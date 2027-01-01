using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace NovaDock;

/// <summary>Inter (SIL OFL 1.1): the free typeface closest to San Francisco, which Apple licenses for its own systems only. Comes with the program, nothing is installed for that.</summary>
static class AppleFont
{
    public static string Dir => Path.Combine(AppContext.BaseDirectory, "fonts"); public const string Name = "Inter";
    public static readonly FontFamily Ui = Make();
    static FontFamily Make() { try { if (File.Exists(Path.Combine(Dir, "Inter-Regular.ttf"))) return new FontFamily(new Uri(Dir + "\\"), "./#Inter, Segoe UI"); } catch { } return new FontFamily("Segoe UI Variable Text, Segoe UI"); }
    public static FontFamily Of(string name) => string.IsNullOrWhiteSpace(name) || name == Name ? Ui : new FontFamily(name);
    /// <summary>Tooltips, menus and dialogs made by WPF.</summary>
    public static void Use(Application a) { foreach (var k in new[] { SystemFonts.StatusFontFamilyKey, SystemFonts.MessageFontFamilyKey, SystemFonts.MenuFontFamilyKey, SystemFonts.CaptionFontFamilyKey, SystemFonts.SmallCaptionFontFamilyKey }) a.Resources[k] = Ui; }

    static System.Drawing.Text.PrivateFontCollection gdi; static readonly object key = new();
    public static System.Drawing.Font Gdi(float px)
    {
        lock (key) { if (gdi == null) { var c = new System.Drawing.Text.PrivateFontCollection(); try { c.AddFontFile(Path.Combine(Dir, "Inter-SemiBold.ttf")); } catch { } gdi = c; } return gdi.Families.Length > 0 ? new System.Drawing.Font(gdi.Families[0], px, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Pixel) : new System.Drawing.Font("Segoe UI Semibold", px, System.Drawing.GraphicsUnit.Pixel); }
    }
}

/// <summary>
/// The same typeface in all programs: copies of Inter that answer to the name "Segoe UI" take the place of Microsoft's in the list of fonts. Microsoft's files are not touched,
/// what the list said before is kept and put back. Needs the administrator's consent and a restart of Windows.
/// </summary>
static class SystemFont
{
    const string List = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Fonts"; static string Kept => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "NovaDock", "fonts-before.json");
    static readonly (string value, string src, string file, string family, string sub, string typo)[] Map =
    {
        ("Segoe UI (TrueType)", "Inter-Regular.ttf", "NovaInter-Regular.ttf", "Segoe UI", "Regular", null), ("Segoe UI Bold (TrueType)", "Inter-Bold.ttf", "NovaInter-Bold.ttf", "Segoe UI", "Bold", null),
        ("Segoe UI Italic (TrueType)", "Inter-Italic.ttf", "NovaInter-Italic.ttf", "Segoe UI", "Italic", null), ("Segoe UI Bold Italic (TrueType)", "Inter-BoldItalic.ttf", "NovaInter-BoldItalic.ttf", "Segoe UI", "Bold Italic", null),
        ("Segoe UI Semibold (TrueType)", "Inter-SemiBold.ttf", "NovaInter-SemiBold.ttf", "Segoe UI Semibold", "Regular", "Semibold"), ("Segoe UI Light (TrueType)", "Inter-Light.ttf", "NovaInter-Light.ttf", "Segoe UI Light", "Regular", "Light"),
    };
    public static bool On => File.Exists(Kept);
    /// <summary>Asks Windows for consent and does it there. False: refused or failed.</summary>
    public static bool Ask(bool on) { try { using var p = Process.Start(new ProcessStartInfo(Environment.ProcessPath, "--system-font " + (on ? "on" : "off")) { UseShellExecute = true, Verb = "runas" }); p.WaitForExit(30000); return p.HasExited && p.ExitCode == 0; } catch { return false; } }

    public static int Run(bool on)
    {
        try
        {
            var fonts = Environment.GetFolderPath(Environment.SpecialFolder.Fonts); using var k = Registry.LocalMachine.OpenSubKey(List, true);
            if (on)
            {
                var made = Map.Select(m => (m, b: Renamed(File.ReadAllBytes(Path.Combine(AppleFont.Dir, m.src)), m.family, m.sub, m.typo))).ToList(); // everything is ready before anything changes
                if (!On) { Directory.CreateDirectory(Path.GetDirectoryName(Kept)); File.WriteAllText(Kept, JsonSerializer.Serialize(Map.ToDictionary(m => m.value, m => k.GetValue(m.value) as string))); }
                foreach (var (m, b) in made) { var f = Path.Combine(fonts, m.file); if (!File.Exists(f)) File.WriteAllBytes(f, b); } foreach (var m in Map) k.SetValue(m.value, m.file);
            }
            else if (On)
            {
                foreach (var (v, f) in JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Kept))) if (f != null) k.SetValue(v, f); File.Delete(Kept); foreach (var m in Map) try { File.Delete(Path.Combine(fonts, m.file)); } catch { } // in use until the restart
            }
            return 0;
        }
        catch { return 1; }
    }

    /// <summary>The font with another name inside (table "name" of the OpenType format); the drawings stay untouched.</summary>
    public static byte[] Renamed(byte[] d, string family, string sub, string typo)
    {
        int U16(int o) => d[o] << 8 | d[o + 1]; uint U32(int o) => (uint)(d[o] << 24 | d[o + 1] << 16 | d[o + 2] << 8 | d[o + 3]); int n = U16(4); var t = new List<(string tag, byte[] b)>();
        for (int i = 0; i < n; i++) { int r = 12 + i * 16; var tag = Encoding.ASCII.GetString(d, r, 4); t.Add((tag, d[(int)U32(r + 8)..(int)(U32(r + 8) + U32(r + 12))])); }
        var full = typo != null ? family : sub == "Regular" ? family : family + " " + sub; var names = new SortedDictionary<int, string> { [0] = "Copyright (c) 2016 The Inter Project Authors (https://github.com/rsms/inter)", [1] = family, [2] = sub, [3] = "NovaDock:" + full, [4] = full, [5] = "Version 4.100", [6] = full.Replace(" ", "") + (full == family && typo == null ? "-Regular" : ""), [13] = "SIL Open Font License, Version 1.1", [14] = "https://openfontlicense.org" }; if (typo != null) { names[16] = "Segoe UI"; names[17] = typo; }
        var ms = new MemoryStream(); void W16(Stream s, int v) { s.WriteByte((byte)(v >> 8)); s.WriteByte((byte)v); } void W32(Stream s, uint v) { W16(s, (int)(v >> 16)); W16(s, (int)(v & 0xFFFF)); }
        W16(ms, 0); W16(ms, names.Count); W16(ms, 6 + 12 * names.Count); int off = 0; foreach (var (id, s) in names) { int l = s.Length * 2; W16(ms, 3); W16(ms, 1); W16(ms, 0x409); W16(ms, id); W16(ms, l); W16(ms, off); off += l; } foreach (var s in names.Values) ms.Write(Encoding.BigEndianUnicode.GetBytes(s));
        t = t.Where(x => x.tag != "DSIG").Select(x => x.tag == "name" ? (x.tag, ms.ToArray()) : x).ToList(); foreach (var x in t) if (x.tag == "head") x.b[8] = x.b[9] = x.b[10] = x.b[11] = 0;
        uint Sum(byte[] b) { uint s = 0; for (int i = 0; i < b.Length; i += 4) { uint v = 0; for (int j = 0; j < 4; j++) v = v << 8 | (i + j < b.Length ? b[i + j] : (uint)0); s += v; } return s; }
        var o = new MemoryStream(); int c = t.Count, e = (int)Math.Log2(c), sr = (1 << e) * 16; o.Write(d, 0, 4); W16(o, c); W16(o, sr); W16(o, e); W16(o, c * 16 - sr); uint at = (uint)(12 + 16 * c); foreach (var (tag, b) in t) { o.Write(Encoding.ASCII.GetBytes(tag)); W32(o, Sum(b)); W32(o, at); W32(o, (uint)b.Length); at += (uint)((b.Length + 3) & ~3); }
        int head = 0; foreach (var (tag, b) in t) { if (tag == "head") head = (int)o.Position; o.Write(b); while (o.Position % 4 != 0) o.WriteByte(0); } var r_ = o.ToArray(); uint adj = 0xB1B0AFBA - Sum(r_); for (int i = 0; i < 4; i++) r_[head + 8 + i] = (byte)(adj >> (24 - 8 * i)); return r_;
    }
}
