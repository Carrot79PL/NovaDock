using System.IO;
using System.Windows;

namespace NovaDock;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        AppContext.SetSwitch("Switch.System.Windows.Controls.Text.UseAdornerForTextboxSelectionRendering", false); // selected text white on the colour, not under it
        if (args.Contains("--shell")) return ShellApp.Run(args);   // second process: island, desktop, Explorer glass
        if (args.Contains("--shell-sheet")) return ShellTest.Run(args); // test: every state off screen into PNG files
        if (args.Length == 4 && args[0] == "--test-window") return ShellTest.Window(args);
        if (args.Length == 2 && args[0] == "--system-font") return SystemFont.Run(args[1] == "on");
        if (args.Length == 3 && args[0] == "--net-watch") return NetWatch.Run(args); // started by the activity monitor with the user's consent
        if (args.Contains("--files")) return FilesApp.Run(args);   // Nova Files window
        if (args.Contains("--shell-restore"))              // uninstaller: native desktop icons and solid Explorer windows back
        {
            int rd = Array.IndexOf(args, "--config-dir");
            NativeIcons.Restore(rd >= 0 && rd + 1 < args.Length ? args[rd + 1] : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NovaDock"));
            WinTaskbar.Restore(rd >= 0 && rd + 1 < args.Length ? args[rd + 1] : ShellConfig.DefaultDir); ExplorerGlass.RestoreAll(); MacFrames.RestoreAll(); WinToasts.Restore(); Genie.RestoreAll(); return 0;
        }
        int ws = Array.IndexOf(args, "--weather-sheet");   // test: render every weather icon, day and night, to a PNG
        if (ws >= 0 && ws + 1 < args.Length) { WidgetArt.WeatherSheet(args[ws + 1]); return 0; }
        int au = Array.IndexOf(args, "--autostart");       // --autostart on|off: set start with Windows and exit
        if (au >= 0 && au + 1 < args.Length) { DockWindow.SetAutostart(args[au + 1] == "on"); return DockWindow.IsAutostart() ? 1 : 0; }
        int xb = Array.IndexOf(args, "--extra-backup");    // --extra-backup onedrive on|off / folder PATH|off: set the second copy, make it now and exit
        if (xb >= 0 && xb + 2 < args.Length)
        {
            int cd = Array.IndexOf(args, "--config-dir");
            ExtraBackup.Init(cd >= 0 && cd + 1 < args.Length ? args[cd + 1] : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NovaDock"));
            string val = args[xb + 2];
            if (args[xb + 1] == "onedrive") ExtraBackup.SetOneDrive(val == "on");
            else if (ExtraBackup.SetFolder(val == "off" ? "" : val) != null) return 2;
            ExtraBackup.Flush();
            return ExtraBackup.RunNow() ? 0 : 1;
        }
        bool snapshot = args.Contains("--snapshot") || args.Contains("--debug-menu") || args.Contains("--beside"); // tests that may stand beside the running dock
        using var mtx = new Mutex(true, "NovaDock.SingleInstance", out bool created);
        if (!created && !snapshot) return 0;

        int di = Array.IndexOf(args, "--config-dir");
        string dir = di >= 0 && di + 1 < args.Length ? args[di + 1] : null;
        if (args.Contains("--login")) { Curtain.Warm(); Curtain.Step(0.1); if (Curtain.Wanted(dir ?? ShellConfig.DefaultDir)) Curtain.Start(); Curtain.WaitForExplorer(); }
        ExtraBackup.Init(dir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NovaDock"));
        string restored = ExtraBackup.RestoreIfEmpty(lookInOneDrive: dir == null);
        var stores = DockWindow.DiscoverStores(dir).ToList();
        var main = stores[0];
        if (args.Contains("--debug-anim")) DockView.AnimLog = Path.Combine(main.Dir, "anim.log");
        if (args.Contains("--stats")) DockView.StatsPath = Path.Combine(main.Dir, "stats.log");

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }; AppleFont.Use(app); app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/NovaDock;component/MacScroll.xaml") });
        app.DispatcherUnhandledException += (_, e) =>
        {
            File.AppendAllText(Path.Combine(main.Dir, "error.log"), $"{DateTime.Now:s} {e.Exception}\n");
            e.Handled = true; // a glitch must never take the dock (or its settings) down
        };
        string log = Path.Combine(main.Dir, "error.log");
        AppDomain.CurrentDomain.UnhandledException += (_, e) => File.AppendAllText(log, $"{DateTime.Now:s} FATAL {e.ExceptionObject}\n");
        TaskScheduler.UnobservedTaskException += (_, e) => { File.AppendAllText(log, $"{DateTime.Now:s} task {e.Exception}\n"); e.SetObserved(); };
        app.Exit += (_, e) => File.AppendAllText(log, $"{DateTime.Now:s} exit code {e.ApplicationExitCode}\n");
        app.Startup += (_, _) =>
        {
            RenderGuard.Start(main.Dir, "dock"); ShellHost.Use(main.Dir); DockWindow.Starting = !snapshot; app.Dispatcher.BeginInvoke(() => DockWindow.Starting = false, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            app.SessionEnding += (_, _) => IconShow.Ending(ShellHost.Cfg, () => DockWindow.AllAway);
            if (!snapshot) Tray.Create();
            foreach (var st in snapshot ? stores.Take(1) : stores)
            {
                var cfg = st.Load();
                if (st == main) st.LastLoadMessage ??= restored;
                new DockWindow(st, cfg, st == main ? args : Array.Empty<string>()).Show();
            }
            if (!snapshot) { ShellHost.Start(main.Dir); Curtain.Finish(ShellHost.Cfg.NeedsShell); DockWindow.RenewAutostart(); }
            if (!snapshot) ExtraBackup.Request(); // catch up if the other disk was missing last time
        };
        app.Run();
        ExtraBackup.Flush();
        return 0;
    }
}
