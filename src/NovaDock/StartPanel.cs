using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;

namespace NovaDock;

/// <summary>A program from the list of Windows (shell:AppsFolder): classic ones and those from the Store.</summary>
public sealed class StartApp : INotifyPropertyChanged
{
    public string Name { get; init; } public string Id { get; init; } internal string Plain; ImageSource img;
    public ImageSource Img { get => img; set { img = value; PropertyChanged?.Invoke(this, new(nameof(Img))); } }
    public event PropertyChangedEventHandler PropertyChanged; public override string ToString() => Name; // what a screen reader says
}

static class StartApps
{
    static readonly object gate = new(); static List<StartApp> all = new(); static bool reading; public static event Action Changed;
    public static List<StartApp> All { get { lock (gate) return all; } }

    /// <summary>Lower case without the Polish marks, so that "zolw" finds "Żółw".</summary>
    public static string Plain(string s) => new string(s.ToLowerInvariant().Replace('ł', 'l').Normalize(System.Text.NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());

    /// <summary>Not programs: pages, manuals, and the uninstallers (Settings has those).</summary>
    static bool Junk(string name, string id)
    {
        if (id.StartsWith("http:", StringComparison.OrdinalIgnoreCase) || id.StartsWith("https:", StringComparison.OrdinalIgnoreCase)) return true;
        string ext = id.LastIndexOf('.') is var i && i > 0 ? id[i..].ToLowerInvariant() : ""; if (ext is ".htm" or ".html" or ".chm" or ".txt" or ".pdf" or ".url" or ".rtf" or ".md") return true;
        var n = Plain(name); return n.StartsWith("uninstall") || n.StartsWith("odinstaluj") || n.StartsWith("deinstal");
    }

    /// <summary>Reads the list and then the icons, on a quiet thread of its own. Icons already known are kept.</summary>
    public static void Refresh()
    {
        lock (gate) { if (reading) return; reading = true; }
        var t = new Thread(() =>
        {
            try
            {
                var old = All.ToDictionary(a => a.Id); var now = new List<StartApp>(); dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")); dynamic items = shell.NameSpace("shell:AppsFolder").Items(); int n = items.Count;
                for (int i = 0; i < n; i++) { dynamic x = items.Item(i); string name = x.Name, id = x.Path; if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(id) || Junk(name, id) || now.Any(a => a.Id == id)) continue; now.Add(old.TryGetValue(id, out var o) && o.Name == name ? o : new StartApp { Name = name, Id = id, Plain = Plain(name) }); }
                now = now.OrderBy(a => a.Name, StringComparer.Create(CultureInfo.CurrentUICulture, true)).ToList(); bool same; lock (gate) { same = now.Select(a => a.Id + a.Name).SequenceEqual(all.Select(a => a.Id + a.Name)); if (!same && now.Count > 0) all = now; }
                if (!same) Changed?.Invoke();
                foreach (var a in All.Where(a => a.Img == null)) a.Img = Bare(IconLoader.Shell(@"shell:AppsFolder\" + a.Id, 96)) ?? IconLoader.Letter(a.Name);
            }
            catch { }
            finally { lock (gate) reading = false; }
        }) { IsBackground = true, Name = "list of programs", Priority = ThreadPriority.BelowNormal };
        t.SetApartmentState(ApartmentState.STA); t.Start();
    }

    /// <summary>A program with small icons only gets from Windows a small picture in the middle of a thin frame: the middle is enough.</summary>
    static ImageSource Bare(ImageSource i)
    {
        if (i is not System.Windows.Media.Imaging.BitmapSource b || b.PixelWidth != 96 || b.PixelHeight != 96 || b.Format.BitsPerPixel != 32) return i; var p = new byte[96 * 96 * 4]; b.CopyPixels(p, 96 * 4, 0); int A(int x, int y) => p[(y * 96 + x) * 4 + 3];
        bool Clear(int d) { for (int k = d; k < 96 - d; k++) if (A(k, d) > 8 || A(k, 95 - d) > 8 || A(d, k) > 8 || A(95 - d, k) > 8) return false; return true; }
        bool Line(int d) { for (int k = 8; k < 88; k++) if (A(k, d) < 40 || A(k, 95 - d) < 40 || A(d, k) < 40 || A(95 - d, k) < 40) return false; return true; }
        int f = Line(0) ? 0 : Line(1) ? 1 : Line(2) ? 2 : -1; if (f < 0 || !Enumerable.Range(f + 1, 5).Any(Clear)) return i; int far = 0; for (int y = f + 6; y < 90 - f; y++) for (int x = f + 6; x < 90 - f; x++) if (A(x, y) > 8) far = Math.Max(far, Math.Max(Math.Abs(2 * x - 95), Math.Abs(2 * y - 95)) / 2 + 1);
        int w = Math.Clamp(far + 5, 20, 46 - f); var c = new System.Windows.Media.Imaging.CroppedBitmap(b, new Int32Rect(48 - w, 48 - w, 2 * w, 2 * w)); c.Freeze(); return c;
    }

    /// <summary>Names that begin with the words first, then those with a word that does, then the rest.</summary>
    public static List<StartApp> Find(string q)
    {
        q = Plain(q.Trim()); if (q == "") return All;
        int Rank(string p) => p.StartsWith(q) ? 0 : p.Contains(" " + q) ? 1 : p.Contains(q) ? 2 : 9; return All.Select(a => (a, r: Rank(a.Plain))).Where(x => x.r < 9).OrderBy(x => x.r).Select(x => x.a).ToList();
    }

    public static void Run(StartApp a, bool admin = false)
    {
        WindowHome.Forget();
        try { Process.Start(admin ? new ProcessStartInfo(@"shell:AppsFolder\" + a.Id) { UseShellExecute = true, Verb = "runas" } : new ProcessStartInfo("explorer.exe", "\"shell:AppsFolder\\" + a.Id + "\"") { UseShellExecute = true }); }
        catch (Win32Exception x) when (x.NativeErrorCode == 1223) { } // the question about rights was answered with no
        catch (Exception x) { MessageBox.Show(x.Message, "NovaDock"); }
    }
}

/// <summary>
/// The Start menu of the dock: search, all programs, and the switches of the computer, in the glass and the colours of the other menus. It grows out of its icon and goes back into it.
/// The window reaches from the panel to the edge with the dock, so that there is room for the way; where nothing is painted, clicks go through it.
/// </summary>
public sealed class StartPanel : Window
{
    const double W = 704, TopH = 62, LowH = 50, Gap = 10, Ms = 320, BackMs = 240;
    readonly Border card; readonly TextBox query; readonly TextBlock hint, none; readonly ListBox list; readonly Border thumb; readonly MatrixTransform way = new(); readonly ObservableCollection<StartApp> shown = new(); TilePanel tiles; ScrollViewer scroll;
    readonly Func<Rect> icon; readonly IntPtr dock; readonly double s, radius; readonly bool motion, glassy; readonly DockConfig cfg; readonly Rect place; GlassBackdrop glass; readonly List<Rect> trail = new(); IntPtr hwnd;
    readonly Stopwatch clock = new(); bool closing, running; double at, from, gone; int frames; TimeSpan seen = TimeSpan.MinValue; internal static bool Stay; internal readonly List<double> Beats = new(); internal bool Settled => !running;

    /// <summary>It is on its way back: the dock may move again.</summary>
    public event Action Leaving;
    /// <param name="icon">where the icon is now, in pixels of the screen</param>
    public StartPanel(DockConfig cfg, Func<Rect> icon, string edge, double scale, IntPtr dock, bool motion, Rect bar = default)
    {
        this.cfg = cfg; this.icon = icon; this.dock = dock; this.motion = motion; s = scale; var look = new ContextMenu(); DockWindow.StyleMenu(look, cfg); var R = look.Resources; // one look for all menus
        glassy = R["MenuShadow"] == null; radius = ((CornerRadius)R["MenuRadius"]).TopLeft; var ink = ((SolidColorBrush)R["MenuFg"]).Color; Brush Ink(byte a) { var b = new SolidColorBrush(Color.FromArgb(a, ink.R, ink.G, ink.B)); b.Freeze(); return b; }
        Title = "NovaDock – Start"; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; AllowsTransparency = true; Background = Brushes.Transparent; ShowInTaskbar = false; Topmost = true; FontFamily = look.FontFamily; FontSize = 13; UseLayoutRounding = true;

        // where it stands: beside the icon, inside the screen
        var a = icon(); var scr = System.Windows.Forms.Screen.FromRectangle(new System.Drawing.Rectangle((int)a.X, (int)a.Y, Math.Max(1, (int)a.Width), Math.Max(1, (int)a.Height))).Bounds; var sc = new Rect(scr.X / s, scr.Y / s, scr.Width / s, scr.Height / s); var i = new Rect(a.X / s, a.Y / s, a.Width / s, a.Height / s);
        if (bar.Width > 1) { var q = new Rect(bar.X / s, bar.Y / s, bar.Width / s, bar.Height / s); i = edge is "Left" or "Right" ? new Rect(q.X, i.Y, q.Width, i.Height) : new Rect(i.X, q.Y, i.Width, q.Height); } // beside the bar at rest, not beside an icon that the wave has made larger
        double room = edge switch { "Top" => sc.Bottom - i.Bottom - Gap - 40, "Left" or "Right" => sc.Height - 80, _ => i.Top - Gap - sc.Top - 40 }, h = Math.Clamp(room, 300, TopH + LowH + 112 * 4.5), x = i.X + i.Width / 2 - W / 2, y;
        switch (edge) { case "Top": y = i.Bottom + Gap; break; case "Left": x = i.Right + Gap; y = i.Y + i.Height / 2 - h / 2; break; case "Right": x = i.Left - Gap - W; y = i.Y + i.Height / 2 - h / 2; break; default: y = i.Top - Gap - h; break; }
        place = new Rect(Math.Round(Math.Clamp(x, sc.Left + 8, Math.Max(sc.Left + 8, sc.Right - W - 8)) * s) / s, Math.Round(Math.Clamp(y, sc.Top + 8, Math.Max(sc.Top + 8, sc.Bottom - h - 8)) * s) / s, W, Math.Round(h * s) / s);
        var all = place; all.Union(i); switch (edge) { case "Top": all.Union(new Point(all.X, sc.Top)); break; case "Left": all.Union(new Point(sc.Left, all.Y)); break; case "Right": all.Union(new Point(sc.Right - 1, all.Y)); break; default: all.Union(new Point(all.X, sc.Bottom - 1)); break; }
        Left = all.X; Top = all.Y; Width = all.Width; Height = all.Height;

        // search
        query = new TextBox { Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Ink(0xF0), CaretBrush = Ink(0xF0), SelectionBrush = (Brush)R["MenuHover"], FontSize = 15, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(36, 0, 12, 0), FocusVisualStyle = null, Template = (ControlTemplate)XamlReader.Parse("<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='TextBox'><ScrollViewer x:Name='PART_ContentHost' Focusable='False' VerticalAlignment='Center'/></ControlTemplate>") };
        hint = new TextBlock { Text = "Szukaj programu", Foreground = Ink(0x88), FontSize = 15, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(38, 0, 0, 0), IsHitTestVisible = false }; var glyphs = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        var field = new Border { CornerRadius = new CornerRadius(10), Background = Ink(0x1C), Height = 36, Margin = new Thickness(16, 16, 16, 10), Child = new Grid { Children = { new TextBlock { Text = "\uE721", FontFamily = glyphs, FontSize = 15, Foreground = Ink(0x98), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), IsHitTestVisible = false }, hint, query } } };
        field.MouseLeftButtonDown += (_, _) => query.Focus(); query.TextChanged += (_, _) => Fill(true);

        // programs
        list = (ListBox)XamlReader.Parse(Tiles); list.Resources["Hover"] = Ink(0x1A); list.Resources["Chosen"] = Ink(0x30); list.Foreground = Ink(0xE6); list.ItemsSource = shown; list.FocusVisualStyle = null;
        thumb = new Border { Width = 5, CornerRadius = new CornerRadius(2.5), Background = Ink(0x50), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 4, 0), IsHitTestVisible = false };
        none = new TextBlock { Foreground = Ink(0x98), FontSize = 15, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        list.PreviewMouseLeftButtonUp += (_, e) => { if (Of(e) is { } p) { e.Handled = true; Go(p); } };
        list.PreviewMouseLeftButtonDown += (_, e) => e.Handled = true; list.PreviewMouseRightButtonDown += (_, e) => e.Handled = true; // the search keeps the keyboard
        list.PreviewMouseRightButtonUp += (_, e) =>
        {
            if (Of(e) is not { } p) return; e.Handled = true; var cm = new ContextMenu(); DockWindow.StyleMenu(cm, cfg); void A(string t, Action go, bool on = true) { var m = new MenuItem { Header = t, IsEnabled = on }; m.Click += (_, _) => go(); cm.Items.Add(m); }
            A("Otwórz", () => Go(p)); A("Uruchom jako administrator", () => Go(p, true), !p.Id.Contains('!')); cm.PlacementTarget = list; cm.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint; cm.IsOpen = true;
        };

        // the computer
        Button Key(string glyph, string tip, Action go) { var b = (Button)XamlReader.Parse(Round); b.Resources["Hover"] = Ink(0x22); b.Content = glyph; b.FontFamily = glyphs; b.Foreground = Ink(0xD8); b.ToolTip = tip; System.Windows.Automation.AutomationProperties.SetName(b, tip); b.Click += (_, _) => { Back(); Dispatcher.BeginInvoke(go, System.Windows.Threading.DispatcherPriority.Background); }; return b; }
        static bool Sure(string q) => MessageBox.Show(q, "NovaDock", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes; static void Open(string f, string args = "") { try { Process.Start(new ProcessStartInfo(f, args) { UseShellExecute = true }); } catch { } }
        var power = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right }; power.Children.Add(Key("\uE72E", "Zablokuj ekran", () => LockWorkStation())); power.Children.Add(Key("\uE708", "Uśpij", () => System.Windows.Forms.Application.SetSuspendState(System.Windows.Forms.PowerState.Suspend, false, false)));
        power.Children.Add(Key("\uE777", "Uruchom ponownie…", () => { if (Sure("Uruchomić komputer ponownie?")) IconShow.Leave(ShellHost.Cfg, true, () => Open("shutdown.exe", "/r /t 0")); })); power.Children.Add(Key("\uE7E8", "Wyłącz…", () => { if (Sure("Wyłączyć komputer?")) IconShow.Leave(ShellHost.Cfg, true, () => Open("shutdown.exe", "/s /t 0")); }));
        var left = Key("\uE713", "Ustawienia Windows", () => Open("ms-settings:")); left.HorizontalAlignment = HorizontalAlignment.Left;
        var low = new Border { Height = LowH, BorderBrush = (Brush)R["MenuLine"], BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(12, 0, 12, 0), Child = new Grid { VerticalAlignment = VerticalAlignment.Center, Children = { left, power } } };

        var body = new DockPanel(); DockPanel.SetDock(field, Dock.Top); DockPanel.SetDock(low, Dock.Bottom); body.Children.Add(field); body.Children.Add(low); body.Children.Add(new Grid { ClipToBounds = true, Children = { list, none, thumb } });
        card = new Border { Width = place.Width, Height = place.Height, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(place.X - all.X, place.Y - all.Y, 0, 0), CornerRadius = new CornerRadius(radius), BorderThickness = new Thickness(1), BorderBrush = (Brush)R["MenuBorder"], Background = (Brush)R["MenuBg"], Child = body, RenderTransform = way, Opacity = 0 };
        Content = new Grid { Children = { card } };

        SourceInitialized += (_, _) => { hwnd = new WindowInteropHelper(this).Handle; SetWindowLong(hwnd, -20, GetWindowLong(hwnd, -20) | 0x80); };
        Loaded += (_, _) => { Fill(false); query.Focus(); StartApps.Changed += Came; StartApps.Refresh(); };
        ContentRendered += (_, _) =>
        {
            tiles = Child<TilePanel>(list); scroll = Child<ScrollViewer>(list); if (scroll != null) { scroll.ScrollChanged += (_, _) => Thumb(); Thumb(); }
            if (glassy) { glass = new GlassBackdrop { Below = hwnd, SystemCorners = true, Title = "NovaDock – szkło" }; glass.Show(); glass.SetKind(false); }
            if (dock != IntPtr.Zero) SetWindowPos(hwnd, dock, 0, 0, 0, 0, 0x0213); // it comes from behind the icon
            Start();
        };
        Deactivated += (_, _) => { if (!Stay) Back(); }; PreviewKeyDown += Keys_;
        Closed += (_, _) => { if (!closing) Leaving?.Invoke(); StartApps.Changed -= Came; CompositionTarget.Rendering -= Step; glass?.Dispose(); glass = null; };
    }

    // ---------- the way out of the icon and back ----------
    void Start() { from = at; gone = 0; frames = 0; clock.Restart(); card.CacheMode = new BitmapCache(s) { EnableClearType = false }; if (!running) { running = true; CompositionTarget.Rendering += Step; } Step(null, null); }
    /// <summary>Back into the icon, from wherever it is, and gone.</summary>
    public void Back() { if (closing) return; closing = true; Leaving?.Invoke(); if (hwnd == IntPtr.Zero || !IsVisible) { Close(); return; } card.IsHitTestVisible = false; Start(); }

    void Step(object o, EventArgs e)
    {
        if (e is RenderingEventArgs g) { if (g.RenderingTime == seen) return; seen = g.RenderingTime; } // WPF may ask several times for one picture
        double dt = clock.Elapsed.TotalMilliseconds; clock.Restart(); if (o != null) { Beats.Add(dt); if (++frames > 2) gone += Math.Min(dt, 20); } // the first pictures take longer, because the panel is being painted for the way: no part of the way may be lost for that
        double span = closing ? BackMs * Math.Max(0.35, from) : Ms, t = motion ? Math.Min(1, gone / span) : 1; at = closing ? from * (1 - t * t * (3 - 2 * t)) : 1 - Math.Pow(1 - t, 3.4);
        var i = icon(); var a = new Rect(i.X / s, i.Y / s, Math.Max(8, i.Width / s), Math.Max(8, i.Height / s)); double M(double p, double q) => p + (q - p) * at; var r = new Rect(M(a.X, place.X), M(a.Y, place.Y), M(a.Width, place.Width), M(a.Height, place.Height));
        way.Matrix = new Matrix(r.Width / place.Width, 0, 0, r.Height / place.Height, r.X - place.X, r.Y - place.Y); card.Opacity = Math.Clamp(at / 0.35, 0, 1);
        // the glass is a window of its own and a moment ahead of what WPF paints: it covers only what the last pictures have in common, so that it never sticks out
        trail.Add(r); if (trail.Count > 3) trail.RemoveAt(0); var common = r; foreach (var x in trail) common.Intersect(x); Glass(t >= 1 && !closing || common.IsEmpty ? r : common);
        if (t < 1) return; CompositionTarget.Rendering -= Step; running = false; clock.Stop(); card.CacheMode = null; if (closing) { glass?.Hide(); Hide(); Close(); } else if (!motion) Glass(r);
    }
    void Glass(Rect r)
    {
        if (glass == null) return; double corner = 8 * s, i = Math.Round(Math.Max(0, radius * s - corner) * (1 - Math.Sqrt(0.5))); glass.Place(new Rect(r.X * s + i, r.Y * s + i, Math.Max(2, r.Width * s - 2 * i), Math.Max(2, r.Height * s - 2 * i)), radius < 4 ? 0 : corner);
    }

    // ---------- the list ----------
    void Came() => Dispatcher.BeginInvoke(() => Fill(false));
    void Fill(bool typed)
    {
        hint.Visibility = query.Text == "" ? Visibility.Visible : Visibility.Collapsed; var l = StartApps.Find(query.Text); if (!l.SequenceEqual(shown)) { var keep = typed ? null : list.SelectedItem; shown.Clear(); foreach (var a in l) shown.Add(a); if (keep != null) list.SelectedItem = keep; }
        if (typed) { list.SelectedIndex = query.Text.Trim() == "" || shown.Count == 0 ? -1 : 0; tiles?.Top(); } none.Text = shown.Count > 0 ? "" : StartApps.All.Count == 0 ? "Wczytuję programy…" : "Nie ma programu o tej nazwie";
    }
    void Thumb()
    {
        if (scroll == null || scroll.ExtentHeight <= scroll.ViewportHeight + 1) { thumb.Visibility = Visibility.Collapsed; return; } double v = scroll.ViewportHeight, h = Math.Max(30, v * v / scroll.ExtentHeight); thumb.Visibility = Visibility.Visible; thumb.Height = h; thumb.Margin = new Thickness(0, (v - h) * scroll.VerticalOffset / (scroll.ExtentHeight - v), 4, 0);
    }
    static StartApp Of(MouseEventArgs e) => (e.OriginalSource as FrameworkElement)?.DataContext as StartApp;
    void Go(StartApp a, bool admin = false) { if (closing) return; StartApps.Run(a, admin); Back(); }
    void Keys_(object o, KeyEventArgs e)
    {
        int n = list.SelectedIndex, row = tiles?.PerRow ?? 6, to = -1;
        switch (e.Key)
        {
            case Key.Escape: e.Handled = true; if (query.Text != "") query.Text = ""; else Back(); return;
            case Key.Enter: e.Handled = true; if (list.SelectedItem is StartApp a) Go(a); return;
            case Key.Down: to = n < 0 ? 0 : n + row < shown.Count ? n + row : n; break; case Key.Up: to = n < 0 ? 0 : n - row >= 0 ? n - row : n; break;
            case Key.Right when n >= 0: to = n + 1; break; case Key.Left when n >= 0: to = n - 1; break; default: return;
        }
        e.Handled = true; if (to < 0 || to >= shown.Count) return; list.SelectedIndex = to; list.ScrollIntoView(shown[to]);
    }
    static T Child<T>(DependencyObject d) where T : DependencyObject { for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) { var c = VisualTreeHelper.GetChild(d, i); if (c is T t) return t; if (Child<T>(c) is { } x) return x; } return null; }

    internal void TestType(string q) => query.Text = q; internal string[] TestShown => shown.Select(a => a.Name).ToArray(); internal string TestChosen => (list.SelectedItem as StartApp)?.Name; internal Rect TestPlace => place;
    internal void TestKey(Key k) => Keys_(this, new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(this), 0, k) { RoutedEvent = PreviewKeyDownEvent });

    const string Ns = "xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' xmlns:n='clr-namespace:NovaDock;assembly=NovaDock'";
    const string Tiles = "<ListBox " + Ns + @" Background='Transparent' BorderThickness='0' Padding='0' Margin='12,0,12,0' Focusable='False'>
  <ListBox.Template><ControlTemplate TargetType='ListBox'><ScrollViewer CanContentScroll='True' VerticalScrollBarVisibility='Hidden' HorizontalScrollBarVisibility='Disabled' Focusable='False'><ItemsPresenter/></ScrollViewer></ControlTemplate></ListBox.Template>
  <ListBox.ItemsPanel><ItemsPanelTemplate><n:TilePanel TileW='112' TileH='112'/></ItemsPanelTemplate></ListBox.ItemsPanel>
  <ListBox.ItemContainerStyle><Style TargetType='ListBoxItem'><Setter Property='Focusable' Value='False'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ListBoxItem'>
    <Border x:Name='Bd' CornerRadius='10' Margin='3' Background='Transparent'><ContentPresenter/></Border>
    <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Bd' Property='Background' Value='{DynamicResource Hover}'/></Trigger><Trigger Property='IsSelected' Value='True'><Setter TargetName='Bd' Property='Background' Value='{DynamicResource Chosen}'/></Trigger></ControlTemplate.Triggers>
  </ControlTemplate></Setter.Value></Setter></Style></ListBox.ItemContainerStyle>
  <ListBox.ItemTemplate><DataTemplate><StackPanel Margin='4,8,4,0'><Image Source='{Binding Img}' Width='52' Height='52' RenderOptions.BitmapScalingMode='HighQuality'/>
    <TextBlock Text='{Binding Name}' FontSize='12' LineHeight='15' LineStackingStrategy='BlockLineHeight' MaxHeight='30' Margin='0,7,0,0' TextAlignment='Center' TextWrapping='Wrap' TextTrimming='CharacterEllipsis'/></StackPanel></DataTemplate></ListBox.ItemTemplate>
</ListBox>";
    const string Round = "<Button " + Ns + @" Width='34' Height='34' FontSize='16' Margin='2,0,2,0' Focusable='False'><Button.Template><ControlTemplate TargetType='Button'><Border x:Name='Bd' CornerRadius='10' Background='Transparent'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>
  <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Bd' Property='Background' Value='{DynamicResource Hover}'/></Trigger></ControlTemplate.Triggers></ControlTemplate></Button.Template></Button>";

    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i); [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v); [DllImport("user32.dll")] static extern bool LockWorkStation();
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, int f);
}
