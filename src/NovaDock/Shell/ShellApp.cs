using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace NovaDock;

/// <summary>
/// The second NovaDock process ("--shell"): island, desktop and Explorer glass. Separate from the dock so that a third-party
/// shell extension crashing in here can never take the dock down; the dock restarts this process and gives the icons back.
/// </summary>
public class ShellApp
{
    public readonly string Dir; public ShellConfig Cfg;
    public Island Island; public DesktopWindow Desktop; public MenuBar MenuBar; ExplorerGlass glass;
    ExplorerTakeover takeover; MacFrames frames;
    FileSystemWatcher watch; readonly DispatcherTimer reload; readonly string[] args;

    ShellApp(string dir, string[] args)
    {
        Dir = dir; this.args = args; Cfg = ShellConfig.Load(dir);
        reload = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        reload.Tick += (_, _) => { reload.Stop(); Cfg = ShellConfig.Load(Dir); Sync(); };
    }

    internal static ShellApp ForTest(string dir, Action<ShellConfig> set) { var a = new ShellApp(dir, Array.Empty<string>()) { Cfg = new ShellConfig() }; set(a.Cfg); return a; }

    static string Arg(string[] a, string name) { int i = Array.IndexOf(a, name); return i >= 0 && i + 1 < a.Length ? a[i + 1] : null; }

    public static int Run(string[] args)
    {
        var dir = Arg(args, "--config-dir") ?? ShellConfig.DefaultDir;
        bool test = args.Contains("--test");
        using var mtx = new Mutex(true, (test ? "NovaDock.Shell.Test" : "NovaDock.Shell.SingleInstance") + (Arg(args, "--config-dir") is { } own && !string.Equals(own, ShellConfig.DefaultDir, StringComparison.OrdinalIgnoreCase) ? "." + own.Replace((char)92, (char)47) : ""), out bool first);
        if (!first) return 0;
        Directory.CreateDirectory(dir);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }; app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/NovaDock;component/MacScroll.xaml") });
        Guard(app, dir, "shell"); AppleFont.Use(app);
        if (!args.Contains("--gpu")) RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly; // windows that always live: with the graphics card, WPF could end in a loop of making its device anew after a game, drawing nothing
        var me = new ShellApp(dir, args);
        app.Startup += (_, _) => me.Start();
        app.Exit += (_, _) => { me.MenuBar?.Close(); WinToasts.Restore(); WinTaskbar.Restore(dir); me.Desktop?.Restore(); me.glass?.Dispose(); me.takeover?.Dispose(); me.frames?.Dispose(); me.plexus?.Dispose(); };
        app.SessionEnding += (_, _) => { IconShow.Ending(me.Cfg, () => me.Desktop?.Away != false); me.Desktop?.Restore(); WinTaskbar.Restore(dir); };
        AppDomain.CurrentDomain.ProcessExit += (_, _) => { WinToasts.Restore(); NativeIcons.Restore(dir); WinTaskbar.Restore(dir); };
        app.Run();
        NativeIcons.Restore(dir); WinTaskbar.Restore(dir);
        return 0;
    }

    public static void Guard(Application app, string dir, string who)
    {
        string log = Path.Combine(dir, "error.log");
        void W(string s) { try { File.AppendAllText(log, $"{DateTime.Now:s} [{who}] {s}\n"); } catch { } }
        app.DispatcherUnhandledException += (_, e) => { W(e.Exception.ToString()); e.Handled = true; };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => W("FATAL " + e.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, e) => { W("task " + e.Exception); e.SetObserved(); };
    }

    void Start()
    {
        if (int.TryParse(Arg(args, "--parent"), out int pid))
            try
            {
                IconShow.Seed = pid;
                var p = Process.GetProcessById(pid); p.EnableRaisingEvents = true;
                p.Exited += (_, _) => Application.Current.Dispatcher.BeginInvoke(() => Application.Current.Shutdown()); // never outlive the dock
            }
            catch { Application.Current.Shutdown(); return; }
        watch = new FileSystemWatcher(Dir, "shell.json") { EnableRaisingEvents = true };
        void Hit(object s, FileSystemEventArgs e) => Application.Current.Dispatcher.BeginInvoke(() => { reload.Stop(); reload.Start(); });
        watch.Changed += Hit; watch.Created += Hit; watch.Renamed += (s, e) => Hit(s, e);
        ExplorerGlass.RestoreAll(); MacFrames.RestoreAll(); // in case the last run was killed while a window was held invisible
        Sync(); Guard(); Application.Current.Dispatcher.BeginInvoke(async () => { for (int i = 0; i < 40 && Desktop != null && Desktop.Count == 0; i++) await Task.Delay(50); try { if (EventWaitHandle.TryOpenExisting(Curtain.ReadyEvent, out var ready)) using (ready) ready.Set(); } catch { } }, DispatcherPriority.ApplicationIdle); // the curtain may go
        if (Arg(args, "--demo") is { } d) Island?.Dispatcher.BeginInvoke(() => Island.Demo(d), DispatcherPriority.ApplicationIdle);
    }

    /// <summary>Makes what runs match the settings; called at start and after every change.</summary>
    VideoWall film; string badFilm;
    PlexusTapeta.Keeper plexus;
    /// <summary>The animated net: lies between the wallpaper of Windows and the icons, so it needs no desktop of ours. Gone during a full-screen program.</summary>
    void Plexus()
    {
        if (Cfg.Plexus && !full) { if (plexus == null) { PlexusTapeta.Wall.StopAlone(); plexus = new(Cfg.PlexusSpeed / 100, m => Log("plexus: " + m)); MenuBar?.Ink(); } else plexus.Speed = Cfg.PlexusSpeed / 100; }
        else if (plexus != null) { plexus.Dispose(); plexus = null; MenuBar?.Ink(); }
    }
    /// <summary>The film behind the icons: only with our desktop, never during a full-screen program.</summary>
    void Film()
    {
        Plexus(); var want = !Cfg.Plexus && Cfg.VideoWall != "" && Cfg.VideoWall != badFilm && Desktop != null && !full && File.Exists(Cfg.VideoWall) ? Cfg.VideoWall : null; if (film?.Path_ == want) { film?.Place(DockWindow.FindScreen(Cfg.Monitor).Bounds); Desktop?.Under(film?.Handle ?? IntPtr.Zero); return; }
        var old = film; film = null; Desktop?.Under(IntPtr.Zero); old?.Dispose(); if (old?.Path_ != want) MenuBar?.Ink(); if (want == null) return;
        try { film = new VideoWall(want, DockWindow.FindScreen(Cfg.Monitor).Bounds); film.Failed += m => { Log("film wallpaper: " + m); badFilm = want; Film(); MessageBox.Show("Windows nie potrafi odtworzyć tego filmu jako tapety:\n" + want + "\n\nDziałają zwykle pliki MP4 (H.264, HEVC), MOV i WMV.", "NovaDock", MessageBoxButton.OK, MessageBoxImage.Information); }; Desktop.Under(film.Handle); } catch (Exception e) { Log("film wallpaper: " + e); badFilm = want; film?.Dispose(); film = null; }
    }
    void Sync()
    {
        if (!Cfg.NeedsShell && !args.Contains("--test")) { Application.Current.Shutdown(); return; }
        if (Cfg.Island && Island == null) { Island = new Island(this); WinToasts.Start(); if (!Island.Waiting) { Island.Opacity = 0; Island.Show(); Island.Opacity = 1; } }
        else if (!Cfg.Island && Island != null) { WinToasts.Shown = null; Island.Close(); Island = null; }
        else Island?.Place();

        if (Cfg.MenuBar != (MenuBar != null)) { if (Cfg.MenuBar) { MenuBar = new MenuBar(this); MenuBar.Show(); } else { MenuBar.Close(); MenuBar = null; } } else MenuBar?.Place();
        if (Cfg.HideTaskbar) WinTaskbar.Hide(Dir); else WinTaskbar.Restore(Dir);
        if (Cfg.Desktop && Desktop == null) OpenDesktop();
        else if (!Cfg.Desktop && Desktop != null) { Desktop.Restore(); Desktop.Close(); Desktop = null; }
        else Desktop?.ApplyConfig();

        Film();

        if (Cfg.ExplorerGlass) { glass ??= new ExplorerGlass(); glass.SetOpacity(Cfg.ExplorerOpacity); }
        else { glass?.Dispose(); glass = null; }
        TerminalLook.Sync(Cfg.TerminalLook); MacFrames.Alpha = Cfg.GlassApps ? (byte)Math.Clamp(Cfg.GlassAppsOpacity * 2.55, 150, 250) : (byte)0;
        MacFrames.Motion = Cfg.Motion; if (Cfg.Frames) frames ??= new MacFrames(); else { frames?.Dispose(); frames = null; }
        if (Cfg.FilesReplace) takeover ??= new ExplorerTakeover(Dir) { Freed = h => frames?.Again(h) }; else { takeover?.Dispose(); takeover = null; }
    }

    // ---------- the desktop must still be there after hours of a game ----------
    DispatcherTimer guard; SN.WinEventProc front; bool full; DateTime fullSince, lastLook = DateTime.Now; int fails;
    public bool InGame => full; public event Action<bool> GameChanged;
    void Guard()
    {
        bool Look() => SN.Fullscreen(DockWindow.FindScreen(Cfg.Monitor).Bounds); var ui = Application.Current.Dispatcher;
        void Turn()
        {
            bool f = Look();
            if (f != full) { full = f; if (!f) GameRest.Set(false); GameChanged?.Invoke(f); Film(); if (f) GameRest.Set(true); takeover?.Game(f); if (f) fullSince = DateTime.Now; else After(DateTime.Now - fullSince > TimeSpan.FromMinutes(3) ? "a long full-screen program" : null); }
            else if (!f && DateTime.Now.Second == 0 && Handles() > 8000) { Log($"{Handles()} handles, starting again"); Desktop?.Restore(); Environment.Exit(3); }
            else if (!f && DateTime.Now - lastLook > TimeSpan.FromMinutes(3)) After(null);
        }
        guard = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => Turn(), ui);
        front = (_, _, _, _, _, _, _) => ui.BeginInvoke(DispatcherPriority.Normal, () => { if (Look() != full) Turn(); }); SN.SetWinEventHook(3, 3, IntPtr.Zero, front, 0, 0, 2); // out of a game at once, not at the next second
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (_, _) => Later(null); Microsoft.Win32.SystemEvents.PowerModeChanged += (_, e) => { if (e.Mode == Microsoft.Win32.PowerModes.Resume) Later("sleep"); };
        Microsoft.Win32.SystemEvents.SessionSwitch += (_, e) => { if (e.Reason is Microsoft.Win32.SessionSwitchReason.SessionUnlock or Microsoft.Win32.SessionSwitchReason.ConsoleConnect) Later(null); };
        System.Windows.Media.RenderCapability.TierChanged += (_, _) => Later("the graphics card was reset");
        void Later(string why) => Application.Current?.Dispatcher.BeginInvoke(() => After(why));
    }
    /// <summary>Looks whether the desktop is really drawn; why: make a new one in any case.</summary>
    async void After(string why)
    {
        lastLook = DateTime.Now; await Task.Delay(1500); if (full || Desktop == null || !Cfg.Desktop) return; var bad = Desktop.Trouble(); if (bad == null && why == null) { fails = 0; return; }
        for (int i = 0; i < 20 && Desktop?.Busy == true; i++) await Task.Delay(1000); if (Desktop == null || full) return;
        Log($"desktop: {bad ?? "fine"}, made anew{(why == null ? "" : " after " + why)}"); if (bad != null && ++fails >= 3) { Log("desktop: still wrong, starting again"); Desktop.Restore(); Environment.Exit(3); } // the drawing of the whole process is broken: the dock starts a fresh one
        Renew();
    }
    static int Handles() { using var p = Process.GetCurrentProcess(); return p.HandleCount; }
    void Renew() { var old = Desktop; if (old == null) return; OpenDesktop(true, () => { old.Close(); }); }
    public void Log(string s) { try { File.AppendAllText(Path.Combine(Dir, "error.log"), $"{DateTime.Now:s} [shell] {s}\n"); } catch { } }

    void OpenDesktop(bool again = false, Action shown = null)
    {
        Desktop = new DesktopWindow(this, again, shown);
        var d = Desktop;
        d.Closed += (_, _) => { if (Desktop == d) { Desktop = null; if (Cfg.Desktop && !Application.Current.Dispatcher.HasShutdownStarted) reload.Start(); } }; // Explorer restarted and took our window along
        d.Show(); if (film != null) d.Under(film.Handle);
    }

    public void SaveConfig() { Cfg.Save(Dir); Sync(); }

    // ---------- things the dock knows ----------
    DockConfig dock; DateTime dockAt;
    DockConfig Dock()
    {
        var f = Path.Combine(Dir, "settings.json");
        try { var t = File.GetLastWriteTimeUtc(f); if (dock == null || t != dockAt) { dockAt = t; if (ConfigStore.TryRead(f, out var c)) dock = c; } } catch { }
        return dock ??= DockConfig.LiquidGlass(SN.SystemDark());
    }
    /// <summary>Menus look exactly like the dock's.</summary>
    public DockConfig MenuLook() => Dock();
    /// <summary>The place set in the dock's weather widget (any dock), so it is asked for only once.</summary>
    public (double lat, double lon)? WeatherPlace() => WeatherPlace(Dir);
    public static (double lat, double lon)? WeatherPlace(string dir)
    {
        foreach (var f in Directory.GetFiles(dir, "*.json"))
            if (Path.GetFileName(f) is var n && (n == "settings.json" || n.StartsWith("dock")) && ConfigStore.TryRead(f, out var c)
                && c.Items.FirstOrDefault(i => i.Widget == "Weather" && (i.Lat != 0 || i.Lon != 0)) is { } w) return (w.Lat, w.Lon);
        return null;
    }

    public const string SettingsEvent = "NovaDock.OpenShellSettings";
    /// <summary>Asks the dock to close everything; it gives the taskbar and the desktop of Windows back.</summary>
    public void Quit() { if (EventWaitHandle.TryOpenExisting(QuitEvent, out var h)) { h.Set(); h.Dispose(); } else Application.Current.Shutdown(); }
    public const string QuitEvent = "NovaDock.Quit";
    public void OpenSettings() { if (EventWaitHandle.TryOpenExisting(SettingsEvent, out var h)) { h.Set(); h.Dispose(); } }
}

/// <summary>Dock side: starts and watches the shell process.</summary>
static class ShellHost
{
    static Process child; static string dir; static ShellConfig cfg; static readonly Queue<DateTime> crashes = new(); static DispatcherTimer save;
    public static ShellConfig Cfg => cfg ??= ShellConfig.Load(dir ??= ShellConfig.DefaultDir);
    public static string Dir => dir; public static void Use(string d) { if (dir == null) dir = d; }

    public static void Start(string configDir)
    {
        dir = configDir; cfg = ShellConfig.Load(dir);
        NativeIcons.Restore(dir); if (!cfg.HideTaskbar) WinTaskbar.Restore(dir);  // left hidden by a power cut or a kill
        var quit = new EventWaitHandle(false, EventResetMode.AutoReset, ShellApp.QuitEvent); ThreadPool.RegisterWaitForSingleObject(quit, (_, _) => Application.Current?.Dispatcher.BeginInvoke(DockWindow.ExitAll), null, -1, true);
        var ev = new EventWaitHandle(false, EventResetMode.AutoReset, ShellApp.SettingsEvent);
        ThreadPool.RegisterWaitForSingleObject(ev, (_, _) => Application.Current?.Dispatcher.BeginInvoke(() => DockWindow.All.FirstOrDefault()?.OpenSettings(SettingsWindow.ShellPageIndex)), null, -1, false);
        var w = new FileSystemWatcher(dir, "shell.json") { EnableRaisingEvents = true };
        void Hit() => Application.Current?.Dispatcher.BeginInvoke(() => { if (save?.IsEnabled != true) { cfg = ShellConfig.Load(dir); Ensure(); } }); // changed from the desktop's own menu
        w.Changed += (_, _) => Hit(); w.Renamed += (_, _) => Hit(); w.Created += (_, _) => Hit();
        keep = w;
        Application.Current.Exit += (_, _) => Stop();
        Ensure();
    }
    static FileSystemWatcher keep;

    /// <summary>After a change in the settings window: saved a moment later, so dragging a slider does not write 50 files.</summary>
    public static void Changed()
    {
        save ??= new DispatcherTimer(TimeSpan.FromMilliseconds(150), DispatcherPriority.Background, (_, _) => { save.Stop(); cfg.Save(dir); Ensure(); }, Application.Current.Dispatcher);
        save.Stop(); save.Start();
    }

    static void Ensure()
    {
        if (!ShellTest.On) Genie.Quiet(cfg.Motion);
        if (!cfg.NeedsShell || child is { HasExited: false }) return;  // when nothing is on any more, the child leaves by itself
        var psi = new ProcessStartInfo(Environment.ProcessPath) { UseShellExecute = false };
        foreach (var a in new[] { "--shell", "--parent", Environment.ProcessId.ToString(), "--config-dir", dir }) psi.ArgumentList.Add(a);
        var p = child = Process.Start(psi);
        p.EnableRaisingEvents = true;
        p.Exited += (_, _) => Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            WinToasts.Restore(); NativeIcons.Restore(dir); if (stopping || !cfg.HideTaskbar || p.ExitCode == 0) WinTaskbar.Restore(dir);
            if (p != child || stopping || !cfg.NeedsShell) return;
            crashes.Enqueue(DateTime.Now); while (crashes.Count > 0 && DateTime.Now - crashes.Peek() > TimeSpan.FromMinutes(5)) crashes.Dequeue();
            if (crashes.Count <= 3) Ensure(); else WinTaskbar.Restore(dir);  // give up after the third crash in five minutes: ordinary Windows is better than a loop
        });
    }

    static bool stopping;
    static void Stop()
    {
        stopping = true;
        try { if (child is { HasExited: false }) child.WaitForExit(50); } catch { } // it sees us leave and closes itself
        NativeIcons.Restore(dir); WinTaskbar.Restore(dir);
    }
}

/// <summary>Windows' own desktop icons: hidden without touching any setting, and only if they were visible. A marker file remembers that we did it.</summary>
static class NativeIcons
{
    static IntPtr List()
    {
        var v = SN.FindWindowEx(SN.FindWindow("Progman", null), IntPtr.Zero, "SHELLDLL_DefView", null);
        if (v == IntPtr.Zero) SN.EnumWindows((w, _) => { v = SN.FindWindowEx(w, IntPtr.Zero, "SHELLDLL_DefView", null); return v == IntPtr.Zero; }, IntPtr.Zero);
        return v == IntPtr.Zero ? IntPtr.Zero : SN.FindWindowEx(v, IntPtr.Zero, "SysListView32", null);
    }
    static string Marker(string dir) => Path.Combine(dir, "icons-hidden.flag");
    public static void Hide(string dir)
    {
        var l = List();
        if (l == IntPtr.Zero || !SN.IsWindowVisible(l)) return;  // the user already hides them: leave it so, also afterwards
        try { File.WriteAllText(Marker(dir), ""); } catch { }
        SN.ShowWindow(l, 0);
    }
    public static void Restore(string dir)
    {
        if (!File.Exists(Marker(dir))) return;
        var l = List(); if (l != IntPtr.Zero) SN.ShowWindow(l, 5);
        try { File.Delete(Marker(dir)); } catch { }
    }
}

/// <summary>
/// Translucent Windows Explorer without injecting anything into it: the window gets an opacity from outside and a blurred pane is kept under it.
/// </summary>
sealed class ExplorerGlass : IDisposable
{
    /// <summary>After the process was killed: give every Explorer window its full opacity back.</summary>
    public static void RestoreAll() { ExplorerTakeover.Free(); SN.EnumWindows((h, _) => { if (Is(h) && (SN.GetWindowLong(h, SN.GWL_EXSTYLE) & SN.WS_EX_LAYERED) != 0) Clear(h); return true; }, IntPtr.Zero); }
    static ExplorerGlass now;
    /// <summary>The window is being looked at and is invisible: no pane under it; and the other way round, it stays with Explorer.</summary>
    public static void Drop(IntPtr h) { if (now != null && now.panes.Remove(h, out var g)) g.Dispose(); }
    public static void Again(IntPtr h) { if (now != null && Is(h)) now.Add(h); }
    static void Clear(IntPtr h)
    {
        SN.SetLayeredWindowAttributes(h, 0, 255, 2);
        SN.SetWindowLong(h, SN.GWL_EXSTYLE, SN.GetWindowLong(h, SN.GWL_EXSTYLE) & ~SN.WS_EX_LAYERED);
    }

    readonly Dictionary<IntPtr, GlassBackdrop> panes = new(); readonly SN.WinEventProc cb; readonly List<IntPtr> hooks = new(); byte alpha = 225; IntPtr moving; public static byte Alpha { get; private set; } = 255;

    public ExplorerGlass()
    {
        now = this; cb = OnEvent;
        foreach (var (a, b) in new (uint, uint)[] { (0x0003, 0x0003), (0x000A, 0x000B), (0x0016, 0x0017), (0x8001, 0x8003), (0x8004, 0x8004), (0x800B, 0x800B) })
            hooks.Add(SN.SetWinEventHook(a, b, IntPtr.Zero, cb, 0, 0, 2)); // OUTOFCONTEXT | SKIPOWNPROCESS
        SN.EnumWindows((h, _) => { if (Is(h)) Add(h); return true; }, IntPtr.Zero);
    }
    static bool Is(IntPtr h) => SN.IsWindowVisible(h) && SN.ClassOf(h) == "CabinetWClass";

    public void SetOpacity(double pct) { alpha = Alpha = (byte)Math.Clamp(pct * 2.55, 130, 255); foreach (var h in panes.Keys) SN.SetLayeredWindowAttributes(h, 0, alpha, 2); }

    void Add(IntPtr h)
    {
        if (ExplorerTakeover.Holds(h)) return; if (panes.ContainsKey(h)) { Follow(h); return; }
        SN.SetWindowLong(h, SN.GWL_EXSTYLE, SN.GetWindowLong(h, SN.GWL_EXSTYLE) | SN.WS_EX_LAYERED);
        SN.SetLayeredWindowAttributes(h, 0, alpha, 2);
        var g = new GlassBackdrop { Topmost = false, Below = h, SystemCorners = true, Title = "NovaDock – szkło" };
        g.Show(); g.SetKind(false); panes[h] = g; Follow(h);
    }

    void Follow(IntPtr h)
    {
        if (!panes.TryGetValue(h, out var g)) return;
        if (!SN.IsWindowVisible(h) || SN.IsIconic(h) || h == moving) { if (g.IsVisible) g.Hide(); return; }
        if (SN.DwmGetWindowAttribute(h, 9, out var r, 16) != 0) return;  // frame without the invisible resize border
        if (!g.IsVisible) { g.Show(); g.Reset(); }
        int inset = SN.IsZoomed(h) ? 0 : 1;
        g.Place(new Rect(r.L + inset, r.T + inset, Math.Max(2, r.R - r.L - 2 * inset), Math.Max(2, r.B - r.T - 2 * inset)), SN.IsZoomed(h) ? 0 : 8 * SN.Dpi);
    }

    void OnEvent(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time)
    {
        if (obj != 0 || h == IntPtr.Zero) return;
        if (ev == 0x8001) { if (panes.Remove(h, out var g)) g.Dispose(); return; }
        if (!panes.ContainsKey(h)) { if (ev is 0x8002 or 0x0003 && Is(h)) Add(h); return; }
        if (ev == 0x000A) moving = h; else if (ev == 0x000B) moving = IntPtr.Zero; // the pane would trail a frame behind: leave it out while dragging
        if (ev is 0x0003 or 0x8004) panes[h].Reset();   // z-order changed: slip under the window again
        Follow(h);
    }

    public void Dispose()
    {
        if (now == this) now = null; Alpha = 255; foreach (var k in hooks) SN.UnhookWinEvent(k); hooks.Clear();
        foreach (var (h, g) in panes)
        {
            g.Dispose();
            if (SN.IsWindow(h)) Clear(h);
        }
        panes.Clear();
    }
}
