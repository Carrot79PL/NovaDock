using System.IO;
using System.Text.Json;

namespace NovaDock;

/// <summary>Settings of everything beyond the dock: island, desktop, Nova Files, translucent Explorer. Kept apart from the dock's
/// settings.json on purpose: an older NovaDock must still be able to read its own file, and vice versa.</summary>
public class ShellConfig
{
    // all off by default: each one visibly changes how Windows looks, so the user switches it on
    public bool Island { get; set; }
    public bool Desktop { get; set; }
    public bool ExplorerGlass { get; set; }
    public bool Frames { get; set; }                // macOS title bars and buttons on the windows of all programs
    public bool Motion { get; set; } = true;        // windows open from the dock, flow into it and fade away
    public bool GlassApps { get; set; }             // ordinary windows of programs let the blurred background through
    public double GlassAppsOpacity { get; set; } = 86;
    public bool TerminalLook { get; set; }          // glass and colours for Windows Terminal
    public bool Curtain { get; set; } = true;       // black screen with the logo after logging on, until everything of ours is ready
    public bool MenuBar { get; set; }               // bar at the top: program, tray, network, sound, clock
    public bool BarTray { get; set; } = true;
    public List<string> BarHidden { get; set; } = new(); // programs whose tray icon stays behind the arrow
    public bool HideTaskbar { get; set; }           // the taskbar of Windows is off while NovaDock runs
    public int Look { get; set; }                   // which generation of the whole look these settings know
    public bool FilesDefault { get; set; }          // dock and desktop open folders in Nova Files

    public string VideoWall { get; set; } = "";     // a film as the wallpaper, behind our desktop
    public bool Plexus { get; set; }                // the animated net of points as the wallpaper, drawn by the graphics card
    public double PlexusSpeed { get; set; } = 100;  // %
    /// <summary>Nova Files chose a picture or a film instead: only then may it touch the switch, its own copy of the settings may be old.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool PlexusOff;
    public string Monitor { get; set; } = "";       // "" = primary
    // island
    public double IslandScale { get; set; } = 1;
    public double IslandTop { get; set; } = 8;
    public bool IslandMusic { get; set; } = true;
    public bool IslandVolume { get; set; } = true;
    public bool IslandDownloads { get; set; } = true;
    public bool IslandToasts { get; set; } = true;  // notifications of Windows
    public bool IslandBattery { get; set; } = true; // a device connects, charges or runs low
    // desktop
    public double DeskIcon { get; set; } = 64;
    public bool DeskWave { get; set; }
    public bool DeskEntrance { get; set; } = true;  // before 1.3.7: false is now IconsIn = "None"
    public string IconsIn { get; set; } = "Rise";   // how the icons of desktop and dock appear at the start (IconMove.In, "Random" or "None")
    public string IconsOut { get; set; } = "Rise";  // and how they go away when NovaDock or the computer is turned off (IconMove.Out)
    public bool DeskStacks { get; set; }
    // files
    public string FilesGlass { get; set; } = "Clear"; // Clear (own glass), Frosted (acrylic) or Mica
    public double FilesTint { get; set; } = 16;         // % of colour over the glass
    public int Glass { get; set; }                  // which generation of the glass these settings know
    public Dictionary<string, string> FilesViews { get; set; } = new(); // see FolderView: places that cannot keep their view themselves
    public double FilesIcon { get; set; } = 84; // this, FilesPhoto and FilesList: folders nobody has set yet
    public double FilesPhoto { get; set; } = 168;   // size in folders of pictures
    public bool FilesSlider { get; set; }           // no longer used: every folder has the size slider
    public bool FilesHidden { get; set; }           // show hidden files
    public bool FilesList { get; set; }
    public bool FilesInfo { get; set; }             // details panel on the right
    public bool FilesMacFolders { get; set; } = true; // animated icons for folders, archives and documents, in Nova Files and on the desktop
    /// <summary>Nova Files instead of Windows Explorer everywhere: Win+E, folders opened by any program.</summary>
    public bool FilesReplace { get; set; }
    // windows' own explorer
    public double ExplorerOpacity { get; set; } = 88;

    [System.Text.Json.Serialization.JsonIgnore] public bool OwnFiles => FilesDefault || FilesReplace; // folders clicked in the dock and on the desktop
    public bool NeedsShell => Island || Desktop || ExplorerGlass || FilesReplace || Frames || MenuBar || HideTaskbar || Plexus;

    static readonly JsonSerializerOptions Opt = new() { WriteIndented = true };
    public static string DefaultDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NovaDock");
    public static string FileIn(string dir) => Path.Combine(dir, "shell.json");

    public static ShellConfig Load(string dir)
    {
        for (int i = 0; i < 3; i++)
        {
            try
            {
                var f = FileIn(dir);
                if (!File.Exists(f)) break;
                var c = JsonSerializer.Deserialize<ShellConfig>(File.ReadAllText(f)) ?? new();
                if (c.Glass < 2) { if (c.FilesGlass == "Frosted") { c.FilesGlass = "Clear"; c.FilesTint = 16; } c.Glass = 2; } // the clear glass came with 1.2.1
                if (!c.DeskEntrance) { c.IconsIn = "None"; c.DeskEntrance = true; }
                if (c.Look < 1) { if (c.Desktop && c.Frames) c.MenuBar = c.HideTaskbar = true; c.Look = 1; } // 1.3: whoever has the macOS desktop and windows gets the bar too
                if (c.Look < 2) { if (c.Frames) c.GlassApps = c.TerminalLook = true; c.Look = 2; } // 1.3.4: the glass belongs to the same look
                return c;
            }
            catch (IOException) { Thread.Sleep(40); }    // the other process is just swapping the file
            catch (JsonException) { break; }
        }
        return new() { Glass = 2, Look = 2 };
    }

    /// <summary>Nova Files is another process: it writes only what it owns, over what the others saved meanwhile.</summary>
    public void SaveFiles(string dir) { var c = Load(dir); lock (FilesViews) c.FilesViews = new(FilesViews); c.FilesIcon = FilesIcon; c.FilesPhoto = FilesPhoto; c.FilesSlider = FilesSlider; c.FilesHidden = FilesHidden; c.FilesList = FilesList; c.FilesInfo = FilesInfo; c.VideoWall = VideoWall; if (PlexusOff) c.Plexus = Plexus = PlexusOff = false; c.Save(dir); }
    public void Save(string dir)
    {
        Directory.CreateDirectory(dir);
        ConfigStore.WriteAtomic(FileIn(dir), JsonSerializer.Serialize(this, Opt));
    }
}

/// <summary>Damped spring; the one motion model of island and desktop, so they feel like one material.</summary>
public struct Spring
{
    public double X, V, Target;
    public Spring(double x) { X = Target = x; V = 0; }
    public void Jump(double x) { X = Target = x; V = 0; }

    /// <summary>Returns true while still moving. Fixed 4 ms sub-steps keep it stable at any frame rate.</summary>
    public bool Step(double dt, double k = 260, double c = 24, double eps = 0.02)
    {
        if (Math.Abs(Target - X) < eps && Math.Abs(V) < eps * 20) { X = Target; V = 0; return false; }
        int n = Math.Max(1, (int)Math.Ceiling(dt / 0.004));
        double h = dt / n;
        for (int i = 0; i < n; i++) { V += (k * (Target - X) - c * V) * h; X += V * h; }
        return true;
    }
}
