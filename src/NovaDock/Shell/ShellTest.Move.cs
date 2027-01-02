using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using WF = System.Windows.Forms;

namespace NovaDock;

/// <summary>Real windows of another process: dragging by our title bar with the real mouse, and the movements of windows, photographed from the screen.</summary>
static partial class ShellTest
{
    /// <summary>"--test-window std|strip X Y": a window with an ordinary title bar, or one that draws its own like browsers do.</summary>
    public sealed class Dummy : WF.Form
    {
        readonly bool strip, tabs, full;
        public Dummy(string kind, int x, int y) { strip = kind != "std"; tabs = kind == "strip"; strip &= kind != "back"; Text = "Próba " + kind; if (kind == "full") { strip = false; full = true; FormBorderStyle = WF.FormBorderStyle.None; StartPosition = WF.FormStartPosition.Manual; Bounds = WF.Screen.PrimaryScreen.Bounds; BackColor = Color.DarkSlateBlue; Shown += (_, _) => SN.Front(Handle); return; } if (kind == "back") { FormBorderStyle = WF.FormBorderStyle.None; Size = new Size(1500, 1300); BackColor = Color.FromArgb(70, 74, 80); ShowInTaskbar = false; return; } StartPosition = WF.FormStartPosition.Manual; Bounds = new Rectangle(x, y, 900, 620); TopMost = true; BackColor = Color.FromArgb(30, 90, 160); Paint += (_, e) => { for (int i = 0; i < 12; i++) { using var b = new SolidBrush(Color.FromArgb(255 - i * 15, 120 + i * 8, 40 + i * 15)); e.Graphics.FillRectangle(b, 60, 70 + i * 42, 620 - i * 20, 26); } }; }
        protected override bool ShowWithoutActivation => !full;
        protected override void WndProc(ref WF.Message m)
        {
            if (strip && m.Msg == 0x83 && m.WParam != IntPtr.Zero) { m.Result = IntPtr.Zero; return; }
            if (strip && m.Msg == 0x84) { int x = (short)((long)m.LParam & 0xFFFF) - Left, y = (short)(((long)m.LParam >> 16) & 0xFFFF) - Top, r = Width - x; m.Result = (IntPtr)(y > 44 || y < 0 ? 1 : r < 69 ? 20 : r < 138 ? 9 : r < 207 ? 8 : tabs && x > 60 && x < 360 ? 1 : 2); return; }
            base.WndProc(ref m);
        }
    }
    public static int Window(string[] a) { WF.Application.SetHighDpiMode(WF.HighDpiMode.PerMonitorV2); WF.Application.Run(new Dummy(a[1], int.Parse(a[2]), int.Parse(a[3]))); return 0; }

    static async Task<IntPtr> Born(string kind, int x, int y, List<Process> all)
    {
        var p = Process.Start(new ProcessStartInfo(Environment.ProcessPath, $"--test-window {kind} {x} {y}") { UseShellExecute = false }); all.Add(p); MacFrames.TestPids.Add(p.Id);
        for (int i = 0; i < 100; i++) { await Task.Delay(50); p.Refresh(); if (p.MainWindowHandle != IntPtr.Zero) return p.MainWindowHandle; } return IntPtr.Zero;
    }
    static Rectangle Of(IntPtr h) { SN.DwmGetWindowAttribute(h, 9, out var r, 16); return Rectangle.FromLTRB(r.L, r.T, r.R, r.B); }
    static double IdleSeconds() { var l = new LASTIN { size = 8 }; GetLastInputInfo(ref l); return (uint)(Environment.TickCount - (int)l.time) / 1000.0; }

    /// <summary>Presses on the bar with the real mouse and pulls. Only over our own test window, and the mouse goes back to where it was.</summary>
    static async Task<string> Pull(IntPtr h, Point from, Point to)
    {
        SN.GetCursorPos(out var was); SetCursorPos(from.X, from.Y); await Task.Delay(120); var at = SN.WindowFromPoint(new SN.POINT { X = from.X, Y = from.Y }); SN.GetWindowThreadProcessId(at, out int pid);
        if (pid != Environment.ProcessId && !MacFrames.TestPids.Contains(pid)) { SetCursorPos(was.X, was.Y); return "something else is under the mouse, not pressed"; }
        var a = Of(h); mouse_event(2, 0, 0, 0, IntPtr.Zero); Rectangle mid = a; try { await Task.Delay(60); for (int i = 1; i <= 20; i++) { SetCursorPos(from.X + (to.X - from.X) * i / 20, from.Y + (to.Y - from.Y) * i / 20); await Task.Delay(15); if (i == 10) mid = Of(h); } await Task.Delay(80); } finally { mouse_event(4, 0, 0, 0, IntPtr.Zero); }
        await Task.Delay(500); SetCursorPos(was.X, was.Y); var b = Of(h); return $"mouse {to.X - from.X},{to.Y - from.Y}  window half way {mid.X - a.X},{mid.Y - a.Y}  at the end {b.X - a.X},{b.Y - a.Y}  size {a.Width}x{a.Height} -> {b.Width}x{b.Height}";
    }

    static async Task Move(string cfg)
    {
        var all = new List<Process>(); MacFrames frames = null;
        try
        {
            for (int i = 0; i < 60 && IdleSeconds() < 3; i++) await Task.Delay(250); Log($"user idle {IdleSeconds():0.0} s"); if (IdleSeconds() < 3) { Log("FAIL the mouse is in use, not tried"); failed = true; return; }
            var std = await Born("std", 700, 500, all); var strip = await Born("strip", 1900, 500, all); var plain = await Born("plain", 2400, 1300, all); frames = new MacFrames(); await Task.Delay(2200);
            foreach (var (h, n) in (Environment.GetCommandLineArgs().Contains("--plain") ? new[] { (plain, "plain") } : new[] { (std, "std"), (strip, "strip"), (plain, "plain") }))
            {
                Log($"{n}: {frames.TestKind(h)}"); foreach (int dx in new[] { 450, 840 }) { var o = Of(h); var w = SN.WindowFromPoint(new SN.POINT { X = o.Left + dx, Y = o.Top + 18 }); SN.GetWindowThreadProcessId(w, out int wp); Log($"  under the mouse at {dx}: \"{OpenApps.Text(w)}\" {SN.ClassOf(w)} of {(wp == Environment.ProcessId ? "ours" : wp.ToString())}"); }
                var f = Of(h); int y = n != "strip" ? f.Top + 18 : f.Top - 18;
                if (n != "std") { var z = Of(h); await Pull(h, new Point(z.Left + 450, n == "strip" ? z.Top - 18 : z.Top + 18), new Point(z.Left + 300, 0)); await Task.Delay(700); var big = Of(h); int by = n == "strip" ? big.Top - 18 : big.Top + 18; Want(big.Width > 3800, $"{n}: dropped at the top edge fills the screen: {big}"); var r0 = await Pull(h, new Point(big.Left + 1900, by), new Point(big.Left + 1900, by + 500)); var back = Of(h); Want(Math.Abs(back.Width - z.Width) < 12 && back.Top > 400, $"{n}: pulled off the full screen gets its size back: {z.Size} -> {back}"); await Pull(h, new Point(back.Left + 450, n == "strip" ? back.Top - 18 : back.Top + 18), new Point(0, 900)); var half = Of(h); Want(Math.Abs(half.Width - 1920) < 12 && half.Left < 5, $"{n}: left half {half}"); SN.SetWindowPos(h, IntPtr.Zero, f.X, f.Y, 900, 620, 0x14); await Task.Delay(400); f = Of(h); y = n != "strip" ? f.Top + 18 : f.Top - 18; }
                foreach (var (x, place) in new[] { (f.Left + f.Width / 2, "middle"), (f.Right - 60, "right end") }) { var g = Of(h); int dx = f.Left - g.Left, dy = f.Top - g.Top; var r = await Pull(h, new Point(x - dx, y - dy), new Point(x - dx + 140, y - dy + 90)); var e = Of(h); Want(Math.Abs(e.X - g.X - 140) < 12 && Math.Abs(e.Y - g.Y - 90) < 12 && e.Size == g.Size, $"{n}, {place}: {r}"); }
            }
        }
        finally { frames?.Dispose(); foreach (var p in all) try { p.Kill(); } catch { } }
    }
    // ---------- movements ----------
    static readonly Rectangle Scene = new(600, 400, 1500, 1300), Icon = new(1350, 1600, 84, 84);
    /// <summary>Photographs the scene while something happens; the pictures go side by side into one file.</summary>
    static async Task<List<(double ms, Bitmap b)>> Film_(string name, double ms, Action go)
    {
        var r = new List<(double, Bitmap)>(); await Task.Run(() => { using var full = new Bitmap(Scene.Width, Scene.Height); var w = Stopwatch.StartNew(); go(); while (w.ElapsedMilliseconds < ms) { double t = w.Elapsed.TotalMilliseconds; using (var g = Graphics.FromImage(full)) g.CopyFromScreen(Scene.Location, Point.Empty, Scene.Size); var s = new Bitmap(375, 325); using (var g = Graphics.FromImage(s)) { g.DrawImage(full, 0, 0, 375, 325); g.DrawString($"{t:0} ms", SystemFonts.DefaultFont, Brushes.White, 6, 4); } r.Add((t, s)); Thread.Sleep(Math.Max(0, 30 - (int)(w.Elapsed.TotalMilliseconds - t))); } });
        int n = Math.Min(r.Count, 24); using var sheet = new Bitmap(6 * 380, ((n + 5) / 6) * 330); using (var g = Graphics.FromImage(sheet)) for (int i = 0; i < n; i++) g.DrawImage(r[i].Item2, i % 6 * 380, i / 6 * 330); sheet.Save(Path.Combine(dir, name + ".png")); return r;
    }
    static string Blue(List<(double ms, Bitmap b)> f) => string.Join(" ", f.Select(x => { int n = 0; for (int i = 4; i < 375; i += 8) for (int j = 4; j < 325; j += 8) { var c = x.b.GetPixel(i, j); if (c.B > c.R + 50) n++; } return $"{x.ms:0}:{n}"; }));
    static async Task Genies()
    {
        var all = new List<Process>(); var hooks = new List<IntPtr>(); SN.WinEventProc cb = null;
        try
        {
            await Born("back", Scene.X, Scene.Y, all); var h = await Born("std", 900, 500, all); await Task.Delay(700); int one = 1, zero = 0; int mode = 0; double ev = 0; var sw = Stopwatch.StartNew(); SN.GetWindowThreadProcessId(h, out int pid);
            cb = (_, e, w, obj, child, _, _) => { if (obj != 0 || child != 0) return; if (e == 0x16 && w == h) { ev = sw.Elapsed.TotalMilliseconds; if (mode == 2) Win.DwmSetWindowAttribute(h, 3, ref one, 4); if (mode == 3) { Genie.Minimise(h, Icon, IntPtr.Zero, "Bottom"); } } };
            hooks.Add(SN.SetWinEventHook(0x16, 0x16, IntPtr.Zero, cb, 0, 0, 2));
            foreach (var (m, n) in new[] { (0, "windows alone"), (1, "attribute set before"), (2, "attribute set at the event"), (4, "animations of the system off") })
            {
                mode = m; if (m == 4) Genie.Quiet(true); int rc = m == 1 ? Win.DwmSetWindowAttribute(h, 3, ref one, 4) : 0; var f = await Film_("min" + m, 320, () => { sw.Restart(); SN.ShowWindow(h, 7); }); Log($"{n} (result {rc}), event after {ev:0.0} ms, how much of the window is seen: {Blue(f)}"); Win.DwmSetWindowAttribute(h, 3, ref zero, 4); SN.ShowWindow(h, 4); await Task.Delay(500);
            }
            mode = 3; var q = await Film_("genie-in", 650, () => { sw.Restart(); SN.ShowWindow(h, 7); }); Log($"genie in: {Blue(q)}"); await Task.Delay(300);
            q = await Film_("genie-out", 950, () => Genie.Restore(h, Icon, IntPtr.Zero, "Bottom")); Log($"genie out: {Blue(q)}"); Want(!SN.IsIconic(h), "the window is back");
            bool asked = false; q = await Film_("close", 450, () => Genie.Close(h, () => asked = true)); Log($"close: {Blue(q)}"); await Task.Delay(500); Want(asked && (SN.GetWindowLong(h, SN.GWL_EXSTYLE) & 0x80000) == 0 && SN.GetProp(h, Genie.Ghost) == IntPtr.Zero, "a window that did not close is back, nothing left on it");
            all.Last().Kill(); await Task.Delay(200); IntPtr born = IntPtr.Zero; SN.WinEventProc show = (_, _, w, obj, child, _, _) => { if (obj != 0 || child != 0 || born != IntPtr.Zero || !SN.IsWindowVisible(w)) return; SN.GetWindowThreadProcessId(w, out int p); if (!MacFrames.TestPids.Contains(p) || !OpenApps.Text(w).StartsWith("Próba")) return; born = w; Genie.Open(w, Icon, IntPtr.Zero); };
            hooks.Add(SN.SetWinEventHook(0x8002, 0x8002, IntPtr.Zero, show, 0, 0, 2)); Task<IntPtr> b = null; q = await Film_("open", 1500, () => b = Born("std", 900, 500, all)); await b; Log($"open: {Blue(q)}"); await Task.Delay(300); Want(born != IntPtr.Zero && SN.GetProp(born, Genie.Ghost) == IntPtr.Zero && (SN.GetWindowLong(born, SN.GWL_EXSTYLE) & 0x80000) == 0, "the new window is whole"); GC.KeepAlive(show);
        }
        finally { Genie.Quiet(false); foreach (var k in hooks) SN.UnhookWinEvent(k); foreach (var p in all) try { p.Kill(); } catch { } GC.KeepAlive(cb); }
    }
    /// <summary>How smooth the movements are, for a small window and one of the whole screen.</summary>
    static async Task Speed()
    {
        var all = new List<Process>();
        try
        {
            Genie.Quiet(true); Genie.Warm(); var h = await Born("std", 900, 500, all); await Task.Delay(500); var icon = new Rectangle(1900, 2050, 84, 84);
            foreach (var (n, big) in new[] { ("900x620", false), ("whole screen", true) })
            {
                if (big) { SN.ShowWindow(h, 3); await Task.Delay(500); }
                for (int i = 0; i < 2; i++) { Genie.Measure(); SN.ShowWindow(h, 7); Genie.Minimise(h, icon, IntPtr.Zero, "Bottom"); await Task.Delay(800); Log($"{n}, into the dock: {Genie.Result()}; {Genie.Note}"); Genie.Measure(); Genie.Restore(h, icon, IntPtr.Zero, "Bottom"); await Task.Delay(1100); Log($"{n}, back: {Genie.Result()}; {Genie.Note}"); }
            }
        }
        finally { Genie.Quiet(false); foreach (var p in all) try { p.Kill(); } catch { } }
    }
    static void Whole(string n, double k = 0.5) { using var b = new Bitmap(3840, 2160); using (var g = Graphics.FromImage(b)) g.CopyFromScreen(0, 0, 0, 0, b.Size); using var s = new Bitmap(b, (int)(3840 * k), (int)(2160 * k)); s.Save(Path.Combine(dir, n)); Log("saved " + n); }
    /// <summary>Glass under an ordinary window: put on, moved, minimised and back, maximised, taken off.</summary>
    static async Task Glazes()
    {
        var all = new List<Process>(); MacFrames frames = null;
        try
        {
            Genie.Quiet(true); Genie.Warm(); var h = await Born("std", 900, 500, all); MacFrames.Alpha = 219; MacFrames.Motion = true; frames = new MacFrames(); await Task.Delay(2500); bool Layered() => (SN.GetWindowLong(h, SN.GWL_EXSTYLE) & 0x80000) != 0; Want(frames.TestKind(h).EndsWith("glass") && Layered(), frames.TestKind(h)); Whole("glass.png");
            SN.SetWindowPos(h, IntPtr.Zero, 1500, 300, 0, 0, 0x0015); await Task.Delay(400); Whole("glass-moved.png"); SN.ShowWindow(h, 7); Genie.Minimise(h, Icon, IntPtr.Zero, "Bottom"); await Task.Delay(1100); Want(SN.IsIconic(h) && SN.GetProp(h, Genie.Ghost) == IntPtr.Zero && SN.GetProp(h, MacFrames.Glazed) == (IntPtr)219, "minimised, glass kept"); Whole("glass-min.png");
            Genie.Restore(h, Icon, IntPtr.Zero, "Bottom"); await Task.Delay(1300); Want(!SN.IsIconic(h) && Layered() && SN.GetProp(h, Genie.Ghost) == IntPtr.Zero, "back with its glass"); Whole("glass-back.png"); frames.TestZoom(h); await Task.Delay(1000); Want(SN.IsZoomed(h) && Layered(), "maximised"); Whole("glass-max.png"); frames.TestZoom(h); await Task.Delay(900);
            MacFrames.Alpha = 0; await Task.Delay(1800); Want(!Layered() && SN.GetProp(h, MacFrames.Glazed) == IntPtr.Zero, "switched off: solid again"); MacFrames.Alpha = 219; await Task.Delay(1800); frames.Dispose(); frames = null; await Task.Delay(200); Want(!Layered(), "solid after we have gone");
        }
        finally { Genie.Quiet(false); frames?.Dispose(); foreach (var p in all) try { p.Kill(); } catch { } }
    }
    /// <summary>The screen after logging on, with the steps made by hand.</summary>
    static async Task Curtains()
    {
        var w = Stopwatch.StartNew(); Curtain.Start(); Log($"up after {w.ElapsedMilliseconds} ms"); await Task.Delay(500); Whole("curtain-1.png", 0.25); Curtain.Step(0.45); await Task.Delay(700); using var e = new EventWaitHandle(false, EventResetMode.ManualReset, "NovaDock.Test.Ready"); Curtain.Step(0.7); await Task.Delay(700); Whole("curtain-2.png", 0.25); w.Restart(); Curtain.End(); while (Curtain.Ended == null && w.ElapsedMilliseconds < 5000) await Task.Delay(20); Want(Curtain.Ended == "ready", $"gone {w.ElapsedMilliseconds} ms after everything was ready ({Curtain.Ended})"); await Task.Delay(100); Whole("curtain-3.png", 0.25);
    }
    /// <summary>One moment of the movement in full size, and the way to the whole screen and back through our title bar.</summary>
    static async Task Zooms()
    {
        var all = new List<Process>(); MacFrames frames = null;
        try
        {
            Genie.Quiet(true); Genie.Warm(); await Born("back", Scene.X, Scene.Y, all); var h = await Born("std", 900, 500, all); await Task.Delay(500); SN.ShowWindow(h, 7); Genie.Minimise(h, Icon, IntPtr.Zero, "Bottom"); await Task.Delay(210); using (var b = new Bitmap(1000, 900)) { using (var g = Graphics.FromImage(b)) g.CopyFromScreen(880, 480, 0, 0, b.Size); b.Save(Path.Combine(dir, "genie-close.png")); } await Task.Delay(500); SN.ShowWindow(h, 4);
            all[0].Kill(); var strip = await Born("strip", 1900, 900, all); MacFrames.Motion = true; frames = new MacFrames(); await Task.Delay(2000);
            foreach (var (w, n) in new[] { (h, "std"), (strip, "strip") }) for (int i = 0; i < 2; i++)
            {
                Genie.Measure(); var f0 = Of(w); var shots = new List<string>(); await Task.Run(async () => { var sw = Stopwatch.StartNew(); frames.TestZoom(w); await Task.Delay(i == 0 ? 190 : 230); if (true) { using var b0 = new Bitmap(3840, 2160); using (var g = Graphics.FromImage(b0)) g.CopyFromScreen(0, 0, 0, 0, b0.Size); using var s0 = new Bitmap(b0, 1600, 900); s0.Save(Path.Combine(dir, $"zoom-{n}-{i}.png")); } while (sw.ElapsedMilliseconds < 900) { await Task.Delay(40); } }); Log($"{n} {(i == 0 ? "to the whole screen" : "back")} (new size after {Genie.Wait} ms): {f0} -> {Of(w)}; {Genie.Result()}"); await Task.Delay(400); Want((SN.GetWindowLong(w, SN.GWL_EXSTYLE) & 0x80000) == 0 && SN.GetProp(w, Genie.Ghost) == IntPtr.Zero, "given back whole; " + frames.TestKind(w)); if (n == "strip" && i == 0) { using var b = new Bitmap(3840, 2160); using (var g = Graphics.FromImage(b)) g.CopyFromScreen(0, 0, 0, 0, b.Size); using var s = new Bitmap(b, 1280, 720); s.Save(Path.Combine(dir, "zoomed.png")); }
            }
        }
        finally { Genie.Quiet(false); frames?.Dispose(); foreach (var p in all) try { p.Kill(); } catch { } }
    }
    /// <summary>"--film PATH": the film on the screen for a moment, before and after the repair, and how much fine detail is in it.</summary>
    static async Task Sharp()
    {
        var a = Environment.GetCommandLineArgs(); var f = a[Array.IndexOf(a, "--film") + 1]; var r = new Rectangle(0, 45, 1920, 1080); var got = new List<double>(); VideoWall.Top = true;
        foreach (bool old in new[] { true, false })
        {
            VideoWall.NoSize = old; var w = new VideoWall(f, r); SN.SetWindowPos(w.Handle, (IntPtr)(-1), 0, 0, 0, 0, 0x53); for (int i = 0; i < 60 && !w.Playing; i++) await Task.Delay(100); await Task.Delay(300); w.Seek(20); await Task.Delay(1100);
            using var b = new Bitmap(r.Width, r.Height); using (var g = Graphics.FromImage(b)) g.CopyFromScreen(r.Location, Point.Empty, r.Size); var what = w.Drawn; w.Dispose();
            long sum = 0, n = 0; var d = b.LockBits(new Rectangle(0, 0, r.Width, r.Height), System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppRgb); var px = new byte[d.Stride]; for (int y = 20; y < 1060; y += 7) { Marshal.Copy(d.Scan0 + y * d.Stride, px, 0, px.Length); for (int x = 20; x < 1900; x++) { sum += Math.Abs(px[x * 4 + 1] - px[x * 4 + 5]); n++; } } b.UnlockBits(d);
            got.Add(sum / (double)n); Log($"{(old ? "before" : "after")}: {what}, difference between neighbouring pixels {got[^1]:0.00}"); using var s = new Bitmap(b, 1280, 720); s.Save(Path.Combine(dir, old ? "sharp-before.png" : "sharp-after.png")); using var c = b.Clone(new Rectangle(600, 300, 800, 500), b.PixelFormat); c.Save(Path.Combine(dir, old ? "sharp-before-crop.png" : "sharp-after-crop.png"));
        }
    }
    /// <summary>The same with a browser: it draws through the graphics card, and must be drawn as before when its window is given back.</summary>
    static async Task Edge()
    {
        var all = new List<Process>(); IntPtr hook = IntPtr.Zero, born = IntPtr.Zero; var exe = @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"; if (!File.Exists(exe)) { Log("no Edge here"); return; }
        SN.WinEventProc show = (_, _, w, obj, child, _, _) => { if (obj != 0 || child != 0 || born != IntPtr.Zero || SN.ClassOf(w) != "Chrome_WidgetWin_1" || !SN.IsWindowVisible(w)) return; SN.GetWindowThreadProcessId(w, out int wp); if (all.Count == 0 || wp != all[0].Id) return; Log($"shown: title \"{OpenApps.Text(w)}\", style {SN.GetWindowLong(w, SN.GWL_STYLE):X}, one {OpenApps.One(w)}"); if (!Genie.Fits(w, exe)) return; born = w; Genie.Open(w, Icon, IntPtr.Zero); };
        try
        {
            Genie.Quiet(true); hook = SN.SetWinEventHook(0x8002, 0x8002, IntPtr.Zero, show, 0, 0, 2); var page = Path.Combine(dir, "proba.html"); File.WriteAllText(page, "<meta charset=utf-8><title>Próba</title><body style='margin:0;background:#1e5aa0;color:#fff;font:60px sans-serif'>Próba<div style='margin:40px;height:200px;background:#f80'></div>"); var prof = Path.Combine(dir, "edge-profile");
            var f = await Film_("edge-open", 3000, () => all.Add(Process.Start(new ProcessStartInfo(exe, $"--user-data-dir=\"{prof}\" --no-first-run --no-default-browser-check --window-position=450,300 --window-size=800,560 --app=\"{new Uri(page)}\"") { UseShellExecute = false }))); await Task.Delay(600); Log($"edge open: {Blue(f)}");
            Want(born != IntPtr.Zero, "its window was met"); if (born == IntPtr.Zero) return; var g = await Film_("edge-after", 200, () => { }); Want(SN.GetProp(born, Genie.Ghost) == IntPtr.Zero && (SN.GetWindowLong(born, SN.GWL_EXSTYLE) & 0x80000) == 0, "given back whole"); Log($"edge after: {Blue(g)}");
            SN.ShowWindow(born, 6); Genie.Minimise(born, Icon, IntPtr.Zero, "Bottom"); await Task.Delay(700); f = await Film_("edge-out", 900, () => Genie.Restore(born, Icon, IntPtr.Zero, "Bottom")); Log($"edge back: {Blue(f)}"); f = await Film_("edge-close", 900, () => Genie.Close(born, () => Win.PostMessage(born, 0x10, IntPtr.Zero, IntPtr.Zero))); Log($"edge close: {Blue(f)}"); Want(!SN.IsWindow(born), "closed");
        }
        finally { Genie.Quiet(false); SN.UnhookWinEvent(hook); foreach (var p in all) try { p.Kill(true); } catch { } GC.KeepAlive(show); }
    }
    struct LASTIN { public int size; public uint time; } [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTIN l); [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y); [DllImport("user32.dll")] static extern void mouse_event(int f, int x, int y, int d, IntPtr e);
}
