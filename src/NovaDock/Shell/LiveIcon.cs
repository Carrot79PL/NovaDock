using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static System.Math;

namespace NovaDock;

/// <summary>
/// Animated icons for folders, files, drives and programs in the look of macOS Tahoe. The pictures are the files of the MacTahoe icon theme
/// by Vince Liuice (GPL-3.0, folder icons\mactahoe, unchanged); the motion is ours: the front of the folder falls and sheets rise, the zip opens, the cover of a document turns.
/// Canvas: 16.933 units, as in the files; o = 0 at rest, 1 open, a spring may go a little past either end.
/// A kind is "folder", "trash", "drive", "usb", "optical", "monitor", "doc:picture", "zip:picture" or "app:path".
/// </summary>
static class LiveIcon
{
    public static string For(string path, bool dir)
    {
        if (path == FileOps.RecycleBin) return "trash"; if (path == FileOps.ThisPC) return "monitor"; if (path == null || path.StartsWith("::")) return null;
        if (dir) { if (path.Length > 3) return FolderColor.Get(path) is { } fc ? "folder:" + fc : "folder"; try { return new DriveInfo(path).DriveType switch { DriveType.Removable => "usb", DriveType.CDRom => "optical", DriveType.Network => "usb", _ => "drive" }; } catch { return "drive"; } }
        return Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".exe" or ".lnk" or ".url" or ".appref-ms" or ".rdp" or ".msc" or ".cpl" or ".scr" => "app:" + path, ".ico" or ".cur" or ".icns" => null,
            ".rar" => "zip:application-x-rar", ".zip" or ".7z" or ".tar" or ".gz" or ".xz" or ".bz2" or ".zst" or ".tgz" or ".jar" => "zip:application-x-zip", ".cab" or ".apk" or ".msix" or ".appx" or ".nupkg" or ".vsix" or ".deb" => "zip:package-x-generic", ".msi" => "zip:application-vnd.microsoft.portable-executable",
            ".iso" or ".img" or ".vhd" or ".vhdx" => "doc:application-x-cd-image", ".pdf" => "doc:application-pdf", ".doc" or ".docx" or ".rtf" => "doc:application-vnd.ms-word", ".odt" => "doc:x-office-document", ".txt" or ".md" or ".log" or ".nfo" => "doc:text-x-generic",
            ".xls" or ".xlsx" or ".xlsm" => "doc:application-vnd.ms-excel", ".ods" or ".csv" => "doc:x-office-spreadsheet", ".ppt" or ".pptx" or ".odp" => "doc:x-office-presentation",
            ".mp3" or ".flac" or ".wav" or ".m4a" or ".ogg" or ".aac" or ".wma" or ".opus" => "doc:audio-x-generic", ".mp4" or ".mkv" or ".avi" or ".mov" or ".webm" or ".wmv" => "doc:video-x-generic",
            ".jpg" or ".jpeg" or ".png" or ".gif" or ".webp" or ".bmp" or ".svg" or ".heic" or ".tif" or ".tiff" or ".psd" or ".avif" => "doc:image-x-generic",
            ".cs" => "doc:text-x-csharp", ".js" or ".mjs" => "doc:text-x-javascript", ".py" => "doc:text-x-python", ".html" or ".htm" => "doc:text-html", ".css" => "doc:text-css", ".xml" or ".xaml" => "doc:text-xml", ".sql" => "doc:text-x-sql", ".json" => "doc:application-json",
            ".ts" or ".cpp" or ".h" or ".c" or ".java" or ".rs" or ".go" or ".lua" or ".yml" or ".yaml" or ".ini" or ".cfg" or ".reg" => "doc:text-x-script", ".bat" or ".cmd" or ".ps1" or ".sh" => "doc:application-x-shellscript",
            ".epub" or ".mobi" or ".azw3" => "doc:application-epub+zip", ".ttf" or ".otf" or ".woff" or ".woff2" => "doc:font-x-generic", _ => Blank,
        };
    }
    const string Blank = "doc:blank";

    /// <summary>Picture on the front of a known folder, or the letters on an archive and on the page of an unknown file type.</summary>
    public static string Sign(string path, bool dir)
    {
        if (path == null || path.StartsWith("::")) return null; if (dir) return MacFolder.Symbol(path);
        var kind = For(path, false); if (kind != Blank && kind?.StartsWith("zip:") != true) return null; var e = Path.GetExtension(path).TrimStart('.').ToUpperInvariant(); return e.Length is > 0 and <= 6 ? e : null;
    }
    /// <summary>A shortcut to a folder or a document looks like what it leads to; one with an icon of its own keeps that. Answers only when there is something to change.</summary>
    public static void Shortcut(string lnk, Action<string, string> found)
    {
        StaWorker.Do(() =>
        {
            try
            {
                dynamic s = StaWorker.Wsh.CreateShortcut(lnk); string t = s.TargetPath, i = s.IconLocation; if (string.IsNullOrEmpty(t) || t.StartsWith(@"\\") || i.Length > 0 && i[0] != ',') return;
                bool dir = Directory.Exists(t); if (!dir && !File.Exists(t)) return; if (For(t, dir) is { } k && !k.StartsWith("app:")) found(k, dir ? "link" : Sign(t, false));
            }
            catch (Exception e) { LastError = e.ToString(); }
        });
    }
    internal static string LastError;
    /// <summary>Kinds for which Windows may have a picture of the content; the others never ask for it.</summary>
    public static bool MayHaveThumb(string kind) => kind is "doc:image-x-generic" or "doc:video-x-generic" or "doc:application-pdf" or "doc:audio-x-generic";

    // ---------- drawing ----------
    const double U = 16.933, C = U / 2;
    static T Fz<T>(T f) where T : Freezable { f.Freeze(); return f; }
    static Brush B(byte a, byte r, byte g, byte b) => Fz(new SolidColorBrush(Color.FromArgb(a, r, g, b)));
    static Brush V(Color a, Color b) => Fz(new LinearGradientBrush(a, b, 90));
    static double Cl(double v) => Clamp(v, 0, 1); static double Bump(double o) => Sin(PI * Cl(o));
    static readonly Brush White = B(255, 255, 255, 255), Paper = V(Color.FromRgb(255, 255, 255), Color.FromRgb(0xE4, 0xEA, 0xF0)), Faint = B(38, 0, 0, 0), FolderBack = V(Color.FromRgb(0x7C, 0xC1, 0xEA), Color.FromRgb(0x56, 0xA1, 0xD3)), FolderFront = V(Color.FromRgb(0x88, 0xCC, 0xF2), Color.FromRgb(0x67, 0xB1, 0xDE)), Shade = B(30, 0, 0, 0), Glint = B(90, 255, 255, 255), Hollow = V(Color.FromArgb(150, 60, 30, 0), Color.FromArgb(70, 60, 30, 0));
    static readonly Geometry BackG = Fz(Geometry.Parse("M1.945 2.381H4.91c.75 0 .904.084 1.27.63.297.441.84.429 1.756.429h7.05a1.146 1.146 0 0 1 1.152 1.152v6.956a1.15 1.15 0 0 1-1.152 1.152H1.944a1.15 1.15 0 0 1-1.15-1.152V3.533a1.15 1.15 0 0 1 1.15-1.152z"));
    static readonly Geometry BackLit = Fz(Geometry.Parse("M1.944 2.381a1.15 1.15 0 0 0-1.15 1.152v.26a1.15 1.15 0 0 1 1.15-1.147h2.967c.75 0 .904.083 1.27.63.297.44.84.428 1.756.428h7.05a1.146 1.146 0 0 1 1.152 1.14v-.253a1.146 1.146 0 0 0-1.152-1.151h-7.05c-.916 0-1.459.012-1.755-.429-.367-.546-.52-.63-1.27-.63z"));
    static readonly Geometry PageG = Fz(Geometry.Parse("M9.6.264H2.904a.53.53 0 0 0-.53.53V15.61c0 .293.237.529.53.529h11.112a.53.53 0 0 0 .529-.53V5.1c0-.3-.13-.5-.35-.75L10.5.7c-.25-.26-.55-.436-.9-.436z"));
    static readonly Geometry Ball = Fz(Geometry.Parse("M-1.5-.9L-.5-1.7L.7-1.45L1.6-.6L1.5.7L.6 1.55L-.7 1.6L-1.6.6z")), BallFolds = Fz(Geometry.Parse("M-.9-.4L.2-.7L.9.1M-.5.9L.1.1L1.1.8M-1.3.3L-.5-.1"));

    /// <summary>The bin at rest, for the dock. Null: not drawn yet, redraw is called when it is.</summary>
    public static ImageSource Bin(bool full, double size, Action redraw) => Art.Get(full ? "user-trash-full" : "user-trash", (int)Ceiling(size * Dpi / 2) * 2, redraw);
    /// <param name="redraw">called once the picture is there, when it had to be loaded first</param>
    public static void Draw(DrawingContext dc, string kind, Rect box, double o, string symbol = null, Action redraw = null)
    {
        if (string.IsNullOrEmpty(kind)) return; double s = Min(box.Width, box.Height) / U, c = Cl(o); if (s <= 0) return; int px = (int)Ceiling(s * U * Dpi / 2) * 2; string arg = null; int colon = kind.IndexOf(':'); if (colon > 0) { arg = kind[(colon + 1)..]; kind = kind[..colon]; }
        dc.PushTransform(new MatrixTransform(s, 0, 0, s, box.X + box.Width / 2 - C * s, box.Y + box.Height / 2 - C * s));
        ImageSource P(string n) => Art.Get(n, px, redraw); void Img(ImageSource i) { if (i != null) dc.DrawImage(i, new Rect(0, 0, U, U)); }
        void At(Matrix m, Action a) { dc.PushTransform(new MatrixTransform(m)); a(); dc.Pop(); }
        switch (kind)
        {
            case "folder": Folder(dc, o, symbol, arg == null ? P : n => P("colors/" + arg + "/" + n), arg); break;
            case "zip": Zip(dc, o, P("page@" + arg + "#open")); Format(dc, symbol); break;
            case "doc":
                var page = P("page@" + arg); if (page == null) break; if (c < 0.005) { Img(page); Letters(dc, symbol); break; }
                // the cover turns on its left edge, a sheet lies under it
                { double k = 1 - 0.07 * c; dc.PushTransform(new ScaleTransform(k, k, C, C)); }
                Img(P("page@blank")); for (int i = 0; i < 6; i++) dc.DrawRoundedRectangle(Faint, null, new Rect(5.2, 6.2 + i * 1.35, i % 3 == 2 ? 4.6 : 7.4, 0.5), 0.25, 0.25);
                Cover(dc, o, () => { Img(page); Letters(dc, symbol); dc.PushOpacity(0.16 * c); dc.DrawGeometry(Brushes.Black, null, PageG); dc.Pop(); }); dc.Pop(); break;
            case "trash":
                var bin = P(symbol == "full" ? "user-trash-full" : "user-trash"); double tilt = -5 * o; var tm = Matrix.Identity; tm.RotateAt(tilt, C, 15.4); double lift = symbol == "full" ? 1 : 1.5;
                if (c > 0.01) { dc.PushOpacity(Min(1, c * 2.5)); var bm = Matrix.Identity; bm.Rotate(200 * o); bm.Translate(C + 2.2 * o, 5.2 - 3.3 * o * lift); At(bm, () => { dc.DrawGeometry(Paper, null, Ball); dc.DrawGeometry(null, Fold, BallFolds); }); dc.Pop(); } // a ball of paper on its way in
                if (bin != null) At(tm, () => Img(bin)); break;
            case "monitor":
                Img(P("computer")); if (c < 0.01) break; var scr = new Rect(1.15, 1.35, 14.63, 8.75); dc.PushClip(Fz(new RectangleGeometry(scr))); dc.PushOpacity(c); double y = 10.5 - 7.4 * o;
                dc.DrawRoundedRectangle(Shade, null, new Rect(3.3, y + 0.25, 8.4, 5.6), 0.6, 0.6); dc.DrawRoundedRectangle(White, null, new Rect(3.3, y, 8.4, 5.5), 0.55, 0.55); dc.DrawEllipse(Lamp[0], null, new Point(4.1, y + 0.75), 0.27, 0.27); dc.DrawEllipse(Lamp[1], null, new Point(4.9, y + 0.75), 0.27, 0.27); dc.DrawEllipse(Lamp[2], null, new Point(5.7, y + 0.75), 0.27, 0.27);
                for (int i = 0; i < 3; i++) dc.DrawRoundedRectangle(FolderFront, null, new Rect(4.2 + i * 2.4, y + 2.1, 1.9, 1.5), 0.3, 0.3); dc.Pop(); dc.Pop(); break;
            case "drive":
                var dm = Matrix.Identity; dm.Translate(0, -0.5 * o); At(dm, () =>
                {
                    Img(P("drive-harddisk")); if (c is < 0.01 or > 0.99) return; dc.PushOpacity(Bump(c) * 0.75); // light turning on the plate
                    dc.PushTransform(new MatrixTransform(3.3, 0, 0, 2.3, 8.5, 6.9)); dc.PushTransform(new RotateTransform(540 * c)); dc.DrawGeometry(Glint, null, Beam); dc.Pop(); dc.Pop(); dc.Pop();
                }); break;
            case "usb" or "optical":
                var um = Matrix.Identity; um.Translate(0, -0.7 * o); At(um, () => { Img(P(kind == "usb" ? "drive-removable-media" : "drive-optical")); if (c > 0.01 && kind == "usb") { dc.PushOpacity(c * (0.55 + 0.45 * Cos(c * 6 * PI))); dc.DrawEllipse(Glow, null, new Point(14.75, 14.95), 1.5, 1.5); dc.Pop(); } }); break;
            case "app": App(dc, arg, o, px, redraw, Img); break;
        }
        dc.Pop();
    }
    static readonly Brush[] Lamp = { B(255, 0xFF, 0x5F, 0x57), B(255, 0xFE, 0xBC, 0x2E), B(255, 0x28, 0xC8, 0x40) };
    static readonly Brush Glow = Fz(new RadialGradientBrush(Color.FromArgb(255, 90, 255, 120), Color.FromArgb(0, 60, 255, 100)));
    static readonly Pen Fold = Fz(new Pen(B(70, 60, 70, 90), 0.16)); static readonly Geometry Beam = Fz(Geometry.Parse("M0 0L.94-.34A1 1 0 0 1 .94.34zM0 0L-.94.34A1 1 0 0 1-.94-.34z"));
    /// <summary>A door seen from the front: the hinge stays where it is, the free edge comes nearer and grows up and down alike. Drawn in narrow strips.</summary>
    static void Cover(DrawingContext dc, double o, Action draw)
    {
        const double L = 2.374, W = 12.171, M = 8.2, Far = 62; const int N = 26; double a = 64 * PI / 180 * o, co = Cos(a), si = Sin(a); double X(double x) => x * co / (1 - x * si / Far); double Z(double x) => 1 / (1 - x * si / Far);
        for (int i = 0; i < N; i++)
        {
            double x0 = W * i / N, x1 = W * (i + 1) / N, p0 = X(x0), p1 = X(x1); if (p1 <= p0) continue; double sx = (p1 - p0) / (x1 - x0), sy = Z((x0 + x1) / 2); double wide = Min(x1 - x0 + 0.7 / sx, W - x0 + (i == N - 1 ? 1 : 0)); // each strip reaches under the next one, so no seam shows
            dc.PushTransform(new MatrixTransform(sx, 0, 0, sy, L + p0 - sx * (L + x0), M - sy * M)); dc.PushClip(Fz(new RectangleGeometry(new Rect(i == 0 ? L - 1 : L + x0, 0, i == 0 ? wide + 1 : wide, U)))); draw(); dc.Pop(); dc.Pop();
        }
    }
    static readonly Typeface Bold = new(AppleFont.Ui, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal); static readonly Brush Ink = B(170, 70, 76, 86);

    static void Letters(DrawingContext dc, string t)
    {
        if (string.IsNullOrEmpty(t)) return; var f = new FormattedText(t, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Bold, 10, Ink, 4); double s = Min(0.31, 9.2 / f.Width); // drawn big and made smaller: tiny type sizes come out uneven
        dc.PushTransform(new MatrixTransform(s, 0, 0, s, 8.46 - f.Width * s / 2, 9.9 - f.Height * s / 2)); dc.DrawText(f, new Point()); dc.Pop();
    }

    /// <summary>RAR, ZIP, 7Z: in the lower right corner of an archive, beside the way of the zip.</summary>
    static void Format(DrawingContext dc, string t)
    {
        if (string.IsNullOrEmpty(t)) return; FormattedText F(Brush b) => new(t, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Bold, 10, b, 4); var f = F(White); double s = Min(0.3, 5.9 / f.Width);
        dc.PushTransform(new MatrixTransform(s, 0, 0, s, 10.7 - f.Width * s / 2, 13.5 - f.Height * s / 2)); dc.DrawText(F(Shade), new Point(0, 0.7)); dc.DrawText(f, new Point()); dc.Pop();
    }

    static readonly ConcurrentDictionary<string, (Brush back, Brush front)> paints = new();
    /// <summary>The shades of a coloured folder, as the coloured folders of the set have them.</summary>
    static (Brush back, Brush front) Paints(string colour) => paints.GetOrAdd(colour, k =>
    {
        var c = FolderColor.Of(k); Color M(double to, double a) => Color.FromRgb((byte)(c.R + (to - c.R) * a), (byte)(c.G + (to - c.G) * a), (byte)(c.B + (to - c.B) * a)); return (V(M(0, 0.06), M(0, 0.3)), V(M(255, 0.15), M(0, 0.15)));
    });
    static void Folder(DrawingContext dc, double o, string symbol, Func<string, ImageSource> pic, string colour = null)
    {
        var (FolderBack, FolderFront) = colour == null ? (LiveIcon.FolderBack, LiveIcon.FolderFront) : Paints(colour);
        double c = Cl(o); bool link = symbol == "link"; var whole = string.IsNullOrEmpty(symbol) || link ? null : pic(symbol);
        dc.DrawGeometry(FolderBack, null, BackG); dc.DrawGeometry(Glint, null, BackLit);
        double top = 4.498 + 3.3 * o, wide = 0.55 * o; // the front falls towards us: lower and a little wider at its upper edge
        if (c < 0.01) dc.DrawRoundedRectangle(White, null, new Rect(1.323, 3.969, 14.287, 10), 0.529, 0.529);
        else
        {
            void Sheet(double x, double y, double turn, double w) { dc.PushTransform(new RotateTransform(turn, C, 13)); dc.DrawRoundedRectangle(Shade, null, new Rect(x - 0.12, y - 0.1, w + 0.24, 13.4 - y), 0.5, 0.5); dc.DrawRoundedRectangle(Paper, null, new Rect(x, y, w, 13.3 - y), 0.45, 0.45); for (int i = 0; i < 3; i++) dc.DrawRoundedRectangle(Faint, null, new Rect(x + 1.2, y + 1 + i * 0.95, (w - 2.4) * (i == 2 ? 0.6 : 1), 0.38), 0.19, 0.19); dc.Pop(); }
            Sheet(1.323 + 1.2 * c, 3.969 - 2.5 * o, -6 * o, 14.287 - 2.8 * c); Sheet(1.323 + 1.6 * c, 3.969 - 1.5 * o, 4 * o, 14.287 - 3 * c);
        }
        // front: rounded, leaning when open
        const double L = 0.794, R = 16.14, D = 14.552, q = 1.058; double tl = L - wide, tr = R + wide; var g = new StreamGeometry();
        using (var z = g.Open()) { z.BeginFigure(new Point(tl, top + q), true, true); z.QuadraticBezierTo(new Point(tl, top), new Point(tl + q, top), true, true); z.LineTo(new Point(tr - q, top), true, true); z.QuadraticBezierTo(new Point(tr, top), new Point(tr, top + q), true, true); z.LineTo(new Point(R, D - q), true, true); z.ArcTo(new Point(R - q, D), new Size(q, q), 0, false, SweepDirection.Clockwise, true, true); z.LineTo(new Point(L + q, D), true, true); z.ArcTo(new Point(L, D - q), new Size(q, q), 0, false, SweepDirection.Clockwise, true, true); }
        g.Freeze(); if (c > 0.01) { dc.PushTransform(new TranslateTransform(0, -0.22)); dc.DrawGeometry(Shade, null, g); dc.Pop(); } dc.DrawGeometry(FolderFront, null, g);
        dc.DrawRoundedRectangle(Glint, null, new Rect(tl + q * 0.7, top, tr - tl - q * 1.4, 0.2), 0.1, 0.1); dc.DrawRoundedRectangle(Faint, null, new Rect(L + q * 0.8, D - 0.16, R - L - q * 1.6, 0.16), 0.08, 0.08);
        if (whole != null) { double k = (D - top) / (D - 4.498); dc.PushTransform(new MatrixTransform(1, 0, 0, k, 0, D - D * k)); dc.PushClip(Middle); dc.DrawImage(whole, new Rect(0, 0, U, U)); dc.Pop(); dc.Pop(); } // the sign of the folder: the middle of its own picture, where the colour is the same as here
        if (link) { dc.DrawRoundedRectangle(Shade, null, new Rect(0.9, 10.35, 4.5, 4.5), 1.1, 1.1); dc.DrawRoundedRectangle(White, null, new Rect(1, 10.3, 4.3, 4.3), 1, 1); dc.DrawGeometry(null, ArrowPen, Arrow); }
    }
    static readonly Geometry Middle = Fz(new RectangleGeometry(new Rect(3.4, 5.4, 10.1, 8.2))), Arrow = Fz(Geometry.Parse("M2.1 13.5C2.2 12.2 2.9 11.9 4.2 11.9M3.3 11L4.3 11.9L3.3 12.8")); static readonly Pen ArrowPen = Fz(new Pen(B(255, 0x2B, 0x7D, 0xD6), 0.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round });

    /// <summary>The slider goes down and the zip parts above it.</summary>
    static void Zip(DrawingContext dc, double o, ImageSource body)
    {
        if (body == null) return; dc.DrawImage(body, new Rect(0, 0, U, U)); const double X = 6.35, T = 0.264, e = 0.529; double end = 7.408 + 5.6 * o, c = Cl(o); double Gap(double y) => 1.7 * o * Max(0, 1 - (y - T) / (end - T));
        if (c > 0.01)
        {
            var g = new StreamGeometry(); using (var z = g.Open()) { z.BeginFigure(new Point(X - Gap(T), T), true, true); z.LineTo(new Point(X + Gap(T), T), true, true); z.LineTo(new Point(X, end), true, true); } g.Freeze(); dc.DrawGeometry(Hollow, null, g);
            dc.PushClip(g); dc.DrawRoundedRectangle(Paper, null, new Rect(X - 1.1, T + 1.1 + 2.5 * (1 - c), 3, 12), 0.2, 0.2); dc.DrawRoundedRectangle(Faint, null, new Rect(X - 0.6, T + 2.2, 2, 0.3), 0.1, 0.1); dc.Pop();
        }
        dc.PushOpacity(0.8); int i = 0; for (double y = T; y + e <= end + 0.02; y += e, i++) { double d = Gap(y + e / 2); dc.DrawRectangle(White, null, i % 2 == 0 ? new Rect(X + d, y, e, e) : new Rect(X - e - d, y, e, e)); }
        dc.PushTransform(new TranslateTransform(0, end - 7.408)); dc.DrawGeometry(White, null, Pull); dc.Pop(); dc.Pop();
    }
    static readonly Geometry Pull = Fz(Geometry.Parse("F0M5.821 7.408v1.72c0 .073.059.132.132.132h.794a.13.13 0 0 0 .132-.132v-1.72zm.265 1.059h.529v.529h-.53z"));

    /// <summary>A program: a tile of macOS that jumps, with a light going over it.</summary>
    static void App(DrawingContext dc, string path, double o, int px, Action redraw, Action<ImageSource> img)
    {
        var a = Art.App(path, redraw); if (a == null) return; double c = Cl(o), z = 1 + 0.045 * o; var m = Matrix.Identity; m.ScaleAt(z, z, C, 15.8); m.Translate(0, -0.75 * o); dc.PushTransform(new MatrixTransform(m));
        if (a.Known != null) { dc.PushTransform(new ScaleTransform(a.Fit, a.Fit, C, C)); img(Art.Get(a.Known, px, redraw)); dc.Pop(); }
        else
        {
            dc.DrawImage(a.Tile, new Rect(0, 0, U, U)); if (a.Glyph != null) { double k = 1 + 0.11 * o; dc.PushClip(Art.Tile); var r = a.At; r.Scale(U, U); dc.PushTransform(new ScaleTransform(k, k, C, C)); dc.DrawImage(a.Glyph, r); dc.Pop(); dc.Pop(); }
            dc.DrawGeometry(null, Rim, Art.Tile);
        }
        if (c is > 0.02 and < 0.98) { dc.PushClip(Art.Tile); double x = -7 + 29 * c; dc.PushTransform(new MatrixTransform(1, 0, -0.45, 1, x, 0)); dc.DrawRectangle(Shine, null, new Rect(0, 0, 5.5, U)); dc.Pop(); dc.Pop(); }
        dc.Pop();
    }
    static readonly Pen Rim = Fz(new Pen(Fz(new LinearGradientBrush(Color.FromArgb(130, 255, 255, 255), Color.FromArgb(20, 255, 255, 255), 90)), 0.14)); static readonly Brush Shine = Fz(new LinearGradientBrush(new GradientStopCollection { new(Color.FromArgb(0, 255, 255, 255), 0), new(Color.FromArgb(120, 255, 255, 255), 0.5), new(Color.FromArgb(0, 255, 255, 255), 1) }, 0));
    internal static readonly double Dpi = Max(1, GetDpiForSystem() / 96.0); [System.Runtime.InteropServices.DllImport("user32.dll")] static extern int GetDpiForSystem();
}

/// <summary>Loads the pictures on a thread of its own and keeps them as bitmaps of the exact size they are shown in.</summary>
static class Art
{
    public sealed class AppArt { public string Known; public ImageSource Tile, Glyph; public Rect At; public double Fit = 1; }
    static readonly string Dir = Path.Combine(AppContext.BaseDirectory, "icons", "mactahoe"); internal static bool Sync; internal static readonly ConcurrentDictionary<string, Rect> Bounds = new(); // tests draw once and do not wait
    static readonly ConcurrentDictionary<(string, int), ImageSource> made = new(); static readonly ConcurrentDictionary<string, AppArt> apps = new(StringComparer.OrdinalIgnoreCase); static readonly Dictionary<string, DrawingImage> drawn = new();
    static readonly Dictionary<object, List<Action>> waiting = new(); static readonly BlockingCollection<Action> jobs = new();
    static Art() { var t = new Thread(() => { foreach (var j in jobs.GetConsumingEnumerable()) try { j(); } catch (Exception e) { LiveIcon.LastError = e.ToString(); } }) { IsBackground = true, Name = "icon art" }; t.SetApartmentState(ApartmentState.STA); t.Start(); }

    static void Ask(object key, Action make, Action redraw)
    {
        if (Sync) { lock (drawn) make(); return; } var d = System.Windows.Threading.Dispatcher.FromThread(Thread.CurrentThread); Action back = redraw == null || d == null ? null : () => d.BeginInvoke(redraw);
        lock (waiting) { if (waiting.TryGetValue(key, out var l)) { if (back != null && l.Count < 4000) l.Add(back); return; } waiting[key] = back == null ? new() : new() { back }; }
        jobs.Add(() => { try { lock (drawn) make(); } finally { List<Action> l; lock (waiting) waiting.Remove(key, out l); foreach (var a in l) a(); } });
    }
    public static ImageSource Get(string name, int px, Action redraw)
    {
        var key = (name, px = Clamp(px, 16, 768)); if (made.TryGetValue(key, out var i)) return i; if (made.Count > 600) made.Clear(); Ask(key, () => made[key] = Raster(name, px), redraw); return made.TryGetValue(key, out i) ? i : null;
    }
    public static AppArt App(string path, Action redraw) { if (apps.TryGetValue(path, out var a)) return a; Ask("app:" + path, () => apps[path] = Make(path), redraw); return apps.TryGetValue(path, out a) ? a : null; }
    public static void Forget(string path) { if (path != null) apps.TryRemove(path, out _); }

    static DrawingImage Load(string name)
    {
        if (drawn.TryGetValue(name, out var i)) return i; int h = name.IndexOf('#'); var file = name == "blank" ? "unknown" : h > 0 ? name[..h] : name; var svg = File.ReadAllText(Path.Combine(Dir, file + ".svg"));
        if (file == "application-x-rar") svg = svg.Replace("#ee63e3", "#a996f8").Replace("#e425d6", "#7656e4"); // violet instead of pink
        if (name == "blank") svg = Regex.Replace(svg, "<path fill=\"#999\"[^>]*/>", ""); if (h > 0) svg = Regex.Replace(svg, "<path fill=\"#fff\" d=\"M5\\.821 7\\.408[^>]*/>", ""); // without the question mark; without the zip, which is drawn open
        using var rd = new SharpVectors.Converters.FileSvgReader(new SharpVectors.Renderers.Wpf.WpfDrawingSettings { IncludeRuntime = false, TextAsGeometry = true, EnsureViewboxPosition = false }); var g = rd.Read(new StringReader(svg));
        // the whole page of the file, not only what is drawn on it: a drawing alone would be stretched to the square
        var m = Regex.Match(svg, "<svg[^>]*\\swidth=\"([\\d.]+)[^>]*\\sheight=\"([\\d.]+)"); var page = m.Success ? new Rect(0, 0, double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture)) : new Rect(0, 0, 64, 64);
        var all = new DrawingGroup { ClipGeometry = new RectangleGeometry(page) }; all.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(page))); all.Children.Add(g); i = new DrawingImage(all); Bounds[name] = g.Bounds; if (i.CanFreeze) i.Freeze(); return drawn[name] = i;
    }
    static ImageSource Raster(string name, int px)
    {
        if (!name.StartsWith("page@")) { var i = Load(name); return Paint(px, dc => dc.DrawImage(i, new Rect(0, 0, px, px))); }
        // pages were drawn by different hands, a pixel or two apart: all are laid on the same outline, or the cover would not meet the sheet
        name = name[5..]; var p = Load(name); var f = fits.GetOrAdd(name.Split('#')[0], PageFit); double s = px / 16.933;
        return Paint(px, dc => { dc.PushTransform(new MatrixTransform(f.M11, 0, 0, f.M22, f.OffsetX * s, f.OffsetY * s)); dc.DrawImage(p, new Rect(0, 0, px, px)); dc.Pop(); });
    }
    static readonly ConcurrentDictionary<string, Matrix> fits = new();
    static Matrix PageFit(string name)
    {
        const int N = 256; const double K = 16.933 / N; var b = (BitmapSource)Raster(name, N); var px = new byte[N * N * 4]; b.CopyPixels(px, N * 4, 0); int l = -1, r = -1, t = -1, u = -1;
        for (int i = 0; i < N; i++) { if (px[(160 * N + i) * 4 + 3] > 225) { if (l < 0) l = i; r = i; } if (px[(i * N + 56) * 4 + 3] > 225) { if (t < 0) t = i; u = i; } }
        if (l < 0 || t < 0) return Matrix.Identity; double w = (r + 1 - l) * K, h = (u + 1 - t) * K, sx = 12.171 / w, sy = 15.875 / h; if (sx is < 0.85 or > 1.18 || sy is < 0.85 or > 1.18) return Matrix.Identity; // not a page
        return new Matrix(sx, 0, 0, sy, 2.374 - sx * l * K, 0.264 - sy * t * K);
    }
    static BitmapSource Paint(int px, Action<DrawingContext> a) { var v = new DrawingVisual(); RenderOptions.SetBitmapScalingMode(v, BitmapScalingMode.HighQuality); using (var dc = v.RenderOpen()) a(dc); var r = new RenderTargetBitmap(px, px, 96, 96, PixelFormats.Pbgra32); r.Render(v); r.Freeze(); return r; }

    // ---------- programs ----------
    /// <summary>The rounded square of macOS: the curve of the corner starts early and has no kink.</summary>
    public static readonly Geometry Tile = Squircle(1.19, 1.19, 14.553, 3.9);
    static Geometry Squircle(double x, double y, double s, double r)
    {
        double k = r * 1.28, h = r * 0.36; var g = new StreamGeometry(); using (var c = g.Open())
        {
            Point P(double a, double b) => new(x + a, y + b); c.BeginFigure(P(k, 0), true, true); c.LineTo(P(s - k, 0), true, true); c.BezierTo(P(s - h, 0), P(s, h), P(s, k), true, true); c.LineTo(P(s, s - k), true, true); c.BezierTo(P(s, s - h), P(s - h, s), P(s - k, s), true, true);
            c.LineTo(P(k, s), true, true); c.BezierTo(P(h, s), P(0, s - h), P(0, s - k), true, true); c.LineTo(P(0, k), true, true); c.BezierTo(P(0, h), P(h, 0), P(k, 0), true, true);
        }
        g.Freeze(); return g;
    }
    static readonly (string pattern, string art)[] known =
    {
        ("^anydesk", "anydesk"), ("^(unreal ?editor|unreal engine|ue4editor)", "unreal-editor"), ("^(chrome|google chrome)$", "google-chrome"), ("^(msedge|microsoft edge)$", "microsoft-edge"), ("^firefox", "firefox"), ("^steam$", "steam"), ("^spotify", "spotify-client"), ("^discord", "discord"), ("^vlc", "vlc"), ("^mpv", "mpv"),
        ("^blender", "blender"), ("^(obs64|obs32|obs studio|obs)$", "obs"), ("^obsidian", "obsidian"), ("^gimp", "gimp"), ("^telegram", "telegram"), ("^whatsapp", "whatsapp"), ("^slack", "slack"), ("^(ms-teams|teams|microsoft teams)", "teams-for-linux"), ("^(winword|word|microsoft word)$", "ms-word"), ("^(excel|microsoft excel)$", "ms-excel"),
        ("^(powerpnt|powerpoint)$", "ms-powerpoint"), ("^(outlook|olk)", "ms-outlook"), ("^(windowsterminal|wt|cmd|powershell|pwsh|git-bash|wiersz polecenia)$", "terminal"), ("^putty", "putty"), ("^qbittorrent", "qbittorrent"), ("^audacity", "audacity"), ("^krita", "krita"), ("^inkscape", "inkscape"), ("^godot", "godot"), ("^unity( hub)?$", "unityhub"),
        ("^thunderbird", "thunderbird"), ("^opera", "opera"), ("^brave", "brave"), ("^signal", "signal-desktop"), ("^viber", "viber"), ("^(mstsc|podłączanie pulpitu zdalnego)", "remote-desktop"), ("^battle\\.net", "battlenet"), ("^regedit", "regedit"), ("^docker desktop", "docker"), ("^(code|visual studio code)$", "visual-studio-code"),
        ("^(7zfm|winrar|7-zip.*)$", "file-roller"), ("^teamviewer", "teamviewer"), ("^(notepad|notatnik)$", "accessories-text-editor"), ("^heroic", "heroic"), ("^(control|ustawienia|panel sterowania)$", "preferences-system"), ("^netflix", "netflix"), ("^youtube$", "youtube"), ("^minecraft", "minecraft"), ("^virtualbox", "virtualbox"), ("^filezilla", "filezilla"),
        ("^proton ?vpn", "protonvpn-gui"), ("^nordvpn", "nordvpn"), ("^skype", "skype"), ("^nvidia app", "nvidia"),
    };
    internal static string Known(string name) { foreach (var (p, a) in known) if (Regex.IsMatch(name, p, RegexOptions.IgnoreCase)) return a; return null; }

    static AppArt Make(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant(); if (ext == ".rdp") return new() { Known = "remote-desktop" }; var k = Known(Path.GetFileNameWithoutExtension(path).Replace(" — skrót", "").Trim());
        if (k == null && ext == ".lnk") { string t = null; using var done = new ManualResetEventSlim(); StaWorker.Do(() => { try { t = StaWorker.Wsh.CreateShortcut(path).TargetPath; } finally { done.Set(); } }); if (done.Wait(3000) && !string.IsNullOrEmpty(t)) k = Known(Path.GetFileNameWithoutExtension(t)); }
        if (k != null && File.Exists(Path.Combine(Dir, k + ".svg"))) return new() { Known = k, Fit = Measure(k) };
        return Compose(Thumbs.Load(path, 256).img);
    }

    /// <summary>The tiles of the set differ in size a little: how much to scale one so that all are equal.</summary>
    static double Measure(string name)
    {
        var b = (BitmapSource)Raster(name, 128); var px = new byte[128 * 128 * 4]; b.CopyPixels(px, 512, 0); int a = -1, z = -1; for (int x = 0; x < 128; x++) if (px[(64 * 128 + x) * 4 + 3] > 215) { if (a < 0) a = x; z = x; }
        double w = (z - a + 1) * 16.933 / 128; return w is > 12 and < 17 ? 14.553 / w : 1;
    }

    /// <summary>A tile for a program the set does not know: a full square picture is cut to the shape, anything else stands on a white (or dark) tile.</summary>
    internal static AppArt Compose(ImageSource own)
    {
        const int N = 256; const double U = 16.933; Color top = Color.FromRgb(255, 255, 255), low = Color.FromRgb(0xE9, 0xEB, 0xEF); ImageSource glyph = null; Rect at = default;
        if (own is BitmapSource bs)
        {
            var b = bs.Format == PixelFormats.Bgra32 ? bs : new FormatConvertedBitmap(bs, PixelFormats.Bgra32, null, 0); int w = b.PixelWidth, h = b.PixelHeight; var px = new byte[w * h * 4]; b.CopyPixels(px, w * 4, 0); int x0 = w, y0 = h, x1 = -1, y1 = -1; double n = 0, light = 0;
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) { int i = (y * w + x) * 4; if (px[i + 3] < 110) continue; n++; light += (px[i] * 0.11 + px[i + 1] * 0.59 + px[i + 2] * 0.3) / 255; x0 = Min(x0, x); y0 = Min(y0, y); x1 = Max(x1, x); y1 = Max(y1, y); }
            if (n > 20)
            {
                int bw = x1 - x0 + 1, bh = y1 - y0 + 1; light /= n; double aspect = (double)bw / bh, fill = n / (bw * (double)bh); var cut = new CroppedBitmap(b, new Int32Rect(x0, y0, bw, bh)); cut.Freeze(); glyph = cut;
                if (aspect is > 0.93 and < 1.075 && fill > 0.86)
                {   // already a square: its own colours go to the edge; what its rounded corners miss gets the colour beside them
                    Color Edge(int y) { double r = 0, g = 0, l = 0, m = 0; for (int x = x0 + bw / 4; x < x1 - bw / 4; x++) { int i = (y * w + x) * 4; if (px[i + 3] < 200) continue; l += px[i]; g += px[i + 1]; r += px[i + 2]; m++; } return m == 0 ? Colors.White : Color.FromRgb((byte)(r / m), (byte)(g / m), (byte)(l / m)); }
                    top = Edge(y0 + bh / 10); low = Edge(y1 - bh / 10); double s = 14.553 / U * (fill > 0.985 ? 1.01 : 1.07); at = new Rect(0.5 - s / 2, 0.5 - s / 2, s, s);
                }
                else
                {
                    if (light > 0.8) { top = Color.FromRgb(0x56, 0x5B, 0x66); low = Color.FromRgb(0x26, 0x29, 0x30); } // a white sign would vanish on white
                    double s = 14.553 / U * (Max(bw, bh) < 70 ? 0.58 : fill < 0.82 && fill > 0.72 && aspect is > 0.9 and < 1.1 ? 0.76 : 0.7), sw = aspect >= 1 ? s : s * aspect, sh = aspect >= 1 ? s / aspect : s; at = new Rect(0.5 - sw / 2, 0.5 - sh / 2, sw, sh);
                }
            }
        }
        var tile = Paint(N, dc =>
        {
            dc.PushTransform(new ScaleTransform(N / U, N / U)); dc.PushTransform(new TranslateTransform(0, 0.16)); for (int i = 5; i >= 1; i--) dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(11, 0, 0, 0)), i * 0.22), Tile); dc.Pop(); dc.DrawGeometry(new LinearGradientBrush(top, low, 90), null, Tile); dc.Pop();
        });
        if (glyph != null) { double gp = at.Width * U; glyph = Small((BitmapSource)glyph, (int)Ceiling(at.Width * 200), (int)Ceiling(at.Height * 200)); }
        return new() { Tile = tile, Glyph = glyph, At = at };
    }
    /// <summary>A large picture made smaller once, well; the card only has to do the rest.</summary>
    static BitmapSource Small(BitmapSource b, int w, int h)
    {
        if (b.PixelWidth <= w * 1.2) return b; var v = new DrawingVisual(); RenderOptions.SetBitmapScalingMode(v, BitmapScalingMode.HighQuality); using (var dc = v.RenderOpen()) dc.DrawImage(b, new Rect(0, 0, w, h)); var r = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32); r.Render(v); r.Freeze(); return r;
    }
}

/// <summary>One lasting thread for Windows' script objects: several short ones at a time made them die in each other's hands.</summary>
static class StaWorker
{
    static readonly System.Collections.Concurrent.BlockingCollection<Action> jobs = new(); [ThreadStatic] static dynamic wsh;
    public static dynamic Wsh => wsh ??= Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
    static StaWorker() { var t = new Thread(() => { foreach (var j in jobs.GetConsumingEnumerable()) try { j(); } catch { } }) { IsBackground = true, Name = "script objects" }; t.SetApartmentState(ApartmentState.STA); t.Start(); }
    public static void Do(Action a) => jobs.Add(a);
}

/// <summary>An animated icon as an element. Opens while the mouse is over the whole tile, or when Open is set.</summary>
public class LiveImage : FrameworkElement
{
    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(nameof(Kind), typeof(string), typeof(LiveImage), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty SymbolProperty = DependencyProperty.Register(nameof(Symbol), typeof(string), typeof(LiveImage), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty OpenProperty = DependencyProperty.Register(nameof(Open), typeof(double), typeof(LiveImage), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public string Kind { get => (string)GetValue(KindProperty); set => SetValue(KindProperty, value); }
    public string Symbol { get => (string)GetValue(SymbolProperty); set => SetValue(SymbolProperty, value); }
    public double Open { get => (double)GetValue(OpenProperty); set => SetValue(OpenProperty, value); }
    public void Play(bool open) => BeginAnimation(OpenProperty, new System.Windows.Media.Animation.DoubleAnimation(open ? 1 : 0, TimeSpan.FromMilliseconds(open ? 520 : 300)) { EasingFunction = open ? new System.Windows.Media.Animation.BackEase { Amplitude = 0.35, EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut } : new System.Windows.Media.Animation.CubicEase() });
    protected override void OnRender(DrawingContext dc) { if (!string.IsNullOrEmpty(Kind)) LiveIcon.Draw(dc, Kind, new Rect(0, 0, ActualWidth, ActualHeight), Open, Symbol, InvalidateVisual); }
}
