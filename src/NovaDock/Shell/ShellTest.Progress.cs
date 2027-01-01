using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace NovaDock;

static partial class ShellTest
{
    [DllImport("user32.dll")] static extern bool EnumWindows(EachWindow f, IntPtr l); delegate bool EachWindow(IntPtr h, IntPtr l); [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr h, out int pid); [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, System.Text.StringBuilder b, int n); [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    static List<(IntPtr h, string text)> Mine() { var r = new List<(IntPtr, string)>(); EnumWindows((h, _) => { GetWindowThreadProcessId(h, out int p); if (p == Environment.ProcessId && SN.IsWindowVisible(h)) { var b = new System.Text.StringBuilder(200); GetWindowText(h, b, 200); r.Add((h, b.ToString())); } return true; }, IntPtr.Zero); return r; }
    static void Film(IntPtr h, string n) { SN.DwmGetWindowAttribute(h, 9, out var r, 16); using var b = new Bitmap(r.R - r.L + 40, r.B - r.T + 40); using (var g = Graphics.FromImage(b)) g.CopyFromScreen(r.L - 20, r.T - 20, 0, 0, b.Size); b.Save(Path.Combine(dir, n)); Log("saved " + n); }
    static string Sum(string f) { using var s = File.OpenRead(f); return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(s)); }

    /// <summary>Does our window make copying slower than the window of Windows did?</summary>
    static async Task Pace()
    {
        var root = Path.Combine(dir, "pace-files"); if (Directory.Exists(root)) Directory.Delete(root, true); var a = Path.Combine(root, "a"); Directory.CreateDirectory(a); for (int i = 0; i < 1500; i++) File.WriteAllText(Path.Combine(a, $"{i}.txt"), "proba " + i);
        try { for (int i = 0; i < 6; i++) { FileOps.OldWay = i % 2 == 0; var to = Path.Combine(root, "to" + i); Directory.CreateDirectory(to); var w = Stopwatch.StartNew(); bool ok = await FileOps.Copy(IntPtr.Zero, new[] { a }, to); Log($"1500 small files, {(FileOps.OldWay ? "window of Windows" : "our window")}: {w.ElapsedMilliseconds} ms, {ok}"); } }
        finally { Directory.Delete(root, true); }
    }

    /// <summary>Copying, pausing, stopping, moving and erasing of files made here, in a folder of its own, with our window of progress.</summary>
    static async Task Progress()
    {
        var root = Path.Combine(dir, "progress-files"); if (Directory.Exists(root)) Directory.Delete(root, true); string a = Path.Combine(root, "Skąd"), b = Path.Combine(root, "Dokąd"), c = Path.Combine(root, "Trzeci"); foreach (var d in new[] { a, b, c }) Directory.CreateDirectory(d);
        try
        {
            var big = Path.Combine(a, "Wakacje nad morzem.mkv"); using (var f = File.Create(big)) { var x = new byte[1 << 20]; new Random(1).NextBytes(x); f.Write(x); f.SetLength(6L << 30); f.Seek(-x.Length, SeekOrigin.End); f.Write(x); }
            var photos = Path.Combine(a, "Zdjęcia"); Directory.CreateDirectory(photos); for (int i = 0; i < 4000; i++) File.WriteAllText(Path.Combine(photos, $"Zdjęcie {i}.txt"), "proba " + i); Log("files ready");

            int seen = FileProgress.Appeared; var w = Stopwatch.StartNew(); var copy = FileOps.Copy(IntPtr.Zero, new[] { big, photos }, b); while (FileProgress.Shown == null && !copy.IsCompleted) await Task.Delay(20); Want(FileProgress.Shown != null, $"our window came after {w.ElapsedMilliseconds} ms"); await Task.Delay(250);
            var job = FileProgress.Shown.Jobs[0]; var hw = new WindowInteropHelper(FileProgress.Shown).Handle; Film(hw, "progress-copy.png"); Log("says: " + FileProgress.Shown.Lines[0]); Log("windows of this process: " + string.Join(", ", Mine().Select(x => "\"" + x.text + "\"")));
            FileProgress.Shown.Press(0, true); long s9 = job.Size; await Task.Delay(300); long s0 = job.Size; await Task.Delay(1200); long s1 = job.Size; Want(s1 - s0 < 1 << 20 && !copy.IsCompleted, $"stands while paused: {s9} -> {s0} -> {s1} of {job.Sizes}"); Film(hw, "progress-paused.png"); Log("says: " + FileProgress.Shown.Lines[0]); FileProgress.Shown.Press(0, true); Want(!job.Paused, "the button lets it go on");
            var said = new List<string>(); while (!copy.IsCompleted) { if (FileProgress.Shown?.Lines.FirstOrDefault() is { } l && !said.Contains(l)) said.Add(l); await Task.Delay(300); } foreach (var l in said) Log("says: " + l);
            Want(await copy, $"copied in {w.Elapsed.TotalSeconds:0.0} s"); Want((await Task.WhenAll(Task.Run(() => Sum(big)), Task.Run(() => Sum(Path.Combine(b, Path.GetFileName(big)))))).Distinct().Count() == 1, "the big file is the same"); Want(Directory.GetFiles(Path.Combine(b, "Zdjęcia")).Length == 4000 && File.ReadAllText(Path.Combine(b, "Zdjęcia", "Zdjęcie 3999.txt")) == "proba 3999", "the small ones too"); await Task.Delay(700); Want(FileProgress.Shown == null, "the window went away");

            var two = FileOps.Copy(IntPtr.Zero, new[] { big }, c); var del = FileOps.Erase(IntPtr.Zero, new[] { Path.Combine(b, "Zdjęcia") }); while (FileProgress.Shown == null && !two.IsCompleted) await Task.Delay(20); await Task.Delay(300); if (FileProgress.Shown != null) { Log("says: " + string.Join(" || ", FileProgress.Shown.Lines)); Film(new WindowInteropHelper(FileProgress.Shown).Handle, "progress-two.png"); FileProgress.Shown.Press(Array.FindIndex(FileProgress.Shown.Jobs, j => j.Verb == FileVerb.Copy), false); }
            w.Restart(); Want(!await two, $"stopped after {w.ElapsedMilliseconds} ms"); await Task.Delay(200); Want(!File.Exists(Path.Combine(c, Path.GetFileName(big))), "no half of a file left"); Want(await del && !Directory.Exists(Path.Combine(b, "Zdjęcia")), "erased 4000 files"); await Task.Delay(800); Want(FileProgress.Shown == null, "the window went away");

            seen = FileProgress.Appeared; var small = Path.Combine(a, "mały.txt"); File.WriteAllText(small, "nowy"); Want(await FileOps.Move(IntPtr.Zero, new[] { small }, b) && File.Exists(Path.Combine(b, "mały.txt")), "moved a small one"); Want(await FileOps.Move(IntPtr.Zero, new[] { big }, c), "moved the big one on the same drive"); await Task.Delay(700); Want(FileProgress.Appeared == seen, "no window for what is done at once");
            File.WriteAllText(small, "stary"); var ask = FileOps.Copy(IntPtr.Zero, new[] { small }, b); await Task.Delay(1800); Log("modes: " + ShellOp.Modes); foreach (var x in Mine()) Log($"window while Windows asks: \"{x.text}\""); var q = Mine().FirstOrDefault(x => FileProgress.Shown == null || x.h != new WindowInteropHelper(FileProgress.Shown).Handle); if (q.h != IntPtr.Zero) Film(q.h, "progress-question.png"); Want(!ask.IsCompleted && q.h != IntPtr.Zero, "Windows asks what to do with the same name"); if (q.h != IntPtr.Zero) PostMessage(q.h, 0x10, IntPtr.Zero, IntPtr.Zero); Want(await Task.WhenAny(ask, Task.Delay(4000)) == ask && !ask.Result && File.ReadAllText(Path.Combine(b, "mały.txt")) == "nowy", "closed: nothing replaced");
            var own = Path.Combine(a, "kosz próba.txt"); File.WriteAllText(own, "x"); bool gone = await FileOps.Recycle(IntPtr.Zero, new[] { own }); var inBin = TrashBin.Read(64).Where(x => x.From == own).ToList(); Want(gone && !File.Exists(own) && inBin.Count == 1, "one file put in the bin"); var bad = await Task.Run(() => TrashBin.Erase(inBin)); Want(bad.Count == 0 && !TrashBin.Read(64).Any(x => x.From == own), "and only that one erased from it");
        }
        finally { await Task.Delay(300); try { Directory.Delete(root, true); } catch (Exception e) { Log("left behind: " + e.Message); } }
    }
}
