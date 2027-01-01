using System.IO;
using System.Windows.Media.Imaging;
namespace NovaDock;
static partial class ShellTest
{
    /// <summary>Lists desktop icons whose picture fills less than half of its sheet after trimming (they would look lost).</summary>
    static Task Icons()
    {
        foreach (var d in new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.CommonDesktopDirectory })
            foreach (var f in Directory.GetFileSystemEntries(Environment.GetFolderPath(d)))
            {
                if (IconLoader.Shell(f) is not BitmapSource raw) continue; var t = (BitmapSource)Thumbs.Load(f, 256).img;
                int w = raw.PixelWidth, h = raw.PixelHeight; var p = new byte[w * h * 4]; raw.CopyPixels(p, w * 4, 0); var hist = new int[4]; var inner = new int[4]; int m = w / 8;
                for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) { int a = p[(y * w + x) * 4 + 3], k = a < 9 ? 0 : a < 60 ? 1 : a < 200 ? 2 : 3; if (x < m || y < m || x >= w - m || y >= h - m) hist[k]++; else inner[k]++; }
                if (inner[3] < w * h * 0.1 || t.PixelWidth != w) Log($"{Path.GetExtension(f)} {w}x{h} -> {t.PixelWidth}  rim alpha 0/low/mid/full: {string.Join('/', hist)}  inner: {string.Join('/', inner)}");
            }
        return Task.CompletedTask;
    }
}
