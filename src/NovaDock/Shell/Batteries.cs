using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace NovaDock;

/// <summary>One device with a battery. Percent -1 = unknown; Rough = the device only reports steps such as "low" or "full".</summary>
public record Battery(string Id, string Name, string Kind, int Percent, bool Charging, bool Rough)
{
    public string Glyph => Kind switch { "pad" => "\uE7FC", "mouse" => "\uE962", "keyboard" => "\uE765", "headset" => "\uE7F6", "laptop" => "\uE7F8", _ => "\uE702" };
    public string Text => Percent < 0 ? (Charging ? "ładuje się" : "?") : Percent == 0 ? "poniżej 10%" : (Rough ? "ok. " : "") + Percent + "%";
    public string Long => $"{Name}: {Text}{(Charging && Percent >= 0 ? (Percent >= 100 ? ", naładowane" : ", ładuje się") : "")}";
    public bool Low => Percent is >= 0 and <= 20 && !Charging;
}

/// <summary>
/// Batteries of connected devices, read only and without touching anyone's settings:
/// DS4Windows (its own query interface), Logitech receivers and mice (HID++ 2.0), Bluetooth devices Windows knows the level of, Xbox pads, the laptop itself.
/// </summary>
public static class Batteries
{
    public static IReadOnlyList<Battery> Now { get; private set; } = Array.Empty<Battery>();
    /// <summary>Raised on a background thread, only when something really changed.</summary>
    public static event Action Changed;
    static Thread worker; static readonly AutoResetEvent wake = new(false);
    static readonly Dictionary<string, (Battery b, DateTime at)> logi = new();

    public static void Start()
    {
        if (worker != null || Fake) return;
        worker = new Thread(() =>
        {
            for (int i = 0; ; i++)
            {
                try { Update(i % 3 == 0); } catch { }
                wake.WaitOne(20000);
            }
        }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "batteries" };
        worker.Start();
    }

    /// <summary>Tests: made-up devices, nothing is read.</summary>
    public static bool Fake; public static void Set(params Battery[] b) { Fake = true; Now = b; Changed?.Invoke(); }

    static void Update(bool slow)
    {
        var all = Read(slow).Select(x => x.b).ToList();
        if (all.SequenceEqual(Now)) return;
        Now = all; Changed?.Invoke();
    }

    public static List<(string source, Battery b)> Read(bool slow, Action<string> log = null)
    {
        var r = new List<(string, Battery)>();
        void Try(string n, Func<IEnumerable<Battery>> f) { try { foreach (var b in f()) r.Add((n, b)); } catch (Exception e) { log?.Invoke($"{n}: {e.GetType().Name} {e.Message}"); } }
        Try("DS4Windows", Ds4Windows); Try("XInput", XInput);
        if (slow) Try("Logitech", () => { Logitech(log); return Array.Empty<Battery>(); });
        // a mouse that sleeps does not answer: its last level stays for an hour
        foreach (var (b, at) in logi.Values) if (DateTime.Now - at < TimeSpan.FromHours(1)) r.Add(("Logitech", b));
        Try("Bluetooth", Bluetooth); Try("Windows", Laptop);
        return r.OrderBy(x => x.Item2.Kind switch { "pad" => 0, "mouse" => 1, "keyboard" => 2, "headset" => 3, _ => 4 }).ThenBy(x => x.Item2.Name).ToList();
    }

    // ---------- DS4Windows: "Query.<pad>.<property>" by WM_COPYDATA, the answer comes in shared memory ----------
    static IEnumerable<Battery> Ds4Windows()
    {
        string cls; var r = new List<Battery>();
        try { using var m = MemoryMappedFile.OpenExisting("DS4Windows_IPCClassName.dat", MemoryMappedFileRights.Read); using var v = m.CreateViewAccessor(0, 128, MemoryMappedFileAccess.Read); cls = Z(v, 128); }
        catch (FileNotFoundException) { return r; }   // not running
        var h = FindWindow(cls, "DS4Windows"); if (h == IntPtr.Zero) return r;
        using var one = new Mutex(false, "DS4Windows_IPCResultData_SingleTaskMtx"); bool mine; try { mine = one.WaitOne(1500); } catch (AbandonedMutexException) { mine = true; }
        if (!mine) return r;
        try
        {
            using var ready = new EventWaitHandle(false, EventResetMode.AutoReset, "DS4Windows_IPCResultData_ReadyEvent"); using var mem = MemoryMappedFile.CreateOrOpen("DS4Windows_IPCResultData.dat", 256); using var view = mem.CreateViewAccessor(0, 256);
            string Ask(int pad, string what)
            {
                view.WriteArray(0, new byte[256], 0, 256); ready.Reset(); var q = $"Query.{pad}.{what}"; var p = Marshal.StringToHGlobalAnsi(q);
                try { var d = new COPYDATA { cb = q.Length, lp = p }; if (SendMessageTimeout(h, 0x4A, IntPtr.Zero, ref d, 2, 800, out _) == IntPtr.Zero || !ready.WaitOne(800)) return ""; }
                finally { Marshal.FreeHGlobal(p); }
                return Z(view, 256);
            }
            for (int i = 1; i <= 4; i++)
            {
                if (!int.TryParse(Ask(i, "Battery"), out int pct)) continue;
                bool ch = Ask(i, "Charging") == "True"; var n = Ask(i, "DisplayName"); string id = "ds4:" + i;
                r.Add(new Battery(id, n.Length > 0 ? n : "Pad " + i, "pad", Math.Clamp(pct, 0, 100), ch, false));
            }
        }
        finally { one.ReleaseMutex(); }
        return r;
    }
    static string Z(MemoryMappedViewAccessor v, int n) { var b = new byte[n]; v.ReadArray(0, b, 0, n); int z = Array.IndexOf(b, (byte)0); return Encoding.ASCII.GetString(b, 0, z < 0 ? n : z); }

    // ---------- Xbox pads: Windows only knows four steps ----------
    static IEnumerable<Battery> XInput()
    {
        for (uint i = 0; i < 4; i++)
        {
            if (XInputGetBatteryInformation(i, 0, out var b) != 0 || b.Type is not (2 or 3)) continue; // wired (also the pad DS4Windows emulates) has no battery
            yield return new Battery("x:" + i, "Pad Xbox" + (i > 0 ? " " + (i + 1) : ""), "pad", b.Level switch { 0 => 5, 1 => 30, 2 => 65, _ => 100 }, false, true);
        }
    }

    static IEnumerable<Battery> Laptop()
    {
        if (!GetSystemPowerStatus(out var s) || (s.Flag & 128) != 0 || s.Percent > 100) yield break;
        yield return new Battery("pc", "Ten komputer", "laptop", s.Percent, (s.Flag & 8) != 0, false);
    }

    // ---------- Bluetooth: the level Windows shows in its own settings ----------
    static readonly PKEY KBattery = new("104EA319-6EE2-4701-BD47-8DDBF425BBE5", 2), KConnected = new("83DA6326-97A6-4088-9453-A1923F573B29", 15), KName = new("A45C254E-DF1C-4EFD-8020-67D146A850E0", 14);
    static IEnumerable<Battery> Bluetooth()
    {
        var level = new Dictionary<string, int>(); var info = new Dictionary<string, (string name, bool on)>();
        foreach (var en in new[] { "BTHENUM", "BTHLE", "BTHLEDEVICE", "BTHHFENUM" })
        {
            if (CM_Get_Device_ID_List_Size(out int n, en, 0x101) != 0 || n < 2) continue;
            var buf = new char[n]; if (CM_Get_Device_ID_List(en, buf, n, 0x101) != 0) continue;
            foreach (var id in new string(buf).Split('\0', StringSplitOptions.RemoveEmptyEntries))
            {
                var mac = System.Text.RegularExpressions.Regex.Match(id, @"(?<![0-9A-F])(?!0{12})[0-9A-F]{12}(?![0-9A-F])", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.RightToLeft).Value.ToUpperInvariant(); if (mac == "" || CM_Locate_DevNode(out uint node, id, 0) != 0) continue;
                if (Prop(node, KBattery) is { Length: > 0 } b && b[0] <= 100) level[mac] = b[0];
                if (id.Contains(@"\DEV_", StringComparison.OrdinalIgnoreCase)) info[mac] = (Prop(node, KName) is { } s ? Encoding.Unicode.GetString(s).TrimEnd('\0') : "Bluetooth", Prop(node, KConnected) is { Length: > 0 } c && c[0] != 0);
            }
        }
        foreach (var (mac, pct) in level) if (info.TryGetValue(mac, out var i) && i.on) yield return new Battery("bt:" + mac, i.name, KindOf(i.name), pct, false, false);
    }
    static string KindOf(string n)
    {
        bool H(params string[] w) => w.Any(x => n.Contains(x, StringComparison.OrdinalIgnoreCase));
        return H("controller", "pad ", "gamepad", "dualsense", "xbox") ? "pad" : H("mouse", "mysz", " MS", "MX Master", "MX Anywhere") ? "mouse" : H("keyboard", "klawiatura", "keys") ? "keyboard" : H("pods", "buds", "EBs", "head", "ear", "WH-", "WF-", "słuchawk", "JBL", "Bose") ? "headset" : "other";
    }
    static byte[] Prop(uint node, PKEY k) { int n = 0; CM_Get_DevNode_Property(node, ref k, out _, null, ref n, 0); if (n <= 0) return null; var b = new byte[n]; return CM_Get_DevNode_Property(node, ref k, out _, b, ref n, 0) == 0 ? b : null; }

    // ---------- Logitech HID++ 2.0 ----------
    class Dev { public string Name, Kind; public byte Index; public int Feature; }
    static readonly Dictionary<string, Dev> known = new(); static DateTime scanned;
    static readonly byte Sw = (byte)(1 + Environment.ProcessId % 14); // tells our answers from those Logi Options+ or the other NovaDock process asked for

    static void Logitech(Action<string> log)
    {
        bool scan = DateTime.Now - scanned > TimeSpan.FromMinutes(5) || known.Count == 0; if (scan) scanned = DateTime.Now;
        foreach (var path in HidPaths().Where(p => p.Contains("vid_046d", StringComparison.OrdinalIgnoreCase) || p.Contains("vid&02046d", StringComparison.OrdinalIgnoreCase)))
        {
            using var h = CreateFile(path, 0xC0000000, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero); if (h.IsInvalid) continue;
            if (!HidD_GetPreparsedData(h, out var pd)) continue; HIDCAPS c; try { if (HidP_GetCaps(pd, out c) != 0x110000) continue; } finally { HidD_FreePreparsedData(pd); }
            if (c.UsagePage is not (0xFF00 or 0xFF43) || c.Out != 20 || c.In != 20) continue;    // the "long report" collection
            using var f = new FileStream(h, FileAccess.ReadWrite, 0, true);
            for (byte dev = 1; dev <= 7; dev++)
            {
                byte d = dev == 7 ? (byte)0xFF : dev; var key = path + "|" + d; known.TryGetValue(key, out var k); if (k == null && !scan) continue;
                if (k == null)
                {
                    int fb = 0; byte ix = 0; foreach (int feat in new[] { 0x1004, 0x1000 }) { var a = Ask(f, d, 0, 0, (byte)(feat >> 8), (byte)feat); if (a == null) break; if (a[0] != 0) { fb = feat; ix = a[0]; break; } }
                    if (fb == 0) continue;
                    string name = "Logitech"; string kind = "other"; var ni = Ask(f, d, 0, 0, 0, 5);
                    if (ni != null && ni[0] != 0)
                    {
                        int len = Ask(f, d, ni[0], 0) is { } l ? l[0] : 0; var sb = new StringBuilder(); while (sb.Length < len && Ask(f, d, ni[0], 1, (byte)sb.Length) is { } part) { int take = Math.Min(16, len - sb.Length); sb.Append(Encoding.ASCII.GetString(part, 0, take)); }
                        if (sb.Length > 0) name = sb.ToString().TrimEnd('\0'); kind = (Ask(f, d, ni[0], 2)?[0] ?? 255) switch { 0 => "keyboard", 3 or 4 or 5 => "mouse", 8 => "headset", 11 => "pad", _ => "other" };
                    }
                    known[key] = k = new Dev { Name = name, Kind = kind, Index = ix, Feature = fb };
                }
                var s = Ask(f, d, k.Index, (byte)(k.Feature == 0x1004 ? 1 : 0)); if (s == null) { log?.Invoke($"Logitech {k.Name}: no answer (asleep or off)"); continue; }
                log?.Invoke($"Logitech {k.Name}: feature {k.Feature:X4} raw {s[0]} {s[1]} {s[2]} {s[3]}");
                int pct = s[0]; bool rough = false; if (pct == 0 && k.Feature == 0x1004) { rough = true; pct = s[1] >= 8 ? 90 : s[1] >= 4 ? 55 : s[1] >= 2 ? 20 : 5; }
                bool ch = s[2] is >= 1 and <= 3; if (k.Feature == 0x1000 && pct == 0) pct = -1;
                logi[key] = (new Battery("logi:" + d + k.Name, k.Name, k.Kind, pct, ch, rough), DateTime.Now);
            }
        }
    }

    /// <summary>One question; the 16 answer bytes, or null when the device does not know the function or does not answer.</summary>
    static byte[] Ask(FileStream f, byte dev, byte feature, byte fn, params byte[] args)
    {
        var q = new byte[20]; q[0] = 0x11; q[1] = dev; q[2] = feature; q[3] = (byte)(fn << 4 | Sw); args.CopyTo(q, 4);
        using var stop = new CancellationTokenSource(450); var b = new byte[20];
        try
        {
            f.WriteAsync(q, 0, 20, stop.Token).GetAwaiter().GetResult();
            while (true)
            {
                int n = f.ReadAsync(b, 0, 20, stop.Token).GetAwaiter().GetResult(); if (n < 7 || b[1] != dev) continue;
                if (b[2] == 0xFF && b[3] == feature && b[4] == q[3]) return null;
                if (b[2] == feature && b[3] == q[3]) return b[4..20];
            }
        }
        catch (OperationCanceledException) { return null; } catch (IOException) { return null; }
    }

    static List<string> HidPaths()
    {
        HidD_GetHidGuid(out var g); if (CM_Get_Device_Interface_List_Size(out int n, ref g, null, 0) != 0 || n < 2) return new();
        var b = new char[n]; return CM_Get_Device_Interface_List(ref g, null, b, n, 0) != 0 ? new() : new string(b).Split('\0', StringSplitOptions.RemoveEmptyEntries).ToList();
    }

    // ---------- native ----------
    [StructLayout(LayoutKind.Sequential)] struct COPYDATA { public IntPtr dw; public int cb; public IntPtr lp; }
    [StructLayout(LayoutKind.Sequential)] struct XBAT { public byte Type, Level; }
    [StructLayout(LayoutKind.Sequential)] struct POWER { public byte Line, Flag, Percent, Saver; public int Left, Full; }
    [StructLayout(LayoutKind.Sequential)] struct PKEY { public Guid G; public uint P; public PKEY(string g, uint p) { G = new Guid(g); P = p; } }
    [StructLayout(LayoutKind.Sequential)] struct HIDCAPS { public ushort Usage, UsagePage, In, Out, Feature; [MarshalAs(UnmanagedType.ByValArray, SizeConst = 27)] public ushort[] Rest; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string c, string t);
    [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr h, int m, IntPtr w, ref COPYDATA l, uint flags, uint ms, out IntPtr res);
    [DllImport("xinput1_4.dll")] static extern int XInputGetBatteryInformation(uint i, byte type, out XBAT b);
    [DllImport("kernel32.dll")] static extern bool GetSystemPowerStatus(out POWER p);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern SafeFileHandle CreateFile(string p, uint access, uint share, IntPtr sec, uint how, uint flags, IntPtr t);
    [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid g);
    [DllImport("hid.dll")] static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr p);
    [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr p);
    [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr p, out HIDCAPS c);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_Device_Interface_List_SizeW")] static extern int CM_Get_Device_Interface_List_Size(out int n, ref Guid g, string id, int f);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_Device_Interface_ListW")] static extern int CM_Get_Device_Interface_List(ref Guid g, string id, [Out] char[] b, int n, int f);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_Device_ID_List_SizeW")] static extern int CM_Get_Device_ID_List_Size(out int n, string filter, int f);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_Device_ID_ListW")] static extern int CM_Get_Device_ID_List(string filter, [Out] char[] b, int n, int f);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Locate_DevNodeW")] static extern int CM_Locate_DevNode(out uint node, string id, int f);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_DevNode_PropertyW")] static extern int CM_Get_DevNode_Property(uint node, ref PKEY k, out uint type, byte[] b, ref int n, int f);
}
