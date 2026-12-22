using System.IO;
using System.Windows;

namespace NovaDock;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        int ws = Array.IndexOf(args, "--weather-sheet");   // test: render every weather icon, day and night, to a PNG
        if (ws >= 0 && ws + 1 < args.Length) { WidgetArt.WeatherSheet(args[ws + 1]); return 0; }
        int au = Array.IndexOf(args, "--autostart");       // --autostart on|off: set start with Windows and exit
        if (au >= 0 && au + 1 < args.Length) { DockWindow.SetAutostart(args[au + 1] == "on"); return DockWindow.IsAutostart() ? 1 : 0; }
        bool snapshot = args.Contains("--snapshot");
        using var mtx = new Mutex(true, "NovaDock.SingleInstance", out bool created);
        if (!created && !snapshot) return 0;

        int di = Array.IndexOf(args, "--config-dir");
        string dir = di >= 0 && di + 1 < args.Length ? args[di + 1] : null;
        var stores = DockWindow.DiscoverStores(dir).ToList();
        var main = stores[0];
        if (args.Contains("--debug-anim")) DockView.AnimLog = Path.Combine(main.Dir, "anim.log");
        if (args.Contains("--stats")) DockView.StatsPath = Path.Combine(main.Dir, "stats.log");

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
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
            if (!snapshot) Tray.Create();
            foreach (var st in snapshot ? stores.Take(1) : stores)
                new DockWindow(st, st.Load(), st == main ? args : Array.Empty<string>()).Show();
        };
        app.Run();
        return 0;
    }
}
