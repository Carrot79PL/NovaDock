using System.IO;
using System.Text;
using System.Text.Json;

namespace NovaDock;

public class DockItem
{
    public string Label { get; set; } = "";
    public string Path { get; set; } = "";
    public string Args { get; set; } = "";
    public string IconPath { get; set; } = "";
    public bool RunAsAdmin { get; set; }
    public bool FolderAsStack { get; set; } = false; // folders open in Explorer; the stack popup is opt-in from the menu
    // stage 4: widgets (Clock, Calendar, Cpu, Ram, Weather); empty = normal shortcut
    public string Widget { get; set; } = "";   // also "Separator" (divider line) and "Spacer" (empty gap)
    public double Gap { get; set; } = 0.6;     // spacer width in icon sizes
    public string City { get; set; } = "";
    public double Lat { get; set; }
    public double Lon { get; set; }
}

public class DockConfig
{
    public int Version { get; set; } = 1;
    public double IconSize { get; set; } = 54;
    public double ZoomSize { get; set; } = 110;
    public double ZoomRange { get; set; } = 2.6;   // in icons
    public double Spacing { get; set; } = 8;
    public double Padding { get; set; } = 9;
    public double BottomMargin { get; set; } = 6;
    public double CornerRadius { get; set; } = 16;
    public string BackgroundColor { get; set; } = "#9A1C1F26";
    public string BorderColor { get; set; } = "#40FFFFFF";
    public string FontFamily { get; set; } = AppleFont.Name;
    public double FontSize { get; set; } = 13;
    public string LabelColor { get; set; } = "#FFFFFFFF";
    public string LabelBackground { get; set; } = "#E01C1F26";
    // stage 2
    public string Edge { get; set; } = "Bottom";        // Bottom, Top, Left, Right
    public string Monitor { get; set; } = "";           // device name, "" = primary
    public string Alignment { get; set; } = "Center";   // Start, Center, End
    public double AlongOffset { get; set; } = 0;
    public bool AlwaysOnTop { get; set; } = true;
    public string BackgroundStyle { get; set; } = "Solid"; // Solid, Gradient, Image, None
    public string BackgroundColor2 { get; set; } = "#C02A3550";
    public string BackgroundImage { get; set; } = "";
    public double BorderThickness { get; set; } = 1;
    public bool BoldLabels { get; set; } = true;
    public string LabelMode { get; set; } = "Hover";    // Hover, Never
    public bool ShowRunning { get; set; } = true;
    public bool BounceOnLaunch { get; set; } = true;
    public double AnimSpeed { get; set; } = 1;
    public string Theme { get; set; } = "";
    // stage 3
    public string AutoHide { get; set; } = "Off";       // Off, Always, Smart
    public double HideDelayMs { get; set; } = 2000;
    public bool ReserveEdge { get; set; } = false;
    public bool WindowPreviews { get; set; } = true;
    public string ClickRunning { get; set; } = "Activate"; // Activate, Launch
    public bool ShowOpen { get; set; } = true;            // open programs without an icon of their own
    public bool StartGiven { get; set; }                  // the Start icon was put in once
    public int Gen { get; set; }                          // which generation of defaults these settings know
    // stage 4
    public string Name { get; set; } = "";
    public bool LabelBorder { get; set; } = true; // thin outline around the label pill
    public bool Locked { get; set; }   // blocks adding, moving and removing items
    public bool GameMode { get; set; } = true;
    public string HotkeyMods { get; set; } = "CtrlAlt";   // CtrlAlt, WinAlt, CtrlShift, AltShift, Off
    // liquid glass (BackgroundStyle = "Glass")
    public bool GlassBlur { get; set; } = true;          // blur what is behind the dock
    public bool GlassFrosted { get; set; } = false;      // frosted (milky) instead of clear blur

    public List<DockItem> Items { get; set; } = new();

    // what a theme carries: appearance only, never items or placement
    static readonly HashSet<string> NotTheme = new() { nameof(ShowOpen), nameof(StartGiven), nameof(Gen), nameof(Items), nameof(Version), nameof(Edge), nameof(Monitor), nameof(Alignment), nameof(AlongOffset), nameof(AlwaysOnTop), nameof(Theme), nameof(AutoHide), nameof(HideDelayMs), nameof(ReserveEdge), nameof(WindowPreviews), nameof(ClickRunning), nameof(Name), nameof(GameMode), nameof(HotkeyMods), nameof(Locked) };
    public static IEnumerable<System.Reflection.PropertyInfo> ThemeProps() =>
        typeof(DockConfig).GetProperties().Where(p => p.CanWrite && !NotTheme.Contains(p.Name));
    public void ApplyTheme(DockConfig t) { foreach (var p in ThemeProps()) p.SetValue(this, p.GetValue(t)); }
    public DockConfig Clone() => JsonSerializer.Deserialize<DockConfig>(JsonSerializer.Serialize(this));

    public static Dictionary<string, DockConfig> BuiltInThemes()
    {
        var d = new Dictionary<string, DockConfig>();
        d["Liquid Glass – jasny (domyślny)"] = LiquidGlass(false);
        d["Liquid Glass – ciemny"] = LiquidGlass(true);
        d["Grafit"] = new DockConfig();
        d["Jasny"] = new DockConfig { BackgroundColor = "#C8F4F5F8", BorderColor = "#30000000", LabelColor = "#FF1C1F26", LabelBackground = "#F0FFFFFF" };
        d["Szkło"] = new DockConfig { BackgroundColor = "#33FFFFFF", BorderColor = "#66FFFFFF", CornerRadius = 22, Padding = 11 };
        d["Ocean"] = new DockConfig { BackgroundStyle = "Gradient", BackgroundColor = "#C0103A5C", BackgroundColor2 = "#C01E7A8C", BorderColor = "#5560D0FF", LabelBackground = "#E0103A5C" };
        d["Zachód słońca"] = new DockConfig { BackgroundStyle = "Gradient", BackgroundColor = "#C07A2E5A", BackgroundColor2 = "#C0E0743A", BorderColor = "#55FFC090", LabelBackground = "#E07A2E5A" };
        d["Minimal (bez tła)"] = new DockConfig { BackgroundStyle = "None", BorderThickness = 0, Spacing = 12 };
        d["Duże ikony"] = new DockConfig { IconSize = 72, ZoomSize = 140, Spacing = 10, Padding = 10, CornerRadius = 20 };
        return d;
    }

    /// <summary>Glass bar in the spirit of macOS "Liquid Glass": clear blur, light rim, soft sheen, pill labels.</summary>
    public static DockConfig LiquidGlass(bool dark) => new()
    {
        BackgroundStyle = "Glass", GlassBlur = true, GlassFrosted = false,
        BackgroundColor = dark ? "#66161618" : "#30FFFFFF",
        BorderColor = dark ? "#59FFFFFF" : "#B3FFFFFF", BorderThickness = 1,
        IconSize = 56, ZoomSize = 100, ZoomRange = 2.4, Spacing = 7, Padding = 8, CornerRadius = 26, BottomMargin = 8,
        FontFamily = AppleFont.Name, FontSize = 13, BoldLabels = true,
        LabelColor = dark ? "#FFF5F5F7" : "#FF1D1D1F",
        LabelBackground = dark ? "#D92C2C2E" : "#E6F2F2F5",
        AnimSpeed = 1.1,
    };

    public static DockConfig CreateDefault()
    {
        var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var sys = Environment.GetFolderPath(Environment.SpecialFolder.System);
        var c = LiquidGlass(false);
        c.Items = new List<DockItem>
        {
            new DockItem { Label = "Eksplorator plików", Path = System.IO.Path.Combine(win, "explorer.exe") },
            new DockItem { Label = "Notatnik", Path = System.IO.Path.Combine(sys, "notepad.exe") },
            new DockItem { Label = "Panel sterowania", Path = System.IO.Path.Combine(sys, "control.exe") },
            new DockItem { Label = "Kosz", Path = "::{645FF040-5081-101B-9F08-00AA002F954E}" },
        };
        return c;
    }

    static DockConfig CreateDefaultOld()
    {
        var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var sys = Environment.GetFolderPath(Environment.SpecialFolder.System);
        return new DockConfig
        {
            Items =
            {
                new DockItem { Label = "Eksplorator plików", Path = System.IO.Path.Combine(win, "explorer.exe") },
                new DockItem { Label = "Notatnik", Path = System.IO.Path.Combine(sys, "notepad.exe") },
                new DockItem { Label = "Panel sterowania", Path = System.IO.Path.Combine(sys, "control.exe") },
                new DockItem { Label = "Kosz", Path = "::{645FF040-5081-101B-9F08-00AA002F954E}" },
            }
        };
    }
}

/// <summary>
/// Settings that cannot be lost: atomic replace on every save, rotating backups,
/// automatic fallback to the newest readable backup.
/// </summary>
public class ConfigStore
{
    public readonly string Dir, MainPath, BackupDir, BaseName;
    public string LastLoadMessage;
    const int KeepBackups = 30;
    static readonly JsonSerializerOptions Opt = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };
    readonly object _lock = new();

    public ConfigStore(string dir = null, string baseName = "settings")
    {
        Dir = dir ?? System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NovaDock");
        BaseName = baseName;
        MainPath = System.IO.Path.Combine(Dir, baseName + ".json");
        BackupDir = System.IO.Path.Combine(Dir, "backups");
        Directory.CreateDirectory(BackupDir);
    }

    public DockConfig Load()
    {
        if (TryRead(MainPath, out var c)) return c;
        bool existed = File.Exists(MainPath);
        if (existed)
        {
            try { File.Copy(MainPath, System.IO.Path.Combine(Dir, $"{BaseName}.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}.json"), true); } catch { }
        }
        foreach (var b in Backups())
        {
            if (TryRead(b, out c))
            {
                LastLoadMessage = $"Plik ustawień był uszkodzony lub go brakowało.\nPrzywrócono automatycznie kopię z {File.GetLastWriteTime(b):dd.MM.yyyy HH:mm:ss}.";
                Save(c);
                return c;
            }
        }
        c = DockConfig.CreateDefault();
        if (existed) LastLoadMessage = "Plik ustawień był uszkodzony i nie znaleziono żadnej kopii. Wczytano ustawienia domyślne (uszkodzony plik zachowano w folderze ustawień).";
        Save(c, mirror: false); // defaults must never replace a good extra copy
        return c;
    }

    public static bool TryRead(string p, out DockConfig c)
    {
        c = null;
        try
        {
            if (!File.Exists(p)) return false;
            c = JsonSerializer.Deserialize<DockConfig>(File.ReadAllText(p), Opt);
            if (c != null && c.Gen < 3) { if (c.HideDelayMs < 2000) c.HideDelayMs = 2000; if (c.FontFamily?.StartsWith("Segoe UI") == true) c.FontFamily = AppleFont.Name; c.Gen = 3; } // 1.3
            return c?.Items != null && c.IconSize > 0;
        }
        catch { c = null; return false; }
    }

    public IEnumerable<string> Backups() =>
        Directory.Exists(BackupDir)
            ? Directory.GetFiles(BackupDir, BaseName + "-2*.json").OrderByDescending(f => f)
            : Enumerable.Empty<string>();

    public void Save(DockConfig c, bool mirror = true)
    {
        lock (_lock)
        {
            var json = JsonSerializer.Serialize(c, Opt);
            if (JsonSerializer.Deserialize<DockConfig>(json, Opt)?.Items == null) return; // never write garbage
            WriteAtomic(MainPath, json);
            var last = Backups().FirstOrDefault();
            if (last == null || File.ReadAllText(last) != json)
            {
                WriteAtomic(System.IO.Path.Combine(BackupDir, $"{BaseName}-{DateTime.Now:yyyyMMdd-HHmmss-fff}.json"), json);
                foreach (var old in Backups().Skip(KeepBackups)) { try { File.Delete(old); } catch { } }
            }
        }
        if (mirror) ExtraBackup.Request();
    }

    public string ThemeDir => System.IO.Path.Combine(Dir, "themes");

    public Dictionary<string, DockConfig> UserThemes()
    {
        var d = new Dictionary<string, DockConfig>();
        if (!Directory.Exists(ThemeDir)) return d;
        foreach (var f in Directory.GetFiles(ThemeDir, "*.json").OrderBy(x => x))
            if (TryRead(f, out var c)) d[System.IO.Path.GetFileNameWithoutExtension(f)] = c;
        return d;
    }

    public void SaveTheme(string name, DockConfig c)
    {
        Directory.CreateDirectory(ThemeDir);
        foreach (var ch in System.IO.Path.GetInvalidFileNameChars()) name = name.Replace(ch, '_');
        var t = c.Clone(); t.Items = new();
        WriteAtomic(System.IO.Path.Combine(ThemeDir, name + ".json"), JsonSerializer.Serialize(t, Opt));
    }

    public void DeleteTheme(string name)
    {
        try { File.Delete(System.IO.Path.Combine(ThemeDir, name + ".json")); } catch { }
    }

    public static void Export(DockConfig c, string path) => WriteAtomic(path, JsonSerializer.Serialize(c, Opt));

    internal static void WriteAtomic(string path, string text)
    {
        var tmp = path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            fs.Write(Encoding.UTF8.GetBytes(text));
            fs.Flush(true); // force to disk before swapping
        }
        if (File.Exists(path)) File.Replace(tmp, path, null, true);
        else File.Move(tmp, path);
    }
}
