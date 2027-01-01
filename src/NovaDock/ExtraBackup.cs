using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace NovaDock;

/// <summary>
/// Second copy of everything the user would miss (all docks, site icons, own themes) outside the settings folder:
/// in OneDrive and / or in a folder on another disk. Off until the user turns it on.
/// The choice lives in its own file, so importing or restoring a dock cannot switch the copy off.
/// Layout of a copy: settings.json, dockN.json, icons\, themes\ and historia\ (one file per day with changes).
/// </summary>
static class ExtraBackup
{
    class Target { public bool OneDrive { get; set; } public string Folder { get; set; } = ""; }

    const int KeepDays = 30;
    static readonly object gate = new();
    static string dir;                       // the settings folder being protected
    static Target target = new();
    static int pending;
    static Task worker = Task.CompletedTask;

    /// <summary>Result of the last run, for the settings page.</summary>
    public static string Status { get; private set; } = "";
    public static bool LastOk { get; private set; } = true;
    public static event Action Changed;

    public static bool UseOneDrive => target.OneDrive;
    public static string Folder => target.Folder ?? "";
    static string TargetFile => Path.Combine(dir, "extra-backup.json");

    // ---------- where ----------
    public static string OneDriveRoot()
    {
        var p = Environment.GetEnvironmentVariable("OneDriveConsumer") ?? Environment.GetEnvironmentVariable("OneDrive");
        if (string.IsNullOrEmpty(p))
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\OneDrive");
            p = k?.GetValue("UserFolder") as string;
        }
        return !string.IsNullOrEmpty(p) && Directory.Exists(p) ? p : null;
    }
    public static bool OneDriveRunning() { var a = Process.GetProcessesByName("OneDrive"); foreach (var p in a) p.Dispose(); return a.Length > 0; }
    static string OneDriveCopy() => OneDriveRoot() is string r ? Path.Combine(r, "NovaDock") : null;

    /// <summary>Folders of the copies that are switched on.</summary>
    public static List<string> Places()
    {
        var l = new List<string>();
        if (!string.IsNullOrEmpty(target.Folder)) l.Add(target.Folder);
        if (target.OneDrive && OneDriveCopy() is string o) l.Add(o);
        return l;
    }

    public static bool SameDisk(string p) =>
        string.Equals(Path.GetPathRoot(Path.GetFullPath(p)), Path.GetPathRoot(Path.GetFullPath(dir)), StringComparison.OrdinalIgnoreCase);

    // ---------- setup ----------
    public static void Init(string settingsDir)
    {
        dir = settingsDir;
        try { if (File.Exists(TargetFile)) target = JsonSerializer.Deserialize<Target>(File.ReadAllText(TargetFile)) ?? new(); }
        catch { target = new(); }
    }

    static void SaveTarget() => Put(TargetFile, JsonSerializer.Serialize(target));

    public static void SetOneDrive(bool on) { target.OneDrive = on; SaveTarget(); Request(); }

    /// <summary>Returns an error text or null. The copy always gets its own "NovaDock" subfolder.</summary>
    public static string SetFolder(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) { target.Folder = ""; SaveTarget(); Request(); return null; }
        path = Path.GetFullPath(path);
        if (!Path.GetFileName(path.TrimEnd('\\')).Contains("NovaDock", StringComparison.OrdinalIgnoreCase)) path = Path.Combine(path, "NovaDock");
        var me = Path.GetFullPath(dir).TrimEnd('\\') + "\\";
        if ((path.TrimEnd('\\') + "\\").StartsWith(me, StringComparison.OrdinalIgnoreCase)) return "Ten folder leży w folderze ustawień NovaDock. Wybierz inne miejsce.";
        target.Folder = path; SaveTarget(); Request();
        return null;
    }

    // ---------- copying ----------
    /// <summary>Ask for a copy soon; calls while one is running are merged. Never blocks the dock.</summary>
    public static void Request()
    {
        if (dir == null) return;
        if (Interlocked.Exchange(ref pending, 1) == 1) return;
        worker = Task.Run(async () => { await Task.Delay(400); Interlocked.Exchange(ref pending, 0); RunNow(); });
    }

    /// <summary>Give a copy that is under way a moment to finish before the program ends.</summary>
    public static void Flush() { try { worker.Wait(4000); } catch { } }

    public static bool RunNow()
    {
        lock (gate)
        {
            var places = Places();
            var bad = new List<string>();
            foreach (var p in places)
                try { Mirror(p); } catch (Exception e) { bad.Add($"{p}: {e.Message}"); }
            if (target.OneDrive && OneDriveCopy() == null) bad.Add("OneDrive: nie znaleziono folderu OneDrive");
            LastOk = bad.Count == 0;
            Status = bad.Count > 0 ? "Nie udało się zapisać kopii: " + string.Join("; ", bad)
                : places.Count > 0 ? $"Kopia aktualna, sprawdzono {DateTime.Now:dd.MM.yyyy HH:mm:ss}." : "";
        }
        try { Changed?.Invoke(); } catch { }
        return LastOk;
    }

    static bool IsDockFile(string f) => Regex.IsMatch(Path.GetFileName(f), @"^(settings|dock\d+)\.json$", RegexOptions.IgnoreCase);

    static void Mirror(string dest)
    {
        if (!Directory.Exists(Path.GetPathRoot(dest))) throw new IOException("dysk jest niedostępny");
        var hist = Path.Combine(dest, "historia");
        Directory.CreateDirectory(hist);
        var mine = Directory.GetFiles(dir, "*.json").Where(IsDockFile).ToList();
        foreach (var f in mine)
        {
            if (!ConfigStore.TryRead(f, out _)) continue; // a damaged file must not replace a good copy
            var json = File.ReadAllText(f);
            var name = Path.GetFileNameWithoutExtension(f);
            PutIfChanged(Path.Combine(dest, name + ".json"), json);
            var days = History(hist, name);
            if (days.Count == 0 || File.ReadAllText(days[0]) != json) Put(Path.Combine(hist, $"{name}-{DateTime.Now:yyyy-MM-dd}.json"), json);
            foreach (var old in History(hist, name).Skip(KeepDays)) File.Delete(old);
        }
        // a dock the user removed: keep it in the history, so a restore does not bring it back
        if (mine.Count > 0)
            foreach (var f in Directory.GetFiles(dest, "dock*.json").Where(IsDockFile))
                if (!File.Exists(Path.Combine(dir, Path.GetFileName(f))))
                    File.Move(f, Path.Combine(hist, $"usuniety-{Path.GetFileNameWithoutExtension(f)}-{DateTime.Now:yyyy-MM-dd}.json"), true);
        foreach (var f in new[] { "shell.json", "desktop-layout.json" }.Select(n => Path.Combine(dir, n)).Where(File.Exists)) PutIfChanged(Path.Combine(dest, Path.GetFileName(f)), File.ReadAllText(f));
        CopyNew(Path.Combine(dir, "icons"), Path.Combine(dest, "icons"), overwrite: true);
        CopyNew(Path.Combine(dir, "themes"), Path.Combine(dest, "themes"), overwrite: true);
    }

    static List<string> History(string hist, string name) => Directory.Exists(hist)
        ? Directory.GetFiles(hist, name + "-2*.json").OrderByDescending(x => x, StringComparer.Ordinal).ToList() : new();

    static void CopyNew(string from, string to, bool overwrite)
    {
        if (!Directory.Exists(from)) return;
        Directory.CreateDirectory(to);
        foreach (var f in new DirectoryInfo(from).GetFiles())
        {
            var t = new FileInfo(Path.Combine(to, f.Name));
            if (t.Exists && (!overwrite || (t.Length == f.Length && t.LastWriteTimeUtc >= f.LastWriteTimeUtc.AddSeconds(-2)))) continue;
            f.CopyTo(t.FullName, true);
        }
    }

    static void PutIfChanged(string path, string text) { if (!File.Exists(path) || File.ReadAllText(path) != text) Put(path, text); }
    static void Put(string path, string text)
    {
        var tmp = path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            fs.Write(System.Text.Encoding.UTF8.GetBytes(text));
            fs.Flush(true);
        }
        File.Move(tmp, path, true); // unlike File.Replace this also works on FAT / exFAT drives
    }

    // ---------- restoring ----------
    /// <summary>
    /// Settings folder empty (new disk, reinstalled Windows)? Bring everything back from a copy before the docks load.
    /// Returns a message for the user or null.
    /// </summary>
    public static string RestoreIfEmpty(bool lookInOneDrive)
    {
        try
        {
            if (File.Exists(Path.Combine(dir, "settings.json"))) return null;
            var b = Path.Combine(dir, "backups");
            if (Directory.Exists(b) && Directory.GetFiles(b, "settings-2*.json").Any(f => ConfigStore.TryRead(f, out _))) return null; // ConfigStore handles it
            var places = Places();
            if (lookInOneDrive && OneDriveCopy() is string o && !places.Contains(o)) places.Add(o);
            foreach (var src in places)
            {
                if (!Directory.Exists(src)) continue;
                var hist = Path.Combine(src, "historia");
                var main = new[] { Path.Combine(src, "settings.json") }.Concat(History(hist, "settings")).FirstOrDefault(f => ConfigStore.TryRead(f, out _));
                if (main == null) continue;
                Directory.CreateDirectory(dir);
                CopyNew(Path.Combine(src, "themes"), Path.Combine(dir, "themes"), overwrite: false);
                foreach (var f in Directory.GetFiles(src, "dock*.json").Where(IsDockFile).Prepend(main))
                {
                    if (!ConfigStore.TryRead(f, out var c)) continue;
                    BringIcons(c, src);
                    ConfigStore.Export(c, Path.Combine(dir, f == main ? "settings.json" : Path.GetFileName(f)));
                }
                foreach (var n in new[] { "shell.json", "desktop-layout.json" })
                    if (File.Exists(Path.Combine(src, n)) && !File.Exists(Path.Combine(dir, n))) File.Copy(Path.Combine(src, n), Path.Combine(dir, n));
                if (OneDriveCopy() == src && !target.OneDrive) { target.OneDrive = true; SaveTarget(); }
                return $"Folder ustawień był pusty.\nPrzywrócono dok z dodatkowej kopii z {File.GetLastWriteTime(main):dd.MM.yyyy HH:mm}:\n{src}";
            }
        }
        catch { }
        return null;
    }

    /// <summary>Config read from a copy: fetch its site icons and point the items at this computer's icon folder.</summary>
    public static void BringIcons(DockConfig c, string copyRoot)
    {
        var icons = Path.Combine(dir, "icons");
        try { CopyNew(Path.Combine(copyRoot, "icons"), icons, overwrite: false); } catch { }
        foreach (var it in c.Items)
        {
            if (string.IsNullOrEmpty(it.IconPath) || File.Exists(IconLoader.Expand(it.IconPath))) continue;
            if (!it.IconPath.Contains(@"\icons\", StringComparison.OrdinalIgnoreCase)) continue;
            var here = Path.Combine(icons, Path.GetFileName(it.IconPath));
            if (File.Exists(here)) it.IconPath = here;
        }
    }

    /// <summary>The copy a chosen file belongs to (files in historia\ share the icons one level up).</summary>
    public static string RootOf(string file)
    {
        var d = Path.GetDirectoryName(Path.GetFullPath(file));
        return string.Equals(Path.GetFileName(d), "historia", StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(d) : d;
    }
}
