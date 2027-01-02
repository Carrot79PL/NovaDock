using System.Diagnostics;
using System.IO.Compression;
using System.Windows.Forms;
using Microsoft.Win32;

namespace NovaDockSetup;

// Per-user installer: no admin needed. Installs to %LOCALAPPDATA%\Programs\NovaDock,
// adds Start menu (and optional desktop) shortcut, an "Apps" uninstall entry and the autostart task.
// Settings in %APPDATA%\NovaDock are never touched, also not by the uninstaller.
// Flags: --silent (install with defaults, no window), --uninstall [--silent].
static class Program
{
    const string Name = "NovaDock";
    internal const string Version = "1.6.0";
    const string UninstKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\NovaDock";
    static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", Name);
    static readonly string Exe = Path.Combine(Dir, "NovaDock.exe");
    static readonly string StartLnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "NovaDock.lnk");
    static readonly string DeskLnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "NovaDock.lnk");
    static readonly string Log = Path.Combine(Path.GetTempPath(), "NovaDockSetup.log");

    [STAThread]
    static int Main(string[] args)
    {
        bool silent = args.Contains("--silent"), uninstall = args.Contains("--uninstall");
        ApplicationConfiguration.Initialize();
        try
        {
            if (uninstall)
            {
                if (!silent && MessageBox.Show("Odinstalować NovaDock?\n\nTwoje ustawienia i motywy zostaną zachowane.", "NovaDock",
                        MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return 1;
                Uninstall();
                if (!silent) MessageBox.Show("NovaDock został odinstalowany.", "NovaDock");
                return 0;
            }
            if (silent) { Install(desktop: true, autostart: true, launch: true, _ => { }); return NoUninstaller ? 3 : 0; } // 3: installed, but without uninstall.exe
            Application.Run(new SetupForm());
            return 0;
        }
        catch (Exception e)
        {
            File.AppendAllText(Log, $"{DateTime.Now:s} {e}\n");
            if (!silent) MessageBox.Show("Błąd: " + e.Message, "NovaDock", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 2;
        }
    }

    static bool NoUninstaller;
    internal static void Install(bool desktop, bool autostart, bool launch, Action<string> status)
    {
        status("Zamykanie działającego NovaDock…");
        StopDock();
        status("Kopiowanie plików…");
        Directory.CreateDirectory(Dir);
        using (var s = typeof(Program).Assembly.GetManifestResourceStream("payload.zip"))
        using (var zip = new ZipArchive(s))
            foreach (var e in zip.Entries)
            {
                var target = Path.GetFullPath(Path.Combine(Dir, e.FullName));
                if (!target.StartsWith(Dir, StringComparison.OrdinalIgnoreCase)) continue;
                if (e.FullName.EndsWith('/') || e.FullName.EndsWith('\\')) { Directory.CreateDirectory(target); continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                e.ExtractToFile(target, true);
            }
        // an antivirus may refuse this copy: the dock itself is in place by now and has to start all the same
        NoUninstaller = false; try { File.Copy(Environment.ProcessPath, Path.Combine(Dir, "uninstall.exe"), true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { NoUninstaller = true; File.AppendAllText(Log, $"{DateTime.Now:s} uninstall.exe: {e.Message}\n"); }

        status("Tworzenie skrótów…");
        Shortcut(StartLnk);
        if (desktop) Shortcut(DeskLnk); else File.Delete(DeskLnk);
        SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); // icons may have changed: Windows forgets the old pictures

        status("Rejestracja w Aplikacjach…");
        using (var k = Registry.CurrentUser.CreateSubKey(UninstKey))
        {
            k.SetValue("DisplayName", Name);
            k.SetValue("DisplayVersion", Version);
            k.SetValue("Publisher", "NovaDock");
            k.SetValue("DisplayIcon", Exe);
            k.SetValue("InstallLocation", Dir);
            k.SetValue("UninstallString", $"\"{Path.Combine(Dir, "uninstall.exe")}\" --uninstall");
            k.SetValue("QuietUninstallString", $"\"{Path.Combine(Dir, "uninstall.exe")}\" --uninstall --silent");
            k.SetValue("NoModify", 1, RegistryValueKind.DWord);
            k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            k.SetValue("EstimatedSize", (int)(DirSize(Dir) / 1024), RegistryValueKind.DWord);
        }

        status("Autostart…");
        Run(Exe, autostart ? "--autostart on" : "--autostart off");

        if (launch) { status("Uruchamianie…"); Process.Start(new ProcessStartInfo(Exe) { UseShellExecute = true, WorkingDirectory = Dir }); }
        status(NoUninstaller ? "Gotowe, ale antywirus zablokował plik uninstall.exe." : "Gotowe.");
    }

    static void Uninstall()
    {
        StopDock();
        if (File.Exists(Exe)) { Run(Exe, "--autostart off"); Run(Exe, "--shell-restore"); }
        if (File.Exists(Exe) && File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "NovaDock", "fonts-before.json"))) try { using var f = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Exe, "--system-font off") { UseShellExecute = true, Verb = "runas" }); f?.WaitForExit(30000); } catch { } // the typeface of Windows back
        File.Delete(StartLnk);
        File.Delete(DeskLnk);
        Registry.CurrentUser.DeleteSubKeyTree(UninstKey, false);
        // The running uninstall.exe sits in Dir: delete the folder from a cmd that waits for us to exit.
        Process.Start(new ProcessStartInfo("cmd.exe", $"/c ping 127.0.0.1 -n 3 >nul & rmdir /s /q \"{Dir}\"")
            { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath() });
    }

    static void StopDock()
    {
        // the dock restarts its second process (island, desktop) when that one dies first: go round until none is left
        for (int i = 0; i < 5; i++)
        {
            var all = Process.GetProcessesByName("NovaDock");
            if (all.Length == 0) return;
            foreach (var p in all) try { p.Kill(); p.WaitForExit(5000); } catch { }
        }
    }

    [System.Runtime.InteropServices.DllImport("shell32.dll")] static extern void SHChangeNotify(int ev, int flags, IntPtr a, IntPtr b);
    static void Shortcut(string lnk)
    {
        dynamic sh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        dynamic l = sh.CreateShortcut(lnk);
        l.TargetPath = Exe; l.WorkingDirectory = Dir; l.IconLocation = Exe + ",0"; l.Description = "NovaDock";
        l.Save();
    }

    static void Run(string exe, string args)
    {
        using var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Dir });
        p.WaitForExit(15000);
    }

    static long DirSize(string d) => new DirectoryInfo(d).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
}

class SetupForm : Form
{
    public SetupForm()
    {
        Text = "Instalator NovaDock"; try { Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath); } catch { } FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen; SuspendLayout(); AutoScaleDimensions = new SizeF(96, 96); AutoScaleMode = AutoScaleMode.Dpi; Font = new Font("Segoe UI", 10);
        ClientSize = new Size(500, 270); BackColor = Color.White;
        var title = new Label { Text = "NovaDock " + Program.Version, Font = new Font("Segoe UI", 16, FontStyle.Bold), Location = new Point(24, 18), AutoSize = true };
        var info = new Label { Text = "Instalacja dla bieżącego użytkownika (bez uprawnień administratora).\nTwoje ustawienia i motywy zostaną zachowane.",
            Location = new Point(26, 58), AutoSize = true, ForeColor = Color.DimGray };
        var desk = new CheckBox { Text = "Skrót na pulpicie", Checked = true, Location = new Point(28, 110), AutoSize = true };
        var auto = new CheckBox { Text = "Uruchamiaj razem z Windows", Checked = true, Location = new Point(28, 138), AutoSize = true };
        var run = new CheckBox { Text = "Uruchom NovaDock po instalacji", Checked = true, Location = new Point(28, 166), AutoSize = true };
        var status = new Label { Location = new Point(26, 222), Size = new Size(260, 24), ForeColor = Color.DimGray };
        var go = new Button { Text = "Zainstaluj", Location = new Point(372, 216), Size = new Size(104, 34) }; bool done = false;
        go.Click += (_, _) =>
        {
            if (done) { Close(); return; }
            go.Enabled = desk.Enabled = auto.Enabled = run.Enabled = false;
            try
            {
                Program.Install(desk.Checked, auto.Checked, run.Checked, s => { status.Text = s; status.Refresh(); });
                go.Text = "Zamknij"; go.Enabled = done = true;
            }
            catch (Exception e) { status.Text = "Błąd: " + e.Message; go.Enabled = true; }
        };
        Controls.AddRange([title, info, desk, auto, run, status, go]);
        AcceptButton = go; ResumeLayout(false); PerformLayout();
    }
}
