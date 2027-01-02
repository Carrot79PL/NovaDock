using System.Diagnostics;

namespace NovaDock;

/// <summary>The shortcuts of Windows that NovaDock answers itself: Ctrl+Shift+Esc, Alt+Tab and Alt+F4. WinKey catches them, this is what they do.</summary>
public partial class DockWindow
{
    static void OpenMonitor() { var dir = All.FirstOrDefault()?.store.Dir; Task.Run(() => { SN.AllowSetForegroundWindow(-1); FileOps.StartFiles(FilesApp.Monitor, dir); }); }
    void KeysOn()
    {
        bool free = !gameHidden; WinKey.Monitor = free && Cfg.KeyMonitor; WinKey.Tabs = free && Cfg.KeySwitch; WinKey.F4 = free && Cfg.KeyClose; if (!WinKey.Tabs) SwitchPanel.Drop();
    }
    void Pressed(int id)
    {
        switch (id)
        {
            case WinKey.Id: StartKey(); break; case WinKey.IdMonitor: OpenMonitor(); break; case WinKey.IdClose: CloseFront(); break;
            case WinKey.IdNext: SwitchPanel.Step(false, Bring); break; case WinKey.IdBack: SwitchPanel.Step(true, Bring); break;
        }
    }
    /// <summary>Alt+F4: a program goes back into its icon and is asked to close, exactly as its own button does; on the desktop it is the question about the computer.</summary>
    static void CloseFront()
    {
        var h = SN.GetForegroundWindow(); if (h == IntPtr.Zero || SN.GetProp(h, SN.Mark) != IntPtr.Zero || Win.ClassOf(h) is "Progman" or "WorkerW" or "Shell_TrayWnd") { _ = PowerOff(); return; }
        void Ask() => Win.PostMessage(h, 0x112, (IntPtr)0xF060, IntPtr.Zero); var w = OpenApps.One(h); if (w != null && Motion && !OpenApps.Ours(w.Key) && Genie.Fits(h, w.Path)) Genie.Close(h, Ask); else Ask();
    }
    static async Task PowerOff()
    {
        int a = await Question.Ask(IntPtr.Zero, "Wyłączyć komputer?", "Programy zostaną zamknięte. Jeśli masz niezapisaną pracę, Windows najpierw o nią zapyta.", null, new Question.Key[] { new("Anuluj"), new("Uśpij"), new("Uruchom ponownie"), new("Wyłącz") }, 3, 0); if (a == 0) return;
        if (a == 1) { System.Windows.Forms.Application.SetSuspendState(System.Windows.Forms.PowerState.Suspend, false, false); return; }
        IconShow.Leave(ShellHost.Cfg, true, () => { try { Process.Start(new ProcessStartInfo("shutdown.exe", a == 2 ? "/r /t 0" : "/s /t 0") { UseShellExecute = false, CreateNoWindow = true })?.Dispose(); } catch { } });
    }
}
