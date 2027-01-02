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
                bool dk = Lum(c1) < 0.5 && c1.A > 60;
                basis = dk ? Color.FromRgb(0x26, 0x26, 0x2A) : Color.FromRgb(0xF2, 0xF2, 0xF5);
                var gl = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
                gl.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(dk ? 150 : 170), basis.R, basis.G, basis.B), 0));
                gl.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(dk ? 135 : 150), basis.R, basis.G, basis.B), 1));
                bg = gl;
                glassMenu = true;
                break;
            case "Glass" or "None":
                // frosted version of the glass tint: same light/dark character as the dock, readable over anything
                bool darkGlass = Lum(c1) < 0.5 && c1.A > 60;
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

    /// <summary>Blur-behind on the menu's popup window, clipped to the rounded panel so nothing shows outside it.</summary>
    static void GlassPopup(Control owner, string panelName)
    {
        try
        {
            owner.ApplyTemplate();
            if (owner.Template.FindName(panelName, owner) is not FrameworkElement panel) return;
            panel.UpdateLayout();
            if (PresentationSource.FromVisual(panel) is not HwndSource src) return;
            // the popup may still resize or re-lay out after opening (late templates, DPI, re-open): keep the clip in step
            if (panel.Tag is not "clip")
            {
                panel.Tag = "clip";
                panel.SizeChanged += (_, _) => Clip(panel);
           }
            // clip and blur only once WPF has painted the popup: touching the region of a layered window
            // before its first paint can leave it blank or with square blurred corners
            panel.Dispatcher.BeginInvoke(() =>
            {
                Clip(panel);
                var accent = new AccentPolicy { AccentState = 3 }; // blur behind
                int size = Marshal.SizeOf<AccentPolicy>();
                var ptr = Marshal.AllocHGlobal(size);
                try
                {
                    Marshal.StructureToPtr(accent, ptr, false);
                    var data = new WindowCompositionAttributeData { Attribute = 19, Data = ptr, SizeOfData = size };
                    SetWindowCompositionAttribute(src.Handle, ref data);
                }
                finally { Marshal.FreeHGlobal(ptr); }
            }, System.Windows.Threading.DispatcherPriority.ContextIdle);
        }
        catch { }
    }

    static void Clip(FrameworkElement panel)
    {
        try
        {
            if (PresentationSource.FromVisual(panel) is not HwndSource src || panel.ActualWidth < 1 || !panel.IsVisible) return;
            var h = src.Handle;
            if (Environment.GetCommandLineArgs().Contains("--debug-menu"))
                System.IO.File.AppendAllText(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NovaDock", "error.log"),
                    $"{DateTime.Now:s} menu popup exstyle={GetWindowLong(h, -20):X} transparent={src.CompositionTarget.BackgroundColor} \n");
            double s = src.CompositionTarget.TransformToDevice.M11;
            var origin = panel.TransformToAncestor(src.RootVisual).Transform(new Point(0, 0));
            int x = (int)Math.Round(origin.X * s), y = (int)Math.Round(origin.Y * s);
            int w = (int)Math.Round(panel.ActualWidth * s), hh = (int)Math.Round(panel.ActualHeight * s), d = (int)Math.Round(menuRadius * 2 * s);
            int rr = SetWindowRgn(h, CreateRoundRectRgn(x, y, x + w + 1, y + hh + 1, d, d), true);
            if (Environment.GetCommandLineArgs().Contains("--debug-menu"))
                System.IO.File.AppendAllText(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NovaDock", "error.log"), $"{DateTime.Now:s} rgn {x},{y},{w},{hh} d={d} result={rr} win={(src.RootVisual is FrameworkElement fr ? fr.ActualWidth * s : 0)}\n");
        }
        catch { }
    }

    [StructLayout(LayoutKind.Sequential)] struct AccentPolicy { public int AccentState, AccentFlags, GradientColor, AnimationId; }
    [StructLayout(LayoutKind.Sequential)] struct WindowCompositionAttributeData { public int Attribute; public IntPtr Data; public int SizeOfData; }
    [DllImport("user32.dll")] static extern int SetWindowCompositionAttribute(IntPtr h, ref WindowCompositionAttributeData d);
    [DllImport("gdi32.dll")] static extern IntPtr CreateRoundRectRgn(int x1, int y1, int x2, int y2, int w, int h);
    [DllImport("user32.dll")] static extern int SetWindowRgn(IntPtr h, IntPtr rgn, bool redraw);
}
