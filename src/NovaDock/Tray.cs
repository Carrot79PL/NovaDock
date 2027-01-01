using System.Windows;
using WF = System.Windows.Forms;

namespace NovaDock;

/// <summary>Icon in the notification area: shows NovaDock is running and gives access when the dock is hidden.</summary>
static class Tray
{
    static WF.NotifyIcon icon;

    public static void Create()
    {
        if (icon != null) return;
        var menu = new WF.ContextMenuStrip();
        menu.Items.Add("Pokaż / ukryj doki", null, (_, _) => DockWindow.ToggleAll());
        menu.Items.Add("Nova Files", null, (_, _) => FileOps.StartFiles("home:", ShellHost.Dir));
        menu.Items.Add("Pulpit, wyspa i pliki…", null, (_, _) => DockWindow.All.FirstOrDefault()?.OpenSettings(SettingsWindow.ShellPageIndex));
        menu.Items.Add("Ustawienia…", null, (_, _) => DockWindow.All.FirstOrDefault()?.OpenSettings());
        var auto = new WF.ToolStripMenuItem("Uruchamiaj razem z Windows") { CheckOnClick = true };
        auto.Click += (_, _) => DockWindow.SetAutostart(auto.Checked);
        menu.Opening += (_, _) => auto.Checked = DockWindow.IsAutostart();
        menu.Items.Add(auto);
        menu.Items.Add(new WF.ToolStripSeparator());
        menu.Items.Add("Zamknij NovaDock", null, (_, _) => DockWindow.ExitAll());
        System.Drawing.Icon ico;
        try { ico = System.Drawing.Icon.ExtractIcon(Environment.ProcessPath, 0, WF.SystemInformation.SmallIconSize.Width) ?? System.Drawing.SystemIcons.Application; }
        catch { ico = System.Drawing.SystemIcons.Application; }
        icon = new WF.NotifyIcon { Icon = ico, Text = "NovaDock", ContextMenuStrip = menu, Visible = true };
        icon.MouseClick += (_, e) => { if (e.Button == WF.MouseButtons.Left) DockWindow.All.FirstOrDefault()?.OpenSettings(); };
        Application.Current.Exit += (_, _) => Remove();
    }

    public static void Remove() { if (icon == null) return; icon.Visible = false; icon.Dispose(); icon = null; }
}
