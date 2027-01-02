using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NovaDock;

/// <summary>"--shell-sheet OUTDIR [--config-dir DIR] [--part island|desktop|files]": draws every state off screen into PNG files.
/// Nothing appears on the monitor, takes the focus or touches Windows' icons, so it can run while the user works or plays.</summary>
static partial class ShellTest
{
    public static bool On; static readonly Stopwatch clock = Stopwatch.StartNew(); static string dir; static ImageSource wall;
    static void Log(string s) => File.AppendAllText(Path.Combine(dir, "sheet.log"), $"{clock.ElapsedMilliseconds,6} ms  {s}\n");

    public static int Run(string[] args)
    {
        On = true; if (!args.Contains("--gpu")) RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly; string V(string n) { int i = Array.IndexOf(args, n); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        dir = V("--shell-sheet"); Directory.CreateDirectory(dir); var cfg = V("--config-dir"); var part = V("--part"); int rc = 0;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }; AppleFont.Use(app); app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/NovaDock;component/MacScroll.xaml") }); app.DispatcherUnhandledException += (_, e) => { Log("ERROR " + e.Exception); rc = 1; e.Handled = true; };
        app.Startup += async (_, _) =>
        {
            try
            {
                var w = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Desktop", "WallPaper", "") as string;
                if (File.Exists(w)) { var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.DecodePixelWidth = 2560; b.UriSource = new Uri(w); b.EndInit(); b.Freeze(); wall = b; }
                var jobs = new List<Task>();
                if (part is null or "island") jobs.Add(Islands(cfg)); if (part is null or "desktop") jobs.Add(Desktop(cfg)); if (part is null or "files") jobs.Add(Files(cfg)); if (part is null or "ops") jobs.Add(Ops()); if (part == "move") jobs.Add(Move(cfg)); if (part == "menu") jobs.Add(Menus()); if (part == "wave") jobs.Add(Wave()); if (part == "start") jobs.Add(StartMenu()); if (part == "genie") jobs.Add(Genies()); if (part == "home") jobs.Add(Homes(cfg)); if (part == "monitor") jobs.Add(Monitor_()); if (part == "keys") jobs.Add(Keys__()); if (part == "game") jobs.Add(Game_()); if (part == "steps") jobs.Add(Steps()); if (part == "folder") jobs.Add(FolderWindow(cfg)); if (part == "inside") jobs.Add(Inside(cfg)); if (part == "progress") jobs.Add(Progress()); if (part == "ask") jobs.Add(Asks()); if (part == "shows") jobs.Add(Shows(cfg)); if (part == "own") jobs.Add(OwnFrames()); if (part == "name") jobs.Add(Names(cfg)); if (part == "pace") jobs.Add(Pace()); if (part == "glass") jobs.Add(Glazes()); if (part == "curtain") jobs.Add(Curtains()); if (part == "zoom") jobs.Add(Zooms()); if (part == "speed") jobs.Add(Speed()); if (part == "sharp") jobs.Add(Sharp()); if (part == "edge") jobs.Add(Edge()); if (part == "host") jobs.Add(Host(cfg)); if (part is null or "icons") jobs.Add(Icons()); if (part == "refresh") jobs.Add(Refresh(cfg)); if (part == "bar") jobs.Add(Bar(cfg)); if (part == "film") jobs.Add(FilmTest(cfg)); if (part == "plexus") jobs.Add(PlexusTest(cfg)); if (part == "font") jobs.Add(FontTest(cfg)); if (part == "bin") jobs.Add(BinView(cfg)); if (part is null or "ui") jobs.Add(Ui(cfg)); if (part is "battery") jobs.Add(Battery_()); if (part is null or "live") jobs.Add(Live()); if (part is "toasts") jobs.Add(Toasts());
                await Task.WhenAll(jobs);
            }
            catch (Exception e) { Log("ERROR " + e); rc = 1; }
            Log(failed ? "done, with failures" : "done"); if (failed) rc = 1; app.Shutdown();
        };
        app.Run(); return rc;
    }

    static void Save(string name, double w, double h, double scale, Action<DrawingContext> draw)
    {
        var v = new DrawingVisual(); RenderOptions.SetBitmapScalingMode(v, BitmapScalingMode.HighQuality); using (var dc = v.RenderOpen()) draw(dc);
        var r = new RenderTargetBitmap((int)(w * scale), (int)(h * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32); r.Render(v);
        var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(r)); using var f = File.Create(Path.Combine(dir, name)); e.Save(f); Log("saved " + name);
    }
    static ImageSource Snap(FrameworkElement el, double scale)
    {
        el.UpdateLayout(); var r = new RenderTargetBitmap((int)Math.Ceiling(el.ActualWidth * scale), (int)Math.Ceiling(el.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32); var v = new DrawingVisual(); using (var dc = v.RenderOpen()) { var o = VisualTreeHelper.GetOffset(el); dc.PushTransform(new TranslateTransform(-o.X, -o.Y)); dc.DrawRectangle(new VisualBrush(el) { Stretch = Stretch.None, AutoLayoutContent = false, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(o.X, o.Y, el.ActualWidth, el.ActualHeight)); }
        r.Render(v); r.Freeze(); return r;
    }

    static async Task Islands(string cfg)
    {
        var states = new[] { "idle", "toast", "track", "volume", "download", "done", "player", "today", "battery" }; Batteries.Set(Fakes); var app = ShellApp.ForTest(cfg, c => { c.IslandMusic = false; c.IslandDownloads = false; });
        var all = states.Select(s => { var i = new Island(app); i.Show(); i.Demo(s); return i; }).ToList(); await Task.Delay(1800);
        var shots = all.Select(i => Snap((FrameworkElement)i.Content, 2)).ToList();
        Save("island.png", 1160, 1300, 1.4, dc =>
        {
            if (wall != null) dc.DrawImage(wall, new Rect(-500, -100, 2500, 1406));
            for (int i = 0; i < shots.Count; i++) { double w = ((FrameworkElement)all[i].Content).ActualWidth, h = ((FrameworkElement)all[i].Content).ActualHeight; dc.DrawImage(shots[i], new Rect(290 + i % 2 * 580 - w / 2, 20 + i / 2 * 245, w, h)); }
        });
        all.ForEach(i => i.Close());
    }

    static async Task Desktop(string cfg)
    {
        var app = ShellApp.ForTest(cfg, c => { c.DeskStacks = false; c.DeskWave = true; c.DeskEntrance = true; c.DeskIcon = 64; }); var d = new DesktopWindow(app); d.Show();
        var el = (FrameworkElement)d.Content; void Shot(string n, double k) { var s = Snap(el, k); Save(n, el.ActualWidth, el.ActualHeight, k, dc => { if (wall != null) dc.DrawImage(wall, new Rect(0, 0, el.ActualWidth, el.ActualHeight)); dc.DrawImage(s, new Rect(0, 0, el.ActualWidth, el.ActualHeight)); }); }
        for (int i = 0; i < 100 && d.Count == 0; i++) await Task.Delay(20); await Task.Delay(330); Shot("desktop-entrance.png", 0.6); await Task.Delay(2200);
        Log($"desktop items={d.Count} unique cells={d.Items.Select(i => (i.Col, i.Row)).Distinct().Count()} frames={d.FrameCount} script per frame={d.WorkMs / Math.Max(1, d.FrameCount):0.000} ms");
        int idle = d.FrameCount; await Task.Delay(700); Log($"frames while idle (must be 0): {d.FrameCount - idle}");
        Shot("desktop.png", 0.75); int f0 = d.FrameCount; double w0 = d.WorkMs; var mid = d.Items.OrderBy(i => i.Live?.StartsWith("folder") != true).ThenBy(i => Math.Abs(i.Col - 1) + Math.Abs(i.Row - 3)).First(); d.FakeMouse(new Point(mid.X.Target + 8, mid.Y.Target)); await Task.Delay(900); Shot("desktop-wave.png", 0.75); Log($"script per frame while opening={(d.WorkMs - w0) / Math.Max(1, d.FrameCount - f0):0.000} ms"); Log($"folder under the mouse is open: {mid.Op.X > 0.9}");
        d.FakeMouse(null); await Task.Delay(900); Log($"shortcuts that lead to folders: {d.Items.Count(i => i.Live?.StartsWith("folder") == true && i.Path.EndsWith(".lnk"))}, error: {LiveIcon.LastError}"); Log($"and closed after it left: {mid.Op.X < 0.01}"); app.Cfg.DeskStacks = true; d.ApplyConfig(); await Task.Delay(1300); d.ToggleStack("Dokumenty"); await Task.Delay(1500); Shot("desktop-stacks.png", 0.75); d.Close();
    }

    static Battery[] Fakes => new Battery[] { new("a", "DualSense", "pad", 75, true, false), new("b", "MX Master 4", "mouse", 45, false, false), new("c", "Słuchawki", "headset", 15, false, false) };

    static async Task Files(string cfg)
    {
        FilesApp.Dir = cfg; FilesApp.Cfg = new ShellConfig(); Batteries.Set(Fakes); FilesWindow.sky = (new WeatherService.Report(5, 2, new() { new(DateTime.Today, 2, 7, 1) }, true), DateTime.Now);
        FilesWindow Open(string p) { var w = new FilesWindow(p) { ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0 }; w.Show(); return w; }
        var pics = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures); var a = Open(Environment.GetFolderPath(Environment.SpecialFolder.Windows)); var b = Open(Directory.Exists(pics) ? pics : "pc:"); var c = Open("pc:"); var hm = Open("home:"); await Task.Delay(3000);
        void Shot(FilesWindow w, string n) { var el = (FrameworkElement)w.Content; var s = Snap(el, 1.25); Save(n, el.ActualWidth, el.ActualHeight, 1.25, dc => { if (wall != null) { dc.PushClip(new RectangleGeometry(new Rect(0, 0, el.ActualWidth, el.ActualHeight), 8, 8)); dc.DrawImage(wall, new Rect(-500, -250, 2200, 1238)); } dc.DrawImage(s, new Rect(0, 0, el.ActualWidth, el.ActualHeight)); }); }
        Shot(a, "files-tiles.png"); Shot(b, "files-pictures.png"); Shot(c, "files-pc.png"); Shot(hm, "files-home.png"); hm.Close(); a.TestSelect("win.ini", true); await Task.Delay(700); Shot(a, "files-peek.png");
        FilesApp.Cfg.FilesInfo = true; FilesApp.Cfg.FilesList = true; var l = Open(Environment.GetFolderPath(Environment.SpecialFolder.Windows)); l.TestSelectLater("win.ini"); await Task.Delay(1500); Shot(l, "files-list.png"); foreach (var w in new[] { a, b, c, l }) w.Close();
    }

}
