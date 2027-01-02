using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using WF = System.Windows.Forms;

namespace NovaDock;

/// <summary>
/// macOS look for the windows of all programs, from outside: nothing is loaded into them (games with anti-cheat would not accept that).
/// One style everywhere: our bar with the three coloured buttons on the left.
/// Std: an ordinary Windows title bar, covered whole. Plain: a title bar drawn by the program with nothing but its name in it, covered whole too.
/// Strip: the program keeps things in its title bar (tabs, search), so our bar stands on top of the window in the same colour and the program's own buttons are painted over.
/// </summary>
sealed class MacFrames : IDisposable
{
    readonly Dictionary<IntPtr, Skin> skins = new(); readonly List<IntPtr> hooks = new(); SN.WinEventProc cb, own; Thread thread; SynchronizationContext ui; IntPtr front; static bool dark;
    readonly Dictionary<int, (bool skip, bool high, bool ours)> procs = new();

    public MacFrames()
    {
        var ready = new ManualResetEventSlim();
        thread = new Thread(() =>   // own thread: asking a busy program where its buttons are must not stall the island
        {
            ui = new WF.WindowsFormsSynchronizationContext(); SynchronizationContext.SetSynchronizationContext(ui); dark = SN.SystemDark(); cb = OnEvent; front = SN.GetForegroundWindow();
            foreach (var (a, b) in new (uint, uint)[] { (0x0003, 0x0003), (0x000A, 0x000B), (0x0016, 0x0017), (0x8001, 0x8004), (0x800B, 0x800C), (0x8017, 0x8018) }) hooks.Add(SN.SetWinEventHook(a, b, IntPtr.Zero, cb, 0, 0, 2)); // OUTOFCONTEXT | SKIPOWNPROCESS
            own = (k, ev, h, obj, child, th, time) => { if (obj == 0 && child == 0 && ev != 0x8004 && (skins.ContainsKey(h) || ev != 0x8001 && Asks(h))) OnEvent(k, ev, h, obj, child, th, time); }; // the questions of Windows that this process itself brings up; never the order of windows, our own bars would answer themselves for ever
            foreach (var (a, b) in new (uint, uint)[] { (0x0003, 0x0003), (0x000A, 0x000B), (0x8001, 0x8003), (0x800B, 0x800C) }) hooks.Add(SN.SetWinEventHook(a, b, IntPtr.Zero, own, Environment.ProcessId, 0, 0));
            SN.EnumWindows((h, _) => { Meet(h, 0); return true; }, IntPtr.Zero);
            var hover = new WF.Timer { Interval = 90 }; hover.Tick += (_, _) => Hover(); hover.Start();
            var check = new WF.Timer { Interval = 1500 }; check.Tick += (_, _) => Check(); check.Start();
            ready.Set(); WF.Application.Run(); hover.Dispose(); check.Dispose();
        }) { IsBackground = true, Name = "frames" };
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); ready.Wait(5000);
    }

    public void Dispose()
    {
        ui?.Send(_ => { foreach (var k in hooks) SN.UnhookWinEvent(k); hooks.Clear(); foreach (var s in skins.Values.ToList()) s.Remove(true); skins.Clear(); WF.Application.ExitThread(); }, null);
        thread?.Join(2000);
    }

    /// <summary>After this process was killed: the ordinary title colours back.</summary>
    public static volatile bool Motion; internal static readonly HashSet<int> TestPids = new(); // test: only these programs
    internal void TestZoom(IntPtr h) => ui.Send(_ => { if (skins.TryGetValue(h, out var s)) s.ZoomNow(); }, null);
    internal string TestKind(IntPtr h) => skins.TryGetValue(h, out var s) ? s.ToString() : "no frame";
    public static void RestoreAll() => SN.EnumWindows((h, _) => { Unglaze(h); if (SN.IsWindowVisible(h) && SN.GetProp(h, Painted) != IntPtr.Zero) { Colours(h, false, false); Unpush(h); } return true; }, IntPtr.Zero);
    // ---------- glass ----------
    public const string Glazed = "NovaDock.Glass"; public static volatile byte Alpha; // 0: off
    static void Unglaze(IntPtr h) { if (SN.GetProp(h, Glazed) == IntPtr.Zero) return; RemoveProp(h, Glazed); if (SN.GetProp(h, Genie.Ghost) != IntPtr.Zero) { SN.SetProp(h, Genie.Ghost, (IntPtr)1); return; } SN.SetLayeredWindowAttributes(h, 0, 255, 2); SN.SetWindowLong(h, SN.GWL_EXSTYLE, SN.GetWindowLong(h, SN.GWL_EXSTYLE) & ~SN.WS_EX_LAYERED); }
    static readonly System.Collections.Concurrent.ConcurrentDictionary<int, (bool no, long at)> draws = new();
    /// <summary>A program that works with the driver of the graphics card shows films, games or 3D: no glass there. WPF is an exception, it draws ordinary windows with it.</summary>
    internal static async Task<bool> Draws3D(IntPtr h)
    {
        SN.GetWindowThreadProcessId(h, out int pid); if (draws.TryGetValue(pid, out var r) && Environment.TickCount64 - r.at < 12000) return r.no;
        bool no = await Task.Run(() => { try { using var p = Process.GetProcessById(pid); var m = p.Modules.Cast<ProcessModule>().Select(x => x.ModuleName.ToLowerInvariant()).ToList(); bool wpf = m.Any(x => x.StartsWith("wpfgfx")); return m.Any(x => x.StartsWith("nvwgf2um") || x.StartsWith("nvoglv") || x.StartsWith("atidxx") || x.StartsWith("atig6") || x.StartsWith("amdxx") || x.StartsWith("atio6") || x.StartsWith("igd1") || x.StartsWith("igxelp") || x.StartsWith("ig9icd") || x.StartsWith("igvk") || x == "vulkan-1.dll" || x == "d3d12core.dll") || !wpf && m.Any(x => x.StartsWith("nvd3dum") || x == "d3d9.dll" || x == "evr.dll"); } catch { return true; } });
        if (draws.Count > 300) draws.Clear(); draws[pid] = (no, Environment.TickCount64); return no;
    }
    /// <summary>The blurred background under one window.</summary>
    sealed class Pane : WF.NativeWindow
    {
        Rectangle at; int round = -1; bool shown;
        public Pane() { CreateHandle(new WF.CreateParams { Caption = "NovaDock – szkło", Style = unchecked((int)0x80000000), ExStyle = 0x80 | 0x08000000 | 0x20 | 0x200000 }); int one = 1; SN.DwmSetWindowAttribute(Handle, 3, ref one, 4); int none = -2; SN.DwmSetWindowAttribute(Handle, 34, ref none, 4); SN.Blur(Handle, true); }
        public void Put(IntPtr over, Rectangle r, int corner)
        {
            if (corner != round) { int c = corner == 0 ? 1 : 2; SN.DwmSetWindowAttribute(Handle, 33, ref c, 4); } bool order = !shown || GetWindow(over, 2) != Handle; if (!order && r == at && corner == round) return; // Windows rounds the blur itself; it does not cut it to a region
            SN.SetWindowPos(Handle, order ? over : IntPtr.Zero, r.X, r.Y, r.Width, r.Height, 0x0010 | 0x0200 | 0x0040 | (order ? 0 : 0x0004)); at = r; round = corner; shown = true;
        }
        public void Hide() { if (shown) SN.ShowWindow(Handle, 0); shown = false; }
        protected override void WndProc(ref WF.Message m) { if (m.Msg == 0x84) { m.Result = (IntPtr)(-1); return; } base.WndProc(ref m); }
    }
    [DllImport("user32.dll", EntryPoint = "GetClassLongPtrW")] static extern IntPtr GetClassLongPtr(IntPtr h, int i);

    const string Painted = "NovaDock.Frame", Pushed = "NovaDock.Push";
    /// <summary>Gives a window back the height it lent to our bar.</summary>
    static void Unpush(IntPtr h)
    {
        int n = (int)(long)SN.GetProp(h, Pushed); if (n == 0) return; RemoveProp(h, Pushed); if (n < 0) { Corners(h, true); if (SN.IsIconic(h)) return; SN.ShowWindow(h, 3); return; } if (SN.IsIconic(h)) return; SN.GetWindowRect(h, out var r);
        if (r.T <= WF.Screen.FromHandle(h).WorkingArea.Top + n + 2) SN.SetWindowPos(h, IntPtr.Zero, r.L, r.T - n, r.R - r.L, r.B - r.T + n, 0x4014);
    }

    // ---------- which windows ----------
    static bool Candidate(IntPtr h)
    {
        int st = SN.GetWindowLong(h, SN.GWL_STYLE), ex = SN.GetWindowLong(h, SN.GWL_EXSTYLE);
        if ((st & 0x10000000) == 0 || (st & 0x40000000) != 0 || (st & 0x00080000) == 0 && (st & 0x00070000) != 0x00070000 || (ex & SN.WS_EX_TOOLWINDOW) != 0) return false; // visible, not a child, has a system menu (Electron programs hide theirs, but can be resized, minimised and maximised)
        return (st & 0x00C00000) == 0x00C00000 || (st & 0x00040000) != 0;
    }
    /// <summary>A question or a file window of Windows, which has an ordinary title bar also when one of our processes shows it (copying, emptying the bin, picking a file).</summary>
    static bool Asks(IntPtr h) { var b = new StringBuilder(64); GetClassName(h, b, 64); return b.ToString() is "#32770" or "OperationStatusWindow"; }
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr m, int kind, out int x, out int y); [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, int how); // a program that knows nothing of a magnified screen says 96, but its title bar is magnified with it
    static bool Cloaked(IntPtr h) => DwmGetWindowAttribute(h, 14, out int c, 4) == 0 && c != 0;

    (bool skip, bool high, bool ours) About(IntPtr h)
    {
        SN.GetWindowThreadProcessId(h, out int pid); if (procs.TryGetValue(pid, out var r)) return r; if (procs.Count > 200) procs.Clear();
        string path = ""; bool high = false; var p = OpenProcess(0x1000, false, pid);
        if (p == IntPtr.Zero) high = true;
        else
        {
            var b = new StringBuilder(1024); int n = 1024; if (QueryFullProcessImageName(p, 0, b, ref n)) path = b.ToString();
            if (!OpenProcessToken(p, 8, out var tk)) high = true; else { if (GetTokenInformation(tk, 20, out int el, 4, out _)) high = el != 0; CloseHandle(tk); }
            CloseHandle(p);
        }
        bool game = new[] { @"\steamapps\", @"\Epic Games\", @"\XboxGames\", @"\Ubisoft Game Launcher\games\", @"\GOG Galaxy\Games\", @"\EA Games\", @"\Battle.net\Games\" }.Any(x => path.Contains(x, StringComparison.OrdinalIgnoreCase));
        bool ours = string.Equals(System.IO.Path.GetFileName(path), "NovaDock.exe", StringComparison.OrdinalIgnoreCase); return procs[pid] = (game || ours, high, ours);
    }

    /// <summary>A window of Explorer that was invisible until now stays with Windows: it gets its frame.</summary>
    public void Again(IntPtr h) => ui?.Post(_ => { if (skins.TryGetValue(h, out var s)) s.Update(h == front); else Meet(h, 0); }, null);

    async void Meet(IntPtr h, int wait)
    {
        if (skins.ContainsKey(h) || !Candidate(h) || ExplorerTakeover.Holds(h)) return; var a = About(h); if (ShellTest.On) { SN.GetWindowThreadProcessId(h, out int pid); if (!TestPids.Contains(pid)) return; } else if (a.skip && !(a.ours && Asks(h))) return;
        var s = skins[h] = new Skin(h, a.high);
        foreach (int ms in new[] { wait, 350, 1200 })   // a new window first finishes its opening animation; slow programs build their title bar late
        {
            if (ms > 0) await Task.Delay(ms); if (!skins.TryGetValue(h, out var now) || now != s) return;
            if (!SN.IsWindow(h)) { Drop(h); return; }
            s.Learn(); s.Update(h == front);
        }
    }
    void Drop(IntPtr h) { if (skins.Remove(h, out var s)) s.Remove(SN.IsWindow(h)); }

    void OnEvent(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint th, uint time)
    {
        if (obj != 0 || child != 0 || h == IntPtr.Zero) { if (ev == 0x8004) Order(); return; }
        if (ev == 0x0003)
        {
            var old = front; front = h; if (skins.TryGetValue(old, out var o)) { o.Update(false); Edge(o); } if (skins.TryGetValue(h, out var fresh)) Edge(fresh); if (skins.TryGetValue(h, out var n)) { n.Update(true); Tint(n); } else Meet(h, 200); Order(); return;
        }
        if (ev == 0x8001) { Drop(h); return; }
        if (ev == 0x8004) { Order(); return; }
        if (!skins.TryGetValue(h, out var s)) { if (ev is 0x8002 or 0x8018 or 0x0017) Meet(h, 200); return; }
        if (ev == 0x000A) { s.Busy = true; return; }
        if (ev == 0x000B) { s.Busy = false; Later(s); return; }
        if (ev is 0x8003 or 0x8017 or 0x0016) { s.Hide(); return; }
        if (ev is 0x8002 or 0x8018 or 0x0017) { Later(s); return; }
        if (ev == 0x800C) { s.Update(h == front); return; }
        if (ev == 0x800B && s.Moved(h == front)) Tint(s);
    }
    async void Later(Skin s) { await Task.Delay(220); if (skins.TryGetValue(s.H, out var n) && n == s) { s.Learn(); s.Update(s.H == front); } }
    async void Tint(Skin s) { foreach (int ms in new[] { 130, 500 }) { await Task.Delay(ms); if (front != s.H || !skins.TryGetValue(s.H, out var n) || n != s) return; if (s.Sample()) s.Update(true); } } // a title bar changes its colour when the window becomes active
    async void Edge(Skin s) { foreach (int ms in new[] { 0, 60, 300 }) { if (ms > 0) await Task.Delay(ms); if (!skins.TryGetValue(s.H, out var n) || n != s) return; s.Edge(); } } // Chromium and Electron put the border line back whenever a window becomes active or stops being it
    void Order() { foreach (var s in skins.Values) s.Order(); }
    void Hover() { if (!SN.GetCursorPos(out var p)) return; foreach (var s in skins.Values) s.Hover(p); }
    void Check()
    {
        bool d = SN.SystemDark(); bool turned = d != dark; dark = d;
        foreach (var s in skins.Values.ToList()) if (!SN.IsWindow(s.H)) Drop(s.H); else { if (turned) s.Stale(); if (s.H == front) s.Sample(); s.Edge(); s.Update(s.H == front); s.Order(); }
    }

    // ---------- one window ----------
    sealed class Skin
    {
        enum Kind { None, Std, Plain, Strip }
        public readonly IntPtr H; public bool Busy; readonly bool high; Kind kind; Layer bar, lights, grab, patch;
        int cap, zoneW, zoneH, pushes; Rectangle normal; // normal: where a window that fills the screen came from
         Color[] row, col; bool tinted, lightBack;      // zone: the program's own buttons, counted from the top right corner
        Rectangle was; bool rising; // was: where the window stood before it filled the screen or came back
        void Rise(Rectangle from, Action change)
        {
            if (rising) return; rising = true; var ui = SynchronizationContext.Current; bool shown = bar?.Shown == true, above = kind == Kind.Strip, full = SN.IsZoomed(H) ? change != null : change == null; var b = shown ? at : Rectangle.Empty;
            Genie.Grow(H, from, b, above, LightsW, above ? b.Height : b.Height + (full ? 7 : -7) * k, change == null ? null : () => ui.Send(_ => change(), null), () => ui.Send(_ => Hide(), null), () => ui.Post(_ => { rising = false; drawn = default; if (!SN.IsWindow(H)) return; Learn(); Update(H == SN.GetForegroundWindow()); was = Frame(H); }, null));
        }
        int learntState = -1, learntW, learntH, learntStyle; Size drawn; string title = ""; bool active, over, painted; int hot = -1; float k = 1; Rectangle at;
        public Skin(IntPtr h, bool high) { H = h; this.high = high; }
        public override string ToString() => $"{kind}, caption {cap}, buttons {zoneW}x{zoneH}, bar {at}, {(Glass ? "glass" : "solid")}";
        int StripH => (int)Math.Round(32 * k); int LightsW => (int)(78 * k); const int StyleBits = 0x00CF0000;

        Rectangle Frame(IntPtr h)
        {
            if (SN.DwmGetWindowAttribute(h, 9, out var r, 16) != 0) SN.GetWindowRect(h, out r);
            if (SN.IsZoomed(h)) { var w = WF.Screen.FromHandle(h).Bounds; r.T = Math.Max(r.T, w.Top); r.L = Math.Max(r.L, w.Left); r.R = Math.Min(r.R, w.Right); }
            return Rectangle.FromLTRB(r.L, r.T, r.R, r.B);
        }
        int CaptionHeight(Rectangle f) { if (kind == Kind.Plain) return cap; var p = new SN.POINT(); ClientToScreen(H, ref p); return p.Y - f.Top; }
        IntPtr ask; // who knows where the buttons are, when it is not the window itself
        int Hit(int x, int y) => SendMessageTimeout(ask == IntPtr.Zero ? H : ask, 0x84, IntPtr.Zero, (IntPtr)((y << 16) | (x & 0xFFFF)), 2, 120, out var res) == IntPtr.Zero ? -1 : (int)res;

        /// <summary>Finds out what kind of title bar it is; for a custom one the window itself says where its buttons are.</summary>
        public void Learn()
        {
            if (SN.IsIconic(H) || !SN.IsWindowVisible(H)) return;
            k = Math.Max(1, Math.Max(GetDpiForWindow(H), GetDpiForMonitor(MonitorFromWindow(H, 2), 0, out int on, out _) == 0 && (on > 96) ? on : 96) / 96f); var was = kind; int wasW = zoneW; kind = Kind.None; var f = Frame(H); int st = SN.GetWindowLong(H, SN.GWL_STYLE), ex = SN.GetWindowLong(H, SN.GWL_EXSTYLE), c = CaptionHeight(f);
            learntState = SN.IsZoomed(H) ? 1 : 0; learntW = f.Width; learntH = f.Height; learntStyle = st & StyleBits;
            if (high || Full(f)) { }     // programs run as administrator do not listen to us: theirs stay as they are
            else if ((st & 0x00C80000) == 0x00C80000 && (ex & 0x400000) == 0 && c >= 22 * k && c <= 46 * k) kind = Kind.Std; // not right-to-left
            else if (!Busy) { kind = Custom(f, st); if (kind == Kind.None && was is Kind.Strip or Kind.Plain && hung) { kind = was; zoneW = wasW; } } else kind = was;
            if (kind != was) { Hide(); drawn = default; if (painted) { Colours(H, false, false); painted = false; } if (was == Kind.Strip) Unpush(H); }
            if (kind == Kind.Std && !painted) painted = Colours(H, true, dark);
            if (kind == Kind.Strip) { if (!painted) painted = Border(H); Room(); Sample(); }
        }
        bool hung, filledSeen;
        Kind Custom(Rectangle f, int st)
        {
            hung = false; zoneW = zoneH = 0; int y = f.Top + (int)(14 * k), left = 0, close = 0, last = 0, from = 0, n = 0; ask = FindWindowEx(H, IntPtr.Zero, "DRAG_BAR_WINDOW_CLASS", null); bool ui = WinUI(H) || ask != IntPtr.Zero; // Windows Terminal: a part of its own stands for the empty piece of the bar with the buttons
            for (int x = f.Right - 2; x > f.Right - 190 * k && x > f.Left; x -= 3)
            {
                int v = Hit(x, y); if (v < 0) { hung = true; return Kind.None; } if (v is not (8 or 9 or 20)) v = 0;
                if (v != last) { if (last != 0) Put(x + 3); from = x; last = v; }
            }
            if (last != 0) Put((int)(f.Right - 190 * k));
            void Put(int l) { if (from - l <= 14 * k || from - l >= 80 * k) return; n++; left = l; if (last == 20) close = (l + from) / 2; }
            if (n > 0 && close != 0)
            {
                int bottom = f.Top + (int)(30 * k); for (int yy = y; yy < f.Top + 60 * k && Hit(close, yy) == 20; yy += 2) bottom = yy + 2;
                zoneW = f.Right - left; zoneH = bottom - f.Top; if (!ui && Empty(f)) return Kind.Plain; zoneW += (int)(2 * k); return Kind.Strip;
            }
            if (SN.DwmGetWindowAttribute(H, 5, out var q, 16) == 0 && Math.Abs(q.R - q.L - 147 * k) <= 8 * k && ui) { zoneW = q.R - q.L; zoneH = q.B - q.T; return Kind.Strip; } // Explorer, Paint and other WinUI programs let Windows draw the buttons: it knows where they are
            if ((st & 0x00070000) != 0x00070000) return Kind.None;
            // Discord, Spotify, Steam: the buttons are part of a web page; the place that cannot be dragged at the right end of a bar that can
            foreach (int dy in new[] { 12, 18, 8 })
            {
                int x = f.Right - (int)(3 * k); y = f.Top + (int)(dy * k); while (x > f.Right - 170 * k && Hit(x, y) is 1 or 11 or 14 or 12) x -= 2;
                if (x < f.Right - 54 * k && x > f.Right - 170 * k && Hit(x, y) == 2 && Hit(x - (int)(6 * k), y) == 2) { zoneW = f.Right - x; zoneH = Below(x - (int)(3 * k), f.Top, y) - f.Top; return Kind.Strip; }
            }
            return Kind.None;
        }
        int Below(int x, int top, int y) { while (y < top + 60 * k && Hit(x, y) == 2) y++; return y; }
        /// <summary>Only the name of the program in its title bar: nothing would be lost under ours.</summary>
        bool Empty(Rectangle f)
        {
            int mid = f.Left + Math.Max((int)(40 * k), (f.Width - zoneW) / 2); cap = Below(mid, f.Top, f.Top + (int)(14 * k)) - f.Top; if (cap < 22 * k || cap > 48 * k) return false;
            foreach (double q in new[] { 0.45, 0.8 }) for (int x = f.Left + (int)(8 * k); x < f.Right - zoneW - 4; x += (int)(7 * k)) if (Hit(x, f.Top + (int)(cap * q)) is not (2 or 3 or 12)) return false;
            return true;
        }
        bool Full(Rectangle f) => !SN.IsZoomed(H) && Rectangle.Intersect(f, WF.Screen.FromHandle(H).Bounds) == WF.Screen.FromHandle(H).Bounds;

        /// <summary>Our bar stands above the window: one that touches the top of the screen gives it the height of the bar.</summary>
        void Room()
        {
            if (kind != Kind.Strip || Busy || SN.IsIconic(H)) return; if (SN.IsZoomed(H)) { if (pushes++ < 3) Fill(); return; } if (Filled) return; var f = Frame(H); var w = WF.Screen.FromHandle(H).WorkingArea; int need = w.Top + StripH - f.Top; if (need <= 0 || pushes > 3) return;
            pushes++; SN.GetWindowRect(H, out var r); bool snapped = f.Top <= w.Top + 2 && f.Height > w.Height * 0.4;
            if (snapped) { SN.SetProp(H, Pushed, (IntPtr)need); SN.SetWindowPos(H, IntPtr.Zero, r.L, r.T + need, r.R - r.L, r.B - r.T - need, 0x0014); } else SN.SetWindowPos(H, IntPtr.Zero, r.L, r.T + need, 0, 0, 0x0015);
        }

        Rectangle Target() { var w = WF.Screen.FromHandle(H).WorkingArea; return Rectangle.FromLTRB(w.Left, w.Top + StripH, w.Right, w.Bottom); }
        /// <summary>Like the green button of macOS: the whole screen under our bar. A maximised browser does not let its upper edge be moved, so the window becomes an ordinary one of that size.</summary>
        bool Filled { get { if ((long)SN.GetProp(H, Pushed) != -1 || SN.IsZoomed(H)) return false; if (SN.IsIconic(H)) return true; var f = Frame(H); var t = Target(); return Math.Abs(f.Left - t.Left) + Math.Abs(f.Top - t.Top) + Math.Abs(f.Right - t.Right) + Math.Abs(f.Bottom - t.Bottom) < 12; } }
        void Fill()
        {
            var t = Target(); var p = new PLACE { len = Marshal.SizeOf<PLACE>() }; if (!GetWindowPlacement(H, ref p)) return; var n = Rectangle.FromLTRB(p.normal.L, p.normal.T, p.normal.R, p.normal.B);
            if (n.Width < t.Width - 40 || n.Height < t.Height - 40 || normal.IsEmpty) normal = n.Width >= t.Width - 40 && n.Height >= t.Height - 40 ? Rectangle.Inflate(t, -t.Width / 8, -t.Height / 8) : n;
            SN.SetProp(H, Pushed, (IntPtr)(-1)); Corners(H, false); p.normal = new SN.RECT { L = t.Left, T = t.Top, R = t.Right, B = t.Bottom }; p.show = H == SN.GetForegroundWindow() ? 1 : 4; p.flags = 0; SetWindowPlacement(H, ref p); Fit(t);
        }
        void Fit(Rectangle t)   // the real rectangle of a window is larger than what is seen of it
        {
            if (SN.IsZoomed(H) || SN.DwmGetWindowAttribute(H, 9, out var d, 16) != 0) return; SN.GetWindowRect(H, out var r); SN.SetWindowPos(H, IntPtr.Zero, t.Left - (d.L - r.L), t.Top - (d.T - r.T), t.Width + d.L - r.L + r.R - d.R, t.Height + d.T - r.T + r.B - d.B, 0x0014);
        }
        void Unfill(SN.POINT? grip)
        {
            var n = normal.IsEmpty ? Rectangle.Inflate(Target(), -Target().Width / 8, -Target().Height / 8) : normal; RemoveProp(H, Pushed); Corners(H, true); drawn = default; pushes = 0; var f = Frame(H);
            if (grip is { } g) { n.X = g.X - (int)((g.X - f.Left) * (double)n.Width / Math.Max(1, f.Width)); n.Y = f.Top; } SN.SetWindowPos(H, IntPtr.Zero, n.X, n.Y, n.Width, n.Height, 0x0014);
        }

        /// <summary>Takes the colours of the window's own title bar from the screen. True when they changed.</summary>
        public bool Sample()
        {
            if (kind != Kind.Strip || Busy || SN.IsIconic(H) || Cloaked(H)) return false; var f = Frame(H); int y = f.Top + (int)(3 * k), e = (int)(10 * k), x1 = f.Right - Math.Max(e, zoneW) - 2, x0 = f.Left + e; if (x1 - x0 < 60 || f.Width > 8000) return false;
            for (int i = 0; i <= 6; i++) if (SN.GetAncestor(SN.WindowFromPoint(new SN.POINT { X = x0 + (x1 - x0) * i / 6, Y = y }), 2) != H) return false;
            var r = new Color[f.Width]; var c = new Color[Math.Max(1, zoneH)];
            using (var b = new Bitmap(x1 - x0, 1, PixelFormat.Format32bppRgb)) { using (var g = Graphics.FromImage(b)) g.CopyFromScreen(x0, y, 0, 0, b.Size); for (int x = 0; x < r.Length; x++) r[x] = b.GetPixel(Math.Clamp(x - e, 0, b.Width - 1), 0); }
            // short pieces (a tab, a letter) take the colour next to them, long ones (a side panel) stay
            static int Far(Color a, Color b) => Math.Max(Math.Abs(a.R - b.R), Math.Max(Math.Abs(a.G - b.G), Math.Abs(a.B - b.B)));
            var runs = new List<(int a, int b)>(); int s = 0; for (int x = 1; x <= r.Length; x++) if (x == r.Length || Far(r[x], r[x - 1]) > 2) { runs.Add((s, x)); s = x; }
            int longest = 0; for (int i = 0; i < runs.Count; i++) if (runs[i].b - runs[i].a > runs[longest].b - runs[longest].a) longest = i; var keep = r[runs[longest].a]; bool Long((int a, int b) q) => q.b - q.a >= (q.a <= e + 2 || q.b >= r.Length - e - 2 ? 60 : 300) * k; // a side panel begins at the edge, a browser tab does not
            if (Long(runs[0])) keep = r[runs[0].a]; foreach (var q in runs) { if (Long(q) || q == runs[longest]) { keep = r[q.b - 1]; continue; } for (int x = q.a; x < q.b; x++) r[x] = keep; }
            if (zoneH > 0) using (var b = new Bitmap(1, zoneH, PixelFormat.Format32bppRgb)) { using (var g = Graphics.FromImage(b)) g.CopyFromScreen(x1 - 1, f.Top, 0, 0, b.Size); var m = r[Math.Clamp(x1 - f.Left - 1, 0, r.Length - 1)]; for (int i = 0; i < zoneH; i++) { c[i] = b.GetPixel(0, i); } int low = zoneH; while (low > zoneH / 2 && Far(c[low - 1], m) > 6) low--; for (int i = 0; i < low; i++) if (Far(c[i], m) > 30 || i < 3) c[i] = m; }
            if (row != null && row.Length == r.Length && col?.Length == c.Length && !row.Where((v, i) => Far(v, r[i]) > 1).Any() && !col.Where((v, i) => Far(v, c[i]) > 1).Any()) return false;
            row = r; col = c; tinted = true; lightBack = r[0].GetBrightness() > 0.5f; drawn = default; return true;
        }
        static bool WinUI(IntPtr h) { var b = new StringBuilder(64); GetClassName(h, b, 64); return b.ToString() is "CabinetWClass" or "ApplicationFrameWindow" or "WinUIDesktopWin32WindowClass" || FindWindowEx(h, IntPtr.Zero, "InputNonClientPointerSource", null) != IntPtr.Zero; }
        public void Edge() { if (kind == Kind.Strip && painted) Border(H); }
        public void Stale() { drawn = default; if (painted && kind == Kind.Std) Colours(H, true, dark); }

        /// <summary>True when the window was maximised, restored or got another kind of frame.</summary>
        public bool Moved(bool act)
        {
            if (SN.IsIconic(H)) { Hide(); return false; } bool turned = false;
            int st = SN.IsZoomed(H) ? 1 : 0, sb = SN.GetWindowLong(H, SN.GWL_STYLE) & StyleBits;
            if (st != learntState && Motion && !Busy && !rising && !was.IsEmpty && kind != Kind.None && !high) Rise(was, null); // by the program itself, a double click or the keyboard
            if (st == learntState && !rising) was = Frame(H);
            if (st != learntState || sb != learntStyle) { turned = true; pushes = 0; if (st == 0 && (long)SN.GetProp(H, Pushed) > 0) RemoveProp(H, Pushed); if (kind != Kind.Std || sb != learntStyle) { Learn(); drawn = default; } }
            else if (st == 1 && kind == Kind.Strip) Room();
            else if (kind == Kind.Strip && !Busy && (long)SN.GetProp(H, Pushed) == -1 && !Filled) { if (filledSeen) { RemoveProp(H, Pushed); Corners(H, true); drawn = default; filledSeen = false; } }
            else if (Filled) filledSeen = true;
            Update(act); return turned;
        }

        public void Update(bool act)
        {
            if (rising) return; if (SN.IsIconic(H) || !SN.IsWindowVisible(H) || Cloaked(H) || ExplorerTakeover.Holds(H) || SN.GetProp(H, Genie.Ghost) != IntPtr.Zero) { Hide(); return; }
            var f = Frame(H); bool zoom = SN.IsZoomed(H);
            if (kind is Kind.Std or Kind.Plain)
            {
                int cap = CaptionHeight(f); if (cap < 18 * k || cap > 60 * k || kind == Kind.Plain && Full(f) || (SN.GetWindowLong(H, SN.GWL_STYLE) & 0x00C00000) != 0x00C00000) { Hide(); return; } // full screen
                int e = zoom ? 0 : 1; var b = new Rectangle(f.Left + e, f.Top + e, f.Width - 2 * e, cap - e); var t = Title();
                bar ??= new Layer(true, null); lights ??= new Layer(false, this); grab ??= new Layer(false, this) { Catcher = true }; int lw = LightsW, gw = kind == Kind.Plain ? b.Width - lw : Math.Min(b.Width - lw, Math.Max(zoneW + 2, (int)(150 * k))); if (gw < 10) { Hide(); return; }
                if (b.Size != drawn || t != title || act != active || !bar.Shown) { title = t; active = act; drawn = b.Size; using (var bmp = DrawBar(b.Size, t, act, zoom)) bar.Paint(bmp, b.Location); using (var l = DrawLights(new Size(lw, b.Height))) lights.Paint(l, b.Location); using (var g = Blank(new Size(gw, b.Height))) grab.Paint(g, new Point(b.Right - gw, b.Top)); Order(); }
                else if (b != at) { bar.Move(b.Location); lights.Move(b.Location); grab.Move(new Point(b.Right - gw, b.Top)); }
                at = b; if (!rising) was = f; Glaze(f, zoom); return;
            }
            if (kind != Kind.Strip || Full(f)) { Hide(); return; } zoom |= Filled;
            int h = StripH, w0 = LightsW; var s = new Rectangle(f.Left, f.Top - h, f.Width, h); if (s.Width < w0 + 20) { Hide(); return; }
            bar ??= new Layer(true, null); lights ??= new Layer(false, this); grab ??= new Layer(false, this) { Catcher = true }; if (zoneW > 0) patch ??= new Layer(false, this) { Catcher = true }; var pp = new Point(f.Right - zoneW, f.Top);
            if (s.Size != drawn || act != active || !bar.Shown)
            {
                active = act; bool size = s.Size != drawn || !bar.Shown; drawn = s.Size;
                if (size) { using (var b = DrawStrip(s.Size, zoom)) bar.Paint(b, s.Location); using (var g = Blank(new Size(s.Width - w0, h))) grab.Paint(g, new Point(s.Left + w0, s.Top)); if (zoneW > 0) using (var q = DrawPatch()) patch.Paint(q, pp); }
                using (var l = DrawLights(new Size(w0, h))) lights.Paint(l, s.Location); Order();
            }
            else if (s != at) { bar.Move(s.Location); lights.Move(s.Location); grab.Move(new Point(s.Left + w0, s.Top)); if (zoneW > 0) patch.Move(pp); }
            at = s; if (!rising) was = f;
        }
        Color At(int x) => row == null ? Back(dark) : row[Math.Clamp(x, 0, row.Length - 1)];
        Bitmap DrawStrip(Size s, bool zoom)
        {
            int r = zoom ? 0 : (int)Math.Round(8 * k), lap = (int)Math.Ceiling(1.3 * k), all = s.Height + Math.Max(r, lap); var b = new Bitmap(s.Width, all, PixelFormat.Format32bppPArgb); using var g = Graphics.FromImage(b); g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var full = new Bitmap(s.Width, all, PixelFormat.Format32bppPArgb))
            {
                using (var q = Graphics.FromImage(full)) for (int x = 0, a = 0; x <= s.Width; x++) if (x == s.Width || At(x) != At(a)) { using var br = new SolidBrush(At(a)); q.FillRectangle(br, a, 0, x - a, all); a = x; }
                using var tex = new TextureBrush(full); using var path = new GraphicsPath();
                if (r == 0) path.AddRectangle(new Rectangle(0, 0, s.Width, all));
                else
                {   // round at the top; at the bottom it fills the gaps that the round corners of the window itself leave
                    path.AddArc(0, 0, 2 * r, 2 * r, 180, 90); path.AddArc(s.Width - 2 * r, 0, 2 * r, 2 * r, 270, 90); path.AddLine(s.Width, s.Height + r, s.Width, s.Height + r);
                    path.AddArc(s.Width - 2 * r, s.Height, 2 * r, 2 * r, 0, -90); path.AddArc(0, s.Height, 2 * r, 2 * r, 270, -90); path.CloseFigure();
                }
                g.PixelOffsetMode = PixelOffsetMode.Half; g.FillPath(tex, path); if (r > 0) g.FillRectangle(tex, 0, s.Height - 1, s.Width, lap + 1); // over the first rows of the window: they are see-through without its border line
                g.PixelOffsetMode = PixelOffsetMode.Default;
            }
            if (r > 0) { using var pen = new Pen(lightBack ? Color.FromArgb(40, 0, 0, 0) : Color.FromArgb(46, 255, 255, 255)); g.DrawArc(pen, 0.5f, 0.5f, 2 * r, 2 * r, 180, 90); g.DrawLine(pen, r, 0.5f, s.Width - r, 0.5f); g.DrawArc(pen, s.Width - 2 * r - 1.5f, 0.5f, 2 * r, 2 * r, 270, 90); }
            return b;
        }
        /// <summary>The background of the title bar over the program's own buttons.</summary>
        Bitmap DrawPatch()
        {
            var b = new Bitmap(zoneW, Math.Max(1, zoneH), PixelFormat.Format32bppPArgb); using var g = Graphics.FromImage(b);
            for (int y = 0; y < b.Height; y++) { using var br = new SolidBrush(col == null ? Back(dark) : col[Math.Min(y, col.Length - 1)]); g.FillRectangle(br, 0, y, b.Width, 1); } return b;
        }

        string Title() { var b = new StringBuilder(300); InternalGetWindowText(H, b, 300); return b.ToString(); }

        Pane pane; bool asking, solid = true; long asked;
        /// <summary>Glass for an ordinary window: it becomes slightly see-through and a blurred pane lies under it.</summary>
        async void Glaze(Rectangle f, bool zoom)
        {
            if (Alpha == 0 || kind != Kind.Std || high) { Solid(); return; } long g = (long)SN.GetProp(H, Glazed);
            if (!asking && Environment.TickCount64 - asked > 12000)
            {
                asking = true; bool no = (GetClassLongPtr(H, -26).ToInt64() & 0x60) != 0 || g == 0 && (SN.GetWindowLong(H, SN.GWL_EXSTYLE) & SN.WS_EX_LAYERED) != 0 || await Draws3D(H); asking = false; asked = Environment.TickCount64; solid = no; if (bar?.Shown != true || !SN.IsWindow(H)) return; f = Frame(H); zoom = SN.IsZoomed(H); g = (long)SN.GetProp(H, Glazed);
            }
            if (solid) { if (!asking) Solid(); return; }
            if (g != Alpha && SN.GetProp(H, Genie.Ghost) == IntPtr.Zero) { if (g == 0) SN.SetWindowLong(H, SN.GWL_EXSTYLE, SN.GetWindowLong(H, SN.GWL_EXSTYLE) | SN.WS_EX_LAYERED); if (!SN.SetLayeredWindowAttributes(H, 0, Alpha, 2)) { solid = true; return; } SN.SetProp(H, Glazed, (IntPtr)Alpha); }
            pane ??= new Pane(); int e = zoom ? 0 : 1; pane.Put(H, Rectangle.Inflate(f, -e, -e), zoom ? 0 : (int)(8 * k));
        }
        void Solid() { pane?.Hide(); Unglaze(H); }
        internal bool Glass => SN.GetProp(H, Glazed) != IntPtr.Zero;
        public void Hide() { pane?.Hide(); bar?.Hide(); lights?.Hide(); grab?.Hide(); patch?.Hide(); }
        public void Remove(bool alive) { pane?.DestroyHandle(); pane = null; if (alive) Unglaze(H); bar?.DestroyHandle(); lights?.DestroyHandle(); grab?.DestroyHandle(); patch?.DestroyHandle(); bar = lights = grab = patch = null; if (!alive) return; if (painted) Colours(H, false, false); Unpush(H); }

        /// <summary>Keeps our pieces directly above their window and under everything that covers it.</summary>
        public void Order()
        {
            if (bar?.Shown != true) return; if (Glass) pane?.Put(H, Rectangle.Inflate(Frame(H), SN.IsZoomed(H) ? 0 : -1, SN.IsZoomed(H) ? 0 : -1), SN.IsZoomed(H) ? 0 : (int)(8 * k)); bool top = (SN.GetWindowLong(H, SN.GWL_EXSTYLE) & 8) != 0; var mine = new[] { bar, lights, grab, patch }.Where(l => l != null).Select(l => l.Handle).ToHashSet();
            var p = H; int n = 0; while (n < mine.Count && mine.Contains(p = GetWindow(p, 3))) n++; if (n == mine.Count) return;
            p = H; do p = GetWindow(p, 3); while (p != IntPtr.Zero && mine.Contains(p));
            var after = p == IntPtr.Zero ? (top ? (IntPtr)(-1) : IntPtr.Zero) : !top && (SN.GetWindowLong(p, SN.GWL_EXSTYLE) & 8) != 0 ? (IntPtr)(-2) : p;
            foreach (var l in new[] { grab, lights, bar, patch }) if (l != null) { SN.SetWindowPos(l.Handle, after, 0, 0, 0, 0, 0x0213); after = l.Handle; }
        }

        // ---------- mouse ----------
        public void Hover(SN.POINT p)
        {
            if (bar?.Shown != true) return; bool on = at.Contains(p.X, p.Y) && p.X < at.Left + LightsW;
            if (on) { var w = SN.GetAncestor(SN.WindowFromPoint(p), 2); on = w == H || w == lights?.Handle; }
            if (on == over) return; over = on;
            using var l = DrawLights(new Size(LightsW, at.Height)); lights.Paint(l, at.Location);
        }
        int LightAt(int x) { for (int i = 0; i < 3; i++) if (Math.Abs(x - (16 + i * 23) * k) <= 11 * k) return i; return -1; }
        bool Can(int i) { int st = SN.GetWindowLong(H, SN.GWL_STYLE); return i == 0 || (i == 1 ? (st & 0x20000) != 0 : (st & 0x10000) != 0); }
        long lastDown; SN.POINT downAt; bool pulling, moving; Point held;
        public void ZoomNow() { if (!Can(2)) return; if (Motion) Rise(Frame(H), ZoomPlain); else ZoomPlain(); }
        void ZoomPlain() { if (Filled) Unfill(null); else PostMessage(H, 0x112, (IntPtr)(SN.IsZoomed(H) ? 0xF120 : 0xF030), IntPtr.Zero); }
        public void Mouse(Layer l, int msg, int x)
        {
            void Cmd(int c) => PostMessage(H, 0x112, (IntPtr)c, IntPtr.Zero); void Zoom() => ZoomNow(); int i = l.Catcher ? -1 : LightAt(x);
            if (msg is 0x201 or 0x203)
            {
                hot = i; if (i >= 0) return; SN.SetForegroundWindow(H); SN.GetCursorPos(out var g); long now = Environment.TickCount64; int near = (int)(6 * k);
                // our small windows get no double clicks from Windows: two presses in a row at one place are one
                if (msg == 0x203 || now - lastDown <= GetDoubleClickTime() && Math.Abs(g.X - downAt.X) <= near && Math.Abs(g.Y - downAt.Y) <= near) { lastDown = 0; pulling = false; Zoom(); return; }
                lastDown = now; downAt = g; pulling = true; SetCapture(l.Handle); return;
            }
            if (msg == 0x200)
            {
                if (moving) { SN.GetCursorPos(out var q); SN.SetWindowPos(H, IntPtr.Zero, q.X - held.X, q.Y - held.Y, 0, 0, 0x4215); return; }
                if (!pulling) return; SN.GetCursorPos(out var g); if (Math.Abs(g.X - downAt.X) + Math.Abs(g.Y - downAt.Y) < 5 * k) return;
                pulling = false; lastDown = 0; Grip(g); return; // the empty part of the bar drags the window, once the mouse really moves
            }
            if (msg is 0x202 or 0x215 && moving) { bool drop = msg == 0x202; moving = Busy = false; if (drop) { ReleaseCapture(); SN.GetCursorPos(out var q); Dock(q); } Update(active); return; }
            if (msg == 0x215) { pulling = false; return; }
            if (msg == 0x202 && pulling) { pulling = false; ReleaseCapture(); }
            else if (msg == 0x202) { if (i >= 0 && i == hot && Can(i)) { if (i == 0) { if (Motion) { Genie.Close(H, () => Cmd(0xF060)); Hide(); } else Cmd(0xF060); } else if (i == 1) Cmd(0xF020); else Zoom(); } hot = -1; }
            else if (msg == 0x205) { SN.SetForegroundWindow(H); SN.GetCursorPos(out var p); PostMessage(H, 0x313, IntPtr.Zero, (IntPtr)((p.Y << 16) | (p.X & 0xFFFF))); } // the window's own menu
        }

        /// <summary>We move the window ourselves: a program asked to do it ("SC_MOVE") looks whether the mouse button is down, and of a press on our bar it knows nothing.</summary>
        void Grip(SN.POINT g)
        {
            Busy = true; if (Filled) Unfill(downAt);
            else if (SN.IsZoomed(H))   // a maximised window comes off the screen under the mouse, in its ordinary size
            {
                var p = new PLACE { len = Marshal.SizeOf<PLACE>() }; if (!GetWindowPlacement(H, ref p)) return; var f = Frame(H); var s = WF.Screen.FromHandle(H); int w = p.normal.R - p.normal.L, h = p.normal.B - p.normal.T;
                int x = downAt.X - (int)((downAt.X - f.Left) * (double)w / Math.Max(1, f.Width)) - (s.WorkingArea.X - s.Bounds.X), y = f.Top - (s.WorkingArea.Y - s.Bounds.Y); p.normal = new SN.RECT { L = x, T = y, R = x + w, B = y + h }; p.show = 1; p.flags = 0; SetWindowPlacement(H, ref p);
            }
            SN.GetWindowRect(H, out var r); held = new Point(downAt.X - r.L, downAt.Y - r.T); moving = true; SN.SetWindowPos(H, IntPtr.Zero, g.X - held.X, g.Y - held.Y, 0, 0, 0x4215);
        }
        /// <summary>Let go at the edge of the screen: top - the whole screen, side - half of it, as Windows does.</summary>
        void Dock(SN.POINT g)
        {
            var s = WF.Screen.FromPoint(new Point(g.X, g.Y)); var b = s.Bounds; int e = (int)(4 * k); if (!Can(2)) return;
            if (g.Y <= b.Top + e) { PostMessage(H, 0x112, (IntPtr)0xF030, IntPtr.Zero); return; } bool left = g.X <= b.Left + e; if (!left && g.X < b.Right - 1 - e) return;
            var w = s.WorkingArea; int up = kind == Kind.Strip ? StripH : 0; Fit(new Rectangle(left ? w.Left : w.Left + w.Width / 2, w.Top + up, w.Width / 2, w.Height - up));
        }

        // ---------- drawing ----------
        static Bitmap Blank(Size s) { var b = new Bitmap(s.Width, s.Height, PixelFormat.Format32bppPArgb); using var g = Graphics.FromImage(b); g.Clear(Color.FromArgb(1, 0, 0, 0)); return b; }
        Bitmap DrawBar(Size s, string text, bool act, bool zoom)
        {
            var b = new Bitmap(s.Width, s.Height, PixelFormat.Format32bppPArgb); using var g = Graphics.FromImage(b); g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            float r = zoom ? 0 : 7.5f * k; using var path = new GraphicsPath(); if (r > 0) { path.AddArc(0, 0, 2 * r, 2 * r, 180, 90); path.AddArc(s.Width - 2 * r, 0, 2 * r, 2 * r, 270, 90); path.AddLine(s.Width, s.Height, 0, s.Height); path.CloseFigure(); } else path.AddRectangle(new Rectangle(Point.Empty, s));
            using (var br = new SolidBrush(Back(dark))) g.FillPath(br, path);
            using (var pen = new Pen(dark ? Color.FromArgb(150, 0, 0, 0) : Color.FromArgb(38, 0, 0, 0))) g.DrawLine(pen, 0, s.Height - 1, s.Width, s.Height - 1);
            using var font = AppleFont.Gdi(12.6f * k); using var ink = new SolidBrush(dark ? Color.FromArgb(act ? 235 : 120, 255, 255, 255) : Color.FromArgb(act ? 215 : 105, 0, 0, 0));
            using var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
            float pad = 80 * k; var box = new RectangleF(pad, 0, s.Width - 2 * pad, s.Height); if (box.Width < 90 * k) { box = new RectangleF(pad, 0, s.Width - pad - 8 * k, s.Height); fmt.Alignment = StringAlignment.Near; }
            if (box.Width > 20 * k) g.DrawString(text, font, ink, box, fmt); return b;
        }
        static readonly Color[] Lamp = { Color.FromArgb(0xEE, 0x5C, 0x54), Color.FromArgb(0xFB, 0xBF, 0x00), Color.FromArgb(0x44, 0xBE, 0x00) }, LampLight = { Color.FromArgb(0xF5, 0x7D, 0x75), Color.FromArgb(0xFC, 0xC6, 0x23), Color.FromArgb(0x8A, 0xD4, 0x54) };
        void Light(Graphics g, int i, float cx, float cy, float d, bool can)
        {
            bool deep = kind == Kind.Strip && tinted ? !lightBack : dark; var c = can && (active || over) ? (deep ? Lamp : LampLight)[i] : deep ? Color.FromArgb(0x54, 0x54, 0x54) : Color.FromArgb(0xF2, 0xF2, 0xF6); using (var br = new SolidBrush(c)) g.FillEllipse(br, cx - d / 2, cy - d / 2, d, d);
            using (var rim = new Pen(Color.FromArgb(40, 0, 0, 0), Math.Max(1, 0.6f * k))) g.DrawEllipse(rim, cx - d / 2, cy - d / 2, d, d);
            if (!over || !can) return; float q = d * 0.21f; using var pen = new Pen(Color.FromArgb(150, 0, 0, 0), 1.3f * k) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            if (i == 0) { g.DrawLine(pen, cx - q, cy - q, cx + q, cy + q); g.DrawLine(pen, cx - q, cy + q, cx + q, cy - q); } else { g.DrawLine(pen, cx - q * 1.2f, cy, cx + q * 1.2f, cy); if (i == 2) g.DrawLine(pen, cx, cy - q * 1.2f, cx, cy + q * 1.2f); }
        }
        Bitmap DrawLights(Size s) { var b = Blank(s); using var g = Graphics.FromImage(b); g.SmoothingMode = SmoothingMode.AntiAlias; for (int i = 0; i < 3; i++) Light(g, i, (16 + i * 23) * k, s.Height / 2f, 14 * k, Can(i)); return b; }
    }

    static Color Back(bool dark) => dark ? Color.FromArgb(0x28, 0x28, 0x28) : Color.FromArgb(0xFF, 0xFF, 0xFF);
    /// <summary>Title in the colour of our bar, so that nothing of the original shows when the window moves faster than the bar.</summary>
    static bool Colours(IntPtr h, bool on, bool dark)
    {
        int c = -1, t = -1; if (on) { var b = Back(dark); c = t = b.R | b.G << 8 | b.B << 16; }
        int r = SN.DwmSetWindowAttribute(h, 35, ref c, 4); SN.DwmSetWindowAttribute(h, 36, ref t, 4); if (!on) { int b0 = -1; SN.DwmSetWindowAttribute(h, 34, ref b0, 4); } if (on) SN.SetProp(h, Painted, (IntPtr)1); else RemoveProp(h, Painted); return r == 0;
    }

    static void Corners(IntPtr h, bool round) { int c = round ? 0 : 1; SN.DwmSetWindowAttribute(h, 33, ref c, 4); }

    /// <summary>No line between the window and the bar that stands on it.</summary>
    static bool Border(IntPtr h) { int none = -2; SN.DwmSetWindowAttribute(h, 34, ref none, 4); SN.SetProp(h, Painted, (IntPtr)1); return true; }

    /// <summary>A small window drawn with real transparency. Never takes the focus.</summary>
    static readonly IntPtr Arrow = LoadCursor(IntPtr.Zero, (IntPtr)32512); [DllImport("user32.dll")] static extern IntPtr LoadCursor(IntPtr i, IntPtr n); [DllImport("user32.dll")] static extern IntPtr SetCursor(IntPtr c); [DllImport("user32.dll")] static extern IntPtr SetCapture(IntPtr h); [DllImport("user32.dll")] static extern int GetDoubleClickTime();
    sealed class Layer : WF.NativeWindow
    {
        readonly Skin owner; public bool Shown, Catcher;
        public Layer(bool through, Skin o) { owner = o; CreateHandle(new WF.CreateParams { Caption = "NovaDock – ramka", Style = unchecked((int)0x80000000), ExStyle = 0x80000 | 0x80 | 0x08000000 | (through ? 0x20 : 0) }); }
        public void Move(Point p) => SN.SetWindowPos(Handle, IntPtr.Zero, p.X, p.Y, 0, 0, 0x0215 | (Shown ? 0 : 0x40));
        public void Hide() { if (Shown) { SN.ShowWindow(Handle, 0); Shown = false; } }
        public void Paint(Bitmap b, Point at)
        {
            var screen = GetDC(IntPtr.Zero); var dc = CreateCompatibleDC(screen); var hb = b.GetHbitmap(Color.FromArgb(0)); var old = SelectObject(dc, hb); var size = b.Size; var zero = Point.Empty; var f = new BLEND { alpha = 255, format = 1 };
            UpdateLayeredWindow(Handle, screen, ref at, ref size, dc, ref zero, 0, ref f, 2); SelectObject(dc, old); DeleteObject(hb); DeleteDC(dc); ReleaseDC(IntPtr.Zero, screen);
            if (!Shown) { Shown = true; SN.SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0, 0x0257); }
        }
        protected override void WndProc(ref WF.Message m)
        {
            if (m.Msg == 0x21) { m.Result = (IntPtr)3; return; }   // never activate
            if (m.Msg == 0x20) { SetCursor(Arrow); m.Result = (IntPtr)1; return; } // a window without a cursor of its own would keep the hourglass
            if (owner != null && m.Msg is (0x200 or 0x201 or 0x202 or 0x203 or 0x205 or 0x215)) { owner.Mouse(this, m.Msg, (short)((long)m.LParam & 0xFFFF)); return; }
            base.WndProc(ref m);
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder b, int n); [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr p, IntPtr a, string c, string t);
    [StructLayout(LayoutKind.Sequential)] struct PLACE { public int len, flags, show; public SN.POINT min, max; public SN.RECT normal; } [DllImport("user32.dll")] static extern bool GetWindowPlacement(IntPtr h, ref PLACE p); [DllImport("user32.dll")] static extern bool SetWindowPlacement(IntPtr h, ref PLACE p);
    [StructLayout(LayoutKind.Sequential)] struct BLEND { public byte op, flags, alpha, format; }
    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dst, ref Point p, ref Size s, IntPtr src, ref Point sp, int key, ref BLEND b, int flags);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h); [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc); [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc); [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o); [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
    [DllImport("user32.dll")] static extern bool ReleaseCapture(); [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int m, IntPtr w, IntPtr l); [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, int c);
    [DllImport("user32.dll")] static extern int GetDpiForWindow(IntPtr h); [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h, ref SN.POINT p); [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int InternalGetWindowText(IntPtr h, StringBuilder b, int n);
    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW")] static extern IntPtr SendMessageTimeout(IntPtr h, int m, IntPtr w, IntPtr l, int f, int ms, out IntPtr r); [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr RemoveProp(IntPtr h, string n);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out int v, int s);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(int a, bool i, int pid); [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h); [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr p, int f, StringBuilder b, ref int n);
    [DllImport("advapi32.dll")] static extern bool OpenProcessToken(IntPtr p, int a, out IntPtr t); [DllImport("advapi32.dll")] static extern bool GetTokenInformation(IntPtr t, int c, out int v, int n, out int r);
}
