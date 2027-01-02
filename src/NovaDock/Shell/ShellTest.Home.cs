using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using Rectangle = System.Drawing.Rectangle;
using Point = System.Windows.Point;

namespace NovaDock;

/// <summary>Windows that grow out of the icon they were opened from and go back into it.</summary>
static partial class ShellTest
{
    /// <summary>The blue of the test window in a picture of the scene, in pixels of the screen.</summary>
    static Rectangle BlueBox(System.Drawing.Bitmap b)
    {
        int l = 999, t = 999, r = -1, d = -1; for (int i = 1; i < b.Width; i += 2) for (int j = 1; j < b.Height; j += 2) { if (i < 110 && j < 26) continue; var c = b.GetPixel(i, j); if (c.B > c.R + 40) { l = Math.Min(l, i); r = Math.Max(r, i); t = Math.Min(t, j); d = Math.Max(d, j); } }
        if (r < 0) return Rectangle.Empty; double kx = Scene.Width / (double)b.Width, ky = Scene.Height / (double)b.Height; return Rectangle.FromLTRB((int)(Scene.X + l * kx), (int)(Scene.Y + t * ky), (int)(Scene.X + (r + 1) * kx), (int)(Scene.Y + (d + 1) * ky));
    }
    static async Task Homes(string cfg)
    {
        for (int i = 0; i < 200 && IdleSeconds() < 6; i++) await Task.Delay(250); if (IdleSeconds() < 6) { Want(false, "the user is working, not tried"); return; }
        foreach (var r in new[] { new Rectangle(-1920, -40, 96, 84), new Rectangle(3700, 2100, 64, 64) }) Want(WindowHome.Unpack(WindowHome.Pack(r)) == r, $"{r} survives the message");
        WindowHome.Suffix = ".Test" + Environment.ProcessId; var all = new List<Process>(); var hooks = new List<IntPtr>(); var me = Environment.ProcessPath; var home = new Rectangle(1750, 1480, 84, 84); int asked = 0; IntPtr one = IntPtr.Zero;
        var dock = new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("test dock") { Width = 10, Height = 10, PositionX = -20000, WindowStyle = unchecked((int)0x90000000), ExtendedWindowStyle = 0x08000088 });
        dock.AddHook((IntPtr h, int m, IntPtr w, IntPtr l, ref bool done) => { if (!WindowHome.Asked(m)) return IntPtr.Zero; done = true; asked++; return WindowHome.Find(w) is { } r ? WindowHome.Pack(r) : IntPtr.Zero; }); WindowHome.Listen(dock.Handle); Genie.Warm(); await Task.Delay(900);
        try
        {
            _ = Born("back", Scene.X, Scene.Y, all); IntPtr back = IntPtr.Zero; for (int i = 0; i < 60 && back == IntPtr.Zero; i++) { await Task.Delay(50); back = SN.FindWindow(null, "Próba back"); } SN.SetWindowPos(back, (IntPtr)(-1), Scene.X, Scene.Y, Scene.Width, Scene.Height, 0x10); await Task.Delay(600); IntPtr born = IntPtr.Zero; Rectangle? claimed = null;
            string late = ""; SN.WinEventProc show = (_, _, w, obj, child, _, time) => { if (obj != 0 || child != 0 || born != IntPtr.Zero || !SN.IsWindowVisible(w)) return; SN.GetWindowThreadProcessId(w, out int p); if (!MacFrames.TestPids.Contains(p) || !OpenApps.Text(w).StartsWith("Próba")) return; born = w; var q0 = Stopwatch.StartNew(); int ago = Environment.TickCount - (int)time; claimed = WindowHome.Claim(w, me, false); double c1 = q0.Elapsed.TotalMilliseconds; Genie.Open(w, claimed ?? default, IntPtr.Zero, claimed != null); late = $"told {ago} ms after it came, icon found in {c1:0.0}, hidden after {q0.Elapsed.TotalMilliseconds:0.0} ms"; SN.SetWindowPos(w, (IntPtr)(-1), 0, 0, 0, 0, 0x13); };
            hooks.Add(SN.SetWinEventHook(0x8002, 0x8002, IntPtr.Zero, show, 0, 0, 2)); WindowHome.Clicked(me, home, IntPtr.Zero);
            Task<IntPtr> b = null; var f = await Film_("home-open", 1500, () => b = Born("std", 900, 500, all)); one = await b; await Task.Delay(300); var full = Of(one); Want(claimed == home, "the new window knows its icon"); Log(late);
            string Way(List<(double ms, System.Drawing.Bitmap b)> q) => string.Join(" ", q.Select(x => { var r = BlueBox(x.b); return r.IsEmpty ? $"{x.ms:0}:-" : $"{x.ms:0}:{r.X + r.Width / 2},{r.Y + r.Height / 2} {r.Width}"; }));
            bool Near(Rectangle r, Rectangle i, int far) => !r.IsEmpty && Math.Abs(r.X + r.Width / 2 - i.X - i.Width / 2) < far && Math.Abs(r.Y + r.Height / 2 - i.Y - i.Height / 2) < far;
            Log("open: " + Way(f)); var seen = f.Select(x => BlueBox(x.b)).Where(r => !r.IsEmpty).ToList(); Want(seen.Count > 3 && seen[0].Width < full.Width * 0.75 && seen[0].Y + seen[0].Height / 2 > full.Y + full.Height / 2 + 30, $"it starts small, towards the icon ({seen.FirstOrDefault()}), whole window {full}"); Want(seen.Count > 0 && Near(seen[^1], full, 60), "and ends at its own place");
            Want(SN.GetProp(one, Genie.Ghost) == IntPtr.Zero && (SN.GetWindowLong(one, SN.GWL_EXSTYLE) & 0x80000) == 0, "the new window is whole");
            f = await Film_("home-close", 700, () => Genie.Close(one, () => Win.PostMessage(one, 0x10, IntPtr.Zero, IntPtr.Zero))); Log("close: " + Way(f)); Log($"backdrop: {Of(back)} style {SN.GetWindowLong(back, SN.GWL_EXSTYLE):X} visible {SN.IsWindowVisible(back)}"); seen = f.Select(x => BlueBox(x.b)).Where(r => !r.IsEmpty).ToList(); Want(asked == 1, $"the dock was asked for the way back once ({asked})");
            Want(seen.Count > 3 && Near(seen[^1], home, 90) && seen[^1].Width < 260, $"it ends at the icon ({seen.LastOrDefault()})"); await Task.Delay(300); Want(!SN.IsWindow(one), "the window is closed"); WindowHome.Gone(one);

            for (int k = 0; k < 4; k++)   // nothing of the whole window may be seen before it grows
            {
                await Task.Delay(60); born = IntPtr.Zero; claimed = null; WindowHome.Clicked(me, home, IntPtr.Zero); Task<IntPtr> again = null; f = await Film_("home-again" + k, 700, () => again = Born("std", 900, 500, all)); var a = await again; var first = f.Select(x => BlueBox(x.b)).FirstOrDefault(r => !r.IsEmpty); Log($"{late}; first seen {first}"); Want(first.Width > 0 && first.Width < full.Width * 0.9, "it is small when it is first seen"); await Task.Delay(200); Win.PostMessage(a, 0x10, IntPtr.Zero, IntPtr.Zero); await Task.Delay(150); WindowHome.Gone(a);
            }
            // who may take a note
            born = (IntPtr)1; WindowHome.Forget(); var x1 = await Born("std", 900, 500, all); var x2 = await Born("std", 1000, 700, all); foreach (var x in new[] { x1, x2 }) SN.SetWindowPos(x, (IntPtr)(-1), 0, 0, 0, 0, 0x13); Want(WindowHome.Claim(x1, me, false) == null, "no click: no icon"); WindowHome.Clicked(me, home, IntPtr.Zero);
            Want(WindowHome.Claim(x1, me, true) == null, "a window of Nova Files does not take the click on a program"); Want(WindowHome.Claim(x1, me, false) == home && WindowHome.Claim(x2, me, false) == null, "one click, one program"); await Task.Delay(30);
            WindowHome.Clicked(Path.GetTempPath(), home, IntPtr.Zero); Want(WindowHome.Claim(x2, me, false) == null && WindowHome.Claim(x2, me, true) == home, "a folder belongs to Nova Files"); await Task.Delay(30);
            var (t1, t2, t3) = ((IntPtr)101, (IntPtr)102, (IntPtr)103); WindowHome.Old(t3); WindowHome.Forget("Gry"); Want(WindowHome.Tile(t3) == null, "an older window does not take the icon of the dock"); Want(WindowHome.Tile(t1) as string == "Gry" && WindowHome.Tile(t1) as string == "Gry", "the folder opened from the dock keeps its icon"); Want(WindowHome.Tile(t2) == null && WindowHome.Tile(t2) == null, "the next window does not"); WindowHome.Gone(t1); WindowHome.Gone(t2);
            WindowHome.Forget("Gry"); WindowHome.Clicked(Path.GetTempPath(), home, IntPtr.Zero); Want(WindowHome.Tile(t2) == null, "a later click on the desktop counts more"); WindowHome.Forget(); Want(WindowHome.Tile(t1) == null, "the Start menu has no icon of a folder"); await Task.Delay(30);
            WindowHome.Clicked(me, home, x1); Want(WindowHome.Claim(x2, me, false) == home, "an icon in a window"); SN.GetWindowRect(x1, out var at); SN.SetWindowPos(x1, IntPtr.Zero, at.L + 40, at.T - 30, 0, 0, 0x15); await Task.Delay(150); Want(WindowHome.Find(x2) == new Rectangle(home.X + 40, home.Y - 30, 84, 84), $"it moves with the window: {WindowHome.Find(x2)}");
            SN.ShowWindow(x1, 7); await Task.Delay(400); Want(WindowHome.Find(x2) == null, "a minimised window has no icon to go back to"); int before = asked; bool told = false; f = await Film_("home-none", 450, () => Genie.Close(x2, () => told = true)); await Task.Delay(700); Want(told && asked == before + 1 && SN.GetProp(x2, Genie.Ghost) == IntPtr.Zero && (SN.GetWindowLong(x2, SN.GWL_EXSTYLE) & 0x80000) == 0, "without an icon it fades; a window that stays open is back"); GC.KeepAlive(show);
        }
        finally { foreach (var k in hooks) SN.UnhookWinEvent(k); foreach (var p in all) try { p.Kill(); } catch { } dock.Dispose(); }
    }

    /// <summary>The dark moment around a game, and what the process gives back meanwhile. Covers the real screen for a few seconds, so it waits for an idle user.</summary>
    static async Task Game_()
    {
        for (int i = 0; i < 80 && IdleSeconds() < 6; i++) await Task.Delay(500); if (IdleSeconds() < 6) { Log("SKIPPED: the user is working"); return; }
        var all = new List<Process>(); var told = new List<bool>(); GameFade.Test = true; var fade = new GameFade(b => { lock (told) told.Add(b); });
        var w = new System.Windows.Window { Width = 900, Height = 600, Left = 60, Top = 60, ShowActivated = false, ShowInTaskbar = false, Background = System.Windows.Media.Brushes.Teal, Content = new System.Windows.Controls.TextBlock { Text = "NovaDock", FontSize = 120, Foreground = System.Windows.Media.Brushes.White } }; w.Show(); await Task.Delay(700);
        async Task<List<(double t, int a)>> See(int ms, Action act) { var r = new List<(double, int)>(); var c = Stopwatch.StartNew(); var run = Task.Run(() => { while (c.ElapsedMilliseconds < ms) { var h = FindWindowW(null, GameFade.Caption); int a = 0; if (h != IntPtr.Zero && SN.IsWindowVisible(h) && GetLayered(h, out _, out byte b, out _)) a = b; r.Add((c.Elapsed.TotalMilliseconds, a)); Thread.Sleep(4); } }); act(); await run; return r; }
        string Line(List<(double t, int a)> r) { var on = r.Where(x => x.a > 0).ToList(); return on.Count == 0 ? "nothing" : $"from {on[0].t:0} to {on[^1].t:0} ms, darkest {on.Max(x => x.a)}, first dark {on.First(x => x.a == on.Max(y => y.a)).t:0}, biggest step {r.Zip(r.Skip(1), (p, q) => Math.Abs(p.a - q.a)).Max()}"; }
        try
        {
            var p = await Born("std", 300, 200, all); await Task.Delay(500); var q = await See(900, () => { }); Want(q.All(x => x.a == 0), "an ordinary window: no fade");
            var g = IntPtr.Zero; q = await See(3200, async () => g = await Born("full", 0, 0, all)); Log("into the game: " + Line(q)); Want(q.Any(x => x.a == 255) && q[^1].a == 0, "into the game: dark and bright again"); lock (told) Want(told.SequenceEqual(new[] { true }), "the dock was told once: a game");
            Want(SN.GetForegroundWindow() == g, "the game stays in front"); var me = Process.GetCurrentProcess(); var drawn = System.Windows.Media.RenderOptions.ProcessRenderMode; me.Refresh(); long a0 = me.WorkingSet64, v0 = Vram(); GameRest.Set(true, 0); await Task.Delay(3500); me.Refresh(); long a1 = me.WorkingSet64, v1 = Vram(); Log($"memory {a0 >> 20} -> {a1 >> 20} MB, graphics card {v0 >> 20} -> {v1 >> 20} MB"); Want(a1 < a0 / 2, "most of the memory is given back"); Want(v1 <= v0, "graphics memory does not grow");
            q = await See(1700, () => { foreach (var x in all.Skip(1)) x.Kill(); }); Log("out of the game: " + Line(q)); var first = q.FirstOrDefault(x => x.a > 0); Want(first.a == 255, "out of the game: dark at once"); Want(q[^1].a == 0, "out of the game: bright again"); lock (told) Want(told.Count == 2 && !told[1], "the dock was told: the game is over");
            GameRest.Set(false); await Task.Delay(900); me.Refresh(); Log($"after: memory {me.WorkingSet64 >> 20} MB, graphics card {Vram() >> 20} MB, priority {me.PriorityClass}, drawing {System.Windows.Media.RenderOptions.ProcessRenderMode}"); Want(me.PriorityClass == ProcessPriorityClass.Normal && System.Windows.Media.RenderOptions.ProcessRenderMode == drawn, "everything is as before");
            using var bmp = new System.Drawing.Bitmap(900, 300); SN.Front(new System.Windows.Interop.WindowInteropHelper(w).Handle); w.Topmost = true; await Task.Delay(300); using (var gr = System.Drawing.Graphics.FromImage(bmp)) gr.CopyFromScreen((int)(100 * SN.Dpi), (int)(140 * SN.Dpi), 0, 0, bmp.Size); int teal = 0, white = 0; for (int y = 0; y < 300; y += 5) for (int x = 0; x < 900; x += 5) { var c = bmp.GetPixel(x, y); if (c.R < 20 && Math.Abs(c.G - 128) < 12) teal++; else if (c.R > 230) white++; } Log($"window after the game: teal {teal}, white {white}"); Want(teal > 1000 && white > 100, "our window is drawn again");
        }
        finally { fade.Dispose(); GameFade.Test = false; w.Close(); foreach (var x in all) try { x.Kill(); } catch { } }
    }
    static long Vram() { try { using var c = new System.Management.ManagementObjectSearcher($"SELECT Name, DedicatedUsage FROM Win32_PerfFormattedData_GPUPerformanceCounters_GPUProcessMemory"); long s = 0; foreach (var o in c.Get()) if (((string)o["Name"]).StartsWith($"pid_{Environment.ProcessId}_")) s += Convert.ToInt64(o["DedicatedUsage"]); return s; } catch { return 0; } }
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern IntPtr FindWindowW(string c, string t); [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetLayeredWindowAttributes")] static extern bool GetLayered(IntPtr h, out int k, out byte a, out int f);
    /// <summary>Where the windows of many folders go.</summary>
    static async Task Steps()
    {
        FilesApp.Cfg = new ShellConfig(); FilesApp.Dir ??= dir; var one = Directory.CreateDirectory(Path.Combine(dir, "rozmiar")).FullName; var two = Directory.CreateDirectory(Path.Combine(dir, "inny")).FullName; foreach (var x in new[] { one, two }) File.Delete(x + ":NovaDock.Window"); var date = Directory.GetLastWriteTimeUtc(one);
        FilesWindow Win_(string p) { var w = new FilesWindow(p) { ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0 }; w.Show(); return w; }
        var a = Win_(one); await Task.Delay(500); Want(a.Width == 1180 && a.Height == 760, "a folder never sized opens as before"); a.TestResized(); Want(!File.Exists(one + ":NovaDock.Window"), "only moved: nothing is written"); a.Width = 900; a.Height = 620; await Task.Delay(100); a.TestResized(); a.Close(); Want(File.ReadAllText(one + ":NovaDock.Window") == "900x620" && Directory.GetLastWriteTimeUtc(one) == date, "its size is kept with the folder, the date stays");
        a = Win_(one); var b = Win_(two); await Task.Delay(300); Want(a.Width == 900 && a.Height == 620 && b.Width == 1180, "the folder opens in its size, another one does not"); b.Close(); b = Win_("select:" + Path.Combine(one, "x.txt")); Want(b.Width == 900, "also from \"show in folder\""); a.Close(); b.Close();
        a = Win_("pc:"); a.Width = 1000; await Task.Delay(100); a.TestResized(); a.Close(); b = Win_("pc:"); Want(b.Width == 1000 && FilesApp.Cfg.FilesViews.Count == 1, "places that are no folders are remembered in the settings"); b.Close();
        foreach (var (n, area, size) in new[] { ("4K at 150 %", new Rect(0, 34, 2560, 1310), new Size(1180, 760)), ("full HD", new Rect(0, 34, 1920, 950), new Size(1180, 760)), ("second screen, small", new Rect(-1366, 0, 1366, 700), new Size(1180, 760)) })
        {
            var open = new List<Rect>(); for (int i = 0; i < 14; i++) open.Add(new Rect(FilesWindow.Next(open, area, size), size)); Log($"{n}: " + string.Join(" ", open.Select(r => $"{r.X:0},{r.Y:0}")));
            Want(Math.Abs(open[0].X + size.Width / 2 - area.X - area.Width / 2) < 1, $"{n}: the first is in the middle"); Want(open.All(r => r.X >= area.X && r.Y >= area.Y && r.X <= Math.Max(area.X, area.Right - size.Width) && r.Y <= Math.Max(area.Y, area.Bottom - size.Height)), $"{n}: all stay on the screen");
            if (area.Height > size.Height) { int same = 0; for (int i = 0; i < open.Count; i++) for (int j = 0; j < i; j++) if (Math.Abs(open[i].X - open[j].X) < 15 && Math.Abs(open[i].Y - open[j].Y) < 15) same++; Want(same == 0, $"{n}: no two in the same place"); Want(open[1].X - open[0].X == FilesWindow.StepX && open[1].Y - open[0].Y == FilesWindow.StepY, $"{n}: the second is one step further"); }
            if (open.Count > 3) { var left = open.Take(3).ToList(); left.RemoveAt(0); Want(Math.Abs(FilesWindow.Next(left, area, size).X - open[0].X) < 1, $"{n}: when the middle is free again, it is used first"); }
        }
    }
    /// <summary>A window of Nova Files of its own: out of an icon and back into it.</summary>
    static async Task FolderWindow(string cfg)
    {
        for (int i = 0; i < 200 && IdleSeconds() < 6; i++) await Task.Delay(250); if (IdleSeconds() < 6) { Want(false, "the user is working, not tried"); return; }
        var root = Path.Combine(dir, "Okno"); foreach (var n in new[] { "Alfa", "Beta", "Gamma", "Delta" }) Directory.CreateDirectory(Path.Combine(root, n)); WindowHome.Suffix = ".Test" + Environment.ProcessId; FilesApp.Dir = cfg; FilesApp.Cfg = new ShellConfig { Motion = true }; FilesWindow.TestMove = true; var all = new List<Process>(); var home = new Rectangle(1750, 1480, 84, 84);
        try
        {
            _ = Born("back", Scene.X, Scene.Y, all); IntPtr back = IntPtr.Zero; for (int i = 0; i < 60 && back == IntPtr.Zero; i++) { await Task.Delay(50); back = SN.FindWindow(null, "Próba back"); } SN.SetWindowPos(back, (IntPtr)(-1), Scene.X, Scene.Y, Scene.Width, Scene.Height, 0x10); await Task.Delay(400); bool cloaked(IntPtr h) => Win.DwmGetWindowAttribute(h, 14, out int c, 4) == 0 && c != 0;
            WindowHome.Clicked(root, home, IntPtr.Zero); FilesWindow w = null; var ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            await Film_("folder-open", 1100, () => ui.BeginInvoke(() => { w = new FilesWindow(root) { Topmost = true, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = 700 / SN.Dpi, Top = 480 / SN.Dpi, Width = 800, Height = 560 }; w.Show(); }));
            var h = new System.Windows.Interop.WindowInteropHelper(w).Handle; Want(!cloaked(h), "the window is shown"); Want(WindowHome.Find(h) == home, "it knows its icon");
            await Film_("folder-close", 700, () => ui.BeginInvoke(w.Close)); await Task.Delay(300); Want(!SN.IsWindow(h), "the window is closed");
        }
        finally { foreach (var p in all) try { p.Kill(); } catch { } }
    }

    /// <summary>A folder that is opened in the same window of Nova Files, and the way back.</summary>
    static async Task Inside(string cfg)
    {
        var root = Path.Combine(dir, "Folder"); if (Directory.Exists(root)) Directory.Delete(root, true); foreach (var n in new[] { "Alfa", "Beta", "Gamma", "Delta" }) { Directory.CreateDirectory(Path.Combine(root, n)); for (int i = 0; i < 7; i++) File.WriteAllText(Path.Combine(root, n, $"plik {n} {i}.txt"), "x"); }
        FilesApp.Dir = cfg; FilesApp.Cfg = new ShellConfig(); var w = View(root); await Task.Delay(1500); var e = (FrameworkElement)w.Content; var icon = w.TestIcon("Gamma"); Want(icon.Width > 20, $"the icon of Gamma: {icon}");
        async Task<List<(double, ImageSource)>> Roll(Action go) { var r = new List<(double, ImageSource)>(); var sw = Stopwatch.StartNew(); go(); while (sw.ElapsedMilliseconds < 620) { r.Add((sw.Elapsed.TotalMilliseconds, Snap(e, 0.5))); await Task.Delay(30); } return r; }
        void Sheet(string n, List<(double ms, ImageSource s)> q) { q = q.Take(12).ToList(); double a = e.ActualWidth * 0.5, b = e.ActualHeight * 0.5; Log($"{n}: " + string.Join(" ", q.Select(x => $"{x.ms:0}"))); Save(n + ".png", a * 4, b * 3, 1, dc => { dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(40, 44, 52)), null, new Rect(0, 0, a * 4, b * 3)); for (int i = 0; i < q.Count; i++) dc.DrawImage(q[i].s, new Rect(i % 4 * a, i / 4 * b, a, b)); }); }
        Sheet("inside-open", await Roll(() => w.TestOpen("Gamma"))); Want(w.Title.StartsWith("Gamma") && w.TestIcon("plik Gamma 3.txt").Width > 10, "the folder is open and its files lie in place"); Sheet("inside-back", await Roll(w.TestBack)); await Task.Delay(300); Want(w.Title.StartsWith("Folder") && w.TestIcon("Gamma") == icon, $"back: Gamma is where it was ({w.TestIcon("Gamma")})"); w.Close();
    }
}
