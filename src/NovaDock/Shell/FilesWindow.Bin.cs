using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;

namespace NovaDock;

/// <summary>What lies in the recycle bin: read from the small "$I" files Windows keeps beside every deleted item ("$R").</summary>
static class TrashBin
{
    public static IEnumerable<string> Folders()
    {
        string sid; using (var me = System.Security.Principal.WindowsIdentity.GetCurrent()) sid = me.User.Value;
        foreach (var d in DriveInfo.GetDrives()) { string p = null; try { if (d.DriveType is DriveType.Fixed or DriveType.Removable && d.IsReady) p = Path.Combine(d.RootDirectory.FullName, "$Recycle.Bin", sid); } catch { } if (p != null && Directory.Exists(p)) yield return p; }
    }
    public static List<FileEntry> Read(double box)
    {
        var r = new List<FileEntry>();
        foreach (var dir in Folders())
        {
            string[] info; try { info = Directory.GetFiles(dir, "$I*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0 }); } catch { continue; }
            foreach (var i in info)
                try
                {
                    var (from, size, when) = Info(i); var real = Path.Combine(dir, "$R" + Path.GetFileName(i)[2..]); bool isDir = Directory.Exists(real); if (!isDir && !File.Exists(real)) continue; var name = Path.GetFileName(from); var ext = Path.GetExtension(name);
                    r.Add(new FileEntry { Path = real, From = from, Name = !isDir && (ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase) || SN.HideExtensions) ? Path.GetFileNameWithoutExtension(name) : name, IsDir = isDir, Modified = when, Size = size, Box = box, Kind = isDir ? "Folder" : ext.Length > 1 ? ext[1..].ToUpperInvariant() : "Plik" });
                }
                catch { }
        }
        return r;
    }
    static (string from, long size, DateTime when) Info(string f)
    {
        var b = File.ReadAllBytes(f); long v = BitConverter.ToInt64(b, 0), size = BitConverter.ToInt64(b, 8); var when = DateTime.FromFileTime(BitConverter.ToInt64(b, 16));
        var p = v >= 2 ? Encoding.Unicode.GetString(b, 28, Math.Min(BitConverter.ToInt32(b, 24) * 2, b.Length - 28)) : Encoding.Unicode.GetString(b, 24, b.Length - 24); int z = p.IndexOf('\0'); return (z >= 0 ? p[..z] : p, size, when);
    }
    static string InfoOf(string real) => Path.Combine(Path.GetDirectoryName(real), "$I" + Path.GetFileName(real)[2..]);

    /// <summary>Puts it back where it was; a name taken in the meantime gets a number. Returns null or what went wrong.</summary>
    public static string Restore(FileEntry x)
    {
        try
        {
            var dir = Path.GetDirectoryName(x.From); Directory.CreateDirectory(dir); var name = Path.GetFileName(x.From); var ext = x.IsDir ? "" : Path.GetExtension(name);
            var to = FileOps.Unique(dir, ext == "" ? name : name[..^ext.Length], ext); if (x.IsDir) Directory.Move(x.Path, to); else File.Move(x.Path, to);
            try { File.Delete(InfoOf(x.Path)); } catch { } Told(dir); return null;
        }
        catch (Exception e) { return e.Message; }
    }
    static IEnumerable<FileSystemInfo> Under(string dir) => new DirectoryInfo(dir).EnumerateFileSystemInfos("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint });
    /// <summary>Erases for good, with the window of progress; what was left when it was stopped stays in the bin.</summary>
    public static List<string> Erase(List<FileEntry> all)
    {
        var j = new FileJob { Verb = FileVerb.Delete, What = all.Count == 1 ? $"„{all[0].Name}”" : FileJob.Things(all.Count), Preparing = true }; FileProgress.Add(j);
        try { foreach (var x in all) try { j.AllItems += x.IsDir ? 1 + Under(x.Path).Count() : 1; } catch { j.AllItems++; } j.Preparing = false; return all.TakeWhile(_ => !j.Stopped).Select(x => Erase(x, j)).Where(e => e != null).ToList(); } finally { j.Over = true; }
    }
    static string Erase(FileEntry x, FileJob j)
    {
        try { if (x.IsDir) { foreach (var f in Under(x.Path)) { while (j.Paused && !j.Stopped) Thread.Sleep(50); if (j.Stopped) return null; if ((f.Attributes & FileAttributes.ReadOnly) != 0) f.Attributes &= ~FileAttributes.ReadOnly; if (f is FileInfo) { j.Item = f.Name; f.Delete(); } Interlocked.Increment(ref j.Items); } new DirectoryInfo(x.Path).Attributes &= ~FileAttributes.ReadOnly; Directory.Delete(x.Path, true); } else { File.SetAttributes(x.Path, FileAttributes.Normal); File.Delete(x.Path); } File.Delete(InfoOf(x.Path)); return null; }
        catch (Exception e) { return e.Message; }
    }
    static void Told(string dir) { var p = Marshal.StringToHGlobalUni(dir); SHChangeNotify(0x1000, 5, p, IntPtr.Zero); Marshal.FreeHGlobal(p); Told(); }
    public static void Told() => SHUpdateRecycleBinIcon();
    [DllImport("shell32.dll")] static extern void SHChangeNotify(int ev, int flags, IntPtr a, IntPtr b); [DllImport("shell32.dll")] static extern int SHUpdateRecycleBinIcon();
}

public partial class FilesWindow
{
    bool InBin => Cur == "bin:"; Border emptyBtn; readonly List<FileSystemWatcher> binWatch = new();
    List<FileEntry> Picked() => list.SelectedItems.Cast<FileEntry>().Where(x => x.From != null).ToList();

    void BinBar()
    {
        emptyBtn.Visibility = InBin ? Visibility.Visible : Visibility.Collapsed; foreach (var w in binWatch) w.Dispose(); binWatch.Clear(); if (!InBin) return;
        foreach (var d in TrashBin.Folders()) try { var w = new FileSystemWatcher(d) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName, EnableRaisingEvents = true }; FileSystemEventHandler h = (_, _) => Dispatcher.BeginInvoke(() => { refresh.Stop(); refresh.Start(); }); w.Created += h; w.Deleted += h; binWatch.Add(w); } catch { }
    }
    async void PutBack(List<FileEntry> x)
    {
        status.Text = "Odkładam…"; var bad = await Task.Run(() => x.Select(TrashBin.Restore).Where(e => e != null).ToList()); await Load(false); if (bad.Count > 0) status.Text = "Nie udało się odłożyć: " + bad[0];
    }
    async void EraseNow(List<FileEntry> x)
    {
        if (x.Count == 0) return; var what = x.Count == 1 ? $"„{x[0].Name}”" : Count(x.Count);
        if (MessageBox.Show(this, $"Usunąć na zawsze {what}?\nTej operacji nie można cofnąć.", "Kosz", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        var bad = await Task.Run(() => TrashBin.Erase(x)); TrashBin.Told(); await Load(false); if (bad.Count > 0) status.Text = "Nie udało się usunąć: " + bad[0];
    }
    async void EmptyBin() { await SysStats.EmptyRecycleBin(hwnd); await Load(false); }

    void BinMenu(ContextMenu cm, Func<ItemsControl, string, Action, bool, bool?, MenuItem> add)
    {
        var x = Picked(); if (x.Count > 0) { add(cm, "Odłóż z powrotem", () => PutBack(x), true, null); add(cm, "Szybki podgląd (spacja)", () => Peek(true), x.Count == 1, null); cm.Items.Add(new Separator()); add(cm, "Usuń natychmiast…", () => EraseNow(x), true, null); }
        add(cm, "Opróżnij kosz…", EmptyBin, all.Count > 0, null); cm.Items.Add(new Separator()); add(cm, "Odśwież", () => _ = Load(false), true, null); add(cm, "Otwórz w Eksploratorze Windows", () => FileHandler.Windows("shell:RecycleBinFolder"), true, null);
    }
}
