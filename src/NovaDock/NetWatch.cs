using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;

namespace NovaDock;

/// <summary>
/// How much each program sends and receives. Windows tells this only to an administrator, so a second process is started with the user's consent (--net-watch PIPE PARENT); it lives as long as the window that asked.
/// It only talks and never listens: nobody can make it do anything. What is inside the packets is never seen, only the process and the number of bytes.
/// </summary>
static class NetWatch
{
    const string Session = "NovaDock.Net"; static readonly Guid Provider = new("7DD42A49-5329-4832-8DFD-43D979153A88"); // Microsoft-Windows-Kernel-Network
    static readonly Dictionary<int, (long i, long o)> sum = new();

    // ---------- the side without rights ----------
    /// <summary>Starts the helper; got: every second what each process has moved since the helper began, on a thread of its own. False: the user said no.</summary>
    public static async Task<bool> Start(Action<Dictionary<int, (long i, long o)>> got, Action over, CancellationToken stop)
    {
        var name = "NovaDock.Net." + Guid.NewGuid().ToString("N"); var s = new NamedPipeServerStream(name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        try { using var p = await Task.Run(() => Process.Start(new ProcessStartInfo(Environment.ProcessPath, $"--net-watch {name} {Environment.ProcessId}") { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden })); } catch { s.Dispose(); return false; }
        try { using var late = CancellationTokenSource.CreateLinkedTokenSource(stop); late.CancelAfter(15000); await s.WaitForConnectionAsync(late.Token); } catch { s.Dispose(); return false; }
        _ = Task.Run(async () =>
        {
            try { using (s) using (var r = new StreamReader(s)) while (await r.ReadLineAsync(stop) is { } l) got(Parse(l)); } catch { } over();
        }); return true;
    }
    internal static Dictionary<int, (long, long)> Parse(string l)
    {
        var d = new Dictionary<int, (long, long)>(); foreach (var x in l.Split(';', StringSplitOptions.RemoveEmptyEntries)) { var p = x.Split(','); if (p.Length == 3 && int.TryParse(p[0], out int id) && long.TryParse(p[1], out long i) && long.TryParse(p[2], out long o)) d[id] = (i, o); } return d;
    }

    // ---------- the side with rights ----------
    static Callback keep;
    public static int Run(string[] a)
    {
        using var pipe = new NamedPipeClientStream(".", a[1], PipeDirection.Out); using var parent = Process.GetProcessById(int.Parse(a[2])); pipe.Connect(5000); using var w = new StreamWriter(pipe) { AutoFlush = true };
        const int props = 120, all = props + 400; var b = Marshal.AllocHGlobal(all); void Fill() { for (int i = 0; i < all; i++) Marshal.WriteByte(b, i, 0); Marshal.WriteInt32(b, 0, all); Marshal.WriteInt32(b, 40, 1); Marshal.WriteInt32(b, 44, 0x20000); Marshal.WriteInt32(b, 64, 0x100); Marshal.WriteInt32(b, 68, 1); Marshal.WriteInt32(b, 116, props); } // real time, clock: performance counter
        Fill(); ControlTrace(0, Session, b, 1); Fill(); int rc = StartTrace(out long h, Session, b); if (rc != 0) return rc; // one left over from a crash is ended first
        try
        {
            var id = Provider; if ((rc = EnableTraceEx2(h, ref id, 1, 4, 0x30, 0, 0, IntPtr.Zero)) != 0) return rc; keep = Event; var log = new LOGFILE { name = Session, mode = 0x10000100, call = keep }; long t = OpenTrace(ref log); if (t == -1) return Marshal.GetLastWin32Error(); // IPv4 and IPv6
            new Thread(() => ProcessTrace(new[] { t }, 1, IntPtr.Zero, IntPtr.Zero)) { IsBackground = true }.Start();
            while (!parent.WaitForExit(1000)) { string l; lock (sum) l = string.Join(";", sum.Select(x => $"{x.Key},{x.Value.i},{x.Value.o}")); w.WriteLine(l); } // the pipe breaks when the window is closed
        }
        catch (IOException) { }
        finally { Fill(); ControlTrace(h, null, b, 1); } return 0;
    }
    static void Event(IntPtr r)
    {
        int id = (ushort)Marshal.ReadInt16(r, 40), len = (ushort)Marshal.ReadInt16(r, 86); bool o = id is 10 or 26 or 42 or 58, i = id is 11 or 27 or 43 or 59; if (!o && !i || len < 8) return; var d = Marshal.ReadIntPtr(r, 96); int pid = Marshal.ReadInt32(d), n = Marshal.ReadInt32(d, 4); if (n <= 0) return; // TCP and UDP, sent and received
        lock (sum) { sum.TryGetValue(pid, out var v); sum[pid] = o ? (v.i, v.o + n) : (v.i + n, v.o); }
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void Callback(IntPtr r);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct LOGFILE // EVENT_TRACE_LOGFILEW
    {
        [MarshalAs(UnmanagedType.LPWStr)] public string file, name; public long time; public int buffers, mode; [MarshalAs(UnmanagedType.ByValArray, SizeConst = 88)] public byte[] current; [MarshalAs(UnmanagedType.ByValArray, SizeConst = 280)] public byte[] header; public IntPtr bufferCall; public int size, filled, lost; public Callback call; public int kernel; public IntPtr context;
    }
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "StartTraceW")] static extern int StartTrace(out long h, string n, IntPtr p); [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "ControlTraceW")] static extern int ControlTrace(long h, string n, IntPtr p, int c);
    [DllImport("advapi32.dll")] static extern int EnableTraceEx2(long h, ref Guid g, int on, byte level, long any, long every, int ms, IntPtr x); [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "OpenTraceW")] static extern long OpenTrace(ref LOGFILE l); [DllImport("advapi32.dll")] static extern int ProcessTrace(long[] h, int n, IntPtr a, IntPtr b);
}
