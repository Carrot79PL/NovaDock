using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NovaDock;

/// <summary>Glass and colours for Windows Terminal through a "fragment": a file of ours that the terminal reads next to its settings. The user's own settings are only read, never written, and always win.</summary>
static class TerminalLook
{
    static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    internal static string Folder = Path.Combine(Local, "Microsoft", "Windows Terminal", "Fragments", "NovaDock");

    public static void Sync(bool on)
    {
        try
        {
            var f = Path.Combine(Folder, "novadock.json"); if (!on) { if (File.Exists(f)) { File.Delete(f); Directory.Delete(Folder); } return; }
            var text = Text(Profiles()); if (File.Exists(f) && File.ReadAllText(f) == text) return; Directory.CreateDirectory(Folder); File.WriteAllText(f, text);
        }
        catch (Exception e) { System.Diagnostics.Debug.WriteLine(e); }
    }
    /// <summary>Windows PowerShell, cmd, PowerShell 7 and whatever else is on the user's list.</summary>
    static IEnumerable<string> Profiles()
    {
        var r = new SortedSet<string>(StringComparer.OrdinalIgnoreCase) { "{61c54bbd-c2c6-5271-96e7-009a87ff44bf}", "{0caa0dad-35be-5f56-a8ff-afceeeaa6101}", "{574e775e-4f2a-5b96-ac1e-a2962a402336}" };
        foreach (var p in new[] { @"Packages\Microsoft.WindowsTerminal_8wekyb3d8bbwe\LocalState", @"Packages\Microsoft.WindowsTerminalPreview_8wekyb3d8bbwe\LocalState", @"Microsoft\Windows Terminal" })
            try { var s = Path.Combine(Local, p, "settings.json"); if (File.Exists(s)) foreach (Match m in Regex.Matches(File.ReadAllText(s), "\"guid\"\\s*:\\s*\"(\\{[0-9a-fA-F-]{36}\\})\"")) r.Add(m.Groups[1].Value); } catch { }
        return r;
    }
    internal static string Text(IEnumerable<string> guids) => JsonSerializer.Serialize(new
    {
        profiles = guids.Select(g => new { updates = g, colorScheme = "NovaDock", useAcrylic = true, opacity = 62, padding = "16, 12, 16, 12", cursorShape = "bar" }),
        schemes = new[] { new { name = "NovaDock", background = "#17171B", foreground = "#F5F5F7", cursorColor = "#F5F5F7", selectionBackground = "#3F638B",
            black = "#3A3A3C", red = "#FF6961", green = "#30DB5B", yellow = "#FFD426", blue = "#409CFF", purple = "#DA8FFF", cyan = "#5DE6FF", white = "#D1D1D6",
            brightBlack = "#8E8E93", brightRed = "#FF8A84", brightGreen = "#5FE67F", brightYellow = "#FFE066", brightBlue = "#70B8FF", brightPurple = "#E5B0FF", brightCyan = "#8CEEFF", brightWhite = "#FFFFFF" } },
    }, new JsonSerializerOptions { WriteIndented = true });
}
