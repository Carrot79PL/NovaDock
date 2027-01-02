using System.Drawing;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Text;

namespace NovaDock;

/// <summary>
/// Which icon a window came from. The desktop, Nova Files and the dock are programs of their own: whoever is clicked leaves a note in shared memory (where, and what was opened), and the dock, which sees every new window,
/// lets it grow out of that icon and remembers it. When the window is closed, it is asked for the way back.
/// </summary>
static class WindowHome
{
    const int Size = 4096; static MemoryMappedFile map; static readonly object gate = new(); static readonly uint Question = SN.RegisterWindowMessage("NovaDock.WindowHome");
    /// <summary>Tests look at notes of their own.</summary>
    internal static string Suffix = "";
    static MemoryMappedViewAccessor View() { lock (gate) map ??= MemoryMappedFile.CreateOrOpen($"NovaDock.Click.{System.Diagnostics.Process.GetCurrentProcess().SessionId}{Suffix}", Size); return map.CreateViewAccessor(); } // stays open: shared memory ends with its last user

    // 0: the dock's window, 8: time of the click, 16..28: the icon, 32: the window of Nova Files the icon is in, 40: a folder?, 44: length, 48: what is opened
    /// <summary>An icon is about to open something.</summary>
    public static void Clicked(string path, Rectangle icon, IntPtr from)
    {
        try
        {
            bool dir = path == FileOps.ThisPC || path == FileOps.RecycleBin || Directory.Exists(path) || FileOps.FolderOf(path) != null; string what = dir ? "" : path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? FileOps.TargetOf(path) ?? "" : path; if (what.Length > 1900) what = "";
            using var v = View(); v.Write(8, 0L); v.Write(16, icon.X); v.Write(20, icon.Y); v.Write(24, icon.Width); v.Write(28, icon.Height); v.Write(32, (long)from); v.Write(40, dir ? 1 : 0); var b = Encoding.Unicode.GetBytes(what); v.Write(44, b.Length); v.WriteArray(48, b, 0, b.Length); v.Write(8, Environment.TickCount64);
        }
        catch { }
    }
    /// <summary>Something is opened from the dock or the Start menu: an older click does not count any more. tile: the icon of the dock, which the next window of a folder belongs to.</summary>
    public static void Forget(object tile = null) { clicked = tile; clickedAt = Environment.TickCount64; try { using var v = View(); v.Write(8, 0L); } catch { } }

    // ---------- in the dock ----------
    sealed record Home(Rectangle Icon, IntPtr From, Rectangle Then); static readonly Dictionary<IntPtr, Home> homes = new(); static long taken; static int takenBy;
    public static void Listen(IntPtr dock) { try { using var v = View(); v.Write(0, (long)dock); } catch { } }
    public static bool Asked(int msg) => msg == (int)Question;
    public static void Gone(IntPtr h) { homes.Remove(h); tiles.Remove(h); met.Remove(h); }

    static object clicked; static long clickedAt; static readonly Dictionary<IntPtr, object> tiles = new(); static readonly HashSet<IntPtr> met = new();
    /// <summary>A window that was there before the dock.</summary>
    public static void Old(IntPtr h) => met.Add(h);
    /// <summary>The icon of the dock a window of a folder was opened with. All folders are windows of one program, so the program alone would always lead to the icon of the files. Decided when the window is first asked about, which is when it opens.</summary>
    public static object Tile(IntPtr h)
    {
        if (!met.Add(h)) return tiles.GetValueOrDefault(h); if (clicked == null || Environment.TickCount64 - clickedAt > 5000) return null;
        try { using var v = View(); if (v.ReadInt64(8) != 0) return null; } catch { } var t = clicked; clicked = null; return tiles[h] = t; // a click on the desktop or in a folder came later
    }

    /// <summary>A new window: the icon it was opened from a moment ago; null when it came from elsewhere.</summary>
    public static Rectangle? Claim(IntPtr h, string program, bool files)
    {
        try
        {
            using var v = View(); long at = v.ReadInt64(8), age = Environment.TickCount64 - at; if (at == 0 || age < 0 || age > 30000) return null; SN.GetWindowThreadProcessId(h, out int pid); bool dir = v.ReadInt32(40) != 0;
            if (taken == at && (takenBy != pid || files || age > 12000)) return null; // one click, one program; it may show more than one window
            if (dir) { if (!files && !Path.GetFileName(program).Equals("explorer.exe", StringComparison.OrdinalIgnoreCase) || age > 5000) return null; }
            else
            {
                if (files) return null; int n = Math.Clamp(v.ReadInt32(44), 0, 3800); var b = new byte[n]; v.ReadArray(48, b, 0, n); bool same = string.Equals(Encoding.Unicode.GetString(b), program, StringComparison.OrdinalIgnoreCase);
                if (!same && age > 9000) return null; // a document or a shortcut to a starter: the next new window is taken for it
            }
            taken = at; takenBy = pid; var icon = new Rectangle(v.ReadInt32(16), v.ReadInt32(20), v.ReadInt32(24), v.ReadInt32(28)); var from = (IntPtr)v.ReadInt64(32); homes[h] = new(icon, from, Of(from)); return icon;
        }
        catch { return null; }
    }
    /// <summary>Where the icon is now. An icon in a window of Nova Files moves with that window; if it is closed or minimised, there is no way back to it.</summary>
    public static Rectangle? Find(IntPtr h)
    {
        if (!homes.TryGetValue(h, out var o)) return null; if (o.From == IntPtr.Zero) return o.Icon; if (!SN.IsWindow(o.From) || !SN.IsWindowVisible(o.From) || SN.IsIconic(o.From)) return null;
        var now = Of(o.From); if (now.Size != o.Then.Size) return null; var r = o.Icon; r.Offset(now.X - o.Then.X, now.Y - o.Then.Y); return r;
    }
    static Rectangle Of(IntPtr h) { if (h == IntPtr.Zero || !SN.GetWindowRect(h, out var r)) return Rectangle.Empty; return Rectangle.FromLTRB(r.L, r.T, r.R, r.B); }
    public static IntPtr Pack(Rectangle r) => (IntPtr)((long)(ushort)(short)r.X | (long)(ushort)(short)r.Y << 16 | (long)(ushort)Math.Clamp(r.Width, 1, 30000) << 32 | (long)(ushort)Math.Clamp(r.Height, 1, 30000) << 48);
    public static Rectangle Unpack(IntPtr p) { long v = (long)p; return new((short)(v & 0xFFFF), (short)(v >> 16 & 0xFFFF), (int)(v >> 32 & 0xFFFF), (int)(v >> 48 & 0xFFFF)); }

    // ---------- where a window is being closed ----------
    /// <summary>The way back of a window, and the dock, which stays in front of it. Empty: nobody knows.</summary>
    public static (Rectangle icon, IntPtr dock) Ask(IntPtr h)
    {
        try { IntPtr dock; using (var v = View()) dock = (IntPtr)v.ReadInt64(0); if (dock == IntPtr.Zero || !SN.IsWindow(dock)) return default; return SendMessageTimeout(dock, (int)Question, h, IntPtr.Zero, 2, 150, out var r) == IntPtr.Zero || r == IntPtr.Zero ? default : (Unpack(r), dock); } catch { return default; }
    }
    /// <summary>The program has finished with what it was told before: it answers.</summary>
    public static bool Answers(IntPtr h) => SendMessageTimeout(h, 0, IntPtr.Zero, IntPtr.Zero, 2, 40, out _) != IntPtr.Zero;
    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW")] static extern IntPtr SendMessageTimeout(IntPtr h, int m, IntPtr w, IntPtr l, int f, int ms, out IntPtr r);
}
