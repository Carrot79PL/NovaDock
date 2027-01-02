using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ManagedShell.WindowsTray;
using global::Windows.Devices.Radios;
using global::Windows.Networking.Connectivity;

namespace NovaDock;

/// <summary>
/// The bar at the top, as in macOS: our menu and the program in front on the left; on the right the icons of programs that live in the tray
/// (received by ManagedShell, which hands everything on to Explorer), network, Bluetooth, sound, search, quick settings and the clock. One colour, black or white by the wallpaper.
/// </summary>
public class MenuBar : Window
{
    public const double H = 30;
    readonly ShellApp app; ShellConfig Cfg => app.Cfg; readonly Border ground; readonly StackPanel left = Row(), tray = Row(), right = Row(); readonly TextBlock name, clock; readonly Cell arrow, win, net, blue, sound;
    readonly DispatcherTimer tick; readonly Speaker speaker = new(); IntPtr hwnd, front; bool registered, closed, showAll; readonly SN.WinEventProc cb; IntPtr hook; static readonly int AbMsg = Win.RegisterWindowMessage("NovaDock.MenuBar");
    Brush ink = Brushes.White; bool dark = true; string netIcon = "network-wired-offline", netName = "", netKind = ""; Radio radio; int beat; (double level, bool mute)? vol;
    static StackPanel Row() => new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

    /// <summary>One thing on the bar; lights up under the mouse.</summary>
    sealed class Cell : Border
    {
        public bool Held;
        public Cell(UIElement c, string tip, double pad = 7) { Child = c; Height = 24; CornerRadius = new CornerRadius(7); Padding = new Thickness(pad, 0, pad, 0); Background = Brushes.Transparent; ToolTip = tip; VerticalAlignment = VerticalAlignment.Center; }
        public void Light(bool on) => Background = on || Held ? new SolidColorBrush(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF)) : Brushes.Transparent;
        protected override void OnMouseEnter(MouseEventArgs e) => Light(true); protected override void OnMouseLeave(MouseEventArgs e) => Light(false);
    }
    /// <summary>A picture of the icon set in the colour of the bar.</summary>
    sealed class Sign : FrameworkElement
    {
        readonly MenuBar bar; string icon; ImageSource img; public Sign(MenuBar b, string i, double s = 17) { bar = b; icon = i; Width = Height = s; }
        public string Icon { set { if (icon == value) return; icon = value; InvalidateVisual(); } } public ImageSource Image { set { img = value; InvalidateVisual(); } }
        protected override void OnRender(DrawingContext dc)
        {
            var r = new Rect(0, 0, ActualWidth, ActualHeight); dc.DrawRectangle(Brushes.Transparent, null, r); var i = icon != null ? Art.Get("bar/" + icon, (int)Math.Ceiling(ActualWidth * SN.Dpi), InvalidateVisual) : img; if (i == null) return;
            dc.PushOpacityMask(new ImageBrush(i)); dc.DrawRectangle(bar.ink, null, r); dc.Pop();
        }
    }

    public MenuBar(ShellApp app)
    {
        this.app = app; Title = "NovaDock – belka"; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; AllowsTransparency = true; Background = Brushes.Transparent; ShowInTaskbar = false; ShowActivated = false; Topmost = true; Height = H;
        FontFamily = AppleFont.Ui; FontSize = 14; UseLayoutRounding = true; TextOptions.SetTextRenderingMode(this, TextRenderingMode.Grayscale); ToolTipService.SetInitialShowDelay(this, 700);
        name = new TextBlock { FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 340, TextTrimming = TextTrimming.CharacterEllipsis }; clock = new TextBlock { FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center }; System.Windows.Documents.Typography.SetNumeralAlignment(clock, FontNumeralAlignment.Tabular); // the seconds do not shake the bar
        var logo = new System.Windows.Shapes.Path { Data = Geometry.Parse("M12.152 6.896c-.948 0-2.415-1.078-3.96-1.04-2.04.027-3.91 1.183-4.961 3.014-2.117 3.675-.546 9.103 1.519 12.09 1.013 1.454 2.208 3.09 3.792 3.039 1.52-.065 2.09-.987 3.935-.987 1.831 0 2.35.987 3.96.948 1.637-.026 2.676-1.48 3.676-2.948 1.156-1.688 1.636-3.325 1.662-3.415-.039-.013-3.182-1.221-3.22-4.857-.026-3.04 2.48-4.494 2.597-4.559-1.429-2.09-3.623-2.324-4.39-2.376-2-.156-3.675 1.09-4.61 1.09zM15.53 3.83c.843-1.012 1.4-2.427 1.245-3.83-1.207.052-2.662.805-3.532 1.818-.78.896-1.454 2.338-1.273 3.714 1.338.104 2.715-.688 3.559-1.701"), Width = 16, Height = 17, Margin = new Thickness(0, -2, 0, 0), Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center }; logo.SetBinding(System.Windows.Shapes.Shape.FillProperty, new System.Windows.Data.Binding(nameof(Foreground)) { Source = this });
        var me = new Cell(logo, null, 10); me.MouseLeftButtonDown += (_, _) => System_(me); left.Children.Add(me);
        var prog = new Cell(name, null, 9); prog.MouseLeftButtonDown += (_, _) => Program_(prog); left.Children.Add(prog);
        win = new Cell(new TextBlock { Text = "Okno", VerticalAlignment = VerticalAlignment.Center }, null, 9); win.MouseLeftButtonDown += (_, _) => Windows_(win); left.Children.Add(win);
        arrow = new Cell(new TextBlock { Text = "\uE76B", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 10, VerticalAlignment = VerticalAlignment.Center }, "Pozostałe ikony (prawy przycisk: wybór)"); arrow.MouseLeftButtonUp += (_, _) => { showAll = !showAll; Tray_(); }; arrow.MouseRightButtonUp += (_, _) => Choose(arrow);
        net = new Cell(new Sign(this, netIcon), ""); net.MouseLeftButtonDown += (_, _) => Network_(net); blue = new Cell(new Sign(this, "bluetooth-disabled"), "Bluetooth") { Visibility = Visibility.Collapsed }; blue.MouseLeftButtonDown += (_, _) => Bluetooth_(blue);
        sound = new Cell(new Sign(this, "audio-volume-high", 18), ""); sound.MouseLeftButtonDown += (_, _) => Sound_(sound); sound.MouseWheel += (_, e) => { if (speaker.Read() is { } v) { speaker.Set(v.level + Math.Sign(e.Delta) * 0.02); Volume(); } };
        var search = new Cell(new Sign(this, "search"), "Szukaj (Win+S)"); search.MouseLeftButtonUp += (_, _) => Keys(0x5B, 0x53);
        var quick = new Cell(new Switches(this), "Szybkie ustawienia (Win+A)"); quick.MouseLeftButtonUp += (_, _) => Keys(0x5B, 0x41);
        var time = new Cell(clock, null, 9); time.MouseLeftButtonUp += (_, _) => Keys(0x5B, 0x4E); time.MouseRightButtonUp += (_, _) => { var m = Menu(); Add(m, "Ustawienia daty i godziny…", () => Open("ms-settings:dateandtime")); Drop(m, time); };
        foreach (var c in new UIElement[] { arrow, tray, net, blue, sound, search, quick, time }) right.Children.Add(c);
        var dock = new DockPanel { LastChildFill = false, Margin = new Thickness(8, 0, 8, 0) }; DockPanel.SetDock(right, Dock.Right); dock.Children.Add(left); dock.Children.Add(right); Content = ground = new Border { Child = dock };
        tick = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => Beat(), Dispatcher); cb = OnFront;
        Place(); Ink(); Beat(); Net();
        SourceInitialized += (_, _) =>
        {
            hwnd = new WindowInteropHelper(this).Handle; SN.SetWindowLong(hwnd, SN.GWL_EXSTYLE, SN.GetWindowLong(hwnd, SN.GWL_EXSTYLE) | SN.WS_EX_TOOLWINDOW | SN.WS_EX_NOACTIVATE); SN.MarkOurs(hwnd); if (ShellTest.On) return;
            HwndSource.FromHwnd(hwnd).AddHook((IntPtr h, int m, IntPtr w, IntPtr l, ref bool done) => { if (m == AbMsg && (int)w == 1) Dispatcher.BeginInvoke(Reserve); return IntPtr.Zero; });
            Reserve(); StartTray(); Front(SN.GetForegroundWindow()); hook = SN.SetWinEventHook(3, 3, IntPtr.Zero, cb, 0, 0, 2);
            NetworkInformation.NetworkStatusChanged += Net2; _ = Radios(); app.GameChanged += Game; Microsoft.Win32.SystemEvents.UserPreferenceChanged += Wall; if (app.InGame) Game(true);
        };
    }
    void Net2(object s) => Dispatcher.BeginInvoke(Net); void Wall(object s, Microsoft.Win32.UserPreferenceChangedEventArgs e) { if (e.Category == Microsoft.Win32.UserPreferenceCategory.Desktop) Dispatcher.BeginInvoke(Ink); }
    void Game(bool on) => Visibility = on ? Visibility.Hidden : Visibility.Visible; // a full-screen program gets the whole screen

    protected override void OnClosed(EventArgs e)
    {
        closed = true; tick.Stop(); if (hook != IntPtr.Zero) SN.UnhookWinEvent(hook); app.GameChanged -= Game; Microsoft.Win32.SystemEvents.UserPreferenceChanged -= Wall; try { NetworkInformation.NetworkStatusChanged -= Net2; } catch { }
        if (registered) { var d = Data(); Win.SHAppBarMessage(1, ref d); registered = false; } area?.Dispose(); area = null; base.OnClosed(e);
    }

    // ---------- place ----------
    public void Place()
    {
        var b = DockWindow.FindScreen(Cfg.Monitor).Bounds; double k = 1 / SN.Dpi; Left = b.Left * k; Top = b.Top * k; Width = b.Width * k; if (ShellTest.On) Left = -20000; else if (registered) Reserve(); if (area != null) Tray_();
    }
    Win.APPBARDATA Data() => new() { cbSize = Marshal.SizeOf<Win.APPBARDATA>(), hWnd = hwnd, uCallbackMessage = AbMsg, uEdge = 1 };
    /// <summary>Maximised windows begin under the bar.</summary>
    void Reserve()
    {
        if (closed) return; var d = Data(); if (!registered) { Win.SHAppBarMessage(0, ref d); registered = true; } var b = DockWindow.FindScreen(Cfg.Monitor).Bounds; int h = (int)Math.Round(H * SN.Dpi);
        d.rc = new Win.RECT { left = b.Left, top = b.Top, right = b.Right, bottom = b.Top + h }; Win.SHAppBarMessage(2, ref d); d.rc.top = b.Top; d.rc.bottom = b.Top + h; Win.SHAppBarMessage(3, ref d);
    }

    // ---------- colour ----------
    /// <summary>White on a dark wallpaper, black on a light one.</summary>
    public void Ink()
    {
        double l = 0.3;
        try
        {
            if (Cfg.Plexus) goto known; // dark at the top
            if (Cfg.VideoWall != "" && Thumbs.Load(Cfg.VideoWall, 256) is (BitmapSource film, true)) { l = Bright(new FormatConvertedBitmap(film, PixelFormats.Bgra32, null, 0)); goto known; }
            var f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Themes\TranscodedWallpaper"); if (!File.Exists(f)) f = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Desktop", "WallPaper", "") as string;
            var i = new BitmapImage(); i.BeginInit(); i.CacheOption = BitmapCacheOption.OnLoad; i.DecodePixelWidth = 320; i.UriSource = new Uri(f); i.EndInit(); l = Bright(new FormatConvertedBitmap(i, PixelFormats.Bgra32, null, 0)); known:;
            double Bright(BitmapSource b)
            {
            int w = b.PixelWidth, h = Math.Max(1, b.PixelHeight / 30); var p = new byte[w * h * 4]; b.CopyPixels(new Int32Rect(0, 0, w, h), p, w * 4, 0);
            double s = 0; for (int n = 0; n < p.Length; n += 4) s += p[n] * 0.11 + p[n + 1] * 0.59 + p[n + 2] * 0.3; return s / (w * h) / 255;
            }
        }
        catch { }
        dark = l < 0.66; ink = dark ? Brushes.White : new SolidColorBrush(Color.FromArgb(0xE6, 0, 0, 0)); Foreground = ink; ground.Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)); // clear, as in macOS; not quite, or clicks would fall through
        foreach (var x in right.Children.OfType<Cell>().Concat(tray.Children.OfType<Cell>())) x.Child.InvalidateVisual();
    }
    sealed class Switches : FrameworkElement
    {
        readonly MenuBar b; public Switches(MenuBar b) { this.b = b; Width = 17; Height = 15; }
        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize)); var pen = new Pen(b.ink, 1.3); foreach (var (y, on) in new[] { (0.9, true), (8.2, false) }) { var r = new Rect(1, y, 15, 5.9); dc.DrawRoundedRectangle(on ? b.ink : null, pen, r, 2.95, 2.95); var p = new Point(on ? r.Right - 3 : r.Left + 3, r.Y + 2.95); dc.DrawEllipse(on ? (b.dark ? Brushes.Black : Brushes.White) : b.ink, null, p, 1.6, 1.6); }
        }
    }

    // ---------- what it shows ----------
    void Beat()
    {
        tick.Interval = TimeSpan.FromMilliseconds(1005 - DateTime.Now.Millisecond); var t = DateTime.Now.ToString("dd'.'MM'.'yyyy   HH':'mm':'ss"); if (clock.Text != t) { clock.Text = t; clock.ToolTip = DateTime.Now.ToString("dddd, d MMMM yyyy"); }
        if (app.InGame) return; if (beat % 2 == 0) Volume(); if (++beat % 30 == 0) Net(); if (area != null && beat % 5 == 0) foreach (var i in area.TrayIcons.Where(i => !SN.IsWindow(i.HWnd)).ToList()) area.TrayIcons.Remove(i); // programs that died without a word
        if (front != IntPtr.Zero && !SN.IsWindow(front)) Front(SN.GetForegroundWindow());
    }
    void Volume()
    {
        var v = speaker.Read(); (double, bool)? n = v is { } x ? (Math.Round(x.level, 2), x.mute) : null; if (n == vol && vol != null) return; vol = n; ((Sign)sound.Child).Icon = n is not { } q || q.Item2 || q.Item1 <= 0 ? "audio-volume-muted" : q.Item1 < 0.34 ? "audio-volume-low" : q.Item1 < 0.67 ? "audio-volume-medium" : "audio-volume-high";
        sound.ToolTip = n is not { } z ? "Brak urządzenia dźwiękowego" : z.Item2 ? "Dźwięk wyciszony" : $"Głośność {z.Item1 * 100:0}%";
    }
    void Net()
    {
        try
        {
            var p = NetworkInformation.GetInternetConnectionProfile(); if (p == null) { netIcon = "network-wired-offline"; netName = ""; netKind = "Brak połączenia"; }
            else
            {
                bool ok = p.GetNetworkConnectivityLevel() == NetworkConnectivityLevel.InternetAccess; netName = p.ProfileName;
                if (p.IsWlanConnectionProfile) { netKind = "Wi-Fi"; netIcon = ok ? "nm-signal-" + (p.GetSignalBars() ?? 4) switch { 0 => 0, 1 => 25, 2 => 50, 3 => 75, _ => 100 } : "network-wireless-no-route"; } else { netKind = "Ethernet"; netIcon = ok ? "network-wired" : "network-wired-no-route"; }
                if (!ok) netKind += " – bez dostępu do internetu";
            }
        }
        catch { netIcon = "network-wired-offline"; netKind = "Sieć"; }
        ((Sign)net.Child).Icon = netIcon; net.ToolTip = netName == "" ? netKind : $"{netName} ({netKind})";
    }
    async Task Radios()
    {
        try { radio = (await Radio.GetRadiosAsync()).FirstOrDefault(r => r.Kind == RadioKind.Bluetooth); if (radio == null) return; Tray_(); radio.StateChanged += (_, _) => Dispatcher.BeginInvoke(Blue); Blue(); } catch { }
    }
    void Blue() { if (radio == null) return; bool on = radio.State == RadioState.On; blue.Visibility = Visibility.Visible; ((Sign)blue.Child).Icon = on ? "bluetooth-active" : "bluetooth-disabled"; blue.ToolTip = on ? "Bluetooth włączony" : "Bluetooth wyłączony"; }

    // ---------- the program in front ----------
    static readonly Dictionary<string, string> names = new(StringComparer.OrdinalIgnoreCase);
    void OnFront(IntPtr k, uint ev, IntPtr h, int obj, int child, uint th, uint time) => Front(h);
    void Front(IntPtr h)
    {
        if (h == IntPtr.Zero || h == hwnd) return; h = SN.GetAncestor(h, 3) is var o && o != IntPtr.Zero ? o : h; var cls = SN.ClassOf(h); SN.GetWindowThreadProcessId(h, out int pid); bool desk = cls is "Progman" or "WorkerW" || h == IntPtr.Zero || pid == Environment.ProcessId && SN.GetProp(h, SN.Mark) != IntPtr.Zero;
        if (!desk && (pid == Environment.ProcessId || cls is "Shell_TrayWnd" or "Windows.UI.Core.CoreWindow" or "XamlExplorerHostIslandWindow" or "Xaml_WindowedPopupClass" || (SN.GetWindowLong(h, SN.GWL_EXSTYLE) & SN.WS_EX_TOOLWINDOW) != 0)) return; // menus, Start, search, the dock: the program stays
        front = desk ? IntPtr.Zero : h; name.Text = desk ? "Pulpit" : Called(h, pid); win.Visibility = desk ? Visibility.Collapsed : Visibility.Visible;
    }
    static string Called(IntPtr h, int pid)
    {
        var p = OpenApps.PathOf(pid); var f = Path.GetFileName(p); if (f.Equals("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase)) return OpenApps.Text(h); return names.TryGetValue(p, out var n) ? n : names[p] = OpenApps.NameOf(p);
    }
    List<OpenApps.Win_> Mine() { if (front == IntPtr.Zero) return new(); var all = OpenApps.All(); var me = all.FirstOrDefault(w => w.Handle == front); return me == null ? new() : all.Where(w => w.Key == me.Key).ToList(); }

    // ---------- menus ----------
    ContextMenu Menu() { var m = new ContextMenu(); DockWindow.StyleMenu(m, app.MenuLook()); return m; }
    static MenuItem Add(ItemsControl to, string t, Action a, bool on = true, bool? check = null) { var m = new MenuItem { Header = t, IsEnabled = on, IsChecked = check == true }; if (a != null) m.Click += (_, _) => a(); to.Items.Add(m); return m; }
    static void Line(ItemsControl m) => m.Items.Add(new Separator());
    void Drop(ContextMenu m, Cell c)
    {
        var back = front; c.Held = true; c.Light(true); m.Closed += (_, _) => { c.Held = false; c.Light(c.IsMouseOver); if (SN.GetForegroundWindow() == hwnd && back != IntPtr.Zero && SN.IsWindow(back)) SN.SetForegroundWindow(back); };
        m.PlacementTarget = c; m.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom; m.VerticalOffset = 5; SN.SetForegroundWindow(hwnd); Dispatcher.BeginInvoke(() => m.IsOpen = true, DispatcherPriority.Input); // in front, or a click elsewhere would not close it
    }
    static void Open(string u, string a = "") { try { Process.Start(new ProcessStartInfo(u, a) { UseShellExecute = true })?.Dispose(); } catch { } }
    bool Sure(string q) => MessageBox.Show(q, "NovaDock", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) == MessageBoxResult.OK;

    void System_(Cell c)
    {
        var m = Menu(); Add(m, "O tym komputerze", () => Open("ms-settings:about")); Line(m); Add(m, "Ustawienia systemu…", () => Open("ms-settings:")); Add(m, "Tryb ciemny", () => SystemLook.Set(!SystemLook.Dark), true, SystemLook.Dark); Add(m, "Ustawienia NovaDock…", app.OpenSettings); Add(m, "Ikony na belce…", () => Dispatcher.BeginInvoke(() => Choose(c), DispatcherPriority.ApplicationIdle)); Line(m);
        Add(m, "Wymuś zakończenie programu…", () => FileOps.StartFiles(FilesApp.Monitor, app.Dir)); Line(m); Add(m, "Uśpij", () => System.Windows.Forms.Application.SetSuspendState(System.Windows.Forms.PowerState.Suspend, false, false));
        Add(m, "Uruchom ponownie…", () => { if (Sure("Uruchomić komputer ponownie?")) IconShow.Leave(app.Cfg, true, () => Open("shutdown.exe", "/r /t 0")); }); Add(m, "Wyłącz…", () => { if (Sure("Wyłączyć komputer?")) IconShow.Leave(app.Cfg, true, () => Open("shutdown.exe", "/s /t 0")); }); Line(m);
        Add(m, "Zablokuj ekran", () => LockWorkStation()); Add(m, "Wyloguj…", () => { if (Sure("Wylogować się z Windows?")) IconShow.Leave(app.Cfg, true, () => Open("shutdown.exe", "/l")); }); Line(m); Add(m, "Zamknij NovaDock…", () => { if (Sure("Zamknąć NovaDock? Wrócą pasek zadań i pulpit Windows.")) app.Quit(); }); Drop(m, c);
    }
    void Program_(Cell c)
    {
        var m = Menu(); var w = Mine(); var n = name.Text; if (front == IntPtr.Zero) { Add(m, "Nowe okno Nova Files", () => FileOps.StartFiles("home:", app.Dir)); Add(m, "Kosz", () => FileOps.StartFiles("bin:", app.Dir)); Drop(m, c); return; }
        Add(m, "Ukryj " + n, () => { foreach (var x in w) SN.ShowWindow(x.Handle, 6); }, w.Count > 0); Add(m, "Ukryj pozostałe", () => { foreach (var x in OpenApps.All()) if (w.All(q => q.Handle != x.Handle)) SN.ShowWindow(x.Handle, 6); }); Line(m); Add(m, "Zakończ " + n, () => { foreach (var x in w) Win.PostMessage(x.Handle, 0x10, IntPtr.Zero, IntPtr.Zero); }, w.Count > 0); Drop(m, c);
    }
    void Windows_(Cell c)
    {
        var m = Menu(); var h = front; void Sys(int cmd) => Win.PostMessage(h, 0x112, (IntPtr)cmd, IntPtr.Zero); int st = SN.GetWindowLong(h, SN.GWL_STYLE); Add(m, "Minimalizuj", () => Sys(0xF020), (st & 0x20000) != 0); Add(m, SN.IsZoomed(h) ? "Przywróć rozmiar" : "Powiększ", () => Sys(SN.IsZoomed(h) ? 0xF120 : 0xF030), (st & 0x10000) != 0); Add(m, "Zamknij okno", () => Sys(0xF060)); var w = Mine(); if (w.Count > 0) Line(m);
        foreach (var x in w.Take(20)) Add(m, (x.Title.Length > 70 ? x.Title[..70] + "…" : x.Title).Replace("_", "__"), () => Win.Activate(x.Handle), true, x.Handle == h); Drop(m, c);
    }
    void Network_(Cell c)
    {
        var m = Menu(); Add(m, netName == "" ? netKind : $"{netName}  ·  {netKind}", null, false); Line(m); Add(m, "Dostępne sieci…", () => Open("ms-availablenetworks:")); Add(m, "Ustawienia sieci…", () => Open("ms-settings:network-status")); Drop(m, c);
    }
    async void Bluetooth_(Cell c)
    {
        var m = Menu(); bool on = radio?.State == RadioState.On; Add(m, "Bluetooth", async () => { try { await Radio.RequestAccessAsync(); await radio.SetStateAsync(on ? RadioState.Off : RadioState.On); } catch { } }, true, on); Line(m);
        if (on) try { var d = await global::Windows.Devices.Enumeration.DeviceInformation.FindAllAsync(global::Windows.Devices.Bluetooth.BluetoothDevice.GetDeviceSelectorFromConnectionStatus(global::Windows.Devices.Bluetooth.BluetoothConnectionStatus.Connected)); foreach (var x in d) Add(m, x.Name, null, false); if (d.Count > 0) Line(m); } catch { }
        Add(m, "Ustawienia Bluetooth…", () => Open("ms-settings:bluetooth")); Drop(m, c);
    }
    void Sound_(Cell c)
    {
        var m = Menu(); var v = speaker.Read(); m.Items.Add(new Level(v?.level ?? 0, x => { speaker.Set(x); Volume(); })); Line(m); Add(m, "Wycisz", () => { speaker.Mute(!(v?.mute ?? false)); Volume(); }, v != null, v?.mute == true); Add(m, "Mikser głośności…", () => Open("ms-settings:apps-volume")); Add(m, "Ustawienia dźwięku…", () => Open("ms-settings:sound")); Drop(m, c);
    }
    /// <summary>The sound slider of a menu.</summary>
    sealed class Level : Separator
    {
        double v; readonly Action<double> set; public Level(double v, Action<double> set) { this.v = v; this.set = set; Style = null; Template = null; Focusable = false; }
        protected override Size MeasureOverride(Size s) => new(250, 42); Rect Track => new(14, 10, ActualWidth - 28, 22);
        void To(Point p) { v = Math.Clamp((p.X - Track.X - 11) / (Track.Width - 22), 0, 1); set(v); InvalidateVisual(); }
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { e.Handled = true; CaptureMouse(); To(e.GetPosition(this)); } protected override void OnMouseMove(MouseEventArgs e) { if (e.LeftButton == MouseButtonState.Pressed && IsMouseCaptured) To(e.GetPosition(this)); }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { e.Handled = true; var m = Parent as ContextMenu; ReleaseMouseCapture(); if (m?.IsOpen == true) Mouse.Capture(m, CaptureMode.SubTree); } // the menu needs the mouse back to close on a click outside
        protected override void OnMouseWheel(MouseWheelEventArgs e) { e.Handled = true; v = Math.Clamp(v + Math.Sign(e.Delta) * 0.02, 0, 1); set(v); InvalidateVisual(); }
        protected override void OnRender(DrawingContext dc)
        {
            var t = Track; dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize)); dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0x46, 0x80, 0x80, 0x88)), null, t, 11, 11); double x = t.X + 11 + (t.Width - 22) * v;
            dc.PushClip(new RectangleGeometry(t, 11, 11)); dc.DrawRectangle(Brushes.White, null, new Rect(t.X, t.Y, x - t.X + 11, t.Height)); dc.Pop(); dc.DrawEllipse(Brushes.White, new Pen(new SolidColorBrush(Color.FromArgb(0x50, 0, 0, 0)), 0.8), new Point(x, t.Y + 11), 10.6, 10.6);
            dc.DrawText(new FormattedText(v <= 0 ? "\uE74F" : "\uE767", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe Fluent Icons"), 12, new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)), 1.5), new Point(t.X + 7, t.Y + 5));
        }
    }

    // ---------- icons of programs ----------
    NotificationArea area; ManagedShell.AppBar.AppBarManager edges; TrayService service; readonly Dictionary<NotifyIcon, Cell> cells = new(); DispatcherTimer later; static readonly string[] Ours = { NotificationArea.VOLUME_GUID, NotificationArea.NETWORK_GUID, NotificationArea.POWER_GUID, NotificationArea.MEETNOW_GUID, NotificationArea.HEALTH_GUID };
    void StartTray()
    {
        if (!Cfg.BarTray) return;
        try
        {
            service = new TrayService(); area = new NotificationArea(Array.Empty<string>(), service, new ExplorerTrayService()); later = new DispatcherTimer(TimeSpan.FromMilliseconds(150), DispatcherPriority.Background, (_, _) => { later.Stop(); Tray_(); }, Dispatcher); later.Stop();
            area.TrayIcons.CollectionChanged += (_, _) => { later.Stop(); later.Start(); }; area.Initialize(); edges = new ManagedShell.AppBar.AppBarManager(new ManagedShell.AppBar.ExplorerHelper(area)); // hands reserved edges on to Explorer: ours and those of other programs
        }
        catch (Exception e) { app.Log("menu bar, tray: " + e); area = null; }
    }
    static string Who(NotifyIcon i) => string.IsNullOrEmpty(i.Path) ? i.Title ?? "" : Path.GetFileName(i.Path).ToLowerInvariant();
    IEnumerable<NotifyIcon> Shown() => area == null ? Array.Empty<NotifyIcon>() : area.TrayIcons.Where(i => !i.IsHidden && i.Icon != null && !Ours.Contains(i.GUID.ToString()) && Who(i) != "novadock.exe" && !(radio != null && i.Title?.Contains("Bluetooth") == true && i.Path?.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows), StringComparison.OrdinalIgnoreCase) == true));
    void Tray_()
    {
        if (closed || area == null) return; var all = Shown().ToList(); var see = all.Where(i => showAll || !Cfg.BarHidden.Contains(Who(i))).ToList(); arrow.Visibility = all.Any(i => Cfg.BarHidden.Contains(Who(i))) ? Visibility.Visible : Visibility.Collapsed; ((TextBlock)arrow.Child).Text = showAll ? "\uE76C" : "\uE76B";
        foreach (var gone in cells.Keys.Where(k => !area.TrayIcons.Contains(k)).ToList()) { gone.PropertyChanged -= Turned; cells.Remove(gone); } tray.Children.Clear(); foreach (var i in see) tray.Children.Add(cells.TryGetValue(i, out var c) ? c : cells[i] = Make(i));
    }
    void Turned(object s, System.ComponentModel.PropertyChangedEventArgs e)
    {
        var i = (NotifyIcon)s; if (e.PropertyName == nameof(NotifyIcon.IsHidden) || e.PropertyName == nameof(NotifyIcon.Icon) && !cells.ContainsKey(i)) { later.Stop(); later.Start(); return; }
        if (!cells.TryGetValue(i, out var c)) return; if (e.PropertyName == nameof(NotifyIcon.Icon)) ((Sign)c.Child).Image = Mono(i.Icon); else if (e.PropertyName == nameof(NotifyIcon.Title)) c.ToolTip = string.IsNullOrWhiteSpace(i.Title) ? null : i.Title;
    }
    Cell Make(NotifyIcon i)
    {
        var c = new Cell(new Sign(this, null, 16) { Image = Mono(i.Icon) }, string.IsNullOrWhiteSpace(i.Title) ? null : i.Title, 6); i.PropertyChanged += Turned; int dbl = System.Windows.Forms.SystemInformation.DoubleClickTime;
        static uint At() { SN.GetCursorPos(out var p); return (uint)((p.Y << 16) | (p.X & 0xFFFF)); } void Spot() { var p = c.PointToScreen(new Point()); i.Placement = new ManagedShell.Interop.NativeMethods.Rect((int)p.X, (int)p.Y, (int)(p.X + c.ActualWidth * SN.Dpi), (int)(p.Y + c.ActualHeight * SN.Dpi)); }
        c.MouseEnter += (_, _) => { Spot(); i.IconMouseEnter(At()); }; c.MouseLeave += (_, _) => i.IconMouseLeave(At()); c.MouseMove += (_, _) => i.IconMouseMove(At());
        c.MouseDown += (_, e) => { e.Handled = true; Spot(); i.IconMouseDown(e.ChangedButton, At(), dbl); }; c.MouseUp += (_, e) => { e.Handled = true; i.IconMouseUp(e.ChangedButton, At(), dbl); }; return c;
    }
    void Choose(Cell at)
    {
        var m = Menu(); Add(m, "Pokazuj na belce:", null, false); foreach (var g in Shown().GroupBy(Who)) { var k = g.Key; var t = OpenApps.NameOf(g.First().Path); Add(m, (string.IsNullOrEmpty(t) ? k : t).Replace("_", "__"), () => { if (!Cfg.BarHidden.Remove(k)) Cfg.BarHidden.Add(k); app.SaveConfig(); Tray_(); }, true, !Cfg.BarHidden.Contains(k)); } Drop(m, at);
    }

    /// <summary>One colour, as macOS wants its bar icons: what is bright stays full, what is dark turns half transparent, so the drawing inside survives.</summary>
    internal static ImageSource Mono(ImageSource src)
    {
        if (src is not BitmapSource s) return src; var b = new FormatConvertedBitmap(s, PixelFormats.Bgra32, null, 0); int w = b.PixelWidth, h = b.PixelHeight; var p = new byte[w * h * 4]; b.CopyPixels(p, w * 4, 0);
        double L(int i) => 0.3 * p[i + 2] + 0.59 * p[i + 1] + 0.11 * p[i]; var seen = new List<double>(); for (int i = 0; i < p.Length; i += 4) if (p[i + 3] > 150) seen.Add(L(i)); if (seen.Count < 4) return src; seen.Sort();
        double lo = seen[seen.Count / 20], hi = seen[seen.Count * 19 / 20]; bool flat = hi - lo < 36; // a sign of one colour stays whole
        for (int i = 0; i < p.Length; i += 4) { double k = flat ? 1 : 0.28 + 0.72 * Math.Pow(Math.Clamp((L(i) - lo) / (hi - lo), 0, 1), 1.15); p[i + 3] = (byte)(p[i + 3] * k); p[i] = p[i + 1] = p[i + 2] = 255; }
        var o = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, p, w * 4); o.Freeze(); return o;
    }

    static void Keys(params byte[] k) { foreach (var x in k) keybd_event(x, 0, 0, IntPtr.Zero); foreach (var x in k.Reverse()) keybd_event(x, 0, 2, IntPtr.Zero); }
    [DllImport("user32.dll")] static extern void keybd_event(byte k, byte s, int f, IntPtr e); [DllImport("user32.dll")] static extern bool LockWorkStation();

    // ---------- test hooks ----------
    internal int IconCount => tray.Children.Count; internal void TestName(string n) { name.Text = n; } internal void TestTray(IEnumerable<ImageSource> i) { foreach (var x in i) tray.Children.Add(new Cell(new Sign(this, null, 16) { Image = Mono(x) }, null, 6)); arrow.Visibility = Visibility.Visible; blue.Visibility = Visibility.Visible; ((Sign)blue.Child).Icon = "bluetooth-active"; }
}
