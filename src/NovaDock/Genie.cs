using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using WF = System.Windows.Forms;

namespace NovaDock;

/// <summary>
/// The window movements of macOS for the windows of all programs, from outside: nothing is loaded into them. The moving picture is the live thumbnail the compositor of Windows
/// keeps of every window (also of a minimised one), cut into strips that follow the curve of the genie. Idea of the curve: "MacOS Minimize Animation" for Windhawk by Abdullah Masood (MIT),
/// which does it from inside the programs; the code is our own.
/// </summary>
static partial class Genie
{
    public const string Ghost = "NovaDock.Ghost"; static readonly BlockingCollection<Action> jobs = new(); static Thread thread; static readonly ConcurrentDictionary<IntPtr, long> busy = new();
    public static bool Busy(IntPtr h) => busy.TryGetValue(h, out var t) && Environment.TickCount64 - t < 900;
    static void Do(Action a)
    {
        if (thread == null) { thread = new Thread(() => { foreach (var j in jobs.GetConsumingEnumerable()) try { j(); } catch { } }) { IsBackground = true, Name = "window movements", Priority = ThreadPriority.AboveNormal }; thread.SetApartmentState(ApartmentState.STA); thread.Start(); }
        jobs.Add(a);
    }

    /// <summary>Flows into the dock. to: the icon, in pixels of the screen; under: the dock, which stays in front.</summary>
    public static void Minimise(IntPtr h, Rectangle to, IntPtr under, string edge) { busy[h] = Environment.TickCount64; Do(() => { var f = Normal(h); if (f.Width > 60 && !In(h, f, to, under, edge)) Flow(h, f, to, under, edge, false, null); }); }
    /// <summary>Flows out of the dock; the window itself comes at the end.</summary>
    public static void Restore(IntPtr h, Rectangle from, IntPtr under, string edge) { busy[h] = Environment.TickCount64; Do(() => { var f = Normal(h); void Show() { ShowWindowAsync(h, 9); SN.SetForegroundWindow(h); } if (f.Width <= 60) Show(); else if (!Out(h, f, from, under, edge, Show)) Rise(h, f, from, under, Show); }); }
    /// <summary>A window that was minimised before we could photograph it: one live picture that grows out of the icon.</summary>
    static void Rise(IntPtr h, Rectangle f, Rectangle from, IntPtr under, Action show)
    {
        using var s = new Stage(f, from, under); s.Cut(h, 1, true); var w = Stopwatch.StartNew(); const double ms = 320; while (true) { double t = Math.Min(1, w.Elapsed.TotalMilliseconds / ms), e = 1 - Math.Pow(1 - t, 3); Beat(false); s.One(Mix(from, f, e), (byte)(255 * Math.Min(1, t * 3))); Beat(true); DwmFlush(); if (t >= 1) break; }
        using var last = new Photo(f, s.Handle); show(); for (int i = 0; i < 40 && SN.IsIconic(h); i++) Thread.Sleep(10); Thread.Sleep(170);
    }

    /// <summary>A new window grows out of its icon. It is kept transparent for that moment; whatever happens, it is given back.</summary>
    public static void Open(IntPtr h, Rectangle from, IntPtr under, bool exact = false)
    {
        if (!Hide(h)) return; busy[h] = Environment.TickCount64;
        Do(() =>
        {
            try
            {
                var f = Now(h); if (f.Width < 60) return; var a = exact ? Small(from, f) : from.IsEmpty ? Rectangle.Inflate(f, -f.Width / 10, -f.Height / 10) : new Rectangle(from.X + from.Width / 2 - f.Width / 12, from.Y - f.Height / 24, f.Width / 6, f.Height / 6);
                using var s = new Stage(f, a, under); s.Cut(h, 1, true); var w = Stopwatch.StartNew(); double ms = exact ? 340 : 300;
                while (true) { double t = Math.Min(1, w.Elapsed.TotalMilliseconds / ms), e = 1 - Math.Pow(1 - t, 3.2); s.One(Mix(a, f, e), (byte)(255 * Math.Min(1, t * 2.6))); DwmFlush(); if (t >= 1) break; }
                Give(h); DwmFlush(); DwmFlush();
            }
            finally { Give(h); }
        });
    }
    /// <summary>A window as small as an icon, in the middle of it.</summary>
    static Rectangle Small(Rectangle icon, Rectangle f) { double k = Math.Min(icon.Width / (double)Math.Max(1, f.Width), icon.Height / (double)Math.Max(1, f.Height)); int w = Math.Max(4, (int)(f.Width * k)), h = Math.Max(4, (int)(f.Height * k)); return new(icon.X + (icon.Width - w) / 2, icon.Y + (icon.Height - h) / 2, w, h); }

    /// <summary>Shrinks back into the icon it came from, then the program is asked to close. Without an icon it shrinks a little and fades. If the program has a question first, its window is back at once.</summary>
    public static void Close(IntPtr h, Action close)
    {
        if (SN.IsIconic(h) || !SN.IsWindowVisible(h) || !Hide(h)) { close(); return; } busy[h] = Environment.TickCount64;
        Do(() =>
        {
            bool sent = false;
            try
            {
                var f = Now(h); var (icon, dock) = WindowHome.Ask(h); bool home = !icon.IsEmpty; var to = home ? Small(icon, f) : Rectangle.Inflate(f, -f.Width / 16, -f.Height / 16);
                using (var s = new Stage(f, to, dock)) { s.Cut(h, 1, false); var w = Stopwatch.StartNew(); double ms = home ? 300 : 170; while (true) { double t = Math.Min(1, w.Elapsed.TotalMilliseconds / ms), e = t * t * (3 - 2 * t), o = home ? Math.Clamp((1 - t) / 0.35, 0, 1) : 1 - e; s.One(Mix(f, to, e), (byte)(255 * o)); DwmFlush(); if (t >= 1) break; } }
                sent = true; close(); Task.Run(() => { try { var gone = Stopwatch.StartNew(); while (SN.IsWindow(h) && SN.IsWindowVisible(h)) { Thread.Sleep(25); if (!IsWindowEnabled(h) || GetLastActivePopup(h) is var q && q != h && SN.IsWindowVisible(q)) break; if (gone.ElapsedMilliseconds > (WindowHome.Answers(h) ? 350 : 1800)) break; } } finally { Give(h); } }); // slow to end: it stays out of sight; asking something: it is back
            }
            finally { if (!sent) { Give(h); close(); } }
        });
    }

    // ---------- Windows' own movements ----------
    /// <summary>Off while ours are on, or both would be seen at once. Only for this session of Windows: the user's own choice stays written in the registry and comes back from there.</summary>
    public static void Quiet(bool on)
    {
        if (!on && (ShellTest.On || Environment.GetCommandLineArgs().Any(a => a is "--shell-restore" or "--debug-menu")) && Mutex.TryOpenExisting("NovaDock.SingleInstance", out var dock)) { dock.Dispose(); return; } // a test, or tidying up, next to a dock that is running: it wants it off
        Set(!on && (Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Desktop\WindowMetrics", "MinAnimate", "1") as string) != "0");
    }
    static void Set(bool on) { if (Environment.GetCommandLineArgs().Contains("--snapshot")) return; var a = new ANIM { size = 8 }; SystemParametersInfo(0x48, 8, ref a, 0); if (a.on != 0 == on) return; a = new ANIM { size = 8, on = on ? 1 : 0 }; SystemParametersInfo(0x49, 8, ref a, 0); }
    struct ANIM { public int size, on; } [DllImport("user32.dll")] static extern bool SystemParametersInfo(int a, int n, ref ANIM p, int f);

    // ---------- with the photograph ----------
    static readonly Dictionary<IntPtr, GenieFilm.Picture> kept = new(); static readonly List<IntPtr> age = new(); const int Keep = 6; internal static string Note = "";
    /// <summary>So that the first movement does not wait for the graphics card.</summary>
    public static void Warm() => Do(() => { Rehearse(); try { GenieFilm.Ready(); var r = new Rectangle(0, 0, 64, 64); using var p = GenieFilm.Take(r, 4); var g = new GenieFilm(p, new Rectangle(-32000, -32000, 64, 64), new Rectangle(-32000, -31000, 8, 8), IntPtr.Zero, "Bottom", false); g.Play(1); GenieFilm.Pump(20); g.End(); } catch { GenieFilm.Lost(); } });
    public static void Forget(IntPtr h) { if (thread != null) Do(() => Drop(h)); }
    /// <summary>A game wants the memory of the graphics card for itself.</summary>
    public static void ForgetAll() { if (thread != null) Do(() => { foreach (var h in age.ToList()) Drop(h); }); }
    static void Drop(IntPtr h) { age.Remove(h); if (kept.Remove(h, out var p)) p.Dispose(); }
    static bool In(IntPtr h, Rectangle f, Rectangle icon, IntPtr under, string edge)
    {
        try
        {
            var w = Stopwatch.StartNew(); GenieFilm g; using (var s = new Stage(f, f, under))   // the window is gone already: its picture stands in its place while it is photographed
            {
                s.Cut(h, 1, false); s.One(f, 255); DwmFlush(); GenieFilm.Ready(); DwmFlush(); double t0 = w.Elapsed.TotalMilliseconds; bool whole = f.Width >= WF.Screen.FromRectangle(f).WorkingArea.Width; Drop(h); int corner = whole ? 0 : (int)(8 * GetDpiForWindow(h) / 96.0); var shot = Task.Run(() => GenieFilm.Shoot(f, corner)); kept[h] = GenieFilm.Blank(f); age.Add(h); if (age.Count > Keep) Drop(age[0]);
                double t1 = w.Elapsed.TotalMilliseconds; g = new GenieFilm(kept[h], f, icon, under, edge, false, false); double t2 = w.Elapsed.TotalMilliseconds; kept[h].Fill(shot.Result); g.Show(under); GenieFilm.Pump(6); Note = $"picture there {t0:0} ms, strips made {t2 - t1:0}, {GenieFilm.Times}, ready after {w.Elapsed.TotalMilliseconds:0}";
            }
            try { b0 = 0; g.Play(Time); GenieFilm.Pump((int)Time + 15); } finally { g.End(); } return true;
        }
        catch (Exception e) { Note = e.Message; Drop(h); GenieFilm.Lost(); return false; }
    }
    static bool Out(IntPtr h, Rectangle f, Rectangle icon, IntPtr under, string edge, Action show)
    {
        if (!kept.TryGetValue(h, out var p)) return false; bool shown = false;
        try
        {
            GenieFilm.Ready(); var w = Stopwatch.StartNew(); var g = new GenieFilm(p, f, icon, under, edge, true); Note = $"strips made {w.Elapsed.TotalMilliseconds:0} ms";
            try { b0 = 0; g.Play(Time); GenieFilm.Pump((int)Time + 8); show(); shown = true; var s = Stopwatch.StartNew(); while (s.ElapsedMilliseconds < 400 && SN.IsIconic(h)) GenieFilm.Pump(0); GenieFilm.Pump(170); } finally { g.End(); } // the picture stays until the program has drawn itself anew beneath it
            Drop(h); return true;
        }
        catch (Exception e) { Note = e.Message; Drop(h); GenieFilm.Lost(); return shown; }
    }
    internal static void Composed() { if (Beats == null) return; Beat(false); Beat(true); }

    /// <summary>To the whole screen and back: the live picture of the window grows from where it was, while the window itself takes its new size out of sight.</summary>
    public static void Grow(IntPtr h, Rectangle from, Rectangle bar, bool above, int lights, double barEnd, Action change, Action taken, Action end)
    {
        bool early = change == null; if (SN.IsIconic(h) || from.Width < 60 || early && !Hide(h)) { Do(() => { taken?.Invoke(); change?.Invoke(); end?.Invoke(); }); return; } busy[h] = Environment.TickCount64;
        Do(() =>
        {
            GenieFilm film = null; GenieFilm.Picture pic = null; bool changed = early;
            try
            {
                var all = Rectangle.Union(bar.IsEmpty ? from : Rectangle.Union(from, bar), WF.Screen.FromRectangle(from).Bounds); float corner = (float)(8 * GetDpiForWindow(h) / 96.0);
                try
                {   // with no photograph the live picture does the whole way alone
                    GenieFilm.Ready(); if (!early || !bar.IsEmpty) { var r = early ? bar : bar.IsEmpty ? from : Rectangle.Union(from, bar); var shot = GenieFilm.Shoot(r, 0); pic = GenieFilm.Blank(r); film = new GenieFilm(shot, pic, all, from, bar, above, !early, lights, from.Width >= all.Width ? 0 : corner); film.Lay(from, bar.Height, 0); pic.Fill(shot); film.Show(IntPtr.Zero); }
                }
                catch (Exception e) { Debug.WriteLine(e); film?.End(); film = null; }
                taken?.Invoke(); if (!early && !Hide(h)) { change(); changed = true; return; }
                using var s = new Stage(all, all, film?.Handle ?? IntPtr.Zero); s.Cut(h, 1, false); s.One(from, 255); DwmFlush(); if (!early) { change(); changed = true; }
                var w = Stopwatch.StartNew(); var last = Now(h); int still = 0; while (w.ElapsedMilliseconds < 350) { DwmFlush(); GenieFilm.Tick(); s.Again(); var n = Now(h); if (n == last) still++; else { still = 0; last = n; } s.One(from, 255); if (last != from && still > 4) break; if (w.ElapsedMilliseconds > 180 && last == from) break; }
                Wait = w.ElapsedMilliseconds; if (last == from) return; w.Restart(); const double ms = 260; while (true) { double t = Math.Min(1, w.Elapsed.TotalMilliseconds / ms), e = 1 - Math.Pow(1 - t, 3); Beat(false); var m = Mix(from, last, e); s.One(m, 255); if (film != null) { film.Lay(m, bar.Height + (barEnd - bar.Height) * e, t); GenieFilm.Tick(); } Beat(true); DwmFlush(); if (t >= 1) break; }
                Give(h); DwmFlush(); DwmFlush(); end?.Invoke(); end = null; if (film != null) GenieFilm.Pump(70); // our real title bar comes up under its picture
            }
            finally { Give(h); if (!changed) change?.Invoke(); end?.Invoke(); film?.End(); pic?.Dispose(); }
        });
    }
    internal static long Wait; // how long the window took to get its new size

    // ---------- keeping a window out of sight ----------
    static bool Hide(IntPtr h)
    {
        int ex = SN.GetWindowLong(h, SN.GWL_EXSTYLE); if (SN.GetProp(h, MacFrames.Glazed) != IntPtr.Zero) { if (SN.GetProp(h, Ghost) != IntPtr.Zero) return true; SN.SetProp(h, Ghost, (IntPtr)2); SetLayeredWindowAttributes(h, 0, 0, 2); return true; } if ((ex & 0x80000) != 0) return false; SN.SetProp(h, Ghost, (IntPtr)1); SN.SetWindowLong(h, SN.GWL_EXSTYLE, ex | 0x80000);
        if ((SN.GetWindowLong(h, SN.GWL_EXSTYLE) & 0x80000) == 0 || !SetLayeredWindowAttributes(h, 0, 0, 2)) { Give(h); return false; } return true; // not ours to touch: runs as administrator
    }
    static void Give(IntPtr h)
    {
        if (!SN.IsWindow(h) || SN.GetProp(h, Ghost) == IntPtr.Zero) return; if (SN.GetProp(h, MacFrames.Glazed) is var g && g != IntPtr.Zero) { SetLayeredWindowAttributes(h, 0, (byte)(long)g, 2); RemoveProp(h, Ghost); return; } SetLayeredWindowAttributes(h, 0, 255, 2); SN.SetWindowLong(h, SN.GWL_EXSTYLE, SN.GetWindowLong(h, SN.GWL_EXSTYLE) & ~0x80000); RemoveProp(h, Ghost);
    }
    /// <summary>After this process was killed in the middle of a movement.</summary>
    public static void RestoreAll() { Quiet(false); Hidden(); }
    static void Hidden() => SN.EnumWindows((h, _) => { Give(h); return true; }, IntPtr.Zero);

    static readonly string[] Games = { @"\steamapps\", @"\Epic Games\", @"\XboxGames\", @"\Ubisoft Game Launcher\games\", @"\GOG Galaxy\Games\", @"\EA Games\", @"\Battle.net\Games\", @"\Riot Games\" };
    /// <summary>Ordinary windows of ordinary programs; games and our own windows are left alone.</summary>
    public static bool Fits(IntPtr h, string path)
    {
        int st = SN.GetWindowLong(h, SN.GWL_STYLE); if ((st & 0x00C00000) != 0x00C00000 && (st & 0x00070000) != 0x00070000 || (st & 0x40000000) != 0) return false; if (ShellTest.On) return true; if (path == "" || Games.Any(g => path.Contains(g, StringComparison.OrdinalIgnoreCase)) || Path.GetFileName(path).Equals("NovaDock.exe", StringComparison.OrdinalIgnoreCase)) return false;
        return SN.ClassOf(h) is not ("ApplicationFrameWindow" or "Windows.UI.Core.CoreWindow"); // those come cloaked, Windows moves them itself
    }

    // ---------- measuring ----------
    internal static List<(double at, double work)> Beats; static long b0, b1; internal static int Strips;
    static void Beat(bool worked) { if (Beats == null) return; long n = Stopwatch.GetTimestamp(); double f = 1000.0 / Stopwatch.Frequency; if (b0 == 0) b0 = b1 = n; if (worked) Beats.Add(((n - b0) * f, (n - b1) * f)); else b1 = n; }
    internal static void Measure() { b0 = 0; Beats = new(); }
    internal static string Result()
    {
        var b = Beats; Beats = null; if (b == null || b.Count < 3) return "no frames"; var d = b.Skip(1).Select((x, i) => x.at - b[i].at).OrderBy(x => x).ToList(); return $"{b.Count} frames in {b[^1].at:0} ms = {(b.Count - 1) * 1000 / (b[^1].at - b[0].at):0} fps, between frames: median {d[d.Count / 2]:0.0}, longest {d[^1]:0.0} ms, our work per frame {b.Average(x => x.work):0.0} (max {b.Max(x => x.work):0.0}) ms, strips {Strips}";
    }

    // ---------- where a window is ----------
    static Rectangle Now(IntPtr h) { if (SN.DwmGetWindowAttribute(h, 9, out var r, 16) != 0) SN.GetWindowRect(h, out r); return Rectangle.FromLTRB(r.L, r.T, r.R, r.B); }
    /// <summary>Where a minimised window was, without its invisible edges.</summary>
    static Rectangle Normal(IntPtr h)
    {
        if (!SN.IsIconic(h)) return Now(h); var p = new PLACE { size = Marshal.SizeOf<PLACE>() }; GetWindowPlacement(h, ref p); var n = Rectangle.FromLTRB(p.n.L, p.n.T, p.n.R, p.n.B); var scr = WF.Screen.FromRectangle(n); if ((p.flags & 2) != 0) return scr.WorkingArea; // was maximised
        n.Offset(scr.WorkingArea.X - scr.Bounds.X, scr.WorkingArea.Y - scr.Bounds.Y); int e = (SN.GetWindowLong(h, SN.GWL_STYLE) & 0x40000) != 0 ? (int)Math.Round(7 * GetDpiForWindow(h) / 96.0) : 0; return Rectangle.FromLTRB(n.Left + e, n.Top, n.Right - e, n.Bottom - e);
    }
    static Rectangle Mix(Rectangle a, Rectangle b, double t) { int M(int x, int y) => (int)Math.Round(x + (y - x) * t); return Rectangle.FromLTRB(M(a.Left, b.Left), M(a.Top, b.Top), M(a.Right, b.Right), M(a.Bottom, b.Bottom)); }

    // ---------- the genie ----------
    const double Time = 430;
    static void Flow(IntPtr h, Rectangle f, Rectangle icon, IntPtr under, string edge, bool back, Action end)
    {
        var all = Rectangle.Union(f, icon); using var s = new Stage(all, all, under); bool side = edge is "Left" or "Right"; int n = Math.Clamp((side ? f.Width : f.Height) / 7, 24, 150); s.Cut(h, n, back, side);
        var w = Stopwatch.StartNew(); while (true) { double t = Math.Min(1, w.Elapsed.TotalMilliseconds / Time); Beat(false); s.Bend(f, icon, edge, back ? 1 - t : t); Beat(true); DwmFlush(); if (t >= 1) break; }
        if (end != null) { using var last = new Photo(f, s.Handle); end(); for (int i = 0; i < 40 && SN.IsIconic(h); i++) Thread.Sleep(10); var hold = Stopwatch.StartNew(); while (hold.ElapsedMilliseconds < 260) DwmFlush(); } // the picture stays until Windows has faded the window in beneath it
    }
    /// <summary>Where the line at depth u (0: far edge of the window, 1: at the icon) has its two ends, at the moment t. Ends first bend towards the icon, then the picture slides down along the bent shape.</summary>
    internal static (double a, double b, double p) Line(double v, double t, double start, double size, double goal, double a0, double b0, double a1, double b1)
    {
        double S(double x) { x = Math.Clamp(x, 0, 1); return x * x * (3 - 2 * x); } double bend = S(t / 0.48), slide = S((t - 0.2) / 0.8); double p = start + v * size + slide * (goal - start); if (p > goal) p = goal;
        double q = goal - start < 1 ? 1 : S((p - start) / (goal - start)) * bend; return (a0 + (a1 - a0) * q, b0 + (b1 - b0) * q, p);
    }

    /// <summary>A window without a surface of its own: only thumbnails in it.</summary>
    sealed class Stage : WF.NativeWindow, IDisposable
    {
        Rectangle at; IntPtr[] th = Array.Empty<IntPtr>(); SIZE src; bool side; Win.DWM_THUMBNAIL_PROPERTIES p;
        public Stage(Rectangle a, Rectangle b, IntPtr under)
        {
            at = Rectangle.Union(a, b); at.Inflate(2, 2); CreateHandle(new WF.CreateParams { Caption = "NovaDock – ruch okna", Style = unchecked((int)0x80000000), ExStyle = SN.WS_EX_TOOLWINDOW | SN.WS_EX_NOACTIVATE | 0x8 | 0x20 | 0x80000 | 0x200000, X = at.X, Y = at.Y, Width = at.Width, Height = at.Height }); int one = 1; Win.DwmSetWindowAttribute(Handle, 3, ref one, 4);
            SN.SetWindowPos(Handle, under != IntPtr.Zero ? under : (IntPtr)(-1), at.X, at.Y, at.Width, at.Height, 0x0050);
        }
        public void Cut(IntPtr h, int n, bool back, bool side = false)
        {
            this.side = side; Strips = n; th = new IntPtr[n]; for (int i = 0; i < n; i++) Win.DwmRegisterThumbnail(Handle, h, out th[i]); if (n > 0 && th[0] != IntPtr.Zero) { Win.DwmQueryThumbnailSourceSize(th[0], out var z); src = new SIZE { w = z.cx, h = z.cy }; }
        }
        public void Again() { if (th.Length > 0 && th[0] != IntPtr.Zero) { Win.DwmQueryThumbnailSourceSize(th[0], out var z); src = new SIZE { w = z.cx, h = z.cy }; } }
        void Put(int i, int l, int t, int r, int b, Win.RECT s, byte op, bool vis)
        {
            if (th[i] == IntPtr.Zero) return; p.dwFlags = 0x1F; p.rcDestination = new Win.RECT { left = l - at.X, top = t - at.Y, right = r - at.X, bottom = b - at.Y }; p.rcSource = s; p.opacity = op; p.fVisible = vis && r > l && b > t; p.fSourceClientAreaOnly = false; Win.DwmUpdateThumbnailProperties(th[i], ref p);
        }
        public void One(Rectangle r, byte op) => Put(0, r.Left, r.Top, r.Right, r.Bottom, new Win.RECT { right = src.w, bottom = src.h }, op, true);
        public void Bend(Rectangle f, Rectangle icon, string edge, double t)
        {
            int n = th.Length; bool up = edge == "Top", left = edge == "Left"; double start, size, goal, a0, b0, a1, b1; byte op = (byte)(255 * Math.Clamp((1 - t) / 0.12, 0, 1));
            if (side) { size = f.Width; start = left ? -f.Right : f.Left; goal = left ? -icon.Right : icon.Left; (a0, b0, a1, b1) = (f.Top, f.Bottom, icon.Top, icon.Bottom); } else { size = f.Height; start = up ? -f.Bottom : f.Top; goal = up ? -icon.Bottom : icon.Top; (a0, b0, a1, b1) = (f.Left, f.Right, icon.Left, icon.Right); }
            bool rev = up || left; double reach = Math.Max(goal, start + size); // the far edge travels to the icon
            for (int i = 0; i < n; i++)
            {
                var (xa, xb, y) = Line(i / (double)n, t, start, size, reach, a0, b0, a1, b1); var (xa2, xb2, y2) = Line((i + 1) / (double)n, t, start, size, reach, a0, b0, a1, b1); int l = (int)Math.Round((xa + xa2) / 2), r = (int)Math.Round((xb + xb2) / 2), y0 = (int)Math.Round(y), y1 = (int)Math.Round(y2);
                if (rev) { (y0, y1) = (-y1, -y0); } double v0 = rev ? 1 - (i + 1) / (double)n : i / (double)n, v1 = rev ? 1 - i / (double)n : (i + 1) / (double)n;
                if (side) Put(i, y0, l, y1, r, new Win.RECT { left = (int)(src.w * v0), right = (int)Math.Ceiling(src.w * v1), bottom = src.h }, op, true); else Put(i, l, y0, r, y1, new Win.RECT { top = (int)(src.h * v0), bottom = (int)Math.Ceiling(src.h * v1), right = src.w }, op, true);
            }
        }
        public void Dispose() { foreach (var x in th) if (x != IntPtr.Zero) Win.DwmUnregisterThumbnail(x); if (Handle != IntPtr.Zero) DestroyHandle(); }
        protected override void WndProc(ref WF.Message m) { if (m.Msg == 0x84) { m.Result = (IntPtr)(-1); return; } base.WndProc(ref m); }
    }
    /// <summary>The last picture of the movement: browsers draw themselves anew when they come back and would be black for a moment.</summary>
    sealed class Photo : WF.NativeWindow, IDisposable
    {
        readonly Bitmap b;
        public Photo(Rectangle r, IntPtr over)
        {
            b = new Bitmap(r.Width, r.Height, System.Drawing.Imaging.PixelFormat.Format32bppRgb); using (var g = Graphics.FromImage(b)) g.CopyFromScreen(r.Location, Point.Empty, r.Size);
            CreateHandle(new WF.CreateParams { Caption = "NovaDock – ruch okna", Style = unchecked((int)0x80000000), ExStyle = SN.WS_EX_TOOLWINDOW | SN.WS_EX_NOACTIVATE | 0x8 | 0x20 | 0x80000, X = r.X, Y = r.Y, Width = r.Width, Height = r.Height }); int one = 1; Win.DwmSetWindowAttribute(Handle, 3, ref one, 4); SetLayeredWindowAttributes(Handle, 0, 255, 2);
            SN.SetWindowPos(Handle, over, r.X, r.Y, r.Width, r.Height, 0x0050); SN.SetWindowPos(over, Handle, 0, 0, 0, 0, 0x13); using var q = Graphics.FromHwnd(Handle); q.DrawImageUnscaled(b, 0, 0); DwmFlush();
        }
        protected override void WndProc(ref WF.Message m) { if (m.Msg == 0x14) { m.Result = (IntPtr)1; return; } if (m.Msg == 0x0F && b != null) { base.WndProc(ref m); using var q = Graphics.FromHwnd(Handle); q.DrawImageUnscaled(b, 0, 0); return; } base.WndProc(ref m); }
        public void Dispose() { DestroyHandle(); b.Dispose(); }
    }
    struct SIZE { public int w, h; } [StructLayout(LayoutKind.Sequential)] struct PLACE { public int size, flags, show; public SN.POINT min, max; public SN.RECT n; }
    [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr h); [DllImport("user32.dll")] static extern IntPtr GetLastActivePopup(IntPtr h);
    [DllImport("dwmapi.dll")] static extern int DwmFlush(); [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h, int k, byte a, int f); [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr RemoveProp(IntPtr h, string n);
    [DllImport("user32.dll")] static extern bool GetWindowPlacement(IntPtr h, ref PLACE p); [DllImport("user32.dll")] static extern int GetDpiForWindow(IntPtr h); [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr h, int c);

    /// <summary>Test: what a window looks like in the middle of each movement.</summary>
    internal static void Still(IntPtr h, Rectangle f, Rectangle icon, double t, Action look) { using var s = new Stage(Rectangle.Union(f, icon), f, IntPtr.Zero); s.Cut(h, Math.Clamp(f.Height / 7, 24, 150), false); s.Bend(f, icon, "Bottom", t); DwmFlush(); DwmFlush(); look(); }
}
