using System.Diagnostics;
using System.IO;
using System.Windows;

namespace NovaDock;

static partial class ShellTest
{
    static bool failed;
    static void Check(string what, bool ok) { Log((ok ? "PASS " : "FAIL ") + what); if (!ok) failed = true; }

    /// <summary>File operations on throw-away files in a folder of our own.</summary>
    static async Task Ops()
    {
        var root = Path.Combine(dir, "ops-" + Guid.NewGuid().ToString("N")[..8]); string A = Path.Combine(root, "a"), B = Path.Combine(root, "b");
        Directory.CreateDirectory(A); Directory.CreateDirectory(B);
        static string F(string d, string n, string t) { var p = Path.Combine(d, n); File.WriteAllText(p, t); return p; }
        var one = F(A, "zażółć gęślą.txt", "1"); var two = F(A, "dwa.txt", "2");
        Check("copy to another folder", await FileOps.Copy(IntPtr.Zero, new[] { one, two }, B) && File.ReadAllText(Path.Combine(B, "zażółć gęślą.txt")) == "1" && File.Exists(one));
        Check("copy into the same folder makes a second file", await FileOps.Copy(IntPtr.Zero, new[] { two }, A) && Directory.GetFiles(A).Length == 3 && File.ReadAllText(two) == "2");
        File.Delete(Path.Combine(B, "dwa.txt"));
        Check("move", await FileOps.Move(IntPtr.Zero, new[] { two }, B) && !File.Exists(two) && File.Exists(Path.Combine(B, "dwa.txt")));
        Check("move onto itself does nothing", !await FileOps.Move(IntPtr.Zero, new[] { one }, A) && File.Exists(one));
        Check("rename", FileOps.Rename(one, "nowa.txt", out var np) == null && File.Exists(np));
        Check("rename refuses a taken name", FileOps.Rename(Path.Combine(B, "dwa.txt"), "zażółć gęślą.txt", out _) != null && File.ReadAllText(Path.Combine(B, "zażółć gęślą.txt")) == "1");
        Check("rename refuses bad characters", FileOps.Rename(np, "a:b?.txt", out _) != null && File.Exists(np));
        Check("rename changes only letter case", FileOps.Rename(np, "NOWA.txt", out _) == null && Directory.GetFiles(A).Any(x => Path.GetFileName(x) == "NOWA.txt"));
        Check("unique name", FileOps.Unique(A, "NOWA", ".txt").EndsWith("NOWA (2).txt"));
        DragDropEffects E(string to, DragDropKeyStates k) => FileOps.EffectFor(new[] { @"C:\x\a" }, to, k, DragDropEffects.All);
        {
            dynamic sh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")); string Link(string n, string to, string args = "") { var p = Path.Combine(root, n + ".lnk"); var l = sh.CreateShortcut(p); l.TargetPath = to; l.Arguments = args; l.Save(); return p; } var sp = Path.Combine(root, "żółty folder"); Directory.CreateDirectory(sp);
            Check("shortcut to a folder", string.Equals(FileOps.FolderOf(Link("f", sp)), sp, StringComparison.OrdinalIgnoreCase)); Check("shortcut to Explorer with a folder", string.Equals(FileOps.FolderOf(Link("e", @"%windir%\explorer.exe", $"\"{sp}\"")), sp, StringComparison.OrdinalIgnoreCase));
            Check("shortcut to a program, a file, Explorer alone, nothing", FileOps.FolderOf(Link("p", @"C:\Windows\notepad.exe")) == null && FileOps.FolderOf(Link("t", np)) == null && FileOps.FolderOf(Link("x", @"C:\Windows\explorer.exe")) == null && FileOps.FolderOf(Link("g", Path.Combine(root, "nie ma"))) == null && FileOps.FolderOf(np) == null && FileOps.FolderOf(sp) == null);
        }
        Check("drag: same drive moves, other drive copies, Ctrl copies, Shift moves", E(@"C:\y", 0) == DragDropEffects.Move && E(@"D:\y", 0) == DragDropEffects.Copy
            && E(@"C:\y", DragDropKeyStates.ControlKey) == DragDropEffects.Copy && E(@"D:\y", DragDropKeyStates.ShiftKey) == DragDropEffects.Move);
        var c = new ShellConfig { Island = true, DeskIcon = 84 }; c.Save(root); var q = ShellConfig.Load(root);
        Check("settings survive a save", q.Island && q.DeskIcon == 84 && !q.Desktop);
        File.WriteAllText(ShellConfig.FileIn(root), "{broken");
        Check("broken settings fall back to everything off", !ShellConfig.Load(root).NeedsShell);
        Directory.Delete(root, true);
    }

    /// <summary>The dock's supervision of the shell process, with a real child that only has the (bottom-most) desktop window.</summary>
    static async Task Host(string cfg)
    {
        static Process[] Kids() => Process.GetProcessesByName("NovaDock").Where(p => { try { return p.Id != Environment.ProcessId && Ours(p.Id); } catch { return false; } }).ToArray();
        async Task<bool> Until(Func<bool> f, int ms = 7000) { var t = Stopwatch.StartNew(); while (t.ElapsedMilliseconds < ms) { if (f()) return true; await Task.Delay(50); } return false; }
        new ShellConfig { Desktop = true }.Save(cfg); ShellHost.Start(cfg);
        Check("shell process starts", await Until(() => Kids().Length == 1)); await Task.Delay(3000);
        var k = Kids(); Check("and keeps running", k.Length == 1); if (k.Length == 0) return;
        Check("desktop layout saved", await Until(() => File.Exists(Path.Combine(cfg, "desktop-layout.json"))));
        k[0].Refresh(); var t0 = k[0].TotalProcessorTime; await Task.Delay(4000); k[0].Refresh();
        Log($"desktop process at rest: {(k[0].TotalProcessorTime - t0).TotalMilliseconds / 4000 * 100:0.00}% of one core, {k[0].PrivateMemorySize64 / 1048576} MB private");
        int old = k[0].Id; k[0].Kill(); Check("killed shell comes back", await Until(() => Kids().Any(p => p.Id != old))); await Task.Delay(1500);
        ShellHost.Cfg.Desktop = false; ShellHost.Changed(); Check("switching everything off ends it", await Until(() => Kids().Length == 0));
        ShellHost.Cfg.Desktop = true; ShellHost.Changed(); Check("switching on starts it again", await Until(() => Kids().Length == 1)); await Task.Delay(1200);
        Log("leaving with the child alive: it must follow");
    }

    /// <summary>A process this test started (never the user's own dock).</summary>
    static bool Ours(int pid)
    {
        using var s = new System.Management.ManagementObjectSearcher($"SELECT CommandLine FROM Win32_Process WHERE ProcessId={pid} AND ParentProcessId={Environment.ProcessId}");
        foreach (var o in s.Get()) return (o["CommandLine"] as string)?.Contains("--shell ") == true; return false;
    }
}
