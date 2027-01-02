using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using WF = System.Windows.Forms;

namespace NovaDock;

/// <summary>
/// The screen goes dark and bright again when a program takes the whole screen, and when it gives it back. One black window over everything, made for these moments only;
/// Windows does the blending, so the game loses nothing. It lives on a thread of its own: the dock may be busy just then.
/// </summary>
sealed class GameFade : IDisposable
{
    public const string Caption = "NovaDock – przejście"; const int Dark = 200, Hold = 150, Bright = 450, After = 600;
    readonly Thread thread; volatile bool stop, show = true; uint tid; readonly Action<bool> changed; IntPtr game, front, near; System.Drawing.Rectangle screen; SN.WinEventProc cb; readonly List<IntPtr> hooks = new();
    Black black; double alpha, from, to, length, hold; readonly Stopwatch clock = new(); bool moving; readonly Stopwatch last = new(); internal static bool Test;
    /// <summary>changed: on the thread of the fade, as soon as a program has taken the screen (true) or given it back.</summary>
    public GameFade(Action<bool> changed)
    {
        this.changed = changed; using var ready = new ManualResetEventSlim(); thread = new Thread(() => { Run(ready); }) { IsBackground = true, Name = "fade" }; thread.SetApartmentState(ApartmentState.STA); thread.Start(); ready.Wait(2000);
    }
    public bool Show { set => show = value; }
    public void Dispose() { stop = true; PostThreadMessage(tid, 0, IntPtr.Zero, IntPtr.Zero); thread.Join(1000); }

    void Run(ManualResetEventSlim ready)
    {
        tid = GetCurrentThreadId(); PeekMessage(out _, IntPtr.Zero, 0, 0, 0); cb = (_, ev, h, obj, _, _, _) => { if (obj == 0 && h != IntPtr.Zero) try { Event(ev, h); } catch { } };
        Hook(3, 3, 0, 0); Hook(0x16, 0x16, 0, 0); front = SN.GetForegroundWindow(); if (Full(front)) game = front; Near(front); ready.Set(); // a game that runs already came in without us
        while (!stop)
        {
            if (!moving) WaitMessage(); while (PeekMessage(out var m, IntPtr.Zero, 0, 0, 1)) { TranslateMessage(ref m); DispatchMessage(ref m); }
            if (moving) { Step(); if (moving) DwmFlush(); }
        }
        black?.DestroyHandle(); foreach (var h in hooks) SN.UnhookWinEvent(h); if (near != IntPtr.Zero) SN.UnhookWinEvent(near); if (near2 != IntPtr.Zero) SN.UnhookWinEvent(near2);
    }
    IntPtr near2;
    void Hook(uint a, uint b, int pid, int th) => hooks.Add(SN.SetWinEventHook(a, b, IntPtr.Zero, cb, pid, th, 0));
    /// <summary>Changes of size and the end of one window only: for all programs these events come by the thousand.</summary>
    void Near(IntPtr h)
    {
        if (near != IntPtr.Zero) SN.UnhookWinEvent(near); if (near2 != IntPtr.Zero) SN.UnhookWinEvent(near2); near = near2 = IntPtr.Zero; if (h == IntPtr.Zero) return;
        int th = (int)SN.GetWindowThreadProcessId(h, out int pid); near = SN.SetWinEventHook(0x8001, 0x8003, IntPtr.Zero, cb, pid, th, 0); near2 = SN.SetWinEventHook(0x800B, 0x800B, IntPtr.Zero, cb, pid, th, 0);
    }

    void Event(uint ev, IntPtr h)
    {
        if (ev == 3) { front = h; if (game != IntPtr.Zero && h != game && !Alive(game)) Leave(); if (game == IntPtr.Zero || h == game) Near(h); Look(h); return; }
        if (h == game) { if (ev is 0x8001 or 0x8003 or 0x16 || ev == 0x800B && !Covers(game)) Leave(ev != 0x800B); return; }
        if (h == front && ev is 0x8002 or 0x800B) Look(h);
    }
    static bool Alive(IntPtr h) => SN.IsWindow(h) && SN.IsWindowVisible(h) && !SN.IsIconic(h);
    void Look(IntPtr h)
    {
        if (h == game || h != front || !Full(h)) return; bool other = game != IntPtr.Zero; game = h; Near(h); screen = WF.Screen.FromHandle(h).Bounds; changed(true);
        if (!show || other || SHQueryUserNotificationState(out int st) == 0 && st == 3) { if (alpha > 0) Go(0, Bright, 0); return; } // a game that owns the screen all by itself would not show it
        if (alpha > 0) { Go(alpha, 1, Hold); return; } if (last.IsRunning && last.ElapsedMilliseconds < 2500) return; // games open their window two or three times while they start
        Go(1, Dark, Hold);
    }
    void Leave(bool gone = true)
    {
        game = IntPtr.Zero; if (show) { if (gone) Put(1); Go(1, gone ? 1 : 110, 220); } changed(false); front = SN.GetForegroundWindow(); Near(front);
    }

    /// <summary>To this darkness in ms, stay there, and then back to nothing.</summary>
    void Go(double goal, double ms, double stay) { from = alpha; to = goal; length = Math.Max(1, ms * Math.Max(0.2, Math.Abs(goal - alpha))); hold = stay; clock.Restart(); last.Restart(); moving = true; }
    void Step()
    {
        double t = clock.Elapsed.TotalMilliseconds; if (t < length) { double k = t / length; Put(from + (to - from) * k * k * (3 - 2 * k)); return; } Put(to); if (to <= 0) { moving = false; black?.DestroyHandle(); black = null; return; }
        if (t < length + hold) return; from = alpha; to = 0; length = game == IntPtr.Zero ? After : Bright; hold = 0; clock.Restart(); last.Restart();
    }
    void Put(double a)
    {
        alpha = a; if (a <= 0) { if (black != null) SN.SetLayeredWindowAttributes(black.Handle, 0, 0, 2); return; }
        black ??= new Black(screen); SN.SetLayeredWindowAttributes(black.Handle, 0, (byte)Math.Round(255 * a), 2); if (!black.Up) { black.Up = true; SN.SetWindowPos(black.Handle, (IntPtr)(-1), screen.X, screen.Y, screen.Width, screen.Height, 0x0050); }
    }

    // ---------- what counts ----------
    static readonly HashSet<string> NoGame = new(StringComparer.OrdinalIgnoreCase) { "explorer.exe", "SnippingTool.exe", "ScreenClippingHost.exe", "LockApp.exe", "LogonUI.exe", "SearchHost.exe", "StartMenuExperienceHost.exe", "ShellExperienceHost.exe", "TextInputHost.exe", "Magnify.exe", "consent.exe" };
    static bool Covers(IntPtr h) { if (SN.IsZoomed(h) || (SN.GetWindowLong(h, SN.GWL_STYLE) & 0x00C00000) == 0x00C00000) return false; SN.GetWindowRect(h, out var r); var b = WF.Screen.FromHandle(h).Bounds; return r.L <= b.Left && r.T <= b.Top && r.R >= b.Right && r.B >= b.Bottom; }
    static bool Full(IntPtr h)
    {
        if (h == IntPtr.Zero || !Alive(h) || !Covers(h) || SN.GetProp(h, SN.Mark) != IntPtr.Zero || (SN.GetWindowLong(h, SN.GWL_EXSTYLE) & (0x80 | 0x20 | 0x08000000)) != 0) return false; // tools, things the mouse goes through, and our own desktop
        if (SN.DwmGetWindowAttribute(h, 14, out var c, 4) == 0 && c.L != 0) return false; SN.GetWindowThreadProcessId(h, out int pid); var path = OpenApps.PathOf(pid) ?? ""; var name = Path.GetFileName(path);
        return !NoGame.Contains(name) && !name.EndsWith(".scr", StringComparison.OrdinalIgnoreCase) && (Test || !string.Equals(path, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase));
    }

    sealed class Black : WF.NativeWindow
    {
        public bool Up;
        public Black(System.Drawing.Rectangle r) => CreateHandle(new WF.CreateParams { Caption = GameFade.Caption, Style = unchecked((int)0x80000000), ExStyle = SN.WS_EX_TOOLWINDOW | SN.WS_EX_NOACTIVATE | 0x8 | 0x20 | 0x80000, X = r.X, Y = r.Y, Width = r.Width, Height = r.Height });
        protected override void WndProc(ref WF.Message m)
        {
            if (m.Msg == 0x14) { GetClientRect(Handle, out var r); FillRect(m.WParam, ref r, GetStockObject(4)); m.Result = (IntPtr)1; return; } base.WndProc(ref m);
        }
    }
    [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr h; public uint m; public IntPtr w, l; public uint t; public int x, y, p; }
    [DllImport("user32.dll")] static extern bool PeekMessage(out MSG m, IntPtr h, uint a, uint b, uint f); [DllImport("user32.dll")] static extern bool TranslateMessage(ref MSG m); [DllImport("user32.dll")] static extern IntPtr DispatchMessage(ref MSG m); [DllImport("user32.dll")] static extern bool WaitMessage();
    [DllImport("user32.dll")] static extern bool PostThreadMessage(uint t, uint m, IntPtr w, IntPtr l); [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId(); [DllImport("dwmapi.dll")] static extern int DwmFlush(); [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int s);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out SN.RECT r); [DllImport("user32.dll")] static extern int FillRect(IntPtr dc, ref SN.RECT r, IntPtr b); [DllImport("gdi32.dll")] static extern IntPtr GetStockObject(int i);
}
