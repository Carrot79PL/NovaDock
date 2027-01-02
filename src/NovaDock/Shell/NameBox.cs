using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace NovaDock;

/// <summary>The field for a new name, as in Finder: exactly over the old name and in its letters, round, with a blue glow, as wide as the text and growing with it.</summary>
class NameBox : TextBox
{
    const double Side = 7, Above = 3; readonly double most, x, y; readonly bool left; bool done;
    /// <summary>x: the middle of the name (or its left edge), y: its upper edge; keep: how much of the name stays out of the selection (the extension).</summary>
    public NameBox(string name, double x, double y, double most, double size, bool left, bool dark, int select, Action<string> end)
    {
        this.x = x; this.y = y; this.most = most; this.left = left; Text = name; FontFamily = AppleFont.Ui; FontSize = size; TextWrapping = left ? TextWrapping.NoWrap : TextWrapping.Wrap; TextAlignment = left ? TextAlignment.Left : TextAlignment.Center; FocusVisualStyle = null; AcceptsReturn = false;
        static SolidColorBrush B(uint c) { var b = new SolidColorBrush(Color.FromArgb((byte)(c >> 24), (byte)(c >> 16), (byte)(c >> 8), (byte)c)); b.Freeze(); return b; }
        Foreground = CaretBrush = B(dark ? 0xFFF5F5F7 : 0xFF1D1D1F); SelectionBrush = B(0xFF0A84FF); SelectionOpacity = 1; SelectionTextBrush = Brushes.White;
        var all = new FrameworkElementFactory(typeof(Grid)); var glow = new FrameworkElementFactory(typeof(Border)); glow.SetValue(MarginProperty, new Thickness(-3)); glow.SetValue(Border.CornerRadiusProperty, new CornerRadius(8)); glow.SetValue(Border.BackgroundProperty, B(0x730A84FF)); all.AppendChild(glow);
        var box = new FrameworkElementFactory(typeof(Border)); box.SetValue(Border.CornerRadiusProperty, new CornerRadius(5.5)); box.SetValue(Border.BackgroundProperty, B(dark ? 0xFF1E1E20 : 0xFFFFFFFF)); box.SetValue(Border.BorderBrushProperty, B(0xFF0A84FF)); box.SetValue(Border.BorderThicknessProperty, new Thickness(1)); box.SetValue(Border.PaddingProperty, new Thickness(Side - 3, Above - 1, Side - 3, Above - 1));
        var host = new FrameworkElementFactory(typeof(ScrollViewer), "PART_ContentHost"); host.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Hidden); host.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Hidden); box.AppendChild(host); all.AppendChild(box); Template = new ControlTemplate(typeof(TextBox)) { VisualTree = all };
        Fit(); TextChanged += (_, _) => Fit(); void End(string t) { if (done) return; done = true; end(t); }
        PreviewKeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Escape) { e.Handled = true; End(e.Key == Key.Enter ? Text : null); } }; LostKeyboardFocus += (_, _) => End(Text); Loaded += (_, _) => { Focus(); Select(0, select); };
    }
    /// <summary>As wide as the text; the middle stays where the name was.</summary>
    void Fit()
    {
        var t = new FormattedText(Text.Length == 0 ? " " : Text, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(FontFamily, FontStyle, FontWeight, FontStretch), FontSize, Brushes.Black, 1.5); if (!left) t.MaxTextWidth = most;
        Width = Math.Clamp(Math.Ceiling(t.WidthIncludingTrailingWhitespace) + 5, 36, most + 5) + 2 * Side; Canvas.SetLeft(this, left ? x - Side : x - Width / 2); Canvas.SetTop(this, y - Above);
    }
}
