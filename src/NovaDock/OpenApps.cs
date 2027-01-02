using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace NovaDock;

/// <summary>The windows a taskbar would show, and which program each belongs to.</summary>
static class OpenApps
{
    /// <summary>Id: the identity a window itself claims (web apps have one of their own). Key: "files:" for Nova Files, "app:ID" for programs from the store, otherwise the path of the program.</summary>
    public record Win_(IntPtr Handle, string Title, string Key, string Path, string Id);
    public const string Files = "files:", Monitor = "monitor:"; /// <summary>A window of our own, which moves by itself.</summary>
    public static bool Ours(string key) => key is Files or Monitor;

    public static List<Win_> All()
    {
        var r = new List<Win_>(); var paths = new Dictionary<int, (string path, string id)>(); SN.EnumWindows((h, _) => { Look(h, r, paths); return true; }, IntPtr.Zero); return r;
    }
    public static Win_ One(IntPtr h) { var r = new List<Win_>(1); Look(h, r, new()); return r.Count > 0 ? r[0] : null; }
    static bool Look(IntPtr h, List<Win_> r, Dictionary<int, (string path, string id)> paths)
    {
            int me = Environment.ProcessId;
            if (!SN.IsWindowVisible(h)) return true; int ex = SN.GetWindowLong(h, SN.GWL_EXSTYLE); bool app = (ex & 0x40000) != 0; if ((ex & SN.WS_EX_TOOLWINDOW) != 0 || !app && (Win.GetWindow(h, 4) != IntPtr.Zero || (ex & SN.WS_EX_NOACTIVATE) != 0)) return true;
            if (Win.DwmGetWindowAttribute(h, 14, out int c, 4) == 0 && c != 0) return true; var t = Text(h); if (t.Length == 0) return true; if (Win.ClassOf(h) is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return true;
            SN.GetWindowThreadProcessId(h, out int pid); if (pid == me) return true; if (!paths.TryGetValue(pid, out var p)) paths[pid] = p = (PathOf(pid), AppId(pid)); if (p.path == "") return true;
            var key = p.path; var wid = WindowId(h) ?? p.id; if (string.Equals(p.path, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase) || System.IO.Path.GetFileName(p.path).Equals("NovaDock.exe", StringComparison.OrdinalIgnoreCase)) { key = t == MonitorWindow.Name_ ? Monitor : Files; if (key == Files && !t.EndsWith("Nova Files")) return true; }
            else if (System.IO.Path.GetFileName(p.path).Equals("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase)) { if (wid == null) return true; key = "app:" + wid; } else if (p.id != null) key = "app:" + p.id;
            r.Add(new(h, t, key, p.path, wid == null ? null : "app:" + wid)); return true;
    }

    public static string Text(IntPtr h) { var b = new StringBuilder(300); InternalGetWindowText(h, b, 300); return b.ToString(); }
    public static string PathOf(int pid)
    {
        var p = OpenProcess(0x1000, false, pid); if (p == IntPtr.Zero) return ""; try { var b = new StringBuilder(1024); int n = 1024; return QueryFullProcessImageName(p, 0, b, ref n) ? b.ToString() : ""; } finally { CloseHandle(p); }
    }
    static string AppId(int pid) { var p = OpenProcess(0x1000, false, pid); if (p == IntPtr.Zero) return null; try { int n = 300; var b = new StringBuilder(n); return GetApplicationUserModelId(p, ref n, b) == 0 ? b.ToString() : null; } finally { CloseHandle(p); } }

    /// <summary>The name of a program as its maker wrote it.</summary>
    public static string NameOf(string path)
    {
        if (string.IsNullOrEmpty(path)) return ""; var f = System.IO.Path.GetFileNameWithoutExtension(path); if (f.Equals("NovaDock", StringComparison.OrdinalIgnoreCase)) return "Nova Files";
        try { var d = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim(); if (!string.IsNullOrEmpty(d) && d.Length < 44) return d; } catch { } return f.Length > 0 ? char.ToUpper(f[0]) + f[1..] : f;
    }

    static string WindowId(IntPtr h)
    {
        try { var iid = typeof(IStore).GUID; if (SHGetPropertyStoreForWindow(h, ref iid, out var s) != 0) return null; var k = new KEY { f = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), id = 5 }; s.GetValue(ref k, out var v); var t = v.type == 31 ? Marshal.PtrToStringUni(v.p) : null; PropVariantClear(ref v); Marshal.ReleaseComObject(s); return string.IsNullOrEmpty(t) ? null : t; } catch { return null; }
    }
    [StructLayout(LayoutKind.Sequential)] struct KEY { public Guid f; public int id; } [StructLayout(LayoutKind.Sequential)] struct VAR { public ushort type, a, b, c; public IntPtr p, q; }
    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IStore { [PreserveSig] int GetCount(out int n); [PreserveSig] int GetAt(int i, out KEY k); [PreserveSig] int GetValue(ref KEY k, out VAR v); }
    [DllImport("shell32.dll")] static extern int SHGetPropertyStoreForWindow(IntPtr h, ref Guid iid, out IStore s); [DllImport("ole32.dll")] static extern int PropVariantClear(ref VAR v);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int InternalGetWindowText(IntPtr h, StringBuilder b, int n); [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(int a, bool i, int pid); [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr p, int f, StringBuilder b, ref int n); [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetApplicationUserModelId(IntPtr p, ref int n, StringBuilder b);
}
