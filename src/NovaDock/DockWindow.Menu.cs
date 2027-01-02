using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media.Effects;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NovaDock;

/// <summary>Right-click menu painted with the dock's own background, colours and font.</summary>
public partial class DockWindow
{
    static ResourceDictionary menuDict;
    static double menuRadius = 12;

    void StyleMenu(ContextMenu cm) => StyleMenu(cm, Cfg);

    internal static void StyleMenu(ContextMenu cm, DockConfig Cfg)
    {
        menuDict ??= new ResourceDictionary { Source = new Uri("pack://application:,,,/NovaDock;component/DockMenu.xaml") };
        cm.Resources.MergedDictionaries.Add(menuDict);

        static Color Opaque(Color c, byte min) => Color.FromArgb(Math.Max(c.A, min), c.R, c.G, c.B);
        static double Lum(Color c) => (c.R * 0.299 + c.G * 0.587 + c.B * 0.114) / 255;

        var c1 = DockView.C(Cfg.BackgroundColor, Color.FromArgb(150, 30, 30, 36));
        Brush bg; Color basis; bool glassMenu = false;
        switch (Cfg.BackgroundStyle)
        {
            case "Gradient":
                var c2 = DockView.C(Cfg.BackgroundColor2, c1);
                bg = new LinearGradientBrush(c1, c2, 90);
                glassMenu = c1.A < 240 || c2.A < 240;
                basis = Color.FromRgb((byte)((c1.R + c2.R) / 2), (byte)((c1.G + c2.G) / 2), (byte)((c1.B + c2.B) / 2));
                break;
            case "Image" when IconLoader.Expand(Cfg.BackgroundImage) is var p && System.IO.File.Exists(p):
                var img = new BitmapImage(); img.BeginInit(); img.CacheOption = BitmapCacheOption.OnLoad; img.UriSource = new Uri(p); img.DecodePixelWidth = 600; img.EndInit();
                var dg = new DrawingGroup();
                dg.Children.Add(new ImageDrawing(img, new Rect(0, 0, 1, 1)));
                dg.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromArgb(120, 0, 0, 0)), null, new RectangleGeometry(new Rect(0, 0, 1, 1))));
                bg = new DrawingBrush(dg) { Stretch = Stretch.UniformToFill };
                basis = Color.FromRgb(40, 40, 44);
                break;
            case "Glass" when Cfg.GlassBlur:
                // real glass like the dock: blurred desktop + tint + sheen (blur applied to the popup window when it opens)
                bool clear = Cfg.LookDark && Lum(c1) < 0.5 && c1.A <= 60, dk = clear || Lum(c1) < 0.5 && c1.A > 60; // the dark Liquid Glass has hardly any tint of its own: its menu needs more, for white text over a white window
                basis = dk ? Color.FromRgb(0x26, 0x26, 0x2A) : Color.FromRgb(0xF2, 0xF2, 0xF5);
                var gl = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
                gl.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(clear ? 205 : dk ? 150 : 170), basis.R, basis.G, basis.B), 0));
                gl.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(clear ? 195 : dk ? 135 : 150), basis.R, basis.G, basis.B), 1));
                bg = gl;
                glassMenu = true;
                break;
            case "Glass" or "None":
                // frosted version of the glass tint: same light/dark character as the dock, readable over anything
                bool darkGlass = Lum(c1) < 0.5 && (c1.A > 60 || Cfg.LookDark);
                basis = darkGlass ? Color.FromRgb(0x2A, 0x2A, 0x2E) : Color.FromRgb(0xF4, 0xF4, 0xF7);
                var g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
                g.GradientStops.Add(new GradientStop(Color.FromArgb(253, (byte)Math.Min(255, basis.R + 8), (byte)Math.Min(255, basis.G + 8), (byte)Math.Min(255, basis.B + 8)), 0));
                g.GradientStops.Add(new GradientStop(Color.FromArgb(252, basis.R, basis.G, basis.B), 1));
                bg = g;
                break;
            default:
                bg = new SolidColorBrush(c1); // exactly the dock's colour and opacity
                basis = c1;
                glassMenu = c1.A < 240;
                break;
        }
        // translucent menus sit on blurred desktop: judge text colour by the tint only when it is strong enough to dominate
        bool light = Lum(basis) > 0.55 && basis.A >= 110;
        var fg = light ? Color.FromRgb(0x1D, 0x1D, 0x1F) : Color.FromRgb(0xF5, 0xF5, 0xF7);
        var border = DockView.C(Cfg.BorderColor, Color.FromArgb(80, 255, 255, 255));
        if (Cfg.BorderThickness <= 0 && Cfg.BackgroundStyle != "Glass") border = Color.FromArgb(40, fg.R, fg.G, fg.B);
        var accent = Color.FromRgb(0x01, 0x7D, 0xFF);

        // glass menus have the measures of macOS 27.4; others follow the corners of the dock (capped so a very round dock does not eat the first and last item)
        bool mac = Cfg.BackgroundStyle == "Glass"; double rad = mac ? 13 : Math.Clamp(Cfg.CornerRadius, 0, 22);
        menuRadius = rad;
        cm.Resources["MenuRadius"] = new CornerRadius(rad);
        cm.Resources["MenuPad"] = new Thickness(mac ? 5 : Math.Max(5, rad * 0.45));
        cm.Resources["ItemRadius"] = new CornerRadius(mac ? 8 : Math.Max(4, rad * 0.55));
        cm.Resources["MenuShadowMargin"] = glassMenu ? new Thickness(0) : new Thickness(0, 0, 14, 16);
        cm.Resources["MenuShadow"] = glassMenu ? null : new DropShadowEffect { BlurRadius = 20, ShadowDepth = 5, Opacity = 0.35 };
        if (glassMenu)
        {
            cm.Opened += (_, _) => GlassPopup(cm, "Panel");
            cm.AddHandler(MenuItem.SubmenuOpenedEvent, new RoutedEventHandler((_, e) =>
            {
                if (e.OriginalSource is MenuItem mi) mi.Dispatcher.BeginInvoke(() => GlassPopup(mi, "SubPanel"), System.Windows.Threading.DispatcherPriority.Loaded);
            }));
        }
        cm.Resources["MenuBg"] = bg;
        cm.Resources["MenuBgSolid"] = bg;
        cm.Resources["MenuFg"] = new SolidColorBrush(mac ? light ? Color.FromArgb(0xD8, 0, 0, 0) : Color.FromArgb(0xD8, 255, 255, 255) : fg);
        cm.Resources["MenuLine"] = new SolidColorBrush(light ? Color.FromArgb(0x1A, 0, 0, 0) : Color.FromArgb(0x2E, 255, 255, 255));
        cm.Resources["MenuMuted"] = new SolidColorBrush(Color.FromArgb((byte)(mac ? 0x50 : 130), fg.R, fg.G, fg.B));
        cm.Resources["MenuHover"] = new SolidColorBrush(accent);
        cm.Resources["MenuHoverFg"] = Brushes.White;
        cm.Resources["MenuBorder"] = new SolidColorBrush(Color.FromArgb((byte)Math.Min(border.A, (byte)110), border.R, border.G, border.B));
        if (!string.IsNullOrWhiteSpace(Cfg.FontFamily)) cm.FontFamily = new FontFamily(Cfg.FontFamily);
    }

    /// <summary>
    /// Blur behind one menu. The blur of Windows cannot be cut to the shape of the menu, only rounded by Windows with the corners of a window (8), and a menu is rounder (13):
    /// so it lies on a pane of its own under the menu, smaller by as much as its corners need to stay inside. That is 2 pixels, under the border line.
    /// </summary>
    static void GlassPopup(Control owner, string panelName)
    {
        try
        {
            owner.ApplyTemplate(); if (owner.Template.FindName(panelName, owner) is not FrameworkElement panel) return; panel.UpdateLayout();
            if (panel.Tag is MenuGlass || PresentationSource.FromVisual(panel) is not HwndSource src) return; double radius = menuRadius;
            panel.Dispatcher.BeginInvoke(() => { if (panel.IsVisible && panel.Tag is not MenuGlass) panel.Tag = new MenuGlass(panel, src, radius); }, System.Windows.Threading.DispatcherPriority.ContextIdle); // once the menu itself is painted
        }
        catch { }
    }

    sealed class MenuGlass
    {
        readonly FrameworkElement panel; readonly HwndSource src; readonly double radius; GlassBackdrop glass; readonly System.Windows.Threading.DispatcherTimer order = new() { Interval = TimeSpan.FromMilliseconds(60) };
        public MenuGlass(FrameworkElement p, HwndSource s, double r)
        {
            panel = p; src = s; radius = r; glass = new GlassBackdrop { Topmost = false, Below = s.Handle, SystemCorners = true, Title = "NovaDock – szkło" }; glass.Show(); glass.SetKind(false); Place();
            panel.SizeChanged += Sized; panel.IsVisibleChanged += Shown; src.AddHook(Hook); order.Tick += (_, _) => Stack(); order.Start();
        }
        /// <summary>Directly under the menu. Windows and WPF move a menu between the topmost windows and the others while it opens (on the desktop it is not topmost), and the pane must go with it, or it covers the text.</summary>
        void Stack()
        {
            if (glass == null || src.IsDisposed) return; IntPtr m = src.Handle, g = glass.Handle; if (SNext(m, 2) == g) return; bool top = (GetWindowLong(m, -20) & 8) != 0;
            if (top != ((GetWindowLong(g, -20) & 8) != 0)) SPos(g, top ? (IntPtr)(-1) : (IntPtr)(-2), 0, 0, 0, 0, 0x0213); SPos(g, m, 0, 0, 0, 0, 0x0213); for (var p = SNext(m, 3); p != IntPtr.Zero; p = SNext(p, 3)) if (p == g) { SPos(m, (IntPtr)(-1), 0, 0, 0, 0, 0x0213); break; } // over the desktop window Windows leaves the pane where it was and reports success: then the menu itself goes up
        }
        void Sized(object o, SizeChangedEventArgs e) => Place(); void Shown(object o, DependencyPropertyChangedEventArgs e) { if (!panel.IsVisible) End(); }
        IntPtr Hook(IntPtr h, int m, IntPtr w, IntPtr l, ref bool done) { if (m == 0x47) { if (IsWindowVisible(h)) Place(); else End(); } else if (m == 2) End(); return IntPtr.Zero; } // moved or sized; destroyed
        void Place()
        {
            if (glass == null || !panel.IsVisible || panel.ActualWidth < 1 || src.IsDisposed || !GetWindowRect(src.Handle, out var r)) return; double s = src.CompositionTarget.TransformToDevice.M11, corner = 8 * s, big = radius * s;
            var o = panel.TransformToAncestor(src.RootVisual).Transform(new Point(0, 0)); double i = Math.Round(Math.Max(0, big - corner) * (1 - Math.Sqrt(0.5)));
            glass.Place(new Rect(r.left + o.X * s + i, r.top + o.Y * s + i, Math.Max(2, panel.ActualWidth * s - 2 * i), Math.Max(2, panel.ActualHeight * s - 2 * i)), radius < 4 ? 0 : corner); Stack();
        }
        void End() { if (glass == null) return; var g = glass; glass = null; order.Stop(); panel.Tag = null; panel.SizeChanged -= Sized; panel.IsVisibleChanged -= Shown; if (!src.IsDisposed) src.RemoveHook(Hook); g.Dispatcher.BeginInvoke(g.Dispose); g.Hide(); }
    }
    [DllImport("user32.dll", EntryPoint = "GetWindow")] static extern IntPtr SNext(IntPtr h, int c); [DllImport("user32.dll", EntryPoint = "SetWindowPos")] static extern bool SPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, int f);
    internal static bool TestUnder(IntPtr menu) { var n = SNext(menu, 2); return Application.Current.Windows.OfType<GlassBackdrop>().Any(x => x.IsVisible && x.Handle == n); } internal static void TestMove(IntPtr h, int after) => SPos(h, (IntPtr)after, 0, 0, 0, 0, 0x0213);
    [DllImport("user32.dll")] static extern int SetWindowRgn(IntPtr h, IntPtr rgn, bool redraw);
}
