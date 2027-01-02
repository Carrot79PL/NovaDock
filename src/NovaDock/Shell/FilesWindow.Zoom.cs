using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace NovaDock;

/// <summary>What is opened grows out of its icon and goes back into it: a folder inside this window, a program or a document in a window of its own, and this window itself.</summary>
public partial class FilesWindow
{
    internal void TestOpen(string n) { if (all.FirstOrDefault(e => e.Name == n) is { } x) OpenEntry(x); } internal void TestBack() => Step(tab.Back, tab.Fwd); internal Rect TestIcon(string n) => all.FirstOrDefault(e => e.Name == n) is { } x ? IconAt(x) : default;
    Rect grow; Image old; string left; bool gone; bool Moving => Cfg.Motion && IsVisible;

    /// <summary>The icon of an entry, in the measures of the window.</summary>
    Rect IconAt(FileEntry x)
    {
        static LiveImage Find(DependencyObject o) { for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) { var k = VisualTreeHelper.GetChild(o, i); if (k is LiveImage l) return l; if (Find(k) is { } r) return r; } return null; }
        if (list.ItemContainerGenerator.ContainerFromItem(x) is not FrameworkElement c || Find(c) is not { ActualWidth: > 0 } p) return default; var r = p.TransformToAncestor(root).TransformBounds(new Rect(p.RenderSize)); var all = list.TransformToAncestor(root).TransformBounds(new Rect(list.RenderSize)); return all.IntersectsWith(r) ? r : default;
    }

    /// <summary>Tells the dock where the next window comes from; without an icon it is the place of the mouse.</summary>
    void Left_(string path, Rect at)
    {
        if (!Moving) return; double k = SN.Dpi; System.Drawing.Rectangle r; if (at.Width > 0) { var a = root.PointToScreen(at.TopLeft); var b = root.PointToScreen(at.BottomRight); r = new((int)a.X, (int)a.Y, (int)(b.X - a.X), (int)(b.Y - a.Y)); } else { SN.GetCursorPos(out var m); int s = (int)(40 * k); r = new(m.X - s / 2, m.Y - s / 2, s, s); }
        WindowHome.Clicked(path, r, hwnd);
    }

    /// <summary>Before the way back to another folder: keeps the picture of this one, which then shrinks into its icon there.</summary>
    void Leave(string to)
    {
        left = null; if (!Moving || list.ActualWidth < 50 || !list.IsVisible || Cur.EndsWith(':') || !string.Equals(Path.GetDirectoryName(Cur.TrimEnd('\\')) ?? "pc:", to, StringComparison.OrdinalIgnoreCase)) return;
        try
        {
            double k = SN.Dpi; var at = list.TransformToAncestor(root).Transform(new Point()); var v = new DrawingVisual(); using (var dc = v.RenderOpen()) dc.DrawRectangle(new VisualBrush(list) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(list.RenderSize) }, null, new Rect(list.RenderSize));
            var b = new RenderTargetBitmap((int)(list.ActualWidth * k), (int)(list.ActualHeight * k), 96 * k, 96 * k, PixelFormats.Pbgra32); b.Render(v); b.Freeze(); root.Children.Remove(old);
            old = new Image { Source = b, Width = list.ActualWidth, Height = list.ActualHeight, Stretch = Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(at.X, at.Y, -9999, -9999), IsHitTestVisible = false, Visibility = Visibility.Hidden }; if (root.ColumnDefinitions.Count > 0) Grid.SetColumnSpan(old, 99); if (root.RowDefinitions.Count > 0) Grid.SetRowSpan(old, 99); root.Children.Add(old); left = Cur;
        }
        catch (Exception) { left = null; }
    }

    /// <summary>The new folder is filled. True when it is shown by one of these movements.</summary>
    bool Zoom()
    {
        var from = grow; grow = default; var was = left; left = null; var pic = old; old = null; var d = TimeSpan.FromMilliseconds(300); list.BeginAnimation(OpacityProperty, null); list.Opacity = 1; list.RenderTransform = Transform.Identity;
        if (was != null && pic != null)
        {
            if (entries.FirstOrDefault(e => string.Equals(e.Path.TrimEnd('\\'), was.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) is { } x)
            {
                pic.Visibility = Visibility.Visible; list.ScrollIntoView(x); list.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, d));
                Dispatcher.BeginInvoke(() => { var to = IconAt(x); if (to.Width <= 0) { root.Children.Remove(pic); return; } Run(pic, new Rect(pic.Margin.Left, pic.Margin.Top, pic.Width, pic.Height), to, false, () => root.Children.Remove(pic)); }, DispatcherPriority.Loaded);
                return true;
            }
            root.Children.Remove(pic); return false;
        }
        if (pic != null) root.Children.Remove(pic); if (!Moving || from.Width <= 0) return false; Run(list, list.TransformToAncestor(root).TransformBounds(new Rect(list.RenderSize)), from, true, null); return true;
    }

    /// <summary>Between its own place and an icon. The middle of the picture goes to the middle of the icon.</summary>
    static void Run(FrameworkElement e, Rect own, Rect icon, bool open, Action end)
    {
        double k = Math.Max(0.02, Math.Min(icon.Width / own.Width, icon.Height / own.Height)), dx = icon.X + icon.Width / 2 - own.X - own.Width / 2, dy = icon.Y + icon.Height / 2 - own.Y - own.Height / 2; var z = new ScaleTransform(); var t = new TranslateTransform(); e.RenderTransformOrigin = new Point(0.5, 0.5); e.RenderTransform = new TransformGroup { Children = { z, t } };
        var d = TimeSpan.FromMilliseconds(open ? 320 : 280); IEasingFunction ease = open ? new QuarticEase { EasingMode = EasingMode.EaseOut } : new CubicEase { EasingMode = EasingMode.EaseInOut }; DoubleAnimation A(double a, double b) => open ? new(a, b, d) { EasingFunction = ease } : new(b, a, d) { EasingFunction = ease };
        foreach (var p in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty }) z.BeginAnimation(p, A(k, 1)); t.BeginAnimation(TranslateTransform.XProperty, A(dx, 0)); t.BeginAnimation(TranslateTransform.YProperty, A(dy, 0));
        var o = open ? new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)) : new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(110)) { BeginTime = TimeSpan.FromMilliseconds(170) }; if (end != null) o.Completed += (_, _) => end(); e.BeginAnimation(OpacityProperty, o);
    }

    /// <summary>This window is being closed: first it goes back into its icon. True: it closes itself when it is there.</summary>
    bool Shrink()
    {
        if (gone || ShellTest.On && !TestMove || !Moving || hwnd == IntPtr.Zero || SN.IsIconic(hwnd) || Cloaked || Left < -10000 || Application.Current?.Dispatcher.HasShutdownStarted == true) return false;
        gone = true; closing = true; Genie.CloseOwn(hwnd, under?.Handle ?? IntPtr.Zero, WindowHome.Find(hwnd), () => Dispatcher.BeginInvoke(Close)); return true;
    }
    internal static bool TestMove;
    /// <summary>A new window stays out of sight until its content is drawn, then it grows out of the icon that was clicked, or out of its tile in the dock.</summary>
    void Grow()
    {
        if (ShellTest.On && !TestMove || !Cfg.Motion || WindowStartupLocation == WindowStartupLocation.Manual && Left < -10000) return; Genie.Cloak(hwnd, true); bool begun = false;
        void Go() { if (begun) return; begun = true; Genie.OpenOwn(hwnd, WindowHome.Claim(hwnd, "", true)); }
        ContentRendered += (_, _) => Go(); var late = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) }; late.Tick += (_, _) => { late.Stop(); Go(); }; late.Start();
    }
}
