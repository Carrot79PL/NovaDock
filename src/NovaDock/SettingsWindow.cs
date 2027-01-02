using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using Microsoft.Win32;

namespace NovaDock;

/// <summary>
/// Settings in the spirit of macOS System Settings: translucent sidebar with coloured icons, pages made of rounded cards,
/// switches and pop-up buttons. Every change is applied to the running dock immediately (the dock is the preview) and saved.
/// </summary>
public partial class SettingsWindow : Window
{
    readonly DockWindow host;
    readonly ConfigStore store;
    readonly DockConfig original;
    DockConfig Cfg => host.Cfg;
    int pageIndex;
    bool building, afterHeader;
    StackPanel page, card;
    ListBox sidebar;
    ContentControl content;
    TextBlock pageTitle;
    ScrollViewer scroller;

    Brush Muted, Ink, Hair, CardBg, SideBg, MainBg;
    bool dark;

    /// <summary>Day / night following Windows (Settings → Personalization → Colors → app mode).</summary>
    static bool SystemDark()
    {
        try { return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is int v && v == 0; }
        catch { return false; }
    }

    void Palette()
    {
        dark = SystemDark();
        SolidColorBrush B(uint argb) { var b = new SolidColorBrush(Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb)); b.Freeze(); return b; }
        Ink = B(dark ? 0xD8FFFFFF : 0xD8000000); Muted = B(dark ? 0x8CFFFFFF : 0x7F000000); // measured on macOS 27.4, like the other colours here
        Hair = B(dark ? 0x1FFFFFFFu : 0x1A000000u); CardBg = B(dark ? 0xFF282828 : 0xFFF8F8F8);
        SideBg = B(dark ? 0xFF2F2F2D : 0xFFF1F1F1); MainBg = B(dark ? 0xFF202020 : 0xFFFFFFFF);
        Resources["Ink"] = Ink; Resources["Muted"] = Muted;
        Resources["CtlBg"] = B(dark ? 0xFF3C3C3C : 0xFFE9E9E9); Resources["CtlBorder"] = B(dark ? 0x1FFFFFFFu : 0x1A000000u); Resources["FieldBg"] = B(dark ? 0xFF161616 : 0xFFFFFFFF);
        Resources["TrackOff"] = B(dark ? 0xFF464646 : 0xFFE0E0E0); Resources["PopupBg"] = B(dark ? 0xFF2C2C2E : 0xFFF8F8FA);
        Resources["HoverBg"] = B(dark ? 0xFF3A3A3C : 0xFFF0F0F3);
        Foreground = Ink;
        var h = new WindowInteropHelper(this).Handle;
        if (h != IntPtr.Zero) { int d = dark ? 1 : 0; DwmSetWindowAttribute(h, 20, ref d, 4); }
    }
    static Brush Br(byte r, byte g, byte b) { var x = new SolidColorBrush(Color.FromRgb(r, g, b)); x.Freeze(); return x; }

    (string title, string glyph, Color color, Func<UIElement> build)[] Pages => new (string, string, Color, Func<UIElement>)[]
    {
        ("Położenie i zachowanie", "", Color.FromRgb(0x0A, 0x84, 0xFF), PlacementPage),
        ("Ikony i animacja", "", Color.FromRgb(0xBF, 0x5A, 0xF2), IconsPage),
        ("Wygląd doku", "", Color.FromRgb(0xFF, 0x9F, 0x0A), BackgroundPage),
        ("Podpisy", "", Color.FromRgb(0x8E, 0x8E, 0x93), LabelsPage),
        ("Motywy", "", Color.FromRgb(0xFF, 0x37, 0x5F), ThemesPage),
        ("Pulpit, wyspa i pliki", "\uE790", Color.FromRgb(0x5E, 0x5C, 0xE6), ShellPage),
        ("Kopie i import", "", Color.FromRgb(0x30, 0xB0, 0x50), BackupPage),
    };

    public SettingsWindow(DockWindow host, ConfigStore store)
    {
        this.host = host; this.store = store;
        original = host.Cfg.Clone();
        Title = $"NovaDock – ustawienia ({host.DockName})";
        Width = 940; Height = 700; MinWidth = 780; MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = AppleFont.Ui; FontSize = 13;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/NovaDock;component/MacTheme.xaml") });
        Background = Brushes.Transparent;
        Palette();
        SystemEvents.UserPreferenceChanged += OnSysPref;
        Closed += (_, _) => SystemEvents.UserPreferenceChanged -= OnSysPref;
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 66, GlassFrameThickness = new Thickness(-1), ResizeBorderThickness = new Thickness(6),
            UseAeroCaptionButtons = false, CornerRadius = new CornerRadius(0)
        });
        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(h).CompositionTarget.BackgroundColor = Colors.Transparent;
            int light = dark ? 1 : 0; DwmSetWindowAttribute(h, 20, ref light, 4);
            int round = 2; DwmSetWindowAttribute(h, 33, ref round, 4);
            int mica = 2; DwmSetWindowAttribute(h, 38, ref mica, 4); // translucent sidebar
        };
        BuildShell();
        ShowPage(0);
    }

    void OnSysPref(object s, UserPreferenceChangedEventArgs e) => Dispatcher.BeginInvoke(() =>
    {
        if (SystemDark() == dark) return;
        Palette(); BuildShell(); ShowPage(pageIndex);
    });

    void Apply() { if (!building) host.ApplyAll(); }
    void BuildUi(int index) => ShowPage(index);

    // ---------- window shell ----------
    void BuildShell()
    {
        var root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(236) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // sidebar (Mica shows through)
        var side = new DockPanel { Background = SideBg };
        var lights = TrafficLights();
        DockPanel.SetDock(lights, Dock.Top);
        side.Children.Add(lights);
        var brand = new TextBlock { Text = host.DockName, Foreground = Muted, FontSize = 11, FontWeight = FontWeights.SemiBold, Margin = new Thickness(22, 4, 0, 6) };
        DockPanel.SetDock(brand, Dock.Top);
        side.Children.Add(brand);
        sidebar = new ListBox { Style = (Style)FindResource("Sidebar"), Margin = new Thickness(10, 0, 10, 10) };
        ScrollViewer.SetHorizontalScrollBarVisibility(sidebar, ScrollBarVisibility.Disabled);
        foreach (var pg in Pages)
        {
            var icon = new Border
            {
                Width = 24, Height = 24, CornerRadius = new CornerRadius(6.5),
                Background = new LinearGradientBrush(Lighter(pg.color), pg.color, 90),
                Child = new TextBlock { Text = pg.glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 13, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            };
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(icon);
            row.Children.Add(new TextBlock { Text = pg.title, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            sidebar.Items.Add(new ListBoxItem { Content = row });
        }
        sidebar.SelectionChanged += (_, _) => { if (!building && sidebar.SelectedIndex >= 0) ShowPage(sidebar.SelectedIndex); };
        side.Children.Add(sidebar);
        root.Children.Add(side);

        // content
        var main = new DockPanel { Background = MainBg };
        Grid.SetColumn(main, 1);
        pageTitle = new TextBlock { FontSize = 17, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(28, 0, 0, 0), Height = 66, Padding = new Thickness(0, 21, 0, 0) };
        DockPanel.SetDock(pageTitle, Dock.Top);
        main.Children.Add(pageTitle);

        var undo = new Button { Content = "Cofnij zmiany z tej sesji" };
        undo.Click += (_, _) =>
        {
            var c = original.Clone(); c.Items = Cfg.Items;
            host.ReplaceConfig(c);
            ShowPage(pageIndex);
        };
        var done = new Button { Content = "Gotowe", IsDefault = true, Margin = new Thickness(10, 0, 0, 0), Padding = new Thickness(18, 0, 18, 0) };
        done.Click += (_, _) => Close();
        var hint = new TextBlock { Text = "Zmiany widać od razu na doku i zapisują się automatycznie.", Foreground = Muted, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        var bottom = new DockPanel { Margin = new Thickness(28, 10, 24, 16) };
        var right = new StackPanel { Orientation = Orientation.Horizontal, Children = { undo, done } };
        DockPanel.SetDock(right, Dock.Right);
        bottom.Children.Add(right); bottom.Children.Add(hint);
        DockPanel.SetDock(bottom, Dock.Bottom);
        main.Children.Add(bottom);

        content = new ContentControl { Margin = new Thickness(28, 2, 28, 8) };
        scroller = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        main.Children.Add(scroller);
        root.Children.Add(main);
        Content = root;
    }

    static Color Lighter(Color c) => Color.FromRgb((byte)(c.R + (255 - c.R) * 0.28), (byte)(c.G + (255 - c.G) * 0.28), (byte)(c.B + (255 - c.B) * 0.28));

    UIElement TrafficLights()
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Height = 52, Margin = new Thickness(19, 0, 0, 0) };
        var glyphs = new List<TextBlock>();
        void Light(Color c, string glyph, Action a)
        {
            var t = new TextBlock { Text = glyph, FontSize = 9, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -1, 0, 0), Visibility = Visibility.Hidden };
            glyphs.Add(t);
            var g = new Grid { Width = 14, Height = 14, Margin = new Thickness(0, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand };
            g.Children.Add(new System.Windows.Shapes.Ellipse { Fill = new SolidColorBrush(c), Stroke = new SolidColorBrush(Color.FromArgb(40, 0, 0, 0)), StrokeThickness = 0.6 });
            g.Children.Add(t);
            g.MouseLeftButtonUp += (_, _) => a();
            WindowChrome.SetIsHitTestVisibleInChrome(g, true);
            panel.Children.Add(g);
        }
        Light(dark ? Color.FromRgb(0xEE, 0x5C, 0x54) : Color.FromRgb(0xF5, 0x7D, 0x75), "✕", Close);
        Light(dark ? Color.FromRgb(0xFB, 0xBF, 0x00) : Color.FromRgb(0xFC, 0xC6, 0x23), "–", () => WindowState = WindowState.Minimized);
        Light(dark ? Color.FromRgb(0x44, 0xBE, 0x00) : Color.FromRgb(0x8A, 0xD4, 0x54), "+", () => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized);
        panel.MouseEnter += (_, _) => glyphs.ForEach(x => x.Visibility = Visibility.Visible);
        panel.MouseLeave += (_, _) => glyphs.ForEach(x => x.Visibility = Visibility.Hidden);
        return panel;
    }

    public void ShowPage(int i)
    {
        building = true;
        pageIndex = i;
        pageTitle.Text = Pages[i].title;
        content.Content = Pages[i].build();
        sidebar.SelectedIndex = i;
        scroller?.ScrollToTop();
        building = false;
    }

    // ---------- row builders ----------
    StackPanel Page()
    {
        page = new StackPanel { MaxWidth = 680, HorizontalAlignment = HorizontalAlignment.Stretch };
        card = null; afterHeader = false;
        return page;
    }

    void Header(Panel p, string text)
    {
        card = null;
        page.Children.Add(new TextBlock { Text = text, FontWeight = FontWeights.SemiBold, Foreground = Ink, Margin = new Thickness(4, page.Children.Count == 0 ? 2 : 22, 0, 8) });
        afterHeader = true;
    }

    /// <summary>Adds a row to the current card (a new card starts after a header or footnote).</summary>
    void Add(UIElement e)
    {
        if (card == null)
        {
            card = new StackPanel();
            page.Children.Add(new Border
            {
                Background = CardBg, CornerRadius = new CornerRadius(12),
                Margin = new Thickness(0, afterHeader || page.Children.Count == 0 ? 0 : 12, 0, 0), Child = card
            });
            afterHeader = false;
        }
        else card.Children.Add(new Border { Height = 1, Background = Hair, Margin = new Thickness(14, 0, 14, 0) });
        card.Children.Add(new Border { Padding = new Thickness(14, 9, 14, 9), Child = e, MinHeight = 44 });
    }

    void Foot(string text)
    {
        card = null;
        page.Children.Add(new TextBlock { Text = text, Foreground = Muted, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6, 7, 6, 2) });
    }

    static Grid Row(string label, UIElement control, UIElement extra = null)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 16, 0) });
        if (control is FrameworkElement fe && double.IsNaN(fe.Width) && control is System.Windows.Controls.Slider or ComboBox or DockPanel or TextBox) fe.Width = 270;
        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        right.Children.Add(control);
        if (extra != null) { if (extra is FrameworkElement x) x.Margin = new Thickness(10, 0, 0, 0); right.Children.Add(extra); }
        Grid.SetColumn(right, 1);
        g.Children.Add(right);
        return g;
    }

    void Slider(Panel p, string label, double min, double max, Func<double> get, Action<double> set, string unit = "", double step = 1)
    {
        var val = new TextBlock { Width = 58, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Foreground = Muted };
        var s = new Slider { Minimum = min, Maximum = max, Value = Math.Clamp(get(), min, max), TickFrequency = step, IsSnapToTickEnabled = true, VerticalAlignment = VerticalAlignment.Center };
        void Show() => val.Text = s.Value.ToString(step < 1 ? "0.0" : "0") + unit;
        Show();
        s.ValueChanged += (_, _) => { Show(); if (building) return; set(s.Value); Apply(); };
        Add(Row(label, s, val));
    }

    void Combo(Panel p, string label, (string key, string text)[] opts, Func<string> get, Action<string> set)
    {
        var cb = new ComboBox();
        foreach (var o in opts) cb.Items.Add(new ComboBoxItem { Content = o.text, Tag = o.key });
        cb.SelectedIndex = Math.Max(0, Array.FindIndex(opts, o => o.key == get()));
        cb.SelectionChanged += (_, _) => { if (building) return; set((string)((ComboBoxItem)cb.SelectedItem).Tag); Apply(); };
        Add(Row(label, cb));
    }

    void Check(Panel p, string label, Func<bool> get, Action<bool> set)
    {
        var c = new CheckBox { IsChecked = get() };
        c.Click += (_, _) => { set(c.IsChecked == true); Apply(); };
        Add(Row(label, c));
    }

    void ColorRow(Panel p, string label, Func<string> get, Action<string> set)
    {
        var col = DockView.C(get(), Colors.Gray);
        var swatchFill = new Border { Background = new SolidColorBrush(col), CornerRadius = new CornerRadius(5) };
        var swatch = new Border
        {
            Width = 40, Height = 24, CornerRadius = new CornerRadius(6), BorderBrush = Hair, BorderThickness = new Thickness(1),
            Background = Checker(), Child = swatchFill, Cursor = Cursors.Hand, Margin = new Thickness(0, 0, 12, 0), ToolTip = "Kliknij, żeby wybrać kolor"
        };
        var alpha = new Slider { Minimum = 0, Maximum = 100, Value = Math.Round(col.A / 2.55), VerticalAlignment = VerticalAlignment.Center, TickFrequency = 1, IsSnapToTickEnabled = true };
        var pct = new TextBlock { Width = 58, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Foreground = Muted, Text = $"{alpha.Value:0}%" };
        void Push()
        {
            swatchFill.Background = new SolidColorBrush(col);
            set($"#{col.A:X2}{col.R:X2}{col.G:X2}{col.B:X2}");
            Apply();
        }
        swatch.MouseLeftButtonUp += (_, _) =>
        {
            using var d = new System.Windows.Forms.ColorDialog { FullOpen = true, Color = System.Drawing.Color.FromArgb(col.R, col.G, col.B) };
            if (d.ShowDialog() == System.Windows.Forms.DialogResult.OK) { col = Color.FromArgb(col.A, d.Color.R, d.Color.G, d.Color.B); Push(); }
        };
        alpha.ValueChanged += (_, _) =>
        {
            pct.Text = $"{alpha.Value:0}%";
            if (building) return;
            col = Color.FromArgb((byte)Math.Round(alpha.Value * 2.55), col.R, col.G, col.B); Push();
        };
        var inner = new DockPanel();
        DockPanel.SetDock(swatch, Dock.Left);
        inner.Children.Add(swatch); inner.Children.Add(alpha);
        Add(Row(label, inner, pct));
    }

    static Brush Checker()
    {
        var g = new DrawingGroup();
        g.Children.Add(new GeometryDrawing(Brushes.White, null, new RectangleGeometry(new Rect(0, 0, 10, 10))));
        g.Children.Add(new GeometryDrawing(Brushes.LightGray, null, new RectangleGeometry(new Rect(0, 0, 5, 5))));
        g.Children.Add(new GeometryDrawing(Brushes.LightGray, null, new RectangleGeometry(new Rect(5, 5, 5, 5))));
        return new DrawingBrush(g) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 10, 10), ViewportUnits = BrushMappingMode.Absolute };
    }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int s);

    // ---------- pages ----------
    UIElement PlacementPage()
    {
        var p = Page();
        Header(p, "Gdzie jest dok");
        Combo(p, "Krawędź ekranu", new[] { ("Bottom", "Dół"), ("Top", "Góra"), ("Left", "Lewa"), ("Right", "Prawa") }, () => Cfg.Edge, v => Cfg.Edge = v);
        var screens = System.Windows.Forms.Screen.AllScreens;
        var opts = screens.Select((s, i) => (s.DeviceName, $"Monitor {i + 1}{(s.Primary ? " (główny)" : "")} – {s.Bounds.Width}×{s.Bounds.Height}")).ToList();
        opts.Insert(0, ("", "Zawsze monitor główny"));
        Combo(p, "Monitor", opts.ToArray(), () => Cfg.Monitor ?? "", v => Cfg.Monitor = v);
        Combo(p, "Wyrównanie", new[] { ("Start", "Do początku (lewo / góra)"), ("Center", "Do środka"), ("End", "Do końca (prawo / dół)") }, () => Cfg.Alignment, v => Cfg.Alignment = v);
        Slider(p, "Przesunięcie wzdłuż krawędzi", -1500, 1500, () => Cfg.AlongOffset, v => Cfg.AlongOffset = v, " px", 5);
        Slider(p, "Odstęp od krawędzi", 0, 80, () => Cfg.BottomMargin, v => Cfg.BottomMargin = v, " px");
        Header(p, "Zachowanie");
        Check(p, "Uruchamiaj NovaDock razem z Windows", DockWindow.IsAutostart, DockWindow.SetAutostart);
        Check(p, "Zablokuj dok – bez przypadkowego dodawania, przesuwania i usuwania ikon", () => Cfg.Locked, v => Cfg.Locked = v);
        Check(p, "Zawsze na wierzchu innych okien", () => Cfg.AlwaysOnTop, v => Cfg.AlwaysOnTop = v);
        Combo(p, "Chowanie doka", new[] { ("Off", "Nie chowaj"), ("Smart", "Inteligentne – chowaj, gdy zasłania okno"), ("Always", "Zawsze chowaj, pokazuj przy krawędzi") },
            () => Cfg.AutoHide, v => Cfg.AutoHide = v);
        Slider(p, "Opóźnienie chowania", 0, 10000, () => Cfg.HideDelayMs, v => Cfg.HideDelayMs = v, " ms", 100);
        Check(p, "Rezerwuj miejsce przy krawędzi (zmaksymalizowane okna nie wchodzą pod dok)", () => Cfg.ReserveEdge, v => Cfg.ReserveEdge = v);
        Foot("Ukryty dok wysuwa się, gdy dotkniesz myszą krawędzi ekranu. Rezerwacja miejsca działa tylko, gdy chowanie jest wyłączone.");
        Check(p, "Tryb gry – ukryj dok i oszczędzaj pamięć, gdy gra lub film działa na pełnym ekranie", () => Cfg.GameMode, v => Cfg.GameMode = v);
        if (host.IsMain)
        {
            Check(p, "Płynne przejście przez czerń przy wejściu na pełny ekran i wyjściu", () => Cfg.GameFade, v => Cfg.GameFade = v);
            Header(p, "Skróty klawiszowe");
            Check(p, "Ctrl+Shift+Esc otwiera Monitor aktywności", () => Cfg.KeyMonitor, v => Cfg.KeyMonitor = v);
            Check(p, "Alt+Tab pokazuje ikony okien na szkle, jak na Macu", () => Cfg.KeySwitch, v => Cfg.KeySwitch = v);
            Check(p, "Alt+F4 chowa okno do jego ikony, a na pulpicie pyta o wyłączenie komputera", () => Cfg.KeyClose, v => Cfg.KeyClose = v);
            Foot("Gdy gra działa na pełnym ekranie albo na wierzchu jest program uruchomiony jako administrator, te skróty obsługuje sam Windows.");
            Combo(p, "Klawisze", new[] { ("CtrlAlt", "Ctrl + Alt + 1…9"), ("CtrlShift", "Ctrl + Shift + 1…9"), ("AltShift", "Alt + Shift + 1…9"), ("WinAlt", "Win + Alt + 1…9"), ("Off", "Wyłączone") },
                () => Cfg.HotkeyMods, v => { Cfg.HotkeyMods = v; host.ApplyAll(); Dispatcher.BeginInvoke(() => BuildUi(0)); });
            var m = DockWindow.ModText(Cfg.HotkeyMods);
            if (m != "")
            {
                Foot($"{m}+1…9 klika 1.–9. ikonę doku (uruchamia albo przełącza okno). {m}+0 chowa i pokazuje cały dok.");
                if (host.HotkeyErrors.Count > 0)
                    Add(new TextBlock { Text = "Zajęte przez inny program lub Windows: " + string.Join(", ", host.HotkeyErrors), Foreground = Brushes.Firebrick, TextWrapping = TextWrapping.Wrap });
            }
        }
        return p;
    }

    UIElement IconsPage()
    {
        var p = Page();
        Header(p, "Ikony");
        Slider(p, "Rozmiar ikon", 24, 128, () => Cfg.IconSize, v =>
        {
            double ratio = Cfg.ZoomSize / Math.Max(1, Cfg.IconSize);
            Cfg.IconSize = v; Cfg.ZoomSize = Math.Round(v * ratio);
        }, " px");
        Slider(p, "Margines wokół ikon", 0, 25, () => Math.Round(Cfg.IconInset * 100), v => Cfg.IconInset = v / 100, " %");
        Slider(p, "Odstęp między ikonami", 0, 40, () => Cfg.Spacing, v => Cfg.Spacing = v, " px");
        if (host.IsMain) { Check(p, "Pokazuj otwarte programy, których nie ma w doku", () => Cfg.ShowOpen, v => { Cfg.ShowOpen = v; host.RefreshOpen(); }); Check(p, "Ikona Start", () => host.HasStart, v => host.HasStart = v); }
        Check(p, "Kropka pod uruchomionymi programami", () => Cfg.ShowRunning, v => Cfg.ShowRunning = v);
        Header(p, "Uruchomione programy");
        Check(p, "Podglądy okien po najechaniu na ikonę", () => Cfg.WindowPreviews, v => Cfg.WindowPreviews = v);
        Combo(p, "Kliknięcie uruchomionego programu", new[] { ("Activate", "Przełącz do jego okna"), ("Launch", "Uruchom kolejną kopię") }, () => Cfg.ClickRunning, v => Cfg.ClickRunning = v);
        Foot("Środkowy przycisk myszy zawsze uruchamia nową kopię. Kolejne kliknięcia przełączają między oknami programu.");
        Header(p, "Powiększanie (fala)");
        Slider(p, "Powiększenie", 100, 300, () => Math.Round(Cfg.ZoomSize / Cfg.IconSize * 100), v => Cfg.ZoomSize = Math.Round(Cfg.IconSize * v / 100), " %", 5);
        Slider(p, "Szerokość fali (ikony)", 1, 6, () => Cfg.ZoomRange, v => Cfg.ZoomRange = v, "", 0.1);
        Foot("Ustaw powiększenie na 100%, żeby wyłączyć falę.");
        Header(p, "Animacja");
        Slider(p, "Szybkość animacji", 0.3, 3, () => Cfg.AnimSpeed, v => Cfg.AnimSpeed = v, "×", 0.1);
        Check(p, "Podskok ikony przy uruchamianiu", () => Cfg.BounceOnLaunch, v => Cfg.BounceOnLaunch = v);
        return p;
    }

    UIElement BackgroundPage()
    {
        var p = Page();
        Header(p, "Tryb jasny i ciemny");
        Combo(p, "Wygląd całego Windows", new[] { ("Light", "Jasny"), ("Dark", "Ciemny") }, () => SystemLook.Dark ? "Dark" : "Light", v => SystemLook.Set(v == "Dark"));
        Check(p, "Zmieniaj kolory doku razem z trybem Windows", () => Cfg.FollowSystem, v => { if (v) { var b = DockView.C(Cfg.BackgroundColor, Colors.White); Cfg.LookDark = b.R * 0.3 + b.G * 0.59 + b.B * 0.11 < 128; Cfg.OtherColors = null; } Cfg.FollowSystem = v; });
        Foot("Każdy tryb pamięta własne kolory doku. Zmiana kolorów niżej dotyczy trybu, który jest teraz włączony.");
        Header(p, "Tło doku");
        Combo(p, "Rodzaj tła", new[] { ("Glass", "Szkło (Liquid Glass)"), ("Solid", "Jednolity kolor"), ("Gradient", "Gradient (dwa kolory)"), ("Image", "Obrazek"), ("None", "Bez tła") },
            () => Cfg.BackgroundStyle, v => { Cfg.BackgroundStyle = v; BuildUi(pageIndex); });
        if (Cfg.BackgroundStyle != "None")
        {
            if (Cfg.BackgroundStyle == "Glass")
            {
                Check(p, "Rozmywaj tło pod szkłem", () => Cfg.GlassBlur, v => Cfg.GlassBlur = v);
                Check(p, "Pokazuj dok na zrzutach i nagraniach", () => Cfg.ShowInCaptures, v => Cfg.ShowInCaptures = v);
                Foot("Prawdziwe szkło załamuje obraz spod doku, ale Windows pomija wtedy dok na zrzutach ekranu, nagraniach i przy udostępnianiu. Po włączeniu tej opcji dok ma zwykłe rozmycie i widać go wszędzie.");
            }
            ColorRow(p, Cfg.BackgroundStyle switch { "Image" => "Krycie obrazka", "Glass" => "Zabarwienie szkła", _ => "Kolor" }, () => Cfg.BackgroundColor, v => Cfg.BackgroundColor = v);
            if (Cfg.BackgroundStyle == "Gradient") ColorRow(p, "Drugi kolor", () => Cfg.BackgroundColor2, v => Cfg.BackgroundColor2 = v);
            if (Cfg.BackgroundStyle == "Image")
            {
                var tb = new TextBox { Text = Cfg.BackgroundImage, IsReadOnly = true, Padding = new Thickness(4, 3, 4, 3) };
                var b = new Button { Content = "Wybierz…", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(6, 0, 0, 0) };
                b.Click += (_, _) =>
                {
                    var d = new OpenFileDialog { Filter = "Obrazy|*.png;*.webp;*.jpg;*.jpeg;*.bmp;*.gif" };
                    if (d.ShowDialog() == true) { Cfg.BackgroundImage = d.FileName; tb.Text = d.FileName; Apply(); }
                };
                Add(Row("Plik obrazka", tb, b));
            }
            ColorRow(p, "Kolor ramki", () => Cfg.BorderColor, v => Cfg.BorderColor = v);
            Slider(p, "Grubość ramki", 0, 4, () => Cfg.BorderThickness, v => Cfg.BorderThickness = v, " px", 0.5);
            Slider(p, "Zaokrąglenie rogów", 0, 40, () => Cfg.CornerRadius, v => Cfg.CornerRadius = v, " px");
        }
        Slider(p, "Margines wewnętrzny", 2, 30, () => Cfg.Padding, v => Cfg.Padding = v, " px");
        return p;
    }

    UIElement LabelsPage()
    {
        var p = Page();
        Header(p, "Podpisy ikon");
        Combo(p, "Pokazuj podpis", new[] { ("Hover", "Po najechaniu myszą"), ("Never", "Nigdy") }, () => Cfg.LabelMode, v => Cfg.LabelMode = v);

        var fonts = new ComboBox { Padding = new Thickness(6, 3, 6, 3), MaxDropDownHeight = 420 };
        fonts.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(VirtualizingStackPanel)));
        var names = Fonts.SystemFontFamilies.Select(f => f.Source).Distinct().OrderBy(n => n).ToList();
        foreach (var n in names) fonts.Items.Add(new ComboBoxItem { Content = n, FontFamily = AppleFont.Of(n), FontSize = 15, Tag = n });
        fonts.SelectedIndex = Math.Max(0, names.IndexOf(Cfg.FontFamily));
        fonts.SelectionChanged += (_, _) => { if (building) return; Cfg.FontFamily = (string)((ComboBoxItem)fonts.SelectedItem).Tag; Apply(); };
        Add(Row("Czcionka", fonts));
        Slider(p, "Rozmiar czcionki", 8, 32, () => Cfg.FontSize, v => Cfg.FontSize = v, " pt");
        Check(p, "Pogrubienie", () => Cfg.BoldLabels, v => Cfg.BoldLabels = v);
        Check(p, "Obrys wokół podpisu", () => Cfg.LabelBorder, v => Cfg.LabelBorder = v);
        ColorRow(p, "Kolor tekstu", () => Cfg.LabelColor, v => Cfg.LabelColor = v);
        ColorRow(p, "Tło podpisu", () => Cfg.LabelBackground, v => Cfg.LabelBackground = v);
        Foot("Najedź myszą na dok, żeby zobaczyć podpis z nowymi ustawieniami.");
        return p;
    }

    UIElement ThemesPage()
    {
        var p = Page();
        Header(p, "Motywy");
        Foot("Motyw zmienia tylko wygląd: kolory, tło, czcionkę i rozmiary. Ikony i położenie doka zostają bez zmian.");
        var list = new ListBox { Height = 300, Style = (Style)FindResource("CardList") };
        void Fill()
        {
            list.Items.Clear();
            foreach (var kv in DockConfig.BuiltInThemes()) list.Items.Add(new ListBoxItem { Content = kv.Key, Tag = ("b", kv.Key, kv.Value), Padding = new Thickness(6, 4, 6, 4) });
            foreach (var kv in store.UserThemes()) list.Items.Add(new ListBoxItem { Content = kv.Key + "   (własny)", Tag = ("u", kv.Key, kv.Value), Padding = new Thickness(6, 4, 6, 4), FontWeight = FontWeights.SemiBold });
        }
        Fill();
        void ApplySel()
        {
            if (list.SelectedItem is not ListBoxItem li) return;
            var (_, name, t) = ((string, string, DockConfig))li.Tag;
            Cfg.ApplyTheme(t); Cfg.Theme = name;
            host.BuildSlots(); host.ApplyAll();
        }
        list.MouseDoubleClick += (_, _) => ApplySel();
        Add(list);

        var apply = new Button { Content = "Zastosuj", Padding = new Thickness(14, 4, 14, 4) };
        apply.Click += (_, _) => ApplySel();
        var save = new Button { Content = "Zapisz obecny wygląd jako motyw…", Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(8, 0, 0, 0) };
        save.Click += (_, _) =>
        {
            var n = InputDialog.Ask("Nazwa motywu:", string.IsNullOrEmpty(Cfg.Theme) ? "Mój motyw" : Cfg.Theme);
            if (string.IsNullOrWhiteSpace(n)) return;
            store.SaveTheme(n.Trim(), Cfg); Cfg.Theme = n.Trim(); Fill();
        };
        var del = new Button { Content = "Usuń", Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(8, 0, 0, 0) };
        del.Click += (_, _) =>
        {
            if (list.SelectedItem is not ListBoxItem li) return;
            var (kind, name, _) = ((string, string, DockConfig))li.Tag;
            if (kind != "u") { MessageBox.Show("Wbudowanych motywów nie można usunąć.", "NovaDock"); return; }
            if (MessageBox.Show($"Usunąć motyw „{name}”?", "NovaDock", MessageBoxButton.YesNo) == MessageBoxResult.Yes) { store.DeleteTheme(name); Fill(); }
        };
        Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { apply, save, del } });
        Foot("Podwójne kliknięcie na motywie też go zastosuje.");
        return p;
    }

    UIElement BackupPage()
    {
        var p = Page();
        Header(p, "Kopie zapasowe");
        Foot($"Każda zmiana zapisuje się bezpiecznie i tworzy nową kopię. Program trzyma 30 ostatnich kopii. Jeśli plik ustawień się uszkodzi, NovaDock sam wczyta ostatnią dobrą kopię.\n\nFolder: {store.Dir}");
        var open = new Button { Content = "Otwórz folder ustawień", Padding = new Thickness(14, 4, 14, 4), HorizontalAlignment = HorizontalAlignment.Left };
        open.Click += (_, _) => Process.Start("explorer.exe", $"\"{store.Dir}\"");
        Add(open);

        Header(p, "Dodatkowa kopia w innym miejscu");
        var oneRoot = ExtraBackup.OneDriveRoot();
        var one = new CheckBox { IsChecked = ExtraBackup.UseOneDrive, IsEnabled = oneRoot != null || ExtraBackup.UseOneDrive };
        Add(Row(oneRoot != null ? "Kopia w OneDrive" : "Kopia w OneDrive (nie znaleziono OneDrive na tym komputerze)", one));
        var folderText = new TextBlock { Foreground = Muted, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 260, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 10, 0) };
        var pick = new Button { Content = "Wybierz…", Padding = new Thickness(14, 4, 14, 4) };
        var off = new Button { Content = "Wyłącz", Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(8, 0, 0, 0) };
        Add(Row("Kopia na innym dysku", new StackPanel { Orientation = Orientation.Horizontal, Children = { folderText, pick, off } }));
        var now = new Button { Content = "Zrób kopię teraz", Padding = new Thickness(14, 4, 14, 4) };
        var back = new Button { Content = "Przywróć z tej kopii…", Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(8, 0, 0, 0) };
        Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { now, back } });
        Foot("");
        var info = (TextBlock)page.Children[^1];
        void Fill()
        {
            bool any = ExtraBackup.Places().Count > 0;
            folderText.Text = ExtraBackup.Folder == "" ? "wyłączona" : ExtraBackup.Folder;
            folderText.ToolTip = ExtraBackup.Folder == "" ? null : ExtraBackup.Folder;
            off.IsEnabled = ExtraBackup.Folder != ""; now.IsEnabled = back.IsEnabled = any;
            var t = "Kopia obejmuje wszystkie doki, ikony stron i Twoje motywy. Odświeża się sama po każdej zmianie, a w podfolderze „historia” zostaje jeden plik na każdy dzień ze zmianami (30 ostatnich).";
            if (ExtraBackup.UseOneDrive && !ExtraBackup.OneDriveRunning()) t += "\n\nUwaga: OneDrive nie jest teraz uruchomiony. Kopia leży w jego folderze na tym komputerze i trafi do chmury dopiero po włączeniu OneDrive.";
            if (ExtraBackup.Folder != "" && ExtraBackup.SameDisk(ExtraBackup.Folder)) t += "\n\nUwaga: wybrany folder jest na tym samym dysku co ustawienia, więc nie ochroni ich przed awarią dysku.";
            if (ExtraBackup.Status != "") t += "\n\n" + ExtraBackup.Status;
            info.Text = t;
        }
        Fill();
        Action done = () => Dispatcher.BeginInvoke(Fill);
        info.Loaded += (_, _) => { ExtraBackup.Changed -= done; ExtraBackup.Changed += done; };
        info.Unloaded += (_, _) => ExtraBackup.Changed -= done;
        one.Click += (_, _) => { ExtraBackup.SetOneDrive(one.IsChecked == true); Fill(); };
        off.Click += (_, _) => { ExtraBackup.SetFolder(""); Fill(); };
        pick.Click += (_, _) =>
        {
            var d = new OpenFolderDialog { Title = "Wybierz folder na kopię (najlepiej na innym dysku)" };
            if (d.ShowDialog() != true) return;
            if (ExtraBackup.SetFolder(d.FolderName) is string err) MessageBox.Show(err, "NovaDock");
            Fill();
        };
        now.Click += (_, _) => ExtraBackup.Request();
        back.Click += (_, _) =>
        {
            var d = new OpenFileDialog { Filter = "Ustawienia NovaDock|*.json", InitialDirectory = ExtraBackup.Places().FirstOrDefault(System.IO.Directory.Exists) ?? "" };
            if (d.ShowDialog() == true) ImportFile(d.FileName);
        };

        Header(p, "Eksport i import");
        Foot("Eksport zapisuje w jednym pliku cały dok: ikony, położenie i wygląd. Taki plik możesz przenieść na inny komputer.");
        var exp = new Button { Content = "Eksportuj ustawienia…", Padding = new Thickness(14, 4, 14, 4) };
        exp.Click += (_, _) =>
        {
            var d = new SaveFileDialog { Filter = "Ustawienia NovaDock|*.json", FileName = $"NovaDock-{DateTime.Now:yyyy-MM-dd}.json" };
            if (d.ShowDialog() == true) { ConfigStore.Export(Cfg, d.FileName); MessageBox.Show("Zapisano.", "NovaDock"); }
        };
        var imp = new Button { Content = "Importuj ustawienia…", Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(8, 0, 0, 0) };
        imp.Click += (_, _) =>
        {
            var d = new OpenFileDialog { Filter = "Ustawienia NovaDock|*.json" };
            if (d.ShowDialog() == true) ImportFile(d.FileName);
        };
        Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { exp, imp } });
        return p;
    }

    void ImportFile(string file)
    {
        if (!ConfigStore.TryRead(file, out var c)) { MessageBox.Show("To nie jest poprawny plik ustawień NovaDock.", "NovaDock"); return; }
        if (MessageBox.Show($"Zastąpić obecny dok ustawieniami z pliku ({c.Items.Count} elementów)?\nObecne ustawienia zostaną w kopiach zapasowych.", "NovaDock", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        ExtraBackup.BringIcons(c, ExtraBackup.RootOf(file));
        host.ReplaceConfig(c); BuildUi(pageIndex);
    }
}