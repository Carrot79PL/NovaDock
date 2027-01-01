using System.IO;
using System.Runtime.InteropServices;

namespace NovaDock;

/// <summary>
/// The taskbar of Windows, off while NovaDock runs: set to hide itself (so that it takes no room) and its window hidden. A marker file remembers
/// how it was, and everybody who finds it gives it back. The way it is done follows ExplorerHelper of ManagedShell (Apache-2.0).
/// </summary>
static class WinTaskbar
{
    static string Marker(string dir) => Path.Combine(dir, "taskbar-hidden.flag");
    static SN.WinEventProc cb; static IntPtr hook; static bool on;

    static IEnumerable<IntPtr> Bars()
    {
        foreach (var cls in new[] { "Shell_TrayWnd", "Shell_SecondaryTrayWnd" })
            for (var h = SN.FindWindowEx(IntPtr.Zero, IntPtr.Zero, cls, null); h != IntPtr.Zero; h = SN.FindWindowEx(IntPtr.Zero, h, cls, null)) { SN.GetWindowThreadProcessId(h, out int pid); if (Explorers(pid)) yield return h; }
    }
    static bool Explorers(int pid) { if (pid == Environment.ProcessId) return false; try { using var p = System.Diagnostics.Process.GetProcessById(pid); return p.ProcessName.Equals("explorer", StringComparison.OrdinalIgnoreCase); } catch { return false; } }
    static int State(int? set)
    {
        var d = new Win.APPBARDATA { cbSize = Marshal.SizeOf<Win.APPBARDATA>(), hWnd = Bars().FirstOrDefault(), lParam = (IntPtr)(set ?? 0) }; return (int)Win.SHAppBarMessage(set == null ? 4 : 10, ref d);
    }

    public static void Hide(string dir)
    {
        if (on || ShellTest.On || !Bars().Any()) return; on = true;
        try { if (!File.Exists(Marker(dir))) File.WriteAllText(Marker(dir), State(null).ToString()); } catch { }
        Off(); cb = (_, _, h, obj, _, _, _) => { if (obj == 0 && h != IntPtr.Zero && SN.ClassOf(h) is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") Off(); }; // Explorer shows it again on its own: after a restart, with a new screen
        hook = SN.SetWinEventHook(0x8002, 0x8002, IntPtr.Zero, cb, 0, 0, 2);
    }
    static void Off()
    {
        if (!on) return; if (State(null) != 1) State(1); foreach (var h in Bars().ToList()) if (SN.IsWindowVisible(h)) SN.SetWindowPos(h, (IntPtr)1, 0, 0, 0, 0, 0x0080 | 0x0013);
    }
    public static void Restore(string dir)
    {
        if (hook != IntPtr.Zero) { SN.UnhookWinEvent(hook); hook = IntPtr.Zero; } on = false; if (!File.Exists(Marker(dir))) return;
        try { State(int.TryParse(File.ReadAllText(Marker(dir)), out int was) ? was : 0); foreach (var h in Bars().ToList()) SN.SetWindowPos(h, (IntPtr)(-1), 0, 0, 0, 0, 0x0040 | 0x0013); File.Delete(Marker(dir)); } catch { }
    }
}
