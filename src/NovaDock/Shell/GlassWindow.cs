using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;

namespace NovaDock;

/// <summary>A window of glass with the three lights of the Mac: what Nova Files and the activity monitor have in common. The look follows the settings of Nova Files.</summary>
public abstract class GlassWindow : Window
{
    protected static ShellConfig Cfg => FilesApp.Cfg ?? ShellHost.Cfg; /// <summary>Grows out of an icon and goes back into it.</summary>
    protected virtual bool Moves => true; protected static readonly FontFamily Glyphs = new("Segoe Fluent Icons, Segoe MDL2 Assets"); internal IntPtr hwnd; protected bool dark, gone; internal bool Leaving => gone; protected readonly Border tint = new();

    /// <summary>Called once by the window while it is being made; root: its whole content.</summary>
    protected void Frame(Grid root, double caption)
    {
        FontFamily = AppleFont.Ui; FontSize = 13; UseLayoutRounding = true; Background = Brushes.Transparent;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/NovaDock;component/Shell/FilesTheme.xaml") });
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = caption, GlassFrameThickness = new Thickness(-1), ResizeBorderThickness = new Thickness(6), UseAeroCaptionButtons = false, CornerRadius = new CornerRadius(0) });
        SourceInitialized += (_, _) =>
        {
            hwnd = new WindowInteropHelper(this).Handle; HwndSource.FromHwnd(hwnd).AddHook(Hook);
            SN.SetWindowLong(hwnd, SN.GWL_STYLE, SN.GetWindowLong(hwnd, SN.GWL_STYLE) & ~0x00080000); // no WS_SYSMENU: Windows would draw its own buttons through the glass
            Glass(); Grow();
        };
        StateChanged += (_, _) => root.Margin = new Thickness(WindowState == WindowState.Maximized ? 7 : 0);
        IsVisibleChanged += (_, _) => Dispatcher.BeginInvoke(() => Under()); Closing += (_, e) => { if (!e.Cancel && Shrink()) { e.Cancel = true; return; } if (!e.Cancel) { closing = true; under?.Hide(); } };
        Closed += (_, _) => { under?.Dispose(); look?.Stop(); if (cloakHook != IntPtr.Zero) SN.UnhookWinEvent(cloakHook); Microsoft.Win32.SystemEvents.UserPreferenceChanged -= Pref; }; Microsoft.Win32.SystemEvents.UserPreferenceChanged += Pref;
    }
    void Pref(object s, Microsoft.Win32.UserPreferenceChangedEventArgs e) => Dispatcher.BeginInvoke(() => { if (SN.SystemDark() != dark) { Colors_(); Glass(); } });

    protected void Colors_()
    {
        dark = SN.SystemDark(); Lamps(); SolidColorBrush B(uint c) { var b = new SolidColorBrush(Color.FromArgb((byte)(c >> 24), (byte)(c >> 16), (byte)(c >> 8), (byte)c)); b.Freeze(); return b; }
        Foreground = B(dark ? 0xD8FFFFFF : 0xD8000000); Resources["Ink"] = Foreground; Resources["Hover"] = B(dark ? 0x1EFFFFFFu : 0x12000000u); Resources["Select"] = B(dark ? 0x66017DFFu : 0x55017DFFu); Resources["SelectEdge"] = B(0x99017DFF);
        Resources["Cap"] = B(dark ? 0x1FFFFFFFu : 0x99FFFFFFu); Resources["Panel"] = B(dark ? 0x17FFFFFFu : 0x8CFFFFFFu); Resources["On"] = B(dark ? 0x38FFFFFFu : 0x1F000000u); Resources["Edge"] = B(dark ? 0x26FFFFFFu : 0x59FFFFFFu);
        var spec = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0.35, 1) }; foreach (var (o, a2) in new[] { (0.0, dark ? 110 : 255), (0.28, dark ? 28 : 120), (0.72, dark ? 16 : 90), (1.0, dark ? 62 : 200) }) spec.GradientStops.Add(new GradientStop(Color.FromArgb((byte)a2, 255, 255, 255), o)); spec.Freeze(); Resources["Spec"] = spec; // light caught by the edge of the glass
        Shade(false);
    }
    protected void Glass()
    {
        HwndSource.FromHwnd(hwnd).CompositionTarget.BackgroundColor = Colors.Transparent; SN.Attr(hwnd, 20, dark ? 1 : 0); SN.Attr(hwnd, 33, 2);
        bool clear = Cfg.FilesGlass == "Clear";
        SN.Attr(hwnd, 38, clear ? 1 : Cfg.FilesGlass == "Mica" ? 2 : 3); if (!clear) { under?.Dispose(); under = null; return; }
        var rgn = CreateRectRgn(0, 0, -1, -1); var bb = new BLURBEHIND { flags = 3, on = 1, region = rgn }; DwmEnableBlurBehindWindow(hwnd, ref bb); DeleteObject(rgn); // lets the window be see-through without any glass of its own
        if (look == null)
        {
            look = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) }; look.Tick += (_, _) => { look.Stop(); Sample(); };
            cloakProc = (_, _, h, obj, _, _, _) => { if (h == hwnd && obj == 0) Under(); }; cloakHook = SN.SetWinEventHook(0x8017, 0x8018, IntPtr.Zero, cloakProc, Environment.ProcessId, 0, 0); // moved to or from another virtual desktop
        }
        Under();
    }
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] struct BLURBEHIND { public int flags, on; public IntPtr region; public int max; }
    [System.Runtime.InteropServices.DllImport("dwmapi.dll")] static extern int DwmEnableBlurBehindWindow(IntPtr h, ref BLURBEHIND b); [System.Runtime.InteropServices.DllImport("gdi32.dll")] static extern IntPtr CreateRectRgn(int a, int b, int c, int d); [System.Runtime.InteropServices.DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);

    // Clear glass: a pane with a light blur and no colour lies right under this window, as under the dock. The acrylic of Windows is milky and cannot be made clearer.
    protected GlassBackdrop under; bool closing, sampling; double glare; IntPtr cloakHook; SN.WinEventProc cloakProc; DispatcherTimer look; // glare: how much of the background would swallow the text, 0..1
    [System.Runtime.InteropServices.DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")] static extern int AttrInt(IntPtr h, int a, out int v, int s);
    protected bool Cloaked => AttrInt(hwnd, 14, out var c, 4) == 0 && c != 0; // on another virtual desktop

    /// <summary>The colour on the glass. Clear glass darkens (or lightens) by itself where the text would be lost, as on a white page under a dark window.</summary>
    protected void Shade(bool slow)
    {
        double a = dark ? Cfg.FilesTint / 100 : 0.45 + Cfg.FilesTint * 0.0055; if (Cfg.FilesGlass == "Clear") { a = dark ? Cfg.FilesTint / 100 : 0.2 + Cfg.FilesTint * 0.008; a += Math.Max(0, 0.66 - a) * glare; }
        var to = dark ? Color.FromArgb((byte)(Math.Clamp(a, 0, 1) * 255), 24, 24, 28) : Color.FromArgb((byte)(Math.Clamp(a, 0, 1) * 255), 240, 241, 246);
        if (tint.Background is not SolidColorBrush b || b.IsFrozen) tint.Background = b = new SolidColorBrush(to); b.BeginAnimation(SolidColorBrush.ColorProperty, slow ? new System.Windows.Media.Animation.ColorAnimation(to, TimeSpan.FromMilliseconds(260)) : null); if (!slow) b.Color = to;
    }
    /// <summary>What lies behind is judged by the strip of screen around the window; only after it was moved, sized or brought forward.</summary>
    protected async void Sample()
    {
        if (sampling || closing || Cfg.FilesGlass != "Clear" || !SN.IsWindowVisible(hwnd) || SN.IsIconic(hwnd) || Cloaked || SN.DwmGetWindowAttribute(hwnd, 9, out var r, 16) != 0) return; sampling = true; bool d = dark;
        try { var g = await Task.Run(() => Glare(r, d)); if (!closing && g is double v && Math.Abs(v - glare) > 0.04) { glare = v; Shade(true); } } catch (Exception e) { System.Diagnostics.Debug.WriteLine(e); } finally { sampling = false; }
    }
    static double? Glare(SN.RECT r, bool dark)
    {
        const int T = 26, Gap = 10; var v = System.Windows.Forms.SystemInformation.VirtualScreen; var s = new List<double>();
        foreach (var q in new[] { System.Drawing.Rectangle.FromLTRB(r.L, r.T - T - Gap, r.R, r.T - Gap), System.Drawing.Rectangle.FromLTRB(r.L, r.B + Gap, r.R, r.B + Gap + T), System.Drawing.Rectangle.FromLTRB(r.L - T - Gap, r.T, r.L - Gap, r.B), System.Drawing.Rectangle.FromLTRB(r.R + Gap, r.T, r.R + Gap + T, r.B) })
        {
            var p = System.Drawing.Rectangle.Intersect(q, v); if (p.Width < 8 || p.Height < 8) continue; using var big = new System.Drawing.Bitmap(p.Width, p.Height); using (var g = System.Drawing.Graphics.FromImage(big)) g.CopyFromScreen(p.Location, System.Drawing.Point.Empty, p.Size);
            for (int i = 0; i < 60; i++) { var c = big.GetPixel(p.Width > p.Height ? i * p.Width / 60 : (i * 7) % p.Width, p.Width > p.Height ? (i * 7) % p.Height : i * p.Height / 60); s.Add((0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255); }
        }
        if (s.Count == 0) return null; s.Sort(); double m = dark ? s[s.Count * 3 / 4] : 1 - s[s.Count / 4]; double x = Math.Clamp((m - 0.28) / 0.55, 0, 1); return x * x * (3 - 2 * x); // the brighter quarter decides, not the mean
    }
    protected void Under(bool order = true)
    {
        if (closing || hwnd == IntPtr.Zero || Cfg.FilesGlass != "Clear") return; if (!SN.IsWindowVisible(hwnd) || SN.IsIconic(hwnd) || Cloaked) { if (under?.IsVisible == true) under.Hide(); return; }
        if (SN.DwmGetWindowAttribute(hwnd, 9, out var r, 16) != 0) return; if (under == null) { under = new GlassBackdrop { Topmost = false, Below = hwnd, SystemCorners = true, Title = "NovaDock – szkło" }; under.Show(); under.SetKind(false); } else if (!under.IsVisible) { under.Show(); order = true; }
        if (order) under.Reset(); int e = SN.IsZoomed(hwnd) ? 0 : 1; under.Place(new Rect(r.L + e, r.T + e, Math.Max(2, r.R - r.L - 2 * e), Math.Max(2, r.B - r.T - 2 * e)), SN.IsZoomed(hwnd) ? 0 : 8 * SN.Dpi); look.Stop(); look.Start();
    }
    protected virtual void Resized() { }
    protected IntPtr Hook(IntPtr h, int m, IntPtr w, IntPtr l, ref bool done)
    {
        if (m == 0x86 && w == IntPtr.Zero) { done = true; return SN.DefWindowProc(h, m, (IntPtr)1, l); } // glass stays glass when another window is active
        if (m == 0x47) Under((System.Runtime.InteropServices.Marshal.ReadInt32(l, IntPtr.Size * 2 + 16) & 4) == 0); // moved, sized, or another place in the pile of windows
        if (m == 0x232) Resized(); // the mouse let go after moving or sizing
        if (m == 0xA3 && w == (IntPtr)2 && (ResizeMode is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip)) { done = true; WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; } // double click on the bar
        return IntPtr.Zero;
    }
    protected Border Capsule(UIElement c) { var b = new Border { Child = c, Height = 36, CornerRadius = new CornerRadius(18), VerticalAlignment = VerticalAlignment.Center, BorderThickness = new Thickness(0.8), Cursor = Cursors.IBeam }; b.SetResourceReference(Border.BackgroundProperty, "Cap"); b.SetResourceReference(Border.BorderBrushProperty, "Spec"); WindowChrome.SetIsHitTestVisibleInChrome(b, true); return b; }
    protected Border Group(params Border[] b) { var p = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 0, 2, 0) }; foreach (var x in b) p.Children.Add(x); var c = Capsule(p); c.Cursor = Cursors.Arrow; c.Margin = new Thickness(0, 0, 8, 0); return c; }
    protected Border Pane(UIElement c, double r) { var b = new Border { Child = c, CornerRadius = new CornerRadius(r), BorderThickness = new Thickness(0.8) }; b.SetResourceReference(Border.BackgroundProperty, "Panel"); b.SetResourceReference(Border.BorderBrushProperty, "Spec"); return b; }
    protected static void Mark(Border b, bool on) { b.Tag = on; if (on) b.SetResourceReference(Border.BackgroundProperty, "On"); else b.Background = Brushes.Transparent; }
    protected Border Btn(string g, Action a, string tip)
    {
        var b = new Border { Width = 32, Height = 28, CornerRadius = new CornerRadius(14), Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(1, 0, 1, 0), ToolTip = tip, Child = new TextBlock { Text = g, FontFamily = Glyphs, FontSize = 14, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
        b.MouseEnter += (_, _) => { if (b.Tag is not true) b.SetResourceReference(Border.BackgroundProperty, "Hover"); }; b.MouseLeave += (_, _) => { if (b.Tag is not true) b.Background = Brushes.Transparent; }; b.MouseLeftButtonUp += (_, e) => { e.Handled = true; a(); }; WindowChrome.SetIsHitTestVisibleInChrome(b, true); return b;
    }
    readonly List<(Border b, uint dark, uint light)> lamps = new(); protected void Lamps() { foreach (var (b, d, l) in lamps) { uint c = dark ? d : l; b.Background = new SolidColorBrush(Color.FromRgb((byte)(c >> 16), (byte)(c >> 8), (byte)c)); } }
    protected UIElement Lights()
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, Height = 52, Margin = new Thickness(19, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Left }; var gl = new List<TextBlock>();
        void L(uint c, uint c2, string g, Action a)
        {
            var t = new TextBlock { Text = g, FontSize = 9, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -1, 0, 0), Visibility = Visibility.Hidden }; gl.Add(t);
            var b = new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(7), Margin = new Thickness(0, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center, Child = t }; lamps.Add((b, c, c2)); b.MouseLeftButtonUp += (_, _) => a(); WindowChrome.SetIsHitTestVisibleInChrome(b, true); p.Children.Add(b);
        }
        L(0xEE5C54, 0xF57D75, "✕", Close); L(0xFBBF00, 0xFCC623, "–", () => WindowState = WindowState.Minimized); L(0x44BE00, 0x8AD454, "+", () => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized);
        p.MouseEnter += (_, _) => gl.ForEach(x => x.Visibility = Visibility.Visible); p.MouseLeave += (_, _) => gl.ForEach(x => x.Visibility = Visibility.Hidden); return p;
    }
    /// <summary>This window is being closed: first it goes back into its icon. True: it closes itself when it is there.</summary>
    protected bool Shrink()
    {
        if (gone || ShellTest.On && !TestMove || !Moves || !Cfg.Motion || !IsVisible || hwnd == IntPtr.Zero || SN.IsIconic(hwnd) || Cloaked || Left < -10000 || Application.Current?.Dispatcher.HasShutdownStarted == true) return false;
        gone = true; closing = true; Genie.CloseOwn(hwnd, under?.Handle ?? IntPtr.Zero, WindowHome.Find(hwnd), () => Dispatcher.BeginInvoke(Close)); return true;
    }
    internal static bool TestMove;
    /// <summary>A new window stays out of sight until its content is drawn, then it grows out of the icon that was clicked, or out of its tile in the dock.</summary>
    protected void Grow()
    {
        if (ShellTest.On && !TestMove || !Moves || !Cfg.Motion || WindowStartupLocation == WindowStartupLocation.Manual && Left < -10000) return; Genie.Cloak(hwnd, true); bool begun = false;
        void Go() { if (begun) return; begun = true; Genie.OpenOwn(hwnd, WindowHome.Claim(hwnd, "", true)); }
        ContentRendered += (_, _) => Go(); var late = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) }; late.Tick += (_, _) => { late.Stop(); Go(); }; late.Start();
    }
}
