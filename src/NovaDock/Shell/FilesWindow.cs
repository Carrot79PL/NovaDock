using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;

namespace NovaDock;

/// <summary>Process "--files [path]": all Nova Files windows live in one process; a second start only asks the first for a window.</summary>
static class FilesApp
{
    public static string Dir; public static ShellConfig Cfg;
    public static int Run(string[] args)
    {
        string V(string n) { int i = Array.IndexOf(args, n); return i >= 0 && i + 1 < args.Length && !args[i + 1].StartsWith("--") ? args[i + 1] : null; }
        Dir = V("--config-dir") ?? ShellConfig.DefaultDir; var path = V("--files") ?? "home:"; path = path.Trim('"'); if (path.Length == 2 && path[1] == ':') path += "\\"; // Windows passes a drive as "C:\", which reads as an escaped quote
         bool test = args.Contains("--test"); string name = "NovaDock.Files" + (test ? ".Test" : "") + "." + Process.GetCurrentProcess().SessionId;
        using var mtx = new Mutex(true, name, out bool first);
        if (!first)
        {
            return Ask(path == "warm:" ? path + V("--parent") : path, 1500, name) ? 0 : 1;
        }
        Directory.CreateDirectory(Dir); Cfg = ShellConfig.Load(Dir);
        bool warm = path == "warm:"; // kept ready without a window, so that Win+E answers at once
        var app = new Application { ShutdownMode = warm ? ShutdownMode.OnExplicitShutdown : ShutdownMode.OnLastWindowClose }; AppleFont.Use(app); app.Startup += (_, _) => RenderGuard.Start(Dir, "files"); app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/NovaDock;component/MacScroll.xaml") }); ShellApp.Guard(app, Dir, "files");
        if (warm && !Stay(V("--parent"))) return 0;
        app.Startup += async (_, _) =>
        {
            _ = Listen(name); if (!warm) { var f = new FilesWindow(path); f.Show(); SN.Front(f.hwnd); return; }
            var w = new FilesWindow("home:") { ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0 }; w.Show(); await Task.Delay(1500); w.Close(); // loads everything once, out of sight
        };
        app.Run(); return 0;
    }
    /// <summary>Stay ready without a window for as long as the given process runs.</summary>
    static bool Stay(string parent)
    {
        try { var p = Process.GetProcessById(int.Parse(parent)); p.EnableRaisingEvents = true; p.Exited += (_, _) => { ExplorerTakeover.Free(); Application.Current?.Dispatcher.BeginInvoke(Leave); }; Application.Current.ShutdownMode = ShutdownMode.OnExplicitShutdown; return true; } catch { return false; }
    }
    /// <summary>Ends with the last window, never under it; a copy still running finishes first (its thread keeps the process).</summary>
    static void Leave() { var a = Application.Current; if (a.Windows.OfType<FilesWindow>().Any()) a.ShutdownMode = ShutdownMode.OnLastWindowClose; else a.Shutdown(); }
    static string Pipe => "NovaDock.Files." + Process.GetCurrentProcess().SessionId;
    /// <summary>Asks the running Nova Files for a window; false when there is none.</summary>
    public static bool Ask(string path, int ms = 150, string name = null)
    {
        try { SN.AllowSetForegroundWindow(-1); using var c = new NamedPipeClientStream(".", name ?? Pipe, PipeDirection.Out, PipeOptions.CurrentUserOnly); c.Connect(ms); using var w = new StreamWriter(c); w.WriteLine(path); return true; } catch { return false; }
    }
    static async Task Listen(string name)
    {
        while (true)
            try
            {
                using var s = new NamedPipeServerStream(name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await s.WaitForConnectionAsync(); using var r = new StreamReader(s); var p = await r.ReadLineAsync();
                if (p == "cool:") Leave(); else if (p == "rest:") { if (Application.Current.Windows.OfType<FilesWindow>().Any()) GameRest.Set(true, 0); else Leave(); } else if (p?.StartsWith("warm:") == true) { GameRest.Set(false); Stay(p[5..]); } else if (!string.IsNullOrWhiteSpace(p)) { Cfg = ShellConfig.Load(Dir); var w = p == "bin:" ? Application.Current.Windows.OfType<FilesWindow>().FirstOrDefault(x => x.Turn(p)) : null; if (w == null) { w = new FilesWindow(p); w.Show(); } w.Topmost = true; w.Topmost = false; SN.Front(w.hwnd); w.Activate(); }
            }
            catch (IOException) { await Task.Delay(200); }
    }
}

public class FileEntry : INotifyPropertyChanged
{
    public string Path, Extra, From; /* From: where a deleted item was */ public bool IsDir, IsDrive, Hidden; public long Size; public DateTime Modified; public double Box = 84;
    public string Name { get; set; } public string Kind { get; set; } = "";
    public double Used { get; set; } public Visibility DriveVis => IsDrive ? Visibility.Visible : Visibility.Collapsed; public string DriveText => $"{FileOps.Size(Free)} wolne z {FileOps.Size(Size)}"; public long Free;
    public string DateText => IsDrive ? "wolne " + FileOps.Size(Free) : Modified == default ? "" : Modified.ToString("dd.MM.yyyy HH:mm"); public string SizeText => IsDrive ? FileOps.Size(Size) : IsDir ? "" : FileOps.Size(Size);
    public double Fade => Hidden ? 0.5 : 1; public double IconSize => Box;
    ImageSource img; bool thumb, asked;
    public bool OwnIcon; void Ask() { if (asked) return; asked = true; if (FilesApp.Cfg.FilesMacFolders && !OwnIcon && LiveIcon.For(Path, IsDir) is { } k) { Symbol = LiveIcon.Sign(Path, IsDir); if (!LiveIcon.MayHaveThumb(k)) { Live = k; return; } later = k; } if (FilesApp.Cfg.FilesMacFolders && Path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) LiveIcon.Shortcut(Path, (k, s) => Application.Current?.Dispatcher.BeginInvoke(() => { Symbol = s; Live = k; img = null; thumb = false; lnk = true; All(); })); res = Want; Thumbs.Request(Path, res, (i, t) => Application.Current?.Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { if (lnk) return; if (!t && later != null) Live = later; else { img = i; thumb = t; } All(); })); } // only tiles on screen ever ask
    public void Recolour() { asked = false; live = null; later = null; img = null; thumb = false; lnk = false; OwnIcon = IsDir && MacFolder.Custom(new DirectoryInfo(Path)); All(); }
    string later, live; bool lnk; public string Symbol { get; private set; } public string Live { get { Ask(); return live; } private set => live = value; } // animated icon
    public ImageSource Any { get { Ask(); return img; } }
    public ImageSource Icon { get { Ask(); return thumb ? null : img; } }
    int res; int Want => Box * 1.18 * SN.Dpi is var p && p > 560 ? 1024 : p > 270 ? 512 : 256;
    public ImageSource Photo { get { if (thumb && Want > res) { int w = res = Want; Thumbs.Request(Path, w, (i, t) => Application.Current?.Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { if (!t || !thumb || w < res) return; img = i; All(); })); } return thumb ? img : null; } } // a larger tile gets a sharper picture
    double K => !thumb || img == null ? 0 : Math.Min(Box * 1.18 / img.Width, Box / img.Height);
    public double ThumbW => thumb ? img.Width * K : 0; public double ThumbH => thumb ? img.Height * K : 0;
    public event PropertyChangedEventHandler PropertyChanged; public void All() => PropertyChanged?.Invoke(this, new(null));
}

class FilesTab { public string Path; public readonly Stack<string> Back = new(), Fwd = new(); public string Title => Path == "pc:" ? "Ten komputer" : Path == "bin:" ? "Kosz" : Path == "home:" ? "Start" : System.IO.Path.GetFileName(Path.TrimEnd('\\')) is { Length: > 0 } n ? n : Path; }

public partial class FilesWindow : Window
{
    static ShellConfig Cfg => FilesApp.Cfg; static readonly FontFamily Glyphs = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    readonly ObservableCollection<FileEntry> entries = new(); List<FileEntry> all = new(); readonly List<FilesTab> tabs = new(); FilesTab tab; string Cur => tab?.Path ?? "home:";
    readonly ListBox list; readonly StackPanel side = new(), strip = new() { Orientation = Orientation.Horizontal }, crumbs = new() { Orientation = Orientation.Horizontal }; readonly TextBox search, address; readonly TextBlock title, status, empty; readonly Grid root = new(), overlay = new() { Visibility = Visibility.Collapsed }, files = new(); readonly Border addressBox, tint, rowTabs; readonly Canvas bandLayer = new() { IsHitTestVisible = false }; readonly System.Windows.Shapes.Rectangle band;
    readonly Border back, fwd, up, asIcons, asList, infoBtn, infoPanel; Grid listHead; internal IntPtr hwnd; bool dark; string sort = "name"; bool desc; FileSystemWatcher watch; readonly DispatcherTimer refresh; int load; CancellationTokenSource finding;

    /// <summary>"home:" start page, "pc:" drives, "select:FILE" folder of a file with the file selected, or a folder.</summary>
    public FilesWindow(string path)
    {
        Title = "Nova Files"; Width = 1180; Height = 760; MinWidth = 720; MinHeight = 420; WindowStartupLocation = WindowStartupLocation.CenterScreen; Step_(); Background = Brushes.Transparent;
        FontFamily = AppleFont.Ui; FontSize = 13; UseLayoutRounding = true;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/NovaDock;component/Shell/FilesTheme.xaml") });
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 66, GlassFrameThickness = new Thickness(-1), ResizeBorderThickness = new Thickness(6), UseAeroCaptionButtons = false, CornerRadius = new CornerRadius(0) });
        SourceInitialized += (_, _) =>
        {
            hwnd = new WindowInteropHelper(this).Handle; HwndSource.FromHwnd(hwnd).AddHook(Hook);
            SN.SetWindowLong(hwnd, SN.GWL_STYLE, SN.GetWindowLong(hwnd, SN.GWL_STYLE) & ~0x00080000); // no WS_SYSMENU: Windows would draw its own buttons through the glass
            Glass(); Grow();
        };
        StateChanged += (_, _) => root.Margin = new Thickness(WindowState == WindowState.Maximized ? 7 : 0);

        tint = new Border(); root.Children.Add(tint);
        var grid = new Grid(); grid.ColumnDefinitions.Add(new() { Width = new GridLength(236) }); grid.ColumnDefinitions.Add(new()); grid.ColumnDefinitions.Add(new() { Width = GridLength.Auto }); root.Children.Add(grid);

        // sidebar: a pane of glass over the whole height of the window, as in macOS 27.4
        var sp = new DockPanel(); var lights = Lights(); DockPanel.SetDock(lights, Dock.Top); sp.Children.Add(lights);
        sp.Children.Add(new ScrollViewer { Content = side, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(8, 0, 2, 8) }); var pane = Pane(sp, 0); pane.BorderThickness = new Thickness(0, 0, 0.8, 0); grid.Children.Add(pane);

        // toolbar: groups of buttons in glass capsules
        var main = new DockPanel { Margin = new Thickness(4, 0, 0, 0) }; Grid.SetColumn(main, 1); grid.Children.Add(main);
        var bar = new DockPanel { Height = 66, Margin = new Thickness(4, 0, 12, 0) }; DockPanel.SetDock(bar, Dock.Top); main.Children.Add(bar);
        back = Btn("\uE76B", () => Step(tab.Back, tab.Fwd), "Wstecz (Alt+←)"); fwd = Btn("\uE76C", () => Step(tab.Fwd, tab.Back), "Dalej (Alt+→)"); up = Btn("\uE74A", Up, "Folder wyżej (Alt+↑)");
        var nav = Group(back, fwd, up); DockPanel.SetDock(nav, Dock.Left); bar.Children.Add(nav);
        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center }; DockPanel.SetDock(right, Dock.Right); bar.Children.Add(right);
        asIcons = Btn("\uF0E2", () => SetView(false), "Ikony"); asList = Btn("\uE8FD", () => SetView(true), "Lista"); emptyBtn = Group(new Border { Padding = new Thickness(12, 0, 12, 0), Background = Brushes.Transparent, Cursor = Cursors.Hand, Child = new TextBlock { Text = "Opróżnij", FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center } }); emptyBtn.MouseLeftButtonUp += (_, _) => EmptyBin(); emptyBtn.Visibility = Visibility.Collapsed; right.Children.Add(emptyBtn); right.Children.Add(Group(asIcons, asList));
        infoBtn = Btn("\uE946", ToggleInfo, "Informacje o pliku (Ctrl+I)"); right.Children.Add(Group(Btn("\uE8CB", SortMenu, "Sortowanie"), Btn("\uE710", () => NewTab("home:"), "Nowa karta (Ctrl+T)"), infoBtn));
        search = new TextBox { Style = (Style)FindResource("Field"), Width = 132, Margin = new Thickness(6, 0, 12, 0) };
        var sg = new TextBlock { Text = "\uE721", FontFamily = Glyphs, FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), Opacity = 0.6 }; var hint = new TextBlock { Text = "Szukaj", Opacity = 0.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0), IsHitTestVisible = false };
        search.TextChanged += (_, _) => { hint.Visibility = search.Text == "" ? Visibility.Visible : Visibility.Hidden; finding?.Cancel(); Filter(); };
        search.KeyDown += (_, e) => { if (e.Key == Key.Enter) _ = Deep(); else if (e.Key == Key.Escape) { search.Text = ""; list.Focus(); } };
        var find = Capsule(new StackPanel { Orientation = Orientation.Horizontal, Children = { sg, new Grid { Children = { hint, search } } } }); right.Children.Add(find);
        title = new TextBlock { FontSize = 16, FontWeight = FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        var head = new Border { Background = Brushes.Transparent, Margin = new Thickness(10, 0, 10, 0), Child = title, VerticalAlignment = VerticalAlignment.Center };
        address = new TextBox { Style = (Style)FindResource("Field"), Margin = new Thickness(14, 0, 14, 0) };
        address.KeyDown += (_, e) => { if (e.Key == Key.Enter) { var t = Environment.ExpandEnvironmentVariables(address.Text.Trim().Trim('"')); EndAddress(); if (Directory.Exists(t)) Go(t); else if (File.Exists(t)) OpenPath(t); else { status.Text = "Nie ma takiego folderu: " + t; System.Media.SystemSounds.Beep.Play(); } } else if (e.Key == Key.Escape) EndAddress(); };
        address.LostKeyboardFocus += (_, _) => EndAddress();
        addressBox = Capsule(address); addressBox.Margin = new Thickness(6, 0, 10, 0); addressBox.Visibility = Visibility.Collapsed; bar.Children.Add(new Grid { Children = { head, addressBox } });

        rowTabs = new Border { Child = strip, Margin = new Thickness(4, 0, 12, 8), Visibility = Visibility.Collapsed }; DockPanel.SetDock(rowTabs, Dock.Top); main.Children.Add(rowTabs);

        // path bar at the bottom
        var foot = new DockPanel { Margin = new Thickness(4, 6, 12, 10), Height = 30 }; DockPanel.SetDock(foot, Dock.Bottom); main.Children.Add(foot);
        status = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Opacity = 0.65, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(12, 0, 4, 0) }; slider = new SizeSlider(x => Sized(x)) { Margin = new Thickness(6, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center }; DockPanel.SetDock(slider, Dock.Right); foot.Children.Add(slider); DockPanel.SetDock(status, Dock.Right); foot.Children.Add(status);
        var cs = new ScrollViewer { Content = crumbs, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(5, 0, 5, 0) };
        var path_ = Capsule(cs); path_.Height = 30; path_.CornerRadius = new CornerRadius(15); path_.HorizontalAlignment = HorizontalAlignment.Left; path_.Cursor = Cursors.Arrow; foot.Children.Add(path_);

        list = new ListBox { Style = (Style)FindResource("Files"), ItemsSource = entries, AllowDrop = true }; empty = new TextBlock { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.5, FontSize = 15, IsHitTestVisible = false };
        band = new() { RadiusX = 6, RadiusY = 6, Fill = new SolidColorBrush(Color.FromArgb(50, 10, 132, 255)), Stroke = new SolidColorBrush(Color.FromArgb(190, 100, 175, 255)), Visibility = Visibility.Collapsed }; bandLayer.Children.Add(band);
        listHead = Head(); var body = new DockPanel { Margin = new Thickness(0, 0, 6, 0) }; DockPanel.SetDock(listHead, Dock.Top); body.Children.Add(listHead); body.Children.Add(new Grid { Children = { list, empty, bandLayer } });
        files.Children.Add(body); files.Children.Add(home); main.Children.Add(files);
        infoPanel = Pane(infoBody, 16); infoPanel.Width = 264; infoPanel.Margin = new Thickness(0, 8, 8, 8); infoPanel.Visibility = Visibility.Collapsed; Grid.SetColumn(infoPanel, 2); grid.Children.Add(infoPanel);
        root.Children.Add(overlay); Content = root;

        list.SelectionChanged += (_, _) => { Status(); Info(); if (overlay.Visibility == Visibility.Visible && list.SelectedItem != null) Peek(false); };
        list.PreviewMouseLeftButtonDown += Down; list.PreviewMouseMove += Move; list.PreviewMouseLeftButtonUp += Release; list.PreviewMouseRightButtonDown += (_, e) => { var x = At(e); if (x == null) list.UnselectAll(); else if (!list.SelectedItems.Contains(x)) list.SelectedItem = x; list.Focus(); };
        list.MouseRightButtonUp += (_, _) => Menu(); list.DragOver += Over; list.Drop += Dropped; PreviewKeyDown += Keys_;
        PreviewMouseWheel += (_, e) => { if (Keyboard.Modifiers != ModifierKeys.Control) return; e.Handled = true; Wheel(Math.Sign(e.Delta)); };
        PreviewMouseDown += (_, e) => { if (e.ChangedButton == MouseButton.XButton1) Step(tab.Back, tab.Fwd); else if (e.ChangedButton == MouseButton.XButton2) Step(tab.Fwd, tab.Back); };
        later.Tick += (_, _) => Flush(); refresh = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) }; refresh.Tick += (_, _) => { refresh.Stop(); _ = Load(false); };
        SizeChanged += (_, _) => Info();
        IsVisibleChanged += (_, _) => Dispatcher.BeginInvoke(() => Under()); Closing += (_, e) => { if (!e.Cancel && Shrink()) { e.Cancel = true; return; } if (!e.Cancel) { closing = true; under?.Hide(); } };
        Closed += (_, _) => { Flush(); under?.Dispose(); look?.Stop(); if (cloakHook != IntPtr.Zero) SN.UnhookWinEvent(cloakHook); watch?.Dispose(); finding?.Cancel(); pulse.Stop(); Microsoft.Win32.SystemEvents.UserPreferenceChanged -= Pref; }; Microsoft.Win32.SystemEvents.UserPreferenceChanged += Pref;
        InitHome(); Colors_(); Look(); Side();
        if (path.StartsWith("select:")) { focusOn = path[7..]; path = Path.GetDirectoryName(focusOn) ?? "pc:"; }
        NewTab(Valid(path) ? path : "home:");
    }
    static bool Valid(string p) => p is "pc:" or "home:" or "bin:" || Directory.Exists(p);
    void Pref(object s, Microsoft.Win32.UserPreferenceChangedEventArgs e) => Dispatcher.BeginInvoke(() => { if (SN.SystemDark() != dark) { Colors_(); Glass(); } });
    void Save() => Cfg.SaveFiles(FilesApp.Dir);

    // ---------- look ----------
    void Colors_()
    {
        dark = SN.SystemDark(); Lamps(); SolidColorBrush B(uint c) { var b = new SolidColorBrush(Color.FromArgb((byte)(c >> 24), (byte)(c >> 16), (byte)(c >> 8), (byte)c)); b.Freeze(); return b; }
        Foreground = B(dark ? 0xD8FFFFFF : 0xD8000000); Resources["Ink"] = Foreground; Resources["Hover"] = B(dark ? 0x1EFFFFFFu : 0x12000000u); Resources["Select"] = B(dark ? 0x66017DFFu : 0x55017DFFu); Resources["SelectEdge"] = B(0x99017DFF);
        Resources["Cap"] = B(dark ? 0x1FFFFFFFu : 0x99FFFFFFu); Resources["Panel"] = B(dark ? 0x17FFFFFFu : 0x8CFFFFFFu); Resources["On"] = B(dark ? 0x38FFFFFFu : 0x1F000000u); Resources["Edge"] = B(dark ? 0x26FFFFFFu : 0x59FFFFFFu);
        var spec = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0.35, 1) }; foreach (var (o, a2) in new[] { (0.0, dark ? 110 : 255), (0.28, dark ? 28 : 120), (0.72, dark ? 16 : 90), (1.0, dark ? 62 : 200) }) spec.GradientStops.Add(new GradientStop(Color.FromArgb((byte)a2, 255, 255, 255), o)); spec.Freeze(); Resources["Spec"] = spec; // light caught by the edge of the glass
        Shade(false);
    }
    void Glass()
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
    GlassBackdrop under; bool closing, sampling; double glare; IntPtr cloakHook; SN.WinEventProc cloakProc; DispatcherTimer look; // glare: how much of the background would swallow the text, 0..1
    [System.Runtime.InteropServices.DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")] static extern int AttrInt(IntPtr h, int a, out int v, int s);
    bool Cloaked => AttrInt(hwnd, 14, out var c, 4) == 0 && c != 0; // on another virtual desktop

    /// <summary>The colour on the glass. Clear glass darkens (or lightens) by itself where the text would be lost, as on a white page under a dark window.</summary>
    void Shade(bool slow)
    {
        double a = dark ? Cfg.FilesTint / 100 : 0.45 + Cfg.FilesTint * 0.0055; if (Cfg.FilesGlass == "Clear") { a = dark ? Cfg.FilesTint / 100 : 0.2 + Cfg.FilesTint * 0.008; a += Math.Max(0, 0.66 - a) * glare; }
        var to = dark ? Color.FromArgb((byte)(Math.Clamp(a, 0, 1) * 255), 24, 24, 28) : Color.FromArgb((byte)(Math.Clamp(a, 0, 1) * 255), 240, 241, 246);
        if (tint.Background is not SolidColorBrush b || b.IsFrozen) tint.Background = b = new SolidColorBrush(to); b.BeginAnimation(SolidColorBrush.ColorProperty, slow ? new System.Windows.Media.Animation.ColorAnimation(to, TimeSpan.FromMilliseconds(260)) : null); if (!slow) b.Color = to;
    }
    /// <summary>What lies behind is judged by the strip of screen around the window; only after it was moved, sized or brought forward.</summary>
    async void Sample()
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
    void Under(bool order = true)
    {
        if (closing || hwnd == IntPtr.Zero || Cfg.FilesGlass != "Clear") return; if (!SN.IsWindowVisible(hwnd) || SN.IsIconic(hwnd) || Cloaked) { if (under?.IsVisible == true) under.Hide(); return; }
        if (SN.DwmGetWindowAttribute(hwnd, 9, out var r, 16) != 0) return; if (under == null) { under = new GlassBackdrop { Topmost = false, Below = hwnd, SystemCorners = true, Title = "NovaDock – szkło" }; under.Show(); under.SetKind(false); } else if (!under.IsVisible) { under.Show(); order = true; }
        if (order) under.Reset(); int e = SN.IsZoomed(hwnd) ? 0 : 1; under.Place(new Rect(r.L + e, r.T + e, Math.Max(2, r.R - r.L - 2 * e), Math.Max(2, r.B - r.T - 2 * e)), SN.IsZoomed(hwnd) ? 0 : 8 * SN.Dpi); look.Stop(); look.Start();
    }
    IntPtr Hook(IntPtr h, int m, IntPtr w, IntPtr l, ref bool done)
    {
        if (m == 0x86 && w == IntPtr.Zero) { done = true; return SN.DefWindowProc(h, m, (IntPtr)1, l); } // glass stays glass when another window is active
        if (m == 0x47) Under((System.Runtime.InteropServices.Marshal.ReadInt32(l, IntPtr.Size * 2 + 16) & 4) == 0); // moved, sized, or another place in the pile of windows
        if (m == 0xA3 && w == (IntPtr)2 && (ResizeMode is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip)) { done = true; WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; } // double click on the bar
        return IntPtr.Zero;
    }
    void Look()
    {
        double s = Box_; bool l = AsList, pc = Cur == "pc:"; Resources["TileW"] = l ? 400.0 : pc ? Math.Max(190, s + 60) : photos ? s * 1.18 + 20 : s + 44; Resources["TileH"] = l ? 34.0 : s + (pc ? 88 : 54); Slide(); Resources["OneColumn"] = l;
        list.ItemTemplate = (DataTemplate)FindResource(l ? "Row" : "Tile"); listHead.Visibility = l ? Visibility.Visible : Visibility.Collapsed; foreach (var e in all) { e.Box = s; e.All(); }
        foreach (var (b, on) in new[] { (asIcons, !l), (asList, l) }) Mark(b, on);
    }
    Border Capsule(UIElement c) { var b = new Border { Child = c, Height = 36, CornerRadius = new CornerRadius(18), VerticalAlignment = VerticalAlignment.Center, BorderThickness = new Thickness(0.8), Cursor = Cursors.IBeam }; b.SetResourceReference(Border.BackgroundProperty, "Cap"); b.SetResourceReference(Border.BorderBrushProperty, "Spec"); WindowChrome.SetIsHitTestVisibleInChrome(b, true); return b; }
    Border Group(params Border[] b) { var p = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 0, 2, 0) }; foreach (var x in b) p.Children.Add(x); var c = Capsule(p); c.Cursor = Cursors.Arrow; c.Margin = new Thickness(0, 0, 8, 0); return c; }
    Border Pane(UIElement c, double r) { var b = new Border { Child = c, CornerRadius = new CornerRadius(r), BorderThickness = new Thickness(0.8) }; b.SetResourceReference(Border.BackgroundProperty, "Panel"); b.SetResourceReference(Border.BorderBrushProperty, "Spec"); return b; }
    static void Mark(Border b, bool on) { b.Tag = on; if (on) b.SetResourceReference(Border.BackgroundProperty, "On"); else b.Background = Brushes.Transparent; }
    void SetView(bool l) { if (Cur == "home:") return; Keep(Box_, l); Look(); }
    Border Btn(string g, Action a, string tip)
    {
        var b = new Border { Width = 32, Height = 28, CornerRadius = new CornerRadius(14), Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(1, 0, 1, 0), ToolTip = tip, Child = new TextBlock { Text = g, FontFamily = Glyphs, FontSize = 14, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
        b.MouseEnter += (_, _) => { if (b.Tag is not true) b.SetResourceReference(Border.BackgroundProperty, "Hover"); }; b.MouseLeave += (_, _) => { if (b.Tag is not true) b.Background = Brushes.Transparent; }; b.MouseLeftButtonUp += (_, e) => { e.Handled = true; a(); }; WindowChrome.SetIsHitTestVisibleInChrome(b, true); return b;
    }
    readonly List<(Border b, uint dark, uint light)> lamps = new(); void Lamps() { foreach (var (b, d, l) in lamps) { uint c = dark ? d : l; b.Background = new SolidColorBrush(Color.FromRgb((byte)(c >> 16), (byte)(c >> 8), (byte)c)); } }
    UIElement Lights()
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
    Grid Head()
    {
        var g = new Grid { Margin = new Thickness(11, 0, 21, 2), Height = 26 }; var cols = new (double, string, string)[] { (32, "", ""), (0, "Nazwa", "name"), (150, "Zmodyfikowano", "date"), (110, "Rodzaj", "kind"), (90, "Rozmiar", "size") };
        for (int i = 0; i < cols.Length; i++)
        {
            g.ColumnDefinitions.Add(new() { Width = cols[i].Item1 == 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(cols[i].Item1) }); var k = cols[i].Item3; if (k == "") continue;
            var t = new TextBlock { Text = cols[i].Item2, FontSize = 11.5, Opacity = 0.6, Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center, TextAlignment = k == "size" ? TextAlignment.Right : TextAlignment.Left }; t.MouseLeftButtonUp += (_, _) => SortBy(k); Grid.SetColumn(t, i); g.Children.Add(t);
        }
        return g;
    }

    // ---------- sidebar ----------
    void Side()
    {
        side.Children.Clear(); void H(string t) => side.Children.Add(new TextBlock { Text = t, FontSize = 11, FontWeight = FontWeights.SemiBold, Opacity = 0.5, Margin = new Thickness(10, side.Children.Count == 0 ? 0 : 14, 0, 4) });
        string F(Environment.SpecialFolder f) => Environment.GetFolderPath(f); side.Children.Add(Place_("Start", "home:", "\uE80F", null)); H("Ulubione");
        foreach (var (n, p, g) in new[] { ("Pulpit", F(Environment.SpecialFolder.DesktopDirectory), "\uE8FC"), ("Pobrane", SN.Downloads, "\uE896"), ("Dokumenty", F(Environment.SpecialFolder.MyDocuments), "\uE8A5"), ("Obrazy", F(Environment.SpecialFolder.MyPictures), "\uE8B9"), ("Muzyka", F(Environment.SpecialFolder.MyMusic), "\uE8D6"), ("Filmy", F(Environment.SpecialFolder.MyVideos), "\uE8B2") }) if (!string.IsNullOrEmpty(p) && Directory.Exists(p)) side.Children.Add(Place_(n, p, g, null));
        H("Ten komputer"); side.Children.Add(Place_("Wszystkie dyski", "pc:", "\uE7F4", null));
        foreach (var d in DriveInfo.GetDrives()) { try { if (d.IsReady) side.Children.Add(Place_(DriveName(d), d.RootDirectory.FullName, "\uEDA2", 1 - d.AvailableFreeSpace / (double)d.TotalSize)); } catch { } }
        side.Children.Add(Place_("Kosz", "bin:", "\uE74D", null));
    }
    static string DriveName(DriveInfo d) => $"{(string.IsNullOrWhiteSpace(d.VolumeLabel) ? "Dysk" : d.VolumeLabel)} ({d.Name.TrimEnd('\\')})";
    Border Place_(string name, string path, string glyph, double? used)
    {
        var t = new StackPanel { Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Children = { new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 152 } } };
        if (used is { } u) t.Children.Add(new Border { Height = 3, Width = 146, CornerRadius = new CornerRadius(1.5), Background = new SolidColorBrush(Color.FromArgb(50, 128, 128, 128)), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0), Child = new Border { Width = 146 * u, CornerRadius = new CornerRadius(1.5), HorizontalAlignment = HorizontalAlignment.Left, Background = new SolidColorBrush(u > 0.9 ? Color.FromRgb(255, 69, 58) : Color.FromRgb(10, 132, 255)) } });
        var b = new Border { Tag = path, CornerRadius = new CornerRadius(9), Padding = new Thickness(10, 6, 6, 6), Background = Brushes.Transparent, AllowDrop = path == "bin:" || !path.EndsWith(':'), Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { new TextBlock { Text = glyph, FontFamily = Glyphs, FontSize = 15, Foreground = new SolidColorBrush(Color.FromRgb(64, 156, 255)), VerticalAlignment = VerticalAlignment.Center }, t } } };
        b.MouseEnter += (_, _) => { if (!Here(b)) b.SetResourceReference(Border.BackgroundProperty, "Hover"); }; b.MouseLeave += (_, _) => { if (!Here(b)) b.Background = Brushes.Transparent; };
        b.MouseLeftButtonUp += (_, _) => Go(path); b.MouseUp += (_, e) => { if (e.ChangedButton == MouseButton.Middle) NewTab(path); };
        if (path == "bin:") { b.DragOver += (_, e) => { e.Handled = true; e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) && e.AllowedEffects.HasFlag(DragDropEffects.Move) ? DragDropEffects.Move : DragDropEffects.None; }; b.Drop += (_, e) => { e.Handled = true; if (e.Data.GetData(DataFormats.FileDrop) is string[] f) _ = FileOps.Recycle(hwnd, f); e.Effects = DragDropEffects.None; }; return b; }
        b.DragOver += (_, e) => Allow(e, path); b.Drop += (_, e) => Take(e, path); return b;
    }
    bool Here(Border b) => tab != null && string.Equals((string)b.Tag, Cur, StringComparison.OrdinalIgnoreCase);

    // ---------- navigation ----------
    /// <summary>Shows the tab with this place when the window has one (there is only one bin, so one window of it is enough).</summary>
    public bool Turn(string p)
    {
        if (!IsVisible || tabs.FirstOrDefault(x => x.Path == p) is not { } t) return false; if (t != tab) { tab = t; Enter(0); } if (SN.IsIconic(hwnd)) SN.ShowWindow(hwnd, 9); return true;
    }
    void NewTab(string p) { tab = new FilesTab { Path = p }; tabs.Add(tab); Enter(0); }
    void CloseTab(FilesTab t) { int i = tabs.IndexOf(t); tabs.Remove(t); if (tabs.Count == 0) { Close(); return; } if (t == tab) { tab = tabs[Math.Min(i, tabs.Count - 1)]; Enter(0); } else Tabs(); }
    void Go(string p) { if (string.Equals(p, Cur, StringComparison.OrdinalIgnoreCase)) { _ = Load(false); return; } tab.Back.Push(Cur); tab.Fwd.Clear(); tab.Path = p; Enter(1); }
    void Step(Stack<string> from, Stack<string> to) { if (from.Count == 0) return; Leave(from.Peek()); to.Push(Cur); tab.Path = from.Pop(); Enter(to == tab.Fwd ? -1 : 1); }
    void Up() { if (Cur.EndsWith(':')) return; var was = Cur; Leave(Path.GetDirectoryName(Cur.TrimEnd('\\')) ?? "pc:"); Go(Path.GetDirectoryName(Cur.TrimEnd('\\')) ?? "pc:"); focusOn = was; }
    string focusOn;

    void Enter(int dir)
    {
        Flush(); finding?.Cancel(); if (search.Text != "") search.Text = ""; Peek_Close(); Title = tab.Title + " – Nova Files"; title.Text = tab.Title; Tabs(); Crumbs(); ShowHome(Cur == "home:");
        foreach (var b in side.Children.OfType<Border>()) if (Here(b)) b.SetResourceReference(Border.BackgroundProperty, "On"); else b.Background = Brushes.Transparent;
        back.Opacity = tab.Back.Count > 0 ? 1 : 0.3; fwd.Opacity = tab.Fwd.Count > 0 ? 1 : 0.3; up.Opacity = !Cur.EndsWith(':') ? 1 : 0.3;
        watch?.Dispose(); watch = null; BinBar();
        if (!Cur.EndsWith(':')) try { watch = new FileSystemWatcher(Cur) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size, EnableRaisingEvents = true }; FileSystemEventHandler h = (_, _) => Dispatcher.BeginInvoke(() => { refresh.Stop(); refresh.Start(); }); watch.Created += h; watch.Deleted += h; watch.Changed += h; watch.Renamed += (_, _) => h(null, null); } catch { }
        _ = Load(true, dir);
    }

    async Task Load(bool fresh, int dir = 0)
    {
        if (Cur == "home:") { load++; all = new(); entries.Clear(); empty.Text = ""; status.Text = ""; FillHome(fresh); return; }
        int id = ++load; var where = Cur; string err = null; double box = Box_; (double, bool)? view = null; List<FileEntry> got = new();
        await Task.Run(() => { if (fresh) view = FolderView.Get(where, Cfg); try { got = Read(where, box); } catch (UnauthorizedAccessException) { err = "Brak dostępu do tego folderu"; } catch (Exception e) { err = e.Message; } });
        if (id != load || where != Cur) return;
        if (!fresh) { var old = all.ToDictionary(e => e.Path, StringComparer.OrdinalIgnoreCase); got = got.Select(e => old.TryGetValue(e.Path, out var o) && o.Modified == e.Modified && o.Size == e.Size && o.Free == e.Free && o.Hidden == e.Hidden && o.Name == e.Name ? o : e).ToList(); } // keeps thumbnails and selection
        bool ph = Photos(where, got); all = got; if (ph != photos || fresh) { photos = ph; if (fresh) own = view; Look(); } if (fresh) { entries.Clear(); } Filter(); empty.Text = err ?? (all.Count == 0 ? where == "bin:" ? "Kosz jest pusty" : "Folder jest pusty" : "");
        if (fresh)
        {
            Panel_()?.Top(); if (Zoom()) goto shown; var t = new TranslateTransform(dir * 26, dir == 0 ? 12 : 0); list.RenderTransform = t; var ease = new CubicEase { EasingMode = EasingMode.EaseOut }; var d = TimeSpan.FromMilliseconds(260);
            t.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, d) { EasingFunction = ease }); t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, d) { EasingFunction = ease }); list.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, d));
        }
        shown:
        if (focusOn != null) { var f = entries.FirstOrDefault(e => string.Equals(e.Path, focusOn, StringComparison.OrdinalIgnoreCase)); if (f != null) { list.SelectedItem = f; list.ScrollIntoView(f); if (renameNext) { renameNext = false; _ = Dispatcher.BeginInvoke(() => Rename(f), DispatcherPriority.Background); } } focusOn = null; }
        if (fresh) list.Focus();
    }
    bool renameNext;

    static List<FileEntry> Read(string where, double box)
    {
        var r = new List<FileEntry>();
        if (where == "bin:") return TrashBin.Read(box);
        if (where == "pc:")
        {
            foreach (var d in DriveInfo.GetDrives()) try { if (d.IsReady) r.Add(new FileEntry { Path = d.RootDirectory.FullName, Name = DriveName(d), IsDir = true, IsDrive = true, Box = box, Kind = d.DriveType switch { DriveType.Removable => "Wymienny", DriveType.Network => "Sieciowy", DriveType.CDRom => "Płyta", _ => "Dysk" }, Size = d.TotalSize, Free = d.AvailableFreeSpace, Used = 1 - d.AvailableFreeSpace / (double)d.TotalSize }); } catch { }
            return r;
        }
        var o = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.System | (FilesApp.Cfg.FilesHidden ? 0 : FileAttributes.Hidden) }; bool noExt = SN.HideExtensions;
        _ = Directory.GetFileSystemEntries(where, "?", new EnumerationOptions { IgnoreInaccessible = false }); // says "no access" instead of showing an empty folder
        foreach (var i in new DirectoryInfo(where).EnumerateFileSystemInfos("*", o)) r.Add(Make(i, box, noExt));
        return r;
    }
    static FileEntry Make(FileSystemInfo i, double box, bool noExt)
    {
        bool dir = i is DirectoryInfo; var ext = i.Extension.ToLowerInvariant();
        return new FileEntry { Path = i.FullName, Name = !dir && (noExt || ext is ".lnk" or ".url") ? Path.GetFileNameWithoutExtension(i.Name) : i.Name, IsDir = dir, Hidden = (i.Attributes & FileAttributes.Hidden) != 0, Modified = i.LastWriteTime, Size = dir ? 0 : ((FileInfo)i).Length, Box = box, OwnIcon = dir && MacFolder.Custom(i), Kind = dir ? "Folder" : ext.Length > 1 ? ext[1..].ToUpperInvariant() : "Plik" };
    }

    void SortBy(string k) { desc = sort == k && !desc; sort = k; Filter(); }
    void Filter()
    {
        var q = search.Text.Trim(); IEnumerable<FileEntry> e = q == "" ? all : all.Where(x => x.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase));
        int C(FileEntry a, FileEntry b) { if (a.IsDir != b.IsDir) return a.IsDir ? -1 : 1; int c = sort switch { "date" => a.Modified.CompareTo(b.Modified), "size" => a.Size.CompareTo(b.Size), "kind" => string.Compare(a.Kind, b.Kind, StringComparison.CurrentCultureIgnoreCase), _ => 0 }; if (c == 0) c = SN.StrCmpLogicalW(a.Name, b.Name); return desc ? -c : c; }
        var want = e.ToList(); want.Sort(C); Show_(want);
    }
    void Show_(List<FileEntry> want)
    {
        if (!want.SequenceEqual(entries))
        {
            var sel = list.SelectedItems.Cast<FileEntry>().Select(x => x.Path).ToHashSet(StringComparer.OrdinalIgnoreCase); list.ItemsSource = null; entries.Clear(); foreach (var x in want) entries.Add(x); list.ItemsSource = entries;
            if (sel.Count is > 0 and < 2000) foreach (var x in entries) if (sel.Contains(x.Path)) list.SelectedItems.Add(x);
        }
        Status();
    }
    /// <summary>Enter in the search box: also look in subfolders.</summary>
    async Task Deep()
    {
        var q = search.Text.Trim(); if (q == "" || Cur.EndsWith(':')) return; finding?.Cancel(); var ct = (finding = new()).Token; var where = Cur; status.Text = "Szukam w podfolderach…"; double box = Box_; bool noExt = SN.HideExtensions, cut = false;
        List<FileEntry> r; try { r = await Task.Run(() => { var l = new List<FileEntry>(); foreach (var i in new DirectoryInfo(where).EnumerateFileSystemInfos("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.System | FileAttributes.Hidden })) { ct.ThrowIfCancellationRequested(); if (i.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase)) { l.Add(Make(i, box, noExt)); if (l.Count >= 2000) { cut = true; break; } } } return l; }, ct); } catch (OperationCanceledException) { return; } catch (Exception e) { status.Text = e.Message; return; }
        if (ct.IsCancellationRequested || where != Cur) return; Show_(r); empty.Text = r.Count == 0 ? "Nic nie znaleziono" : ""; status.Text = $"Znaleziono: {r.Count}{(cut ? " (pokazuję pierwsze 2000)" : "")} – także w podfolderach";
    }
    static string Count(int n) => n == 1 ? "1 element" : n % 10 is >= 2 and <= 4 && n % 100 is < 12 or > 14 ? $"{n} elementy" : $"{n} elementów";
    void Status()
    {
        if (Cur == "home:") { status.Text = ""; return; }
        var s = list.SelectedItems.Cast<FileEntry>().ToList(); string t = Count(entries.Count); if (s.Count > 0) { long b = s.Where(x => !x.IsDir).Sum(x => x.Size); t += $"   ·   zaznaczono {s.Count}" + (b > 0 ? $" ({FileOps.Size(b)})" : ""); }
        if (InBin && s.Count == 1 && s[0].From != null) t += "   ·   było w: " + Path.GetDirectoryName(s[0].From); if (!Cur.EndsWith(':') && Cur.Length > 2 && Cur[1] == ':') try { t += $"   ·   wolne {FileOps.Size(new DriveInfo(Cur[..1]).AvailableFreeSpace)}"; } catch { } status.Text = t; if (all.Count > 0) empty.Text = entries.Count == 0 ? InBin ? "Brak pasujących" : "Brak pasujących – Enter szuka w podfolderach" : "";
    }
    void Tabs()
    {
        rowTabs.Visibility = tabs.Count > 1 ? Visibility.Visible : Visibility.Collapsed; strip.Children.Clear();
        foreach (var t in tabs)
        {
            var me = t; var x = new TextBlock { Text = "\uE711", FontFamily = Glyphs, FontSize = 9, Opacity = 0.6, Padding = new Thickness(8, 4, 2, 4), VerticalAlignment = VerticalAlignment.Center }; x.MouseLeftButtonUp += (_, e) => { e.Handled = true; CloseTab(me); };
            var b = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(13, 6, 9, 6), Margin = new Thickness(0, 0, 5, 0), Background = Brushes.Transparent, Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { new TextBlock { Text = t.Title, MaxWidth = 150, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center }, x } } }; b.SetResourceReference(Border.BackgroundProperty, t == tab ? "Cap" : "Hover");
            b.MouseLeftButtonUp += (_, _) => { if (tab != me) { tab = me; Enter(0); } }; b.MouseUp += (_, e) => { if (e.ChangedButton == MouseButton.Middle) CloseTab(me); }; strip.Children.Add(b);
        }
    }
    void Crumbs()
    {
        crumbs.Children.Clear(); var parts = new List<(string, string)> { Cur == "home:" ? ("Start", "home:") : Cur == "bin:" ? ("Kosz", "bin:") : ("Ten komputer", "pc:") };
        if (!Cur.EndsWith(':')) { var st = new List<(string, string)>(); for (var p = Cur; p != null; p = Path.GetDirectoryName(p.TrimEnd('\\') is { Length: > 2 } q ? q : p)) st.Insert(0, (Path.GetFileName(p.TrimEnd('\\')) is { Length: > 0 } n ? n : p.TrimEnd('\\'), p)); parts.AddRange(st); }
        for (int i = 0; i < parts.Count; i++)
        {
            var (n, p) = parts[i]; if (i > 0) crumbs.Children.Add(new TextBlock { Text = "\uE76C", FontFamily = Glyphs, FontSize = 9, Opacity = 0.45, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(1, 1, 1, 0) });
            var b = new Border { CornerRadius = new CornerRadius(11), Padding = new Thickness(8, 3, 8, 4), Background = Brushes.Transparent, Cursor = Cursors.Hand, Child = new TextBlock { Text = n, FontWeight = i == parts.Count - 1 ? FontWeights.SemiBold : FontWeights.Normal }, AllowDrop = !p.EndsWith(':') };
            b.MouseEnter += (_, _) => b.SetResourceReference(Border.BackgroundProperty, "Hover"); b.MouseLeave += (_, _) => b.Background = Brushes.Transparent; b.MouseLeftButtonUp += (_, e) => { e.Handled = true; Go(p); }; b.DragOver += (_, e) => Allow(e, p); b.Drop += (_, e) => Take(e, p); crumbs.Children.Add(b);
        }
        Dispatcher.BeginInvoke(() => (crumbs.Parent as ScrollViewer)?.ScrollToRightEnd(), DispatcherPriority.Loaded);
    }
    void EditAddress() { address.Text = Cur.EndsWith(':') ? "" : Cur; addressBox.Visibility = Visibility.Visible; title.Visibility = Visibility.Hidden; address.Focus(); address.SelectAll(); }
    void EndAddress() { addressBox.Visibility = Visibility.Collapsed; title.Visibility = Visibility.Visible; }
    TilePanel Panel_() { DependencyObject F(DependencyObject o) { for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) { var c = VisualTreeHelper.GetChild(o, i); if (c is TilePanel) return c; if (F(c) is { } r) return r; } return null; } return F(list) as TilePanel; }

    // ---------- mouse: open, select, rubber band, drag ----------
    Point downAt; FileEntry downOn; bool banding, soloOnUp; HashSet<FileEntry> bandBase;
    FileEntry At(MouseEventArgs e) { var o = e.OriginalSource as DependencyObject; while (o != null && o is not ListBoxItem && o != list) o = o is Visual ? VisualTreeHelper.GetParent(o) : LogicalTreeHelper.GetParent(o); return (o as ListBoxItem)?.DataContext as FileEntry; }
    static bool OnBar(MouseEventArgs e) { var o = e.OriginalSource as DependencyObject; while (o is Visual) { if (o is System.Windows.Controls.Primitives.ScrollBar) return true; o = VisualTreeHelper.GetParent(o); } return false; }
    void Down(object s, MouseButtonEventArgs e)
    {
        if (OnBar(e)) return; downAt = e.GetPosition(list); downOn = At(e); soloOnUp = false; bool mod = Keyboard.Modifiers != ModifierKeys.None;
        if (downOn == null) { if (!mod) list.UnselectAll(); banding = true; bandBase = list.SelectedItems.Cast<FileEntry>().ToHashSet(); list.CaptureMouse(); list.Focus(); e.Handled = true; return; }
        if (e.ClickCount == 2 && !mod) { e.Handled = true; var x = downOn; downOn = null; OpenEntry(x); return; }
        if (!mod && list.SelectedItems.Contains(downOn)) { soloOnUp = true; list.Focus(); e.Handled = true; } // keep the whole selection: this may be the start of a drag
    }
    void Move(object s, MouseEventArgs e)
    {
        var p = e.GetPosition(list);
        if (banding)
        {
            var r = new Rect(downAt, p); band.Visibility = Visibility.Visible; Canvas.SetLeft(band, r.X); Canvas.SetTop(band, r.Y); band.Width = r.Width; band.Height = r.Height; var tp = Panel_(); if (tp == null) return;
            for (int i = 0; i < entries.Count; i++) { var tr = tp.TileRect(i); if (tr.Bottom < -tp.ViewportHeight || tr.Top > 2 * tp.ViewportHeight) continue; bool on = bandBase.Contains(entries[i]) || tr.IntersectsWith(r), is_ = list.SelectedItems.Contains(entries[i]); if (on && !is_) list.SelectedItems.Add(entries[i]); else if (!on && is_) list.SelectedItems.Remove(entries[i]); }
            return;
        }
        if (downOn == null || e.LeftButton != MouseButtonState.Pressed || (p - downAt).Length < 6 || Cur.EndsWith(':')) return;
        var f = Sel(); downOn = null; soloOnUp = false; if (f.Length == 0) return; try { DragDrop.DoDragDrop(list, FileOps.Data(f, false), DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link); } catch { }
    }
    void Release(object s, MouseButtonEventArgs e) { if (banding) { banding = false; band.Visibility = Visibility.Collapsed; list.ReleaseMouseCapture(); } if (soloOnUp && downOn != null) { var x = downOn; list.UnselectAll(); list.SelectedItem = x; } downOn = null; soloOnUp = false; }
    string[] Sel() => list.SelectedItems.Cast<FileEntry>().Where(x => !x.IsDrive && x.From == null).Select(x => x.Path).ToArray();
    string Target(DragEventArgs e) { var o = e.OriginalSource as DependencyObject; while (o != null && o is not ListBoxItem && o != list) o = o is Visual ? VisualTreeHelper.GetParent(o) : LogicalTreeHelper.GetParent(o); var x = (o as ListBoxItem)?.DataContext as FileEntry; return x?.IsDir == true ? x.Path : Cur; }
    static void Allow(DragEventArgs e, string dir) { e.Handled = true; e.Effects = DragDropEffects.None; if (dir.EndsWith(':') || !e.Data.GetDataPresent(DataFormats.FileDrop)) return; var f = (string[])e.Data.GetData(DataFormats.FileDrop); if (f.Any(x => string.Equals(x, dir, StringComparison.OrdinalIgnoreCase))) return; var k = FileOps.EffectFor(f, dir, e.KeyStates, e.AllowedEffects); if (k == DragDropEffects.Move && f.All(x => string.Equals(Path.GetDirectoryName(x), dir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))) k = DragDropEffects.None; e.Effects = k; }
    void Take(DragEventArgs e, string dir) { Allow(e, dir); if (e.Effects == DragDropEffects.None) return; var f = (string[])e.Data.GetData(DataFormats.FileDrop); bool copy = e.Effects == DragDropEffects.Copy; _ = copy ? FileOps.Copy(hwnd, f, dir) : FileOps.Move(hwnd, f, dir); e.Effects = copy ? DragDropEffects.Copy : DragDropEffects.None; }
    void Over(object s, DragEventArgs e) => Allow(e, Target(e));
    void Dropped(object s, DragEventArgs e) => Take(e, Target(e));

    void OpenEntry(FileEntry x) { if (x.From != null) { Peek(true); return; } var at = IconAt(x); if (x.IsDir) { grow = at; Go(x.Path); } else OpenPath(x.Path, at); }
    void OpenPath(string p, Rect at = default)
    {
        if (p.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) try { dynamic sh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")); string t = sh.CreateShortcut(p).TargetPath; if (Directory.Exists(t)) { grow = at; Go(t); return; } } catch { }
        Left_(p, at); FileOps.Open(p, false);
    }

    // ---------- keyboard, menu ----------
    void Keys_(object s, KeyEventArgs e)
    {
        if (e.OriginalSource is TextBox) return; bool ctrl = Keyboard.Modifiers == ModifierKeys.Control, alt = Keyboard.Modifiers == ModifierKeys.Alt; var k = e.Key == Key.System ? e.SystemKey : e.Key; var one = list.SelectedItem as FileEntry;
        switch (k)
        {
            case Key.Space when one != null: if (overlay.Visibility == Visibility.Visible) Peek_Close(); else Peek(true); break;
            case Key.Escape: if (overlay.Visibility == Visibility.Visible) Peek_Close(); else list.UnselectAll(); break;
            case Key.Enter when one != null: foreach (var x in list.SelectedItems.Cast<FileEntry>().ToList()) { OpenEntry(x); if (x.IsDir) break; } break;
            case Key.Back: case Key.Left when alt: Step(tab.Back, tab.Fwd); break; case Key.Right when alt: Step(tab.Fwd, tab.Back); break; case Key.Up when alt: Up(); break;
            case Key.Delete when InBin: EraseNow(Picked()); break; case Key.F2 when one is { IsDrive: false, From: null }: Rename(one); break; case Key.H when ctrl: HiddenToo(); break; case Key.OemPeriod when Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift): HiddenToo(); break; case Key.F5: Side(); _ = Load(false); break; case Key.Delete when Sel().Length > 0: _ = FileOps.Recycle(hwnd, Sel()); break;
            case Key.C when ctrl: FileOps.ToClipboard(Sel(), false); break; case Key.X when ctrl: FileOps.ToClipboard(Sel(), true); break; case Key.V when ctrl && !Cur.EndsWith(':'): _ = FileOps.Paste(hwnd, Cur); break;
            case Key.I when ctrl: ToggleInfo(); break; case Key.T when ctrl: NewTab("home:"); break; case Key.W when ctrl: CloseTab(tab); break; case Key.N when ctrl: new FilesWindow(Cur).Show(); break; case Key.N when Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift): NewFolder(); break;
            case Key.L when ctrl: EditAddress(); break; case Key.F when ctrl: search.Focus(); break; case Key.Tab when ctrl: tab = tabs[(tabs.IndexOf(tab) + 1) % tabs.Count]; Enter(0); break;
            case Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End or Key.PageUp or Key.PageDown when Keyboard.Modifiers is ModifierKeys.None or ModifierKeys.Shift && entries.Count > 0:
                var tp = Panel_(); int i = list.SelectedIndex, n = Math.Max(1, tp?.PerRow ?? 1), page = tp?.PerPage ?? 1; if (AsList && k is Key.Left or Key.Right) return;
                int to = Math.Clamp(i < 0 ? 0 : k switch { Key.Left => i - 1, Key.Right => i + 1, Key.Up => i - n < 0 ? i : i - n, Key.Down => i + n > entries.Count - 1 ? (i / n == (entries.Count - 1) / n ? i : entries.Count - 1) : i + n, Key.Home => 0, Key.End => entries.Count - 1, Key.PageUp => i - page, _ => i + page }, 0, entries.Count - 1);
                if (Keyboard.Modifiers == ModifierKeys.Shift) { for (int j = Math.Min(i, to); j <= Math.Max(i, to); j++) if (j >= 0 && !list.SelectedItems.Contains(entries[j])) list.SelectedItems.Add(entries[j]); } else list.SelectedIndex = to; list.ScrollIntoView(entries[to]); break;
            default: return;
        }
        e.Handled = true;
    }
    void NewFolder() { if (Cur.EndsWith(':')) return; try { var p = FileOps.Unique(Cur, "Nowy folder", ""); Directory.CreateDirectory(p); focusOn = p; renameNext = true; refresh.Stop(); refresh.Start(); } catch (Exception e) { status.Text = e.Message; } }
    internal void TestName(string n) { if (all.FirstOrDefault(e => e.Name == n) is { } x) Rename(x); }
    void Rename(FileEntry x)
    {
        if (x.IsDrive || list.ItemContainerGenerator.ContainerFromItem(x) is not FrameworkElement c) return; var r = c.TransformToAncestor(root).TransformBounds(new Rect(c.RenderSize)); bool l = AsList;
        var real = Path.GetFileName(x.Path); string ext = real != x.Name && !x.IsDir ? Path.GetExtension(real) : ""; var host = new Canvas();
        static IEnumerable<TextBlock> Words(DependencyObject o) { for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) { var k = VisualTreeHelper.GetChild(o, i); if (k is TextBlock t) yield return t; foreach (var z in Words(k)) yield return z; } }
        if (Words(c).FirstOrDefault(t => t.Text == x.Name) is not { } old) return; var at = old.TransformToAncestor(root).TransformBounds(new Rect(old.RenderSize)); int dot = x.IsDir ? -1 : x.Name.LastIndexOf('.'); old.Visibility = Visibility.Hidden; root.Children.Add(host);
        host.Children.Add(new NameBox(x.Name, l ? at.X : at.X + at.Width / 2, at.Y, l ? Math.Max(160, at.Width) : r.Width + 40, l ? old.FontSize : 12.3, l, dark, dot > 0 ? dot : x.Name.Length, End));
        void End(string text) { old.Visibility = Visibility.Visible; root.Children.Remove(host); list.Focus(); if (text == null || text == x.Name) return; var err = FileOps.Rename(x.Path, text + ext, out var np); if (err != null) { status.Text = err; System.Media.SystemSounds.Beep.Play(); } else { focusOn = np; refresh.Stop(); refresh.Start(); } }
    }

    void Menu()
    {
        var look = DockConfig.LiquidGlass(dark); if (ConfigStore.TryRead(Path.Combine(FilesApp.Dir, "settings.json"), out var dc)) look = dc; var cm = new ContextMenu(); DockWindow.StyleMenu(cm, look); SN.GetCursorPos(out var scr); var s = Sel(); var one = list.SelectedItem as FileEntry;
        MenuItem A(ItemsControl to, string t, Action a, bool on = true, bool? chk = null) { var m = new MenuItem { Header = t, IsEnabled = on, IsChecked = chk == true }; if (a != null) m.Click += (_, _) => a(); to.Items.Add(m); return m; }
        void Native(string[] p, Action ren) => Dispatcher.BeginInvoke(() => NativeMenu.Show(HwndSource.FromHwnd(hwnd), p, scr.X, scr.Y, ren), DispatcherPriority.ApplicationIdle);
        if (InBin) BinMenu(cm, A);
        else if (one != null)
        {
            A(cm, "Otwórz", () => OpenEntry(one)); if (one.IsDir) A(cm, "Otwórz w nowej karcie", () => NewTab(one.Path)); A(cm, "Szybki podgląd (spacja)", () => Peek(true)); cm.Items.Add(new Separator());
            if (s.Length > 0) { A(cm, "Wytnij", () => FileOps.ToClipboard(s, true)); A(cm, "Kopiuj", () => FileOps.ToClipboard(s, false)); A(cm, "Kopiuj ścieżkę", () => { try { Clipboard.SetText(string.Join("\r\n", s)); } catch { } }); if (s.Length == 1) A(cm, "Zmień nazwę", () => Rename(one)); A(cm, "Przenieś do kosza", () => _ = FileOps.Recycle(hwnd, s)); cm.Items.Add(new Separator()); }
            if (s.Length == 1 && (Wallpaper.Fits(one.Path) || Wallpaper.Film(one.Path) && Cfg.Desktop)) { A(cm, "Ustaw jako tło pulpitu", () => { Cfg.PlexusOff = true; Cfg.VideoWall = Wallpaper.Film(one.Path) ? one.Path : ""; Save(); status.Text = (Cfg.VideoWall == "" ? Wallpaper.Picture(one.Path) : null) ?? "Ustawiono tło pulpitu: " + one.Name; }); cm.Items.Add(new Separator()); }
            var dirs = list.SelectedItems.OfType<FileEntry>().Where(x => x.IsDir && !x.IsDrive).ToList();
            if (dirs.Count > 0 && Cfg.FilesMacFolders) { cm.Items.Add(new SwatchRow(FolderColor.Get(dirs[0].Path), Foreground, k => { foreach (var x in dirs) { if (FolderColor.Set(x.Path, k) is { } err) { status.Text = err; System.Media.SystemSounds.Beep.Play(); } x.Recolour(); } Info(); })); cm.Items.Add(new Separator()); }
            A(cm, "Właściwości", () => NativeMenu.Properties(one.Path, hwnd)); A(cm, "Więcej opcji Windows…", () => Native(s.Length > 0 ? s : new[] { one.Path }, () => Dispatcher.BeginInvoke(() => Rename(one))));
        }
        else
        {
            bool real = !Cur.EndsWith(':'); A(cm, "Nowy folder", NewFolder, real); A(cm, "Wklej", () => _ = FileOps.Paste(hwnd, Cur), real && FileOps.CanPaste()); cm.Items.Add(new Separator()); var so = A(cm, "Sortuj według", null); foreach (var (t, k) in new[] { ("Nazwa", "name"), ("Data", "date"), ("Rodzaj", "kind"), ("Rozmiar", "size") }) A(so, t, () => SortBy(k), true, sort == k);
            A(cm, "Lista", () => SetView(!AsList), true, AsList); A(cm, "Pokaż ukryte pliki (Ctrl+H)", HiddenToo, true, Cfg.FilesHidden); A(cm, "Odśwież", () => _ = Load(false)); cm.Items.Add(new Separator());
            A(cm, "Otwórz w terminalu", () => { try { Process.Start(new ProcessStartInfo("wt.exe", $"-d \"{Cur.TrimEnd('\\')}\\.\"") { UseShellExecute = true }); } catch { Process.Start(new ProcessStartInfo("powershell.exe") { UseShellExecute = true, WorkingDirectory = Cur }); } }, real); A(cm, "Otwórz w Eksploratorze Windows", () => FileHandler.Windows(real ? $"\"{Cur}\"" : "shell:MyComputerFolder")); if (real) A(cm, "Właściwości folderu", () => NativeMenu.Properties(Cur, hwnd));
        }
        cm.PlacementTarget = list; cm.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint; cm.IsOpen = true;
    }

    // ---------- quick look ----------
    MediaElement player; int peek;
    void Peek(bool animate)
    {
        if (list.SelectedItem is not FileEntry x) return; int id = ++peek; player?.Close(); player = null; overlay.Children.Clear();
        var shade = new Border { Background = new SolidColorBrush(Color.FromArgb(120, 0, 0, 0)) }; shade.MouseLeftButtonUp += (_, _) => Peek_Close(); overlay.Children.Add(shade);
        var body = new Grid(); var title = new TextBlock { Text = x.Name, FontWeight = FontWeights.SemiBold, FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center }; var info = new TextBlock { Text = string.Join("   ·   ", new[] { x.Kind, x.SizeText, x.DateText }.Where(t => t != "")), Opacity = 0.6, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
        var head = new DockPanel { Height = 44, Margin = new Thickness(18, 0, 18, 0) }; DockPanel.SetDock(info, Dock.Right); head.Children.Add(info); head.Children.Add(title); var dp = new DockPanel(); DockPanel.SetDock(head, Dock.Top); dp.Children.Add(head); dp.Children.Add(body);
        var z = new ScaleTransform(1, 1); var box = new Border { CornerRadius = new CornerRadius(18), Background = new SolidColorBrush(dark ? Color.FromArgb(246, 30, 30, 33) : Color.FromArgb(250, 250, 250, 252)), BorderBrush = new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)), BorderThickness = new Thickness(0.8), Child = dp, MinWidth = 420, MaxWidth = Math.Max(420, ActualWidth - 140), MaxHeight = Math.Max(300, ActualHeight - 110), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, RenderTransform = z, RenderTransformOrigin = new Point(0.5, 0.5) }; overlay.Children.Add(box);
        overlay.Visibility = Visibility.Visible; if (animate) { var e = new BackEase { Amplitude = 0.35, EasingMode = EasingMode.EaseOut }; foreach (var p in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty }) z.BeginAnimation(p, new DoubleAnimation(0.86, 1, TimeSpan.FromMilliseconds(280)) { EasingFunction = e }); overlay.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160))); }
        var kind = x.IsDir ? "" : FileOps.Kind(x.Path, false); var ext = Path.GetExtension(x.Path).ToLowerInvariant();
        void Big() { var im = new Image { MaxWidth = 512, MaxHeight = 512, Margin = new Thickness(24, 0, 24, 24), Stretch = Stretch.Uniform }; body.Children.Add(im); Thumbs.Request(x.Path, 512, (s, _) => Dispatcher.BeginInvoke(() => { if (id == peek) im.Source = s; })); }
        if (kind is "Filmy" or "Muzyka") { player = new MediaElement { Source = new Uri(x.Path), LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Close, Margin = new Thickness(0, 0, 0, 18), MinHeight = 60 }; player.MediaFailed += (_, _) => { if (id == peek) { body.Children.Clear(); Big(); } }; if (kind == "Muzyka") Big(); body.Children.Add(player); player.Play(); }
        else if (kind == "Obrazy" && ext != ".svg") Task.Run(() => { try { var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.DecodePixelWidth = 2000; b.UriSource = new Uri(x.Path); b.EndInit(); b.Freeze(); return b; } catch { return null; } }).ContinueWith(t => Dispatcher.BeginInvoke(() => { if (id != peek) return; if (t.Result == null) Big(); else body.Children.Add(new Image { Source = t.Result, Margin = new Thickness(0, 0, 0, 18), StretchDirection = StretchDirection.DownOnly }); }));
        else if (ext is ".txt" or ".md" or ".log" or ".json" or ".xml" or ".cs" or ".cpp" or ".h" or ".js" or ".ts" or ".py" or ".ini" or ".csv" or ".html" or ".css" or ".yml" or ".yaml" or ".ps1" or ".bat" or ".cmd" or ".rdp") { string t; try { using var f = new FileStream(x.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite); using var r = new StreamReader(f); var b = new char[60000]; int n = r.ReadBlock(b); t = new string(b, 0, n) + (r.Peek() >= 0 ? "\n…" : ""); } catch (Exception e) { t = e.Message; } body.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(18, 0, 10, 16), Content = new TextBlock { Text = t, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Width = 680 } }); }
        else Big();
    }
    void Peek_Close() { if (overlay.Visibility != Visibility.Visible) return; peek++; player?.Close(); player = null; overlay.Visibility = Visibility.Collapsed; overlay.Children.Clear(); list.Focus(); }

    // ---------- test hooks ----------
    internal async void TestSelectLater(string n) { await Task.Delay(700); TestSelect(n, false); }
    internal void TestSelect(string name, bool look) { var x = entries.FirstOrDefault(e => e.Name.Contains(name)); if (x == null) return; list.SelectedItem = x; if (look) Peek(false); }
}
