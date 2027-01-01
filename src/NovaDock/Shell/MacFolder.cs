using System.IO;

namespace NovaDock;

/// <summary>Which folders are well known (they carry a sign: a picture of the icon set) and which have an icon of their own.</summary>
static class MacFolder
{
    static readonly Dictionary<string, string> glyphs = Known();
    static Dictionary<string, string> Known()
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); void A(string p, string g) { if (!string.IsNullOrEmpty(p)) d[p.TrimEnd('\\')] = g; } string F(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
        A(F(Environment.SpecialFolder.DesktopDirectory), "user-desktop"); A(SN.Downloads, "folder-download"); A(F(Environment.SpecialFolder.MyDocuments), "folder-documents"); A(F(Environment.SpecialFolder.MyPictures), "folder-images"); A(F(Environment.SpecialFolder.MyMusic), "folder-music"); A(F(Environment.SpecialFolder.MyVideos), "folder-videos");
        A(F(Environment.SpecialFolder.UserProfile), "user-home"); A(F(Environment.SpecialFolder.Windows), "folder-root"); A(F(Environment.SpecialFolder.ProgramFiles), "folder-code"); A(F(Environment.SpecialFolder.ProgramFilesX86), "folder-code"); A(Path.GetDirectoryName(F(Environment.SpecialFolder.UserProfile)), "folder-public");
        return d;
    }
    public static string Symbol(string path) => glyphs.GetValueOrDefault(path = path.TrimEnd('\\')) ?? Path.GetFileName(path).ToLowerInvariant() switch { "gry" or "games" or "steam" or "steamapps" or "epic games" or "saved games" => "folder-games", "onedrive" or "dropbox" or "google drive" => "folder-cloud", "src" or "source" or "repos" or "github" => "folder-code", _ => null };

    /// <summary>A folder somebody gave its own icon keeps it.</summary>
    public static bool Custom(FileSystemInfo i)
    {
        if ((i.Attributes & (FileAttributes.ReadOnly | FileAttributes.System)) == 0 || glyphs.ContainsKey(i.FullName) || FolderColor.Get(i.FullName) != null) return false; // a colour chosen here wins over the icon
        try { var f = Path.Combine(i.FullName, "desktop.ini"); return File.Exists(f) && File.ReadLines(f).Take(40).Any(l => l.StartsWith("IconResource", StringComparison.OrdinalIgnoreCase) || l.StartsWith("IconFile", StringComparison.OrdinalIgnoreCase)); } catch { return false; }
    }

}
