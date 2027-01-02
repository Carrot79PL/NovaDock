using System.Windows;
using System.Windows.Media;
namespace NovaDock;
static partial class ShellTest
{
    /// <summary>Every animated icon at six moments of its opening; then all tiles, and the shortcuts of this desktop.</summary>
    static Task Live()
    {
        Art.Sync = true; var k = new[] { "folder", "folder|folder-download", "folder|link", "zip:application-x-zip|ZIP", "zip:application-x-rar|RAR", "zip:application-x-zip|7Z", "zip:package-x-generic|NUPKG", "trash", "trash|full", "doc:application-pdf", "doc:application-vnd.ms-word", "doc:blank|DLL", "doc:text-x-python", "doc:audio-x-generic", "drive", "usb", "monitor", "app:C:\\x\\anydesk.exe", "app:C:\\Windows\\System32\\charmap.exe", "app:C:\\Windows\\System32\\mspaint.exe" }; var f = new[] { 0, 0.2, 0.45, 0.7, 1, 1.08 };
        void One(DrawingContext dc, string x, Rect r, double o) { var p = x.Split('|'); LiveIcon.Draw(dc, p[0], r, o, p.Length > 1 ? p[1] : null); }
        Save("live.png", 1240, 1040, 1.5, dc => { if (wall != null) dc.DrawImage(wall, new Rect(-300, -100, 2200, 1238)); for (int i = 0; i < k.Length; i++) for (int j = 0; j < f.Length; j++) One(dc, k[i], new Rect(20 + i % 2 * 620 + j * 98, 16 + i / 2 * 102, 84, 84), f[j]); });
        Save("live-small.png", 820, 60, 2, dc => { dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 820, 60)); for (int i = 0; i < k.Length; i++) One(dc, k[i], new Rect(8 + i * 40, 16, 24, 24), i % 2); });
        var all = new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.CommonDesktopDirectory }.SelectMany(d => System.IO.Directory.GetFiles(Environment.GetFolderPath(d))).Where(x => LiveIcon.For(x, false)?.StartsWith("app:") == true).ToList();
        Save("live-apps.png", 980, (all.Count + 8) / 9 * 108 + 10, 1.5, dc => { if (wall != null) dc.DrawImage(wall, new Rect(-300, -100, 2200, 1238)); for (int i = 0; i < all.Count; i++) One(dc, "app:" + all[i], new Rect(12 + i % 9 * 108, 10 + i / 9 * 108, 92, 92), 0); });
        foreach (var n in new[] { "blank", "folder-download", "anydesk", "user-trash" }) if (Art.Bounds.TryGetValue(n, out var bb)) Log($"{n}: {bb}");
        if (LiveIcon.LastError != null) Log(LiveIcon.LastError); Art.Sync = false; return Task.CompletedTask;
    }

    /// <summary>May we read Windows notifications? Logs only the answer, the number and the time it takes, never the content.</summary>
    static async Task Toasts()
    {
        try
        {
            var l = Windows.UI.Notifications.Management.UserNotificationListener.Current; var s = l.GetAccessStatus(); Log("toast access: " + s); var sw = System.Diagnostics.Stopwatch.StartNew();
            var n = await l.GetNotificationsAsync(Windows.UI.Notifications.NotificationKinds.Toast); Log($"toasts: {n.Count} in {sw.ElapsedMilliseconds} ms"); sw.Restart(); n = await l.GetNotificationsAsync(Windows.UI.Notifications.NotificationKinds.Toast); Log($"again in {sw.Elapsed.TotalMilliseconds:0.0} ms");
            try { l.NotificationChanged += (_, _) => { }; Log("toast event: ok"); } catch (Exception e) { Log("toast event: " + e.Message); }
        }
        catch (Exception e) { Log("toasts: " + e.GetType().Name + " " + e.Message); }
    }
}
