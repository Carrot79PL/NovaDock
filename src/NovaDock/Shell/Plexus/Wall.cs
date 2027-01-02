using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
namespace PlexusTapeta;

/// <summary>Pilnuje okien tapety na wlasnym watku: po jednym na monitor, odtwarzane po restarcie Explorera i zmianie ekranu.</summary>
public sealed class Keeper : IDisposable
{
    readonly Thread thread; readonly List<Wall> walls = new(); string layout = ""; long retryAt; double speed; volatile bool pause, quit;
    public static string StatsFile; readonly Action<string> log;
    public static int Drawn; // klatki od startu, dla testow
    public bool Pause { set => pause = value; }
    public double Speed { set => Volatile.Write(ref speed, Math.Clamp(value, .1, 5)); }

    public Keeper(double speed, Action<string> log)
    {
        Speed = speed; this.log = log; thread = new Thread(() =>
        {
            SetThreadDpiAwarenessContext(-4);
            using var timer = new System.Windows.Forms.Timer { Interval = 400 }; timer.Tick += (_, _) => { if (quit) { Close(); Application.ExitThread(); } else Tick(); };
            Tick(); timer.Start(); Application.Run();
        }) { IsBackground = true, Name = "Plexus keeper" };
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
    }
    void Tick()
    {
        try
        {
            var now = string.Join("|", Screen.AllScreens.Select(s => s.Bounds.ToString()));
            if (now != layout || walls.Count == 0 || walls.Any(w => w.Dead))
            {
                Close(); layout = now; if (Environment.TickCount64 < retryAt) return; retryAt = Environment.TickCount64 + 2000;
                foreach (var s in Screen.AllScreens) { var w = Wall.Create(s.Bounds, log); if (w == null) { Close(); return; } walls.Add(w); }
            }
            foreach (var w in walls) { w.Speed = Volatile.Read(ref speed); w.Paused = pause || Desktop.Covered(w.Bounds); }
        }
        catch (Exception e) { Close(); log?.Invoke(e.ToString()); }
    }
    void Close() { foreach (var w in walls) w.Dispose(); walls.Clear(); }
    public void Dispose() { quit = true; thread.Join(3000); }
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr c);
}

/// <summary>Okno tapety na jednym monitorze i jego watek rysujacy.</summary>
public sealed class Wall : NativeWindow, IDisposable
{
    public Rectangle Bounds; public volatile bool Paused; volatile bool quit, failed; Thread thread; double speed = 1; Action<string> log;
    public double Speed { set => Volatile.Write(ref speed, value); }
    public bool Dead => failed || Handle == IntPtr.Zero || !Desktop.IsWindow(Handle);

    /// <summary>Zamyka samodzielny program PlexusTapeta, zeby nie dzialaly dwie tapety naraz.</summary>
    public static void StopAlone() { if (EventWaitHandle.TryOpenExisting(@"Local\PlexusTapeta.Stop", out var e)) using (e) e.Set(); }

    public static Wall Create(Rectangle r, Action<string> log)
    {
        var w = new Wall { Bounds = r, log = log };
        w.CreateHandle(new CreateParams { Caption = "PlexusTapeta", X = r.X, Y = r.Y, Width = r.Width, Height = r.Height, Style = unchecked((int)0x80000000), ExStyle = 0x080800A0 }); // POPUP; LAYERED|TRANSPARENT|TOOLWINDOW|NOACTIVATE
        if (!Desktop.Attach(w.Handle, r)) { w.Dispose(); return null; }
        w.thread = new Thread(w.Run) { IsBackground = true, Name = "Plexus" }; w.thread.Start(); return w;
    }

    void Run()
    {
        try
        {
            using var r = new Renderer(Handle, Bounds.Width, Bounds.Height);
            uint interval = (uint)Math.Clamp(Math.Round(Desktop.Hz(Bounds) / 60.0), 1, 4); // zawsze rowne ok. 60 kl./s, takze na ekranie 180 Hz
            double t = 40; var clock = Stopwatch.StartNew(); double last = 0, mark = 0; int frames = 0; bool shown = false; double work = 0;
            while (!quit)
            {
                if (Paused && shown) { Thread.Sleep(100); last = clock.Elapsed.TotalSeconds; mark = last; frames = 0; work = 0; continue; }
                double now = clock.Elapsed.TotalSeconds; t += Math.Min(now - last, .1) * Volatile.Read(ref speed); last = now;
                r.Draw(t); work += clock.Elapsed.TotalSeconds - now;
                if (!r.Present(interval)) Thread.Sleep(100); // zasloniete lub wygaszone
                shown = true; frames++; Interlocked.Increment(ref Keeper.Drawn);
                if (Keeper.StatsFile != null && last - mark > 5) { File.AppendAllText(Keeper.StatsFile, FormattableString.Invariant($"{frames / (last - mark):0.0} fps, cpu {work / frames * 1000:0.00} ms/kl., punkty {r.Nodes}, linie {r.Links}\r\n")); mark = last; frames = 0; work = 0; }
            }
        }
        catch (Exception e) { if (!quit) { log?.Invoke(e.ToString()); failed = true; } }
    }
    public void Dispose() { quit = true; thread?.Join(2000); if (Handle != IntPtr.Zero) DestroyHandle(); }
}

static class Desktop
{
    /// <summary>Wstawia okno miedzy ikony a zwykla tapete. Od Windows 11 24H2 wszystko to sa dzieci Progmana, wczesniej osobne okno WorkerW.</summary>
    public static bool Attach(IntPtr w, Rectangle r)
    {
        var progman = FindWindow("Progman", null); if (progman == IntPtr.Zero) return false;
        SendMessageTimeout(progman, 0x052C, 0xD, 1, 0, 1000, out _);
        SetLayeredWindowAttributes(w, 0, 255, 2);
        var icons = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null); IntPtr parent = progman, back = IntPtr.Zero;
        if (icons != IntPtr.Zero && ((long)GetWindowLongPtr(progman, -20) & 0x200000) != 0) back = FindWindowEx(progman, IntPtr.Zero, "WorkerW", null);
        else
        {
            IntPtr worker = IntPtr.Zero;
            EnumWindows((h, _) => { if (FindWindowEx(h, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero) worker = FindWindowEx(IntPtr.Zero, h, "WorkerW", null); return true; }, IntPtr.Zero);
            if (worker != IntPtr.Zero) { parent = worker; icons = IntPtr.Zero; }
        }
        SetWindowLongPtr(w, -16, (IntPtr)0x40000000); // CHILD
        if (SetParent(w, parent) == IntPtr.Zero) return false;
        var p = new POINT { X = r.X, Y = r.Y }; ScreenToClient(parent, ref p);
        SetWindowPos(w, icons, p.X, p.Y, r.Width, r.Height, 0x10 | 0x40 | 0x20); // pod ikonami; NOACTIVATE|SHOWWINDOW|FRAMECHANGED
        if (back != IntPtr.Zero) SetWindowPos(back, w, 0, 0, 0, 0, 0x13);
        return true;
    }

    /// <summary>Czy jakies zwykle okno zakrywa caly obszar roboczy monitora (maksymalizacja, gra, film).</summary>
    public static bool Covered(Rectangle r)
    {
        var area = Rectangle.Intersect(Screen.FromRectangle(r).WorkingArea, r); bool hit = false; area.Inflate(-4, -4);
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h) || IsIconic(h)) return true;
            long ex = (long)GetWindowLongPtr(h, -20); if ((ex & 0x080000A0) != 0) return true; // nakladki, docki, paski
            if (DwmGetWindowAttribute(h, 14, out int cloaked, 4) == 0 && cloaked != 0) return true;
            GetWindowRect(h, out var q); if (!Rectangle.FromLTRB(q.L, q.T, q.R, q.B).Contains(area)) return true;
            var c = new System.Text.StringBuilder(64); GetClassName(h, c, 64); if (c.ToString() is "Progman" or "WorkerW") return true;
            hit = true; return false;
        }, IntPtr.Zero);
        return hit;
    }
    public static int Hz(Rectangle r)
    {
        var s = Screen.FromRectangle(r); var d = new DEVMODE { dmSize = (short)Marshal.SizeOf<DEVMODE>() };
        return EnumDisplaySettings(s.DeviceName, -1, ref d) && d.dmDisplayFrequency > 1 ? d.dmDisplayFrequency : 60;
    }
    public static void Refresh() => SystemParametersInfo(0x14, 0, null, 0); // odswieza zwykla tapete, niczego nie zmienia

    struct POINT { public int X, Y; } struct RECT { public int L, T, R, B; } delegate bool EnumProc(IntPtr h, IntPtr l);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName; public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra; public int dmFields, dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
        public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public short dmLogPixels; public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency, a, b, c, d, e, f, g, h;
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string c, string t);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr p, IntPtr after, string c, string t);
    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW")] static extern IntPtr SendMessageTimeout(IntPtr h, int m, IntPtr w, IntPtr l, int f, int ms, out IntPtr r);
    [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h, int key, byte alpha, int f);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr(IntPtr h, int i, IntPtr v);
    [DllImport("user32.dll")] static extern IntPtr SetParent(IntPtr h, IntPtr p);
    [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr h, ref POINT p);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, int f);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc p, IntPtr l);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SystemParametersInfoW")] static extern bool SystemParametersInfo(int a, int b, string c, int f);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "EnumDisplaySettingsW")] static extern bool EnumDisplaySettings(string d, int m, ref DEVMODE v);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out int v, int n);
}
