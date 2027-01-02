using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace NovaDock;

/// <summary>One process at one moment. Rates are per second since the last look.</summary>
sealed class Proc_
{
    public int Pid, Parent, Session, Threads, Handles, Conns, Ports; public long Born; public string File = "", Name = "", Path = "", User = ""; public double Cpu, CpuTime; public long Memory, Private;
    public long Read, Write; public double ReadRate, WriteRate; public int Windows; public bool Critical; internal long time; internal bool looked;
}

/// <summary>Numbers about the computer, asked from Windows without any administrator's rights. Every call of Look is one picture of everything.</summary>
sealed class SysInfo
{
    public readonly Dictionary<int, Proc_> All = new(); public double User, System_, Idle = 100; public int Threads, Handles; public long Total, Used, Cached, Commit, CommitMax, Kernel; public double ReadRate, WriteRate, InRate, OutRate; public long In, Out, DiskRead, DiskWrite;
    readonly Stopwatch clock = Stopwatch.StartNew(); double lastT = -1; long idle0, kernel0, user0, in0 = -1, out0, read0 = -1, write0; IntPtr buf; int size = 1 << 20; readonly int cores = Environment.ProcessorCount;
    static readonly HashSet<string> Vital = new(StringComparer.OrdinalIgnoreCase) { "System", "Registry", "Secure System", "Memory Compression", "smss.exe", "csrss.exe", "wininit.exe", "winlogon.exe", "services.exe", "lsass.exe", "LsaIso.exe", "dwm.exe", "fontdrvhost.exe" };

    public void Look()
    {
        double t = clock.Elapsed.TotalSeconds, dt = lastT < 0 ? 0 : Math.Max(0.05, t - lastT); lastT = t; Processes(dt); Cpu(); Mem(); Net(dt); Disk(dt);
    }

    // ---------- processes: one call for all, also those of the system ----------
    void Processes(double dt)
    {
        int st, need; if (buf == IntPtr.Zero) buf = Marshal.AllocHGlobal(size);
        while ((st = NtQuerySystemInformation(5, buf, size, out need)) == unchecked((int)0xC0000004)) { Marshal.FreeHGlobal(buf); size = need + 65536; buf = Marshal.AllocHGlobal(size); } if (st < 0) return;
        var seen = new HashSet<int>(); Threads = Handles = 0; int at = 0;
        while (true)
        {
            var p = buf + at; int next = Marshal.ReadInt32(p); int threads = Marshal.ReadInt32(p, 4); long priv = Marshal.ReadInt64(p, 8), born = Marshal.ReadInt64(p, 32), user = Marshal.ReadInt64(p, 40), kernel = Marshal.ReadInt64(p, 48); int len = (ushort)Marshal.ReadInt16(p, 56); var str = Marshal.ReadIntPtr(p, 64);
            int pid = (int)Marshal.ReadInt64(p, 80), parent = (int)Marshal.ReadInt64(p, 88), handles = Marshal.ReadInt32(p, 96), session = Marshal.ReadInt32(p, 100);
            if (pid != 0)
            {
                seen.Add(pid); if (!All.TryGetValue(pid, out var q) || q.Born != born) { var f = str == IntPtr.Zero ? "System" : Marshal.PtrToStringUni(str, len / 2); All[pid] = q = new Proc_ { Pid = pid, Born = born, File = f, Name = Bare(f), Parent = parent, Session = session, time = -1, Critical = Vital.Contains(f) || pid == 4 }; }
                long time = user + kernel, rd = Marshal.ReadInt64(p, 232), wr = Marshal.ReadInt64(p, 240); bool first = q.time < 0 || dt <= 0; q.Cpu = first ? 0 : Math.Clamp((time - q.time) / 1e7 / dt / cores * 100, 0, 100); q.ReadRate = first ? 0 : Math.Max(0, rd - q.Read) / dt; q.WriteRate = first ? 0 : Math.Max(0, wr - q.Write) / dt;
                q.time = time; q.CpuTime = time / 1e7; q.Read = rd; q.Write = wr; q.Threads = threads; q.Handles = handles; q.Memory = priv; q.Private = Marshal.ReadInt64(p, 200); q.Conns = q.Ports = 0; Threads += threads; Handles += handles;
            }
            if (next == 0) break; at += next;
        }
        foreach (var dead in All.Keys.Where(k => !seen.Contains(k)).ToList()) All.Remove(dead);
    }
    static string Bare(string f) => f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? f[..^4] : f;

    /// <summary>The path and the name a person would use; slow the first time (reads the file), so not on the thread of the window.</summary>
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> names = new(StringComparer.OrdinalIgnoreCase);
    public static void Describe(Proc_ p)
    {
        if (p.looked) return; p.looked = true; var h = OpenProcess(0x1000, false, p.Pid);
        if (h == IntPtr.Zero) p.Path = Kernel_(p.Pid); else try { var b = new char[1024]; int n = b.Length; if (QueryFullProcessImageName(h, 0, b, ref n)) p.Path = new string(b, 0, n); if (IsProcessCritical(h, out bool c) && c) p.Critical = true; } finally { CloseHandle(h); }
        if (p.Path != "") p.Name = names.GetOrAdd(p.Path, x => { try { var d = FileVersionInfo.GetVersionInfo(x).FileDescription?.Trim(); if (!string.IsNullOrEmpty(d) && d.Length < 70) return d; } catch { } return Bare(Path.GetFileName(x)); });
    }

    /// <summary>The same for processes that may not be opened: the kernel knows the file by the name of its volume.</summary>
    static string Kernel_(int pid)
    {
        const int n = 2048; var b = Marshal.AllocHGlobal(n + 24);
        try
        {
            Marshal.WriteInt64(b, 0, pid); Marshal.WriteInt16(b, 8, 0); Marshal.WriteInt16(b, 10, n - 2); Marshal.WriteIntPtr(b, 16, b + 24); if (NtQuerySystemInformation(88, b, 24, out _) < 0) return ""; var s = Marshal.PtrToStringUni(b + 24, (ushort)Marshal.ReadInt16(b, 8) / 2);
            lock (volumes) { if (volumes.Count == 0) foreach (var d in Environment.GetLogicalDrives()) { var t = new char[300]; int l = QueryDosDevice(d[..2], t, t.Length); if (l > 0) volumes[new string(t, 0, Array.IndexOf(t, '\0')) + "\\"] = d; } foreach (var (v, d) in volumes) if (s.StartsWith(v, StringComparison.OrdinalIgnoreCase)) return d + s[v.Length..]; } return "";
        }
        finally { Marshal.FreeHGlobal(b); }
    }
    static readonly Dictionary<string, string> volumes = new();

    void Cpu()
    {
        if (!GetSystemTimes(out long i, out long k, out long u)) return; long di = i - idle0, dk = k - kernel0, du = u - user0, all = dk + du; if (kernel0 != 0 && all > 0) { Idle = Math.Clamp(di * 100.0 / all, 0, 100); User = du * 100.0 / all; System_ = Math.Max(0, dk - di) * 100.0 / all; } idle0 = i; kernel0 = k; user0 = u; // the kernel's time includes the idle one
    }
    void Mem()
    {
        var m = new MEMEX { size = Marshal.SizeOf<MEMEX>() }; if (GlobalMemoryStatusEx(ref m)) { Total = m.total; Used = m.total - m.free; } var p = new PERF { size = Marshal.SizeOf<PERF>() };
        if (GetPerformanceInfo(ref p, p.size)) { long g = (long)p.page; Commit = (long)p.commit * g; CommitMax = (long)p.limit * g; Cached = (long)p.cache * g; Kernel = ((long)p.paged + (long)p.nonpaged) * g; }
    }
    void Net(double dt)
    {
        long a = 0, b = 0; try { foreach (var n in NetworkInterface.GetAllNetworkInterfaces()) if (n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211 or NetworkInterfaceType.Wwanpp or NetworkInterfaceType.Wwanpp2 && Real(n)) { var s = n.GetIPStatistics(); a += s.BytesReceived; b += s.BytesSent; } } catch { }
        if (in0 >= 0 && dt > 0) { InRate = Math.Max(0, a - in0) / dt; OutRate = Math.Max(0, b - out0) / dt; } In = in0 = a; Out = out0 = b;
        Table(true, 2, 5, 24, 20); Table(true, 23, 5, 56, 52); Table(false, 2, 1, 12, 8); Table(false, 23, 1, 28, 24);
    }
    /// <summary>A card with an address of its own and a way out: the virtual ones would count the same bytes twice.</summary>
    static bool Real(NetworkInterface n) { try { return n.GetIPProperties().GatewayAddresses.Count > 0; } catch { return false; } }
    void Table(bool tcp, int family, int kind, int row, int pidAt)
    {
        int n = 0; if (tcp) GetExtendedTcpTable(IntPtr.Zero, ref n, false, family, kind, 0); else GetExtendedUdpTable(IntPtr.Zero, ref n, false, family, kind, 0); if (n == 0) return; n += 4096; var b = Marshal.AllocHGlobal(n);
        try
        {
            if ((tcp ? GetExtendedTcpTable(b, ref n, false, family, kind, 0) : GetExtendedUdpTable(b, ref n, false, family, kind, 0)) != 0) return; int c = Marshal.ReadInt32(b);
            for (int i = 0; i < c; i++) { var r = b + 4 + i * row; if (!All.TryGetValue(Marshal.ReadInt32(r, pidAt), out var p)) continue; if (!tcp) p.Ports++; else { int st = Marshal.ReadInt32(r, family == 2 ? 0 : 48); if (st == 5) p.Conns++; else if (st == 2) p.Ports++; } }
        }
        finally { Marshal.FreeHGlobal(b); }
    }
    /// <summary>What really went to and from the drives, as the drives count it.</summary>
    void Disk(double dt)
    {
        long r = 0, w = 0; bool any = false; for (int i = 0; i < 16; i++)
        {
            using var h = CreateFile($@"\\.\PhysicalDrive{i}", 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero); if (h.IsInvalid) continue; var b = new byte[128]; if (!DeviceIoControl(h, 0x70020, IntPtr.Zero, 0, b, b.Length, out _, IntPtr.Zero)) continue; any = true; r += BitConverter.ToInt64(b, 0); w += BitConverter.ToInt64(b, 8);
        }
        if (!any) return; if (read0 >= 0 && dt > 0) { ReadRate = Math.Max(0, r - read0) / dt; WriteRate = Math.Max(0, w - write0) / dt; } DiskRead = read0 = r; DiskWrite = write0 = w;
    }

    // ---------- ending ----------
    public enum End { Done, Gone, Denied, Vital }
    /// <summary>Only the very process that was shown: a number can belong to another one a moment later.</summary>
    public static End Kill(Proc_ p)
    {
        if (p.Critical) return End.Vital; var h = OpenProcess(0x1001, false, p.Pid); if (h == IntPtr.Zero) return Marshal.GetLastWin32Error() == 87 ? End.Gone : End.Denied;
        try { if (!GetProcessTimes(h, out long born, out _, out _, out _) || born != p.Born) return End.Gone; if (IsProcessCritical(h, out bool c) && c) return End.Vital; return TerminateProcess(h, 1) ? End.Done : Marshal.GetLastWin32Error() == 5 && !Alive(p) ? End.Gone : End.Denied; } finally { CloseHandle(h); }
    }
    public static bool Alive(Proc_ p) { var h = OpenProcess(0x1000, false, p.Pid); if (h == IntPtr.Zero) return Marshal.GetLastWin32Error() != 87; try { return GetProcessTimes(h, out long b, out _, out _, out _) && b == p.Born && GetExitCodeProcess(h, out int x) && x == 259; } finally { CloseHandle(h); } }

    [StructLayout(LayoutKind.Sequential)] struct MEMEX { public int size, load; public long total, free, pageTotal, pageFree, vTotal, vFree, ext; }
    [StructLayout(LayoutKind.Sequential)] struct PERF { public int size; public nint commit, limit, peak, physTotal, physFree, cache, kernel, paged, nonpaged, page; public int handles, procs, threads; }
    [DllImport("ntdll.dll")] static extern int NtQuerySystemInformation(int c, IntPtr b, int n, out int need); [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "QueryDosDeviceW")] static extern int QueryDosDevice(string d, [Out] char[] b, int n); [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long i, out long k, out long u); [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMEX m); [DllImport("psapi.dll")] static extern bool GetPerformanceInfo(ref PERF p, int n);
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(int a, bool i, int pid); [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h); [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "QueryFullProcessImageNameW")] static extern bool QueryFullProcessImageName(IntPtr h, int f, [Out] char[] b, ref int n);
    [DllImport("kernel32.dll")] static extern bool IsProcessCritical(IntPtr h, out bool c); [DllImport("kernel32.dll")] static extern bool GetProcessTimes(IntPtr h, out long born, out long end, out long k, out long u); [DllImport("kernel32.dll", SetLastError = true)] static extern bool TerminateProcess(IntPtr h, int c); [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr h, out int c);
    [DllImport("iphlpapi.dll")] static extern int GetExtendedTcpTable(IntPtr b, ref int n, bool o, int f, int k, int r); [DllImport("iphlpapi.dll")] static extern int GetExtendedUdpTable(IntPtr b, ref int n, bool o, int f, int k, int r);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "CreateFileW")] static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFile(string n, int a, int s, IntPtr x, int d, int f, IntPtr t); [DllImport("kernel32.dll")] static extern bool DeviceIoControl(Microsoft.Win32.SafeHandles.SafeFileHandle h, int c, IntPtr i, int ni, [Out] byte[] o, int no, out int r, IntPtr v);
}
