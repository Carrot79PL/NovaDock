using System.IO;
using System.Windows;
using System.Windows.Interop;
namespace NovaDock;
static partial class ShellTest
{
    /// <summary>The settings page, and the real Windows menu with every installed extension (built, not shown).</summary>
    /// <summary>The dock widget with one, two and three devices, and with none.</summary>
    static void Widget()
    {
        var f = Fakes; Save("battery-widget.png", 560, 140, 2, dc => { int i = 0; foreach (var l in new[] { f[..1], f[..2], f, f[..0] }) dc.DrawImage(WidgetArt.Batteries(l), new Rect(6 + i++ * 138, 6, 128, 128)); });
    }
    static Task Battery_() => Task.Run(() => { foreach (var (src, b) in Batteries.Read(true, s => Log("  " + s))) Log($"battery [{src}] {b.Kind}: {b.Long}"); });
    static async Task Ui(string cfg)
    {
        Widget();         var f = Path.Combine(dir, "menu-test.txt"); File.WriteAllText(f, "x"); var src = new HwndSource(new HwndSourceParameters("menu test") { Width = 1, Height = 1, PositionX = -20000, WindowStyle = 0 });
        foreach (var (n, p) in new[] { ("file", new[] { f }), ("folder", new[] { dir }), ("recycle bin", new[] { FileOps.RecycleBin }), ("two items", new[] { f, Path.Combine(dir, "sheet.log") }) }) { int c = 0; NativeMenu.Show(src, p, 0, 0, null, x => c = x); Check($"Windows menu for {n}: {c} entries", c > 3); }
        File.Delete(f); src.Dispose();
        var store = new ConfigStore(cfg); var host = new DockWindow(store, store.Load(), Array.Empty<string>()); var w = new SettingsWindow(host, store) { ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0, Height = 3000 };
        w.Show(); w.ShowPage(SettingsWindow.ShellPageIndex); await Task.Delay(700); var el = (FrameworkElement)w.Content; IEnumerable<DependencyObject> Tree(DependencyObject o) { for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(o); i++) { var c = System.Windows.Media.VisualTreeHelper.GetChild(o, i); yield return c; foreach (var x in Tree(c)) yield return x; } }
        if (Tree(el).OfType<System.Windows.Controls.TextBlock>().FirstOrDefault(x => x.Text == "Animacje ikon") is { } head) { head.BringIntoView(new Rect(0, 0, 10, 500)); await Task.Delay(400); } var s = Snap(el, 1); Save("settings.png", el.ActualWidth, el.ActualHeight, 1, dc => dc.DrawImage(s, new Rect(0, 0, el.ActualWidth, el.ActualHeight)));
    }
}
