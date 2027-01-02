using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace NovaDock;

/// <summary>How an icon stands at one moment: moved, turned, slanted, scaled, faded.</summary>
struct Pose
{
    public double X, Y, S, W, R, K, O; // S: size, W: extra width (a turn around the upright axis), K: slant
    /// <summary>In front of everything else that is done to the icon, whose middle is at 0,0 and whose size is given.</summary>
    public Matrix At(double size, double ox, double oy) { var m = Matrix.Identity; double a = ox * size, b = oy * size; m.Translate(-a, -b); m.Skew(K, 0); m.Scale(S * W, S); m.Rotate(R); m.Translate(a + X, b + Y); return m; }
}

/// <summary>
/// The icons of the desktop and the dock appear and go away in a way the user picks. The movements are the keyframes of animate.css 3.7.2 by Daniel Eden (MIT),
/// worked out here because there is no browser; "Dock" is our own.
/// </summary>
sealed class IconMove
{
    public readonly string Key, Name; public double Time = 1, Ox, Oy, Spread = 0.45; public bool ToDock; readonly (double a, double b, double c, double d) ease; double[][] x, y, s, f, r, k, o; // each: moment, value, moment, value...
    IconMove(string key, string name, double time, (double, double, double, double)? e = null) { Key = key; Name = name; Time = time; ease = e ?? (0.25, 0.1, 0.25, 1); }
    static double[][] T(params double[] v) => Enumerable.Range(0, v.Length / 2).Select(i => new[] { v[2 * i], v[2 * i + 1] }).ToArray();
    static readonly (double, double, double, double) Soft = (0.215, 0.61, 0.355, 1), OutE = (0, 0, 0.58, 1), InE = (0.42, 0, 1, 1), InOut = (0.42, 0, 0.58, 1);

    public static readonly IconMove[] In =
    {
        new("Rise", "Unoszenie", 0.7, Soft) { y = T(0, 0.9, 1, 0), s = T(0, 0.6, 1, 1), o = T(0, 0, 0.7, 1) },
        new("Bounce", "Sprężynka", 0.75, Soft) { s = T(0, 0.3, 0.2, 1.1, 0.4, 0.9, 0.6, 1.03, 0.8, 0.97, 1, 1), o = T(0, 0, 0.6, 1) },
        new("Drop", "Spadanie z góry", 1, Soft) { y = T(0, -25, 0.6, 0.25, 0.75, -0.1, 0.9, 0.05, 1, 0), o = T(0, 0, 0.6, 1) },
        new("Zoom", "Powiększanie", 0.6) { s = T(0, 0.3, 1, 1), o = T(0, 0, 0.5, 1) },
        new("Jack", "Pudełko z niespodzianką", 0.9) { s = T(0, 0.1, 1, 1), r = T(0, 30, 0.5, -10, 0.7, 3, 1, 0), o = T(0, 0, 1, 1), Oy = 0.5 },
        new("Roll", "Wtaczanie", 0.8) { x = T(0, -1, 1, 0), r = T(0, -120, 1, 0), o = T(0, 0, 1, 1) },
        new("Flip", "Obracanie", 0.9, InE) { f = T(0, 90, 0.4, -20, 0.6, 10, 0.8, -5, 1, 0), o = T(0, 0, 0.6, 1) },
        new("Light", "Z prędkością światła", 0.8, OutE) { x = T(0, 1, 0.6, 0), k = T(0, -30, 0.6, 20, 0.8, -5, 1, 0), o = T(0, 0, 0.6, 1) },
        new("Dock", "Wylatują z docka", 0.75, Soft) { s = T(0, 0.12, 1, 1), o = T(0, 0, 0.25, 1), ToDock = true },
        new("Fade", "Przenikanie", 0.6) { o = T(0, 0, 1, 1) },
    };
    public static readonly IconMove[] Out =
    {
        new("Rise", "Opadanie", 0.5, InE) { y = T(0, 0, 1, 0.9), s = T(0, 1, 1, 0.6), o = T(0.2, 1, 1, 0) },
        new("Bounce", "Sprężynka", 0.6) { s = T(0, 1, 0.2, 0.9, 0.5, 1.1, 0.55, 1.1, 1, 0.3), o = T(0.55, 1, 1, 0) },
        new("Drop", "Spadanie w dół", 0.7) { y = T(0, 0, 0.2, 0.1, 0.4, -0.2, 0.45, -0.2, 1, 17), o = T(0.45, 1, 1, 0) },
        new("Zoom", "Pomniejszanie", 0.5) { s = T(0, 1, 0.5, 0.3, 1, 0.3), o = T(0, 1, 0.5, 0) },
        new("Hinge", "Urwany zawias", 1, InOut) { y = T(0.8, 0, 1, 6), r = T(0, 0, 0.2, 80, 0.4, 60, 0.6, 80, 0.8, 60, 1, 0), o = T(0.8, 1, 1, 0), Ox = -0.5, Oy = -0.5, Spread = 0.25 },
        new("Roll", "Wytaczanie", 0.6) { x = T(0, 0, 1, 1), r = T(0, 0, 1, 120), o = T(0, 1, 1, 0) },
        new("Flip", "Obracanie", 0.55) { f = T(0, 0, 0.3, -15, 1, 90), o = T(0.3, 1, 1, 0) },
        new("Light", "Z prędkością światła", 0.5, InE) { x = T(0, 0, 1, 1), k = T(0, 0, 1, 30), o = T(0, 1, 1, 0) },
        new("Dock", "Wciągane do docka", 0.6, InE) { s = T(0, 1, 1, 0.12), o = T(0.8, 1, 1, 0), ToDock = true },
        new("Fade", "Przenikanie", 0.5) { o = T(0, 1, 1, 0) },
    };
    /// <summary>null: none wanted.</summary>
    public static IconMove Pick(IconMove[] from, string key, int seed) => key == "None" ? null : key == "Random" ? from[(int)((uint)(seed * 2654435761L >> 7) % from.Length)] : from.FirstOrDefault(c => c.Key == key) ?? from[0];
    public static (string, string)[] Choice(IconMove[] from) => from.Select(c => (c.Key, c.Name)).Append(("Random", "Losowa – za każdym razem inna")).Append(("None", "Bez animacji")).ToArray();

    double Bend(double p)
    {
        if (p <= 0) return 0; if (p >= 1) return 1; double lo = 0, hi = 1, t = p; static double Z(double a, double b, double t) => 3 * (1 - t) * (1 - t) * t * a + 3 * (1 - t) * t * t * b + t * t * t;
        for (int i = 0; i < 18; i++) { if (Z(ease.a, ease.c, t) < p) lo = t; else hi = t; t = (lo + hi) / 2; } return Z(ease.b, ease.d, t);
    }
    double Of(double[][] q, double p, double none)
    {
        if (q == null) return none; if (p <= q[0][0]) return q[0][1];
        for (int i = 1; i < q.Length; i++) if (p <= q[i][0]) return q[i - 1][1] + (q[i][1] - q[i - 1][1]) * Bend((p - q[i - 1][0]) / (q[i][0] - q[i - 1][0])); return q[^1][1];
    }
    /// <summary>p: 0..1; size: of the icon, the lengths are counted in it; dock: the way from the icon to the dock.</summary>
    public Pose At(double p, double size, Vector dock)
    {
        var z = new Pose { X = Of(x, p, 0) * size, Y = Of(y, p, 0) * size, S = Of(s, p, 1), W = Math.Cos(Of(f, p, 0) * Math.PI / 180), R = Of(r, p, 0), K = Of(k, p, 0), O = Math.Clamp(Of(o, p, 1), 0, 1) };
        if (ToDock) { double e = (z.S - 0.12) / 0.88; z.X = dock.X * (1 - e); z.Y = dock.Y * (1 - e) * (1 + 0.35 * e); } return z;
    }
}

/// <summary>Plays a clip over a row of icons, one a little after the other.</summary>
sealed class IconShow
{
    IconMove clip; double t; public bool Running { get; private set; } public bool Covered { get; private set; } public bool Showing { get; private set; } = true; public double Total => clip == null ? 0 : clip.Time + clip.Spread; public double Left => Running ? Total - t : 0;
    public IconMove Now => clip;
    public void Cover() { Covered = true; Running = false; Showing = false; }
    public void Play(IconMove c, bool show) { clip = c; t = 0; Showing = show; Running = c != null; Covered = c == null && !show; }
    public void Step(double dt) { if (!Running) return; t += dt; if (t >= Total) { Running = false; Covered = !Showing; } }
    /// <summary>order: 0 the first icon, 1 the last. null: the icon stands as always.</summary>
    public Pose? Of(double order, double size, Vector dock) => Covered ? default(Pose) : !Running ? null : clip.At((t - Math.Clamp(order, 0, 1) * clip.Spread) / clip.Time, size, dock);

    // ---------- between the two processes (dock; desktop and bar) ----------
    public const int Hide = 0, Show = 1, Preview = 2; public static readonly uint Message = RegisterWindowMessage("NovaDock.Icons"); public static int Seed = Environment.ProcessId;
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string s); [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    /// <summary>To the docks and the desktop, wherever they are. They all get the same number, so that "random" is the same for all.</summary>
    public static void Tell(int what)
    {
        var ours = System.Diagnostics.Process.GetProcessesByName("NovaDock").Select(p => { using (p) return p.Id; }).ToHashSet(); var l = (IntPtr)(Environment.TickCount & 0xFFFFFF); // one by one: a broadcast passes by windows that belong to another one, as ours do
        SN.EnumWindows((h, _) => { SN.GetWindowThreadProcessId(h, out int pid); if (ours.Contains(pid)) PostMessage(h, Message, (IntPtr)what, l); return true; }, IntPtr.Zero);
    }
    /// <summary>How long it takes until all icons are away, the dock too.</summary>
    public static int Away(ShellConfig c) => c.IconsOut == "None" ? 0 : (int)(1000 * ((c.IconsOut == "Random" ? IconMove.Out.Max(x => x.Time + x.Spread) : IconMove.Pick(IconMove.Out, c.IconsOut, 0) is { } k ? k.Time + k.Spread : 0) + 0.25));
    /// <summary>At the start of the computer the icons wait under the start screen until it begins to fade; otherwise at once.</summary>
    public static void WhenSeen(Action go)
    {
        static bool Sheet() => SN.FindWindowEx(IntPtr.Zero, IntPtr.Zero, "NovaDockCurtain", null) != IntPtr.Zero || SN.FindWindowEx(IntPtr.Zero, IntPtr.Zero, null, Curtain.SheetName) != IntPtr.Zero; if (ShellTest.On || !Sheet()) { go(); return; }
        int since = Environment.TickCount, up = 0; var w = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        w.Tick += (_, _) => { int now = Environment.TickCount; if (up == 0 && EventWaitHandle.TryOpenExisting("NovaDock.Up", out var h)) { h.Dispose(); up = now; } if (!Sheet() || up != 0 && now - up > 480 || now - since > 50000) { w.Stop(); go(); } }; w.Start();
    }
    static bool gone;
    /// <summary>The computer is turned off from somewhere else: the icons go away while Windows waits for our answer.</summary>
    public static void Ending(ShellConfig c, Func<bool> covered)
    {
        int ms = Away(c); if (gone || ms == 0 || covered()) return; gone = true; Tell(Hide); var f = new DispatcherFrame(); var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Math.Min(ms, 1300)) }; t.Tick += (_, _) => { t.Stop(); f.Continue = false; }; t.Start(); Dispatcher.PushFrame(f);
    }
    /// <summary>First the icons go, then what was asked for. Should the computer stay on after all, they come back.</summary>
    public static void Leave(ShellConfig c, bool sheet, Action go)
    {
        int ms = Away(c); if (ms > 0) Tell(Hide); var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Math.Max(1, ms)) };
        t.Tick += async (_, _) =>
        {
            t.Stop(); if (sheet) try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(System.IO.Path.Combine(AppContext.BaseDirectory, "NovaStart.exe"), "--down") { UseShellExecute = false })?.Dispose(); await Task.Delay(330); } catch { }
            go(); await Task.Delay(15000); if (ms > 0) Tell(Show);
        };
        t.Start();
    }
}
