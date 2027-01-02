using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace NovaDock;

/// <summary>Windows calls shared by the island, the desktop and Nova Files.</summary>
static class SN
{
    public const int GWL_STYLE = -16, GWL_EXSTYLE = -20;
    public const int WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000, WS_EX_LAYERED = 0x80000;

    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct WINDOWPOS { public IntPtr hwnd, after; public int x, y, cx, cy, flags; }
    [StructLayout(LayoutKind.Sequential)] struct MARGINS { public int l, r, t, b; }
    [StructLayout(LayoutKind.Sequential)] struct ACCENT { public int State, Flags, Color, Anim; }
    [StructLayout(LayoutKind.Sequential)] struct WCAD { public int Attribute; public IntPtr Data; public int Size; }

    public delegate bool EnumProc(IntPtr h, IntPtr l);
    public delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);

    [DllImport("user32.dll")] public static extern bool AllowSetForegroundWindow(int pid);
    [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr h, int i, int v);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] public static extern IntPtr SetWindowLongPtr(IntPtr h, int i, IntPtr v);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, int f);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string cls, string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string name);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [StructLayout(LayoutKind.Sequential)] struct INPUT { public int type, pad, dx, dy, data, flags, time; public IntPtr extra; } // 40 bytes on x64
    [DllImport("user32.dll")] static extern uint SendInput(uint n, ref INPUT i, int size);
    /// <summary>Brings a window the user has just asked for to the front. Windows lets only the process that got the last input do that,
    /// so an empty mouse event (no movement, no button) is sent first.</summary>
    public static void Front(IntPtr h) { var i = new INPUT(); SendInput(1, ref i, Marshal.SizeOf<INPUT>()); SetForegroundWindow(h); }
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT p);
    [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr h, int flag);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32.dll")] public static extern uint GetDpiForSystem();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern uint RegisterWindowMessage(string s);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool SetProp(IntPtr h, string name, IntPtr v);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr GetProp(IntPtr h, string name);
    [DllImport("user32.dll")] public static extern bool GetLayeredWindowAttributes(IntPtr h, out int key, out byte alpha, out int flags);
    [DllImport("user32.dll")] public static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);
    [DllImport("user32.dll")] public static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEventProc cb, int pid, int tid, uint flags);
    [DllImport("user32.dll")] public static extern bool UnhookWinEvent(IntPtr h);
    [DllImport("user32.dll")] static extern int SetWindowCompositionAttribute(IntPtr h, ref WCAD d);
    [DllImport("user32.dll")] public static extern IntPtr DefWindowProc(IntPtr h, int m, IntPtr w, IntPtr l);
    [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int s);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out RECT r, int s);
    [DllImport("dwmapi.dll")] static extern int DwmExtendFrameIntoClientArea(IntPtr h, ref MARGINS m);
    [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] public static extern int StrCmpLogicalW(string a, string b);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)] static extern string SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token);

    public static string ClassOf(IntPtr h) { var s = new StringBuilder(128); GetClassName(h, s, 128); return s.ToString(); }
    public static string Downloads { get { try { return SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, IntPtr.Zero); } catch { return null; } } }
    public static double Dpi => GetDpiForSystem() / 96.0;
    public static void Attr(IntPtr h, int a, int v) => DwmSetWindowAttribute(h, a, ref v, 4);

    public static bool SystemDark()
    {
        if (Environment.GetEnvironmentVariable("NOVADOCK_THEME") is { Length: > 0 } t) return t == "dark"; // for test images
        try { return Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is int v && v == 0; }
        catch { return false; }
    }

    /// <summary>Explorer's own view options, so the new desktop and Nova Files show the same files under the same names.</summary>
    public static bool ExplorerFlag(string name, int on) =>
        Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", name, null) is int v && v == on;
    public static bool ShowHidden => ExplorerFlag("Hidden", 1);
    public static bool HideExtensions => ExplorerFlag("HideFileExt", 1);

    /// <summary>Hardware-rendered window with real per-pixel transparency (no layered window: a full-screen one would copy 8 Mpx per frame).</summary>
    public static void Transparent(IntPtr h)
    {
        HwndSource.FromHwnd(h).CompositionTarget.BackgroundColor = Colors.Transparent;
        var m = new MARGINS { l = -1, r = -1, t = -1, b = -1 };
        DwmExtendFrameIntoClientArea(h, ref m);
        Attr(h, 33, 1); Attr(h, 34, unchecked((int)0xFFFFFFFE)); Attr(h, 3, 1); Attr(h, 2, 1);
    }

    public static void Blur(IntPtr h, bool on)
    {
        var a = new ACCENT { State = on ? 3 : 0 };
        int n = Marshal.SizeOf<ACCENT>();
        var p = Marshal.AllocHGlobal(n);
        try { Marshal.StructureToPtr(a, p, false); var d = new WCAD { Attribute = 19, Data = p, Size = n }; SetWindowCompositionAttribute(h, ref d); }
        finally { Marshal.FreeHGlobal(p); }
    }

    public const string Mark = "NovaDock.Shell";
    /// <summary>Marks our desktop window so that game mode never mistakes it for a full-screen game.</summary>
    public static void MarkOurs(IntPtr h) => SetProp(h, Mark, (IntPtr)1);

    public static bool Fullscreen(System.Drawing.Rectangle mon)
    {
        if (SHQueryUserNotificationState(out int st) == 0 && st == 3) return true;
        var fg = GetForegroundWindow();
        if (fg == IntPtr.Zero || GetProp(fg, Mark) != IntPtr.Zero) return false;
        if (ClassOf(fg) is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "XamlExplorerHostIslandWindow") return false;
        if ((GetWindowLong(fg, GWL_STYLE) & 0x00C00000) == 0x00C00000) return false;
        GetWindowRect(fg, out var r);
        return r.L <= mon.Left && r.T <= mon.Top && r.R >= mon.Right && r.B >= mon.Bottom;
    }
}
