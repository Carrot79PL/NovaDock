using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NovaDock;

/// <summary>
/// Smaller copies of an icon, made once. Without them WPF scales the 256-pixel original of every icon
/// in high quality, on the processor, in every frame of the wave.
/// </summary>
sealed class IconLevels
{
    static readonly ConditionalWeakTable<ImageSource, IconLevels> all = new();
    /// <summary>--old-scaling: the way it was before, to compare the two.</summary>
    public static readonly bool Off = Environment.GetCommandLineArgs().Contains("--old-scaling");

    int rest, largest; List<int> sizes; BitmapSource[] made; BitmapSource source; bool failed;

    /// <summary>The picture to draw when the icon covers px × px screen pixels.</summary>
    public static ImageSource Pick(ImageSource img, double px, int rest, int largest)
    {
        if (Off || img is not { IsFrozen: true }) return img;
        var l = all.GetOrCreateValue(img);
        if (l.rest != rest || l.largest != largest) { l.rest = rest; l.largest = largest; l.sizes = Shrink.Sizes(rest, largest); l.made = new BitmapSource[l.sizes.Count]; l.source = null; l.failed = false; }
        return l.failed ? img : l.Get(img, px);
    }

    ImageSource Get(ImageSource img, double px)
    {
        try
        {
            source ??= img as BitmapSource ?? Draw(img, largest);
            int i = sizes.FindIndex(s => s >= px - 0.5); if (i < 0) i = sizes.Count - 1;
            int n = sizes[i]; if (n >= source.PixelWidth || n >= source.PixelHeight) return source;
            return made[i] ??= Make(source, n);
        }
        catch { failed = true; return img; }
    }

    static BitmapSource Make(BitmapSource s, int n)
    {
        var c = s.Format == PixelFormats.Pbgra32 ? s : new FormatConvertedBitmap(s, PixelFormats.Pbgra32, null, 0);
        int w = c.PixelWidth, h = c.PixelHeight; var p = new byte[w * h * 4]; c.CopyPixels(p, w * 4, 0);
        var b = BitmapSource.Create(n, n, 96, 96, PixelFormats.Pbgra32, null, Shrink.Area(p, w, h, n), n * 4); b.Freeze(); return b;
    }

    /// <summary>A vector icon, drawn once in the largest size the dock can show.</summary>
    static BitmapSource Draw(ImageSource img, int n)
    {
        var v = new DrawingVisual(); using (var dc = v.RenderOpen()) dc.DrawImage(img, new Rect(0, 0, n, n));
        var r = new RenderTargetBitmap(n, n, 96, 96, PixelFormats.Pbgra32); r.Render(v); r.Freeze(); return r;
    }
}
