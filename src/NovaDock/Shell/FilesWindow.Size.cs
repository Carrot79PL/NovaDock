using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace NovaDock;

public partial class FilesWindow
{
    // ---------- size of the icons, hidden files ----------
    SizeSlider slider; bool photos;
    double Box_ => photos ? Cfg.FilesPhoto : Cur == "pc:" ? Math.Clamp(Cfg.FilesIcon, 48, 120) : Cfg.FilesIcon;

    /// <summary>A folder of pictures: inside "Obrazy" of the user, or at least half of its files are pictures or films.</summary>
    static bool Photos(string where, List<FileEntry> l)
    {
        if (where.EndsWith(':')) return false; var pics = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures).TrimEnd('\\'); if (pics != "" && (where.TrimEnd('\\') + "\\").StartsWith(pics + "\\", StringComparison.OrdinalIgnoreCase)) return true;
        int n = 0, p = 0; foreach (var e in l) if (!e.IsDir) { n++; if (FileOps.Kind(e.Path, false) is "Obrazy" or "Filmy") p++; } return p > 0 && p * 2 >= n;
    }
    void Sized(double v)
    {
        if (photos) Cfg.FilesPhoto = Math.Clamp(v, 64, 480); else Cfg.FilesIcon = Math.Clamp(v, 48, 220); Cfg.FilesList = false; Panel_()?.Hold(list.SelectedIndex); Look(); later.Stop(); later.Start();
    }
    readonly System.Windows.Threading.DispatcherTimer later = new() { Interval = TimeSpan.FromMilliseconds(400) };
    void Slide() { if (slider == null) return; slider.Visibility = (photos || Cfg.FilesSlider) && Cur != "home:" ? Visibility.Visible : Visibility.Collapsed; slider.Set(Box_, photos ? 64 : 48, photos ? 480 : 220); }
    internal List<string> TestNames => entries.Select(e => Path.GetFileName(e.Path)).ToList(); internal bool TestSlider => slider.Visibility == Visibility.Visible; internal void TestSize(double v) => Sized(v); internal void TestHidden() => HiddenToo();
    void HiddenToo() { Cfg.FilesHidden = !Cfg.FilesHidden; Save(); _ = Load(false); }
}

/// <summary>How full a drive is.</summary>
public class Gauge : FrameworkElement
{
    public static readonly DependencyProperty UsedProperty = DependencyProperty.Register(nameof(Used), typeof(double), typeof(Gauge), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender)); public double Used { get => (double)GetValue(UsedProperty); set => SetValue(UsedProperty, value); }
    protected override void OnRender(DrawingContext dc)
    {
        double h = ActualHeight, w = ActualWidth, u = Math.Clamp(Used, 0, 1); dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0x50, 0x80, 0x80, 0x88)), null, new Rect(0, 0, w, h), h / 2, h / 2);
        var c = u > 0.95 ? Color.FromRgb(255, 69, 58) : u > 0.88 ? Color.FromRgb(255, 159, 10) : Color.FromRgb(10, 132, 255); if (u > 0) dc.DrawRoundedRectangle(new SolidColorBrush(c), null, new Rect(0, 0, Math.Max(h, w * u), h), h / 2, h / 2);
    }
}

/// <summary>The size slider of macOS: a small and a large picture with a thin line and a round knob between them.</summary>
public class SizeSlider : FrameworkElement
{
    double v, min = 48, max = 220; readonly Action<double> set; public SizeSlider(Action<double> set) { this.set = set; Width = 168; Height = 24; ToolTip = "Wielkość (Ctrl + kółko myszy)"; }
    public void Set(double x, double lo, double hi) { v = x; min = lo; max = hi; InvalidateVisual(); }
    double L => 22; double R => ActualWidth - 28; double At => L + (R - L) * Math.Sqrt(Math.Clamp((v - min) / (max - min), 0, 1));
    void To(double x) { double t = Math.Clamp((x - L) / (R - L), 0, 1); set(Math.Round(min + (max - min) * t * t)); } // finer where the pictures are small
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { e.Handled = true; double x = e.GetPosition(this).X; if (x < 18) set(v - (max - min) / 12); else if (x > ActualWidth - 24) set(v + (max - min) / 12); else { CaptureMouse(); To(x); } }
    protected override void OnMouseMove(MouseEventArgs e) { if (IsMouseCaptured) To(e.GetPosition(this).X); } protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { e.Handled = true; ReleaseMouseCapture(); }
    protected override void OnRender(DrawingContext dc)
    {
        var fg = (TextElementColor() as SolidColorBrush)?.Color ?? Colors.White; var soft = new SolidColorBrush(Color.FromArgb(0x9A, fg.R, fg.G, fg.B)); var line = new SolidColorBrush(Color.FromArgb(0x40, fg.R, fg.G, fg.B)); double m = ActualHeight / 2; dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        Pic(dc, new Rect(3, m - 4, 10, 8), soft); Pic(dc, new Rect(ActualWidth - 19, m - 6.5, 16, 13), soft);
        dc.DrawRoundedRectangle(line, null, new Rect(L, m - 2, R - L, 4), 2, 2); dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(10, 132, 255)), null, new Rect(L, m - 2, Math.Max(0, At - L), 4), 2, 2);
        dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(0x30, 0, 0, 0)), null, new Point(At, m + 1), 8.4, 8.4); dc.DrawEllipse(Brushes.White, null, new Point(At, m), 7.6, 7.6);
    }
    object TextElementColor() => System.Windows.Documents.TextElement.GetForeground(this);
    static void Pic(DrawingContext dc, Rect r, Brush b)
    {
        dc.DrawRoundedRectangle(null, new Pen(b, 1.1), r, 2, 2); var g = new StreamGeometry(); using (var c = g.Open()) { c.BeginFigure(new Point(r.X + 1, r.Bottom - 1), true, true); c.LineTo(new Point(r.X + r.Width * 0.4, r.Y + r.Height * 0.42), true, true); c.LineTo(new Point(r.X + r.Width * 0.62, r.Y + r.Height * 0.7), true, true); c.LineTo(new Point(r.X + r.Width * 0.75, r.Y + r.Height * 0.56), true, true); c.LineTo(new Point(r.Right - 1, r.Bottom - 1), true, true); } dc.DrawGeometry(b, null, g);
    }
}
