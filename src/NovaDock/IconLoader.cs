using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NovaDock;

static class IconLoader
{
    static readonly string[] Raster = { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp", ".tif", ".tiff" };

    public static bool IsImageFile(string p)
    {
        var e = System.IO.Path.GetExtension(p).ToLowerInvariant();
        return e == ".ico" || e == ".svg" || Raster.Contains(e);
    }

    public static string Expand(string p) => Environment.ExpandEnvironmentVariables(p ?? "");

    public static ImageSource Load(DockItem it)
    {
        try { if (!string.IsNullOrWhiteSpace(it.IconPath)) { var r = LoadFile(Expand(it.IconPath)); if (r != null) return r; } } catch { }
        try { var r = Shell(Expand(it.Path)); if (r != null) return r; } catch { }
        return Letter(it.Label);
    }

    /// <summary>The bin's empty / full icon as Windows defines it (DefaultIcon "empty" / "full"), never from the shell cache.</summary>
    public static ImageSource RecycleIcon(bool full)
    {
        string spec = null;
        foreach (var key in new[] { @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\CLSID\{645FF040-5081-101B-9F08-00AA002F954E}\DefaultIcon",
                                    @"HKEY_CLASSES_ROOT\CLSID\{645FF040-5081-101B-9F08-00AA002F954E}\DefaultIcon" })
        {
            spec = Microsoft.Win32.Registry.GetValue(key, full ? "Full" : "Empty", null) as string;
            if (!string.IsNullOrWhiteSpace(spec)) break;
        }
        spec ??= full ? @"%SystemRoot%\System32\imageres.dll,-54" : @"%SystemRoot%\System32\imageres.dll,-55";
        int comma = spec.LastIndexOf(',');
        string file = Expand(comma > 0 ? spec[..comma] : spec).Trim('"');
        int index = comma > 0 && int.TryParse(spec[(comma + 1)..], out var i) ? i : 0;
        if (SHDefExtractIcon(file, index, 0, out var large, out var small, 256) != 0 || large == IntPtr.Zero) return null;
        try
        {
            var bs = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(large, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            bs.Freeze(); return bs;
        }
        finally { DestroyIcon(large); if (small != IntPtr.Zero) DestroyIcon(small); }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHDefExtractIcon(string file, int index, uint flags, out IntPtr large, out IntPtr small, uint size);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);

    public static ImageSource LoadIconFile(string p) { try { return LoadFile(p); } catch { return null; } }

    static ImageSource LoadFile(string p)
    {
        if (!File.Exists(p)) return null;
        var ext = System.IO.Path.GetExtension(p).ToLowerInvariant();
        if (ext == ".ico")
        {
            using var fs = File.OpenRead(p);
            var dec = BitmapDecoder.Create(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            var f = dec.Frames.OrderByDescending(x => x.PixelWidth).ThenByDescending(x => x.Format.BitsPerPixel).First();
            f.Freeze();
            return f;
        }
        if (ext == ".svg")
        {
            var st = new SharpVectors.Renderers.Wpf.WpfDrawingSettings { IncludeRuntime = false, TextAsGeometry = true };
            using var rd = new SharpVectors.Converters.FileSvgReader(st);
            var dg = rd.Read(p);
            if (dg == null) return null;
            var di = new DrawingImage(dg); // stays vector: sharp at every zoom level
            if (di.CanFreeze) di.Freeze();
            return di;
        }
        if (Raster.Contains(ext))
        {
            try { return Raster_(p); }
            catch { return Shell(p); } // e.g. WebP without the Windows codec: let Explorer's thumbnailer try
        }
        return Shell(p); // exe, dll, lnk ...
    }

    static ImageSource Raster_(string p)
    {
        {
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            bi.UriSource = new Uri(p);
            if (new FileInfo(p).Length > 200_000) bi.DecodePixelWidth = 256; // big photos: keep only what the dock can show
            bi.EndInit();
            bi.Freeze();
            return bi;
        }
    }

    public static ImageSource Shell(string path, int size = 256, int flags = 0x1 | 0x4)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        var iid = typeof(IShellItemImageFactory).GUID;
        if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out var f) != 0 || f == null) return null;
        try
        {
            if (f.GetImage(new SIZE { cx = size, cy = size }, flags, out var hbm) != 0 || hbm == IntPtr.Zero) return null;
            try { var b = FromHBitmap(hbm); if (size < 128 || !Framed(b)) return b; } finally { DeleteObject(hbm); }
            if (f.GetImage(new SIZE { cx = 48, cy = 48 }, flags, out hbm) != 0 || hbm == IntPtr.Zero) return null; try { return FromHBitmap(hbm); } finally { DeleteObject(hbm); }
        }
        finally { Marshal.ReleaseComObject(f); }
    }
    /// <summary>A program with only a small icon: Windows puts it in the middle of a large empty frame. Then the small one itself is better.</summary>
    static bool Framed(BitmapSource b)
    {
        int w = b.PixelWidth, h = b.PixelHeight; if (w < 128 || h < 128 || b.Format.BitsPerPixel != 32) return false; var p = new byte[w * h * 4]; b.CopyPixels(p, w * 4, 0); int edge = 0, between = 0, n = 0; bool On(int x, int y) => p[(y * w + x) * 4 + 3] > 40;
        for (int x = w / 8; x < w * 7 / 8; x += 4) { for (int y = 0; y < 5; y++) if (On(x, y)) { edge++; break; } n++; for (int y = h / 12; y < h / 4; y += 3) if (On(x, y) || On(x, h - 1 - y)) between++; } return edge > n * 0.9 && between == 0;
    }

    static BitmapSource FromHBitmap(IntPtr hbm)
    {
        GetObject(hbm, Marshal.SizeOf<DIBSECTION>(), out DIBSECTION ds);
        int w = ds.dsBm.bmWidth, h = Math.Abs(ds.dsBm.bmHeight), stride = ds.dsBm.bmWidthBytes;
        if (ds.dsBm.bmBits == IntPtr.Zero || ds.dsBm.bmBitsPixel != 32)
        {
            var s = System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(hbm, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            s.Freeze(); return s;
        }
        // ask GDI for top-down rows: the DIBSECTION header claims "bottom-up" for icons and thumbnails alike, which turned photos upside down
        stride = w * 4;
        var buf = new byte[stride * h];
        var bi = new BITMAPINFOHEADER { biSize = 40, biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
        var dc = GetDC(IntPtr.Zero);
        try { GetDIBits(dc, hbm, 0, (uint)h, buf, ref bi, 0); } finally { ReleaseDC(IntPtr.Zero, dc); }
        bool anyAlpha = false;
        for (int i = 3; i < buf.Length; i += 4) if (buf[i] != 0) { anyAlpha = true; break; }
        if (!anyAlpha) for (int i = 3; i < buf.Length; i += 4) buf[i] = 255;
        var bs = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, buf, stride);
        bs.Freeze();
        return bs;
    }

    public static ImageSource Letter(string label)
    {
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            var g = new LinearGradientBrush(Color.FromRgb(0x5B, 0x8C, 0xFF), Color.FromRgb(0x8A, 0x4D, 0xFF), 45);
            dc.DrawRoundedRectangle(g, null, new Rect(16, 16, 224, 224), 52, 52);
            var t = string.IsNullOrWhiteSpace(label) ? "?" : label.Trim()[..1].ToUpperInvariant();
            var ft = new FormattedText(t, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface(AppleFont.Ui, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), 130, Brushes.White, 1.0);
            dc.DrawText(ft, new Point(128 - ft.Width / 2, 128 - ft.Height / 2));
        }
        var rtb = new RenderTargetBitmap(256, 256, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        rtb.Freeze();
        return rtb;
    }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItemImageFactory { [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr phbm); }

    [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }
    [StructLayout(LayoutKind.Sequential)] struct BITMAP { public int bmType, bmWidth, bmHeight, bmWidthBytes; public ushort bmPlanes, bmBitsPixel; public IntPtr bmBits; }
    [StructLayout(LayoutKind.Sequential)] struct BITMAPINFOHEADER { public uint biSize; public int biWidth, biHeight; public ushort biPlanes, biBitCount; public uint biCompression, biSizeImage; public int biXPelsPerMeter, biYPelsPerMeter; public uint biClrUsed, biClrImportant; }
    [StructLayout(LayoutKind.Sequential)] struct DIBSECTION { public BITMAP dsBm; public BITMAPINFOHEADER dsBmih; public uint b0, b1, b2; public IntPtr dshSection; public uint dsOffset; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    static extern int SHCreateItemFromParsingName(string path, IntPtr pbc, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory ppv);
    [DllImport("gdi32.dll")] static extern int GetObject(IntPtr h, int c, out DIBSECTION ds);
    [DllImport("gdi32.dll")] static extern int GetDIBits(IntPtr dc, IntPtr hbm, uint start, uint lines, byte[] bits, ref BITMAPINFOHEADER bi, uint usage);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);
}
