using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace NovaDock;

public partial class DockWindow
{
    public const string RecycleBin = "::{645FF040-5081-101B-9F08-00AA002F954E}";
    public static readonly List<DockWindow> All = new();
    static bool exiting;
    static readonly CultureInfo PL = new("pl-PL");

    DispatcherTimer widgetTimer;
    int tick;
    bool gameHidden, userHidden;
    readonly List<int> hotkeyIds = new();
    public readonly List<string> HotkeyErrors = new();
    public bool IsMain => store.BaseName == "settings";
    public string DockName => IsMain ? "Dok główny" : (string.IsNullOrWhiteSpace(Cfg.Name) ? store.BaseName : Cfg.Name);

    void InitStage4()
    {
        InitTaskbarWatch();
        All.Add(this);
        // the dock only closes through "Zamknij NovaDock" or "Usuń dok" (not Alt+F4 or a stray WM_CLOSE)
        Closing += (_, e) => { if (!exiting && !allowClose) { e.Cancel = true; Log("blocked close request"); } };
        Closed += (_, _) =>
        {
            All.Remove(this);
            UnregisterHotkeys(); if (IsMain) { fade?.Dispose(); fade = null; }
            Log($"dock closed (exiting={exiting})");
            if (exiting) Application.Current.Shutdown();
        };
        widgetTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        widgetTimer.Tick += (_, _) => RefreshWidgets(false);
        widgetTimer.Start();
        SourceInitialized += (_, _) => { RegisterHotkeys(); Dispatcher.BeginInvoke(UpdateGlass); };
        Closed += (_, _) => CloseGlass();
    }

    // ---------- widgets ----------
    double? cpuThisTick; (double, double, double)? ramThisTick;

    public void RefreshWidgets(bool force)
    {
        if ((gameHidden || userHidden) && !force) return;
        tick++;
        cpuThisTick = null; ramThisTick = null;
        var now = DateTime.Now;
        bool changed = false;
        foreach (var sl in view.Slots)
        {
            switch (sl.Item.Widget)
            {
                case "Start": if (sl.Image == null && (sl.Image = Art.Get("start", 256, () => RefreshWidgets(true))) != null) changed = true; break;
                case "Clock":
                    var second = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, now.Second);
                    if (force || sl.State is not DateTime last || last != second)
                    {
                        sl.State = second; // redraw every second for the second hand
                        sl.Image = WidgetArt.Clock(now);
                        sl.DynLabel = now.ToString("dddd, d MMMM yyyy, HH:mm", PL);
                        changed = true;
                    }
                    break;
                case "Calendar":
                    if (force || sl.State is not DateTime d || d.Date != now.Date)
                    {
                        sl.State = now.Date; sl.Image = WidgetArt.Calendar(now);
                        sl.DynLabel = $"{now.ToString("dddd, d MMMM yyyy", PL)} · tydzień {ISOWeek.GetWeekOfYear(now)}";
                        changed = true;
                    }
                    break;
                case "Cpu":
                    if (force || tick % 2 == 0)
                    {
                        cpuThisTick ??= SysStats.Cpu();
                        int v = (int)Math.Round(cpuThisTick.Value);
                        double g = SysStats.CpuGhz();
                        string gs = g > 0 ? $"{g:0.0} GHz" : null;
                        if (force || sl.State is not string old || old != $"{v}|{gs}")
                        {
                            sl.State = $"{v}|{gs}";
                            sl.Image = WidgetArt.Gauge("CPU", v, gs);
                            sl.DynLabel = g > 0 ? $"Procesor: {v}% · {g:0.00} GHz" : $"Procesor: {v}%";
                            changed = true;
                        }
                    }
                    break;
                case "Ram":
                    if (force || tick % 5 == 0)
                    {
                        ramThisTick ??= SysStats.Ram();
                        var (p, u, t) = ramThisTick.Value;
                        sl.DynLabel = $"Pamięć: {u:0.0} z {t:0.0} GB ({p:0}%)";
                        if (force || sl.State is not double old || old != p) { sl.State = p; sl.Image = WidgetArt.Gauge("RAM", p); changed = true; }
                    }
                    break;
                case "Battery":
                    Batteries.Start(); var bat = Batteries.Now;
                    if (force || !ReferenceEquals(sl.State, bat)) { sl.State = bat; sl.Image = WidgetArt.Batteries(bat); sl.DynLabel = bat.Count == 0 ? "Baterie: brak urządzeń" : string.Join("  ·  ", bat.Select(b => b.Long)); changed = true; }
                    break;
                case "Weather":
                    if (force && sl.State == null) { sl.Image = WidgetArt.Weather(3, null); sl.DynLabel = $"{sl.Item.City}: pobieranie…"; changed = true; }
                    if (!sl.Fetching && (sl.State == null || (now - sl.LastUpdate).TotalMinutes >= 10) && (now - sl.LastUpdate).TotalSeconds > 60)
                        FetchWeather(sl);
                    break;
                default:
                    if (sl.Item.Path == RecycleBin && (force || tick % 3 == 0) && !sl.Fetching)
                    {
                        sl.Fetching = true; var bin = sl; // counting a full bin takes time: not on the thread that draws
                        Task.Run(SysStats.RecycleBin).ContinueWith(t => Dispatcher.BeginInvoke(() => { bin.Fetching = false; if (t.IsCompletedSuccessfully) Bin(bin, t.Result.count, t.Result.bytes, force); }));
                    }
                    break;
            }
        }
        if (changed) view.InvalidateVisual();
    }

    void Bin(Slot sl, long cnt, long bytes, bool force)
    {
        bool live = ShellHost.Cfg.FilesMacFolders && string.IsNullOrEmpty(sl.Item.IconPath); // the same bin as on the desktop
        if (force || sl.State is not long old || old != cnt || live != (sl.Live != null))
        {
            sl.State = cnt;
            // own empty / full icon: the shell's icon for the bin is cached and goes stale
            if (string.IsNullOrEmpty(sl.Item.IconPath)) { var ri = IconLoader.RecycleIcon(cnt > 0); if (Environment.GetCommandLineArgs().Contains("--debug-bin")) Log($"bin cnt={cnt} icon={(ri == null ? "null" : ri.Width.ToString())}"); sl.Image = ri ?? sl.Image; }
            sl.Live = live ? "trash" : null; sl.Symbol = cnt > 0 ? "full" : null;
            if (live) { void Put() { if (sl.Live != null && LiveIcon.Bin(sl.Symbol == "full", 256, Put) is { } i) { sl.Image = i; view.InvalidateVisual(); } } Put(); }
            sl.DynLabel = cnt <= 0 ? $"{sl.Item.Label} (pusty)" : $"{sl.Item.Label}: {cnt} elem. ({Size(bytes)})";
            view.InvalidateVisual();
        }
    }

    static string Size(long b) => b >= 1L << 30 ? $"{b / 1073741824.0:0.0} GB" : b >= 1 << 20 ? $"{b / 1048576.0:0} MB" : $"{b / 1024.0:0} KB";

    async void FetchWeather(Slot sl)
    {
        var it = sl.Item;
        if (it.Lat == 0 && it.Lon == 0) return;
        sl.Fetching = true;
        try
        {
            var r = await WeatherService.Get(it.Lat, it.Lon);
            sl.State = r;
            sl.Image = WidgetArt.Weather(r.Code, r.Temp, r.IsDay);
            sl.DynLabel = $"{it.City}: {Math.Round(r.Temp):0}°C, {WidgetArt.WeatherText(r.Code)}";
        }
        catch { sl.DynLabel = $"{it.City}: brak połączenia (spróbuję ponownie)"; }
        sl.LastUpdate = DateTime.Now;
        sl.Fetching = false;
        view.InvalidateVisual();
    }

    bool WidgetClick(Slot s)
    {
        switch (s.Item.Widget)
        {
            case "Start": StartMenu(s); return true;
            case "Clock": Shell("ms-clock:"); return true;
            case "Battery": ShowPopup(BatteryPanel(), s, null); return true;
            case "Cpu" or "Ram": Shell("taskmgr.exe"); return true;
            case "Calendar":
                var cal = new System.Windows.Controls.Calendar { DisplayDate = DateTime.Today, SelectedDate = DateTime.Today, IsTodayHighlighted = true };
                ShowPopup(new Viewbox { Width = 330, Child = cal, Margin = new Thickness(8) }, s, Brushes.White);
                return true;
            case "Weather":
                if (s.State is WeatherService.Report r) ShowPopup(WeatherPanel(s.Item.City, r), s, null);
                else { s.LastUpdate = DateTime.MinValue; FetchWeather(s); }
                return true;
        }
        return false;
    }

    static void Shell(string what) { try { Process.Start(new ProcessStartInfo(what) { UseShellExecute = true }); } catch { } }

    static UIElement BatteryPanel()
    {
        var p = new StackPanel { Margin = new Thickness(18, 14, 18, 8), MinWidth = 260 }; p.Children.Add(new TextBlock { Text = "Baterie", Foreground = Brushes.White, FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12) });
        foreach (var b in Batteries.Now)
        {
            var t = new StackPanel { Margin = new Thickness(13, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Children = { new TextBlock { Text = b.Name, Foreground = Brushes.White, FontSize = 14, FontWeight = FontWeights.SemiBold }, new TextBlock { Text = b.Text + (b.Charging && b.Percent >= 0 ? ", ładuje się" : ""), Foreground = Brushes.LightGray, FontSize = 12.5 } } };
            p.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12), Children = { Ring.Of(b, 42, 4), t } });
        }
        if (Batteries.Now.Count == 0) p.Children.Add(new TextBlock { Text = "Żadne podłączone urządzenie nie podaje stanu baterii.", Foreground = Brushes.LightGray, Margin = new Thickness(0, 0, 0, 10) });
        return p;
    }

    UIElement WeatherPanel(string city, WeatherService.Report r)
    {
        var p = new StackPanel { Margin = new Thickness(16, 12, 16, 14), MinWidth = 300 };
        p.Children.Add(new TextBlock { Text = city, Foreground = Brushes.White, FontSize = 18, FontWeight = FontWeights.SemiBold });
        p.Children.Add(new TextBlock { Text = $"Teraz {Math.Round(r.Temp):0}°C, {WidgetArt.WeatherText(r.Code)}", Foreground = Brushes.LightGray, Margin = new Thickness(0, 2, 0, 10) });
        foreach (var d in r.Days)
        {
            var g = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            void Cell(UIElement e, int c) { Grid.SetColumn(e, c); g.Children.Add(e); }
            Cell(new Image { Source = WidgetArt.Weather(d.Code, null, true), Width = 30, Height = 30, HorizontalAlignment = HorizontalAlignment.Left }, 0);
            Cell(new TextBlock { Text = d.Date.Date == DateTime.Today ? "dziś" : d.Date.ToString("ddd d.MM", PL), Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center }, 1);
            Cell(new TextBlock { Text = WidgetArt.WeatherText(d.Code), Foreground = Brushes.LightGray, VerticalAlignment = VerticalAlignment.Center }, 2);
            Cell(new TextBlock { Text = $"{Math.Round(d.Max):0}° / {Math.Round(d.Min):0}°", Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) }, 3);
            p.Children.Add(g);
        }
        p.Children.Add(new TextBlock { Text = "Dane: Open-Meteo.com", Foreground = Brushes.Gray, FontSize = 11, Margin = new Thickness(0, 10, 0, 0) });
        return p;
    }

    void ShowPopup(UIElement content, Slot s, Brush bg)
    {
        var w = new Window
        {
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, Topmost = true,
            SizeToContent = SizeToContent.WidthAndHeight, Left = -20000, Top = -20000, Content = content,
            Background = bg ?? new SolidColorBrush(Color.FromRgb(0x22, 0x25, 0x2D)), FontFamily = AppleFont.Ui, FontSize = 13
        };
        var anchor = view.ScreenRect(s);
        string edge = Cfg.Edge;
        bool closing = false;
        w.SourceInitialized += (_, _) => Win.RoundCorners(new WindowInteropHelper(w).Handle);
        w.ContentRendered += (_, _) =>
        {
            var m = PresentationSource.FromVisual(w).CompositionTarget.TransformFromDevice;
            double cx = (anchor.Left + anchor.Width / 2) * m.M11, cy = (anchor.Top + anchor.Height / 2) * m.M22, gap = 14, l, t;
            switch (edge)
            {
                case "Top": l = cx - w.ActualWidth / 2; t = anchor.Bottom * m.M22 + gap; break;
                case "Left": l = anchor.Right * m.M11 + gap; t = cy - w.ActualHeight / 2; break;
                case "Right": l = anchor.Left * m.M11 - gap - w.ActualWidth; t = cy - w.ActualHeight / 2; break;
                default: l = cx - w.ActualWidth / 2; t = anchor.Top * m.M22 - gap - w.ActualHeight; break;
            }
            w.Left = Math.Clamp(l, SystemParameters.VirtualScreenLeft + 4, SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - w.ActualWidth - 4);
            w.Top = Math.Clamp(t, SystemParameters.VirtualScreenTop + 4, SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - w.ActualHeight - 4);
        };
        w.Deactivated += (_, _) => { if (!closing) { closing = true; w.Close(); } };
        w.KeyDown += (_, e) => { if (e.Key == Key.Escape) w.Close(); };
        stackWin?.Close();
        w.Show(); w.Activate();
    }

    void AddWidget(string kind, string label, Action<DockItem> setup = null)
    {
        var it = new DockItem { Label = label, Widget = kind };
        setup?.Invoke(it);
        Cfg.Items.Add(it);
        view.Slots.Add(new Slot { Item = it, Image = IconLoader.Letter(label) });
        RefreshWidgets(true);
        Changed();
    }

    async void AddWeather(DockItem existing = null)
    {
        var city = InputDialog.Ask("Miasto (np. Kraków, Gdańsk, Berlin):", existing?.City ?? "Warszawa");
        if (string.IsNullOrWhiteSpace(city)) return;
        (string name, double lat, double lon)? g = null;
        try { g = await WeatherService.Geocode(city.Trim()); } catch { }
        if (g == null) { MessageBox.Show($"Nie znaleziono miasta „{city}” albo brak połączenia z internetem.", "NovaDock"); return; }
        if (existing != null)
        {
            existing.City = g.Value.name; existing.Lat = g.Value.lat; existing.Lon = g.Value.lon; existing.Label = "Pogoda – " + g.Value.name;
            var sl = view.Slots.FirstOrDefault(x => x.Item == existing);
            if (sl != null) { sl.State = null; sl.LastUpdate = DateTime.MinValue; }
            RefreshWidgets(true); Changed();
            return;
        }
        AddWidget("Weather", "Pogoda – " + g.Value.name, it => { it.City = g.Value.name; it.Lat = g.Value.lat; it.Lon = g.Value.lon; });
    }

    void InsertGap(string kind, Slot after)
    {
        var it = new DockItem { Label = kind == "Separator" ? "Separator" : "Odstęp", Widget = kind };
        int idx = after != null ? view.Slots.IndexOf(after) + 1 : view.Slots.Count;
        idx = Math.Clamp(idx, 0, view.Slots.Count);
        Cfg.Items.Insert(ItemAt(idx), it);
        view.Slots.Insert(idx, new Slot { Item = it });
        Changed();
    }

    void AddStage4Menu(ContextMenu cm, Slot s)
    {
        if (s?.Item.Path == RecycleBin)
            cm.Items.Add(MI("Opróżnij kosz…", async () => { await SysStats.EmptyRecycleBin(IntPtr.Zero); foreach (var d in All) d.RefreshWidgets(true); }));
        if (s?.Item.Widget == "Weather")
            cm.Items.Add(MI("Zmień miasto…", () => AddWeather(s.Item)));
        if (s?.Item.Widget == "Spacer")
        {
            var gw = new MenuItem { Header = "Szerokość odstępu" };
            foreach (var (txt, val) in new[] { ("Wąski", 0.3), ("Średni", 0.6), ("Szeroki", 1.0), ("Bardzo szeroki", 2.0), ("Ogromny", 4.0) })
            {
                var mi = new MenuItem { Header = txt, IsCheckable = true, IsChecked = Math.Abs(s.Item.Gap - val) < 0.01 };
                mi.Click += (_, _) => { s.Item.Gap = val; Changed(); PositionWindow(); };
                gw.Items.Add(mi);
            }
            cm.Items.Add(gw);
        }
        cm.Items.Add(MI(s != null ? "Wstaw separator za tą ikoną" : "Dodaj separator (linia)", () => InsertGap("Separator", s)));
        cm.Items.Add(MI(s != null ? "Wstaw odstęp za tą ikoną" : "Dodaj odstęp (pusta przerwa)", () => InsertGap("Spacer", s)));
        var w = new MenuItem { Header = "Dodaj widżet" };
        w.Items.Add(MI("Zegar", () => AddWidget("Clock", "Zegar")));
        w.Items.Add(MI("Kalendarz", () => AddWidget("Calendar", "Kalendarz")));
        w.Items.Add(MI("Procesor (CPU)", () => AddWidget("Cpu", "Procesor")));
        w.Items.Add(MI("Pamięć RAM", () => AddWidget("Ram", "Pamięć RAM")));
        w.Items.Add(MI("Baterie urządzeń", () => AddWidget("Battery", "Baterie")));
        w.Items.Add(MI("Pogoda…", () => AddWeather()));
        w.Items.Add(MI("Kosz (z licznikiem)", () =>
        {
            var it = new DockItem { Label = "Kosz", Path = RecycleBin };
            Cfg.Items.Add(it); view.Slots.Add(new Slot { Item = it, Image = IconLoader.Load(it) }); RefreshWidgets(true); Changed();
        }));
        cm.Items.Add(w);
        cm.Items.Add(new Separator());
        cm.Items.Add(MI("Nowy dok", NewDock));
        if (!IsMain) cm.Items.Add(MI($"Usuń ten dok ({DockName})…", RemoveDock));
    }

    // ---------- multiple docks ----------
    public static IEnumerable<ConfigStore> DiscoverStores(string dir)
    {
        yield return new ConfigStore(dir);
        var d = dir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NovaDock");
        if (!Directory.Exists(d)) yield break;
        foreach (var f in Directory.GetFiles(d, "dock*.json").OrderBy(f => f))
        {
            var n = Path.GetFileNameWithoutExtension(f);
            if (System.Text.RegularExpressions.Regex.IsMatch(n, @"^dock\d+$")) yield return new ConfigStore(dir, n);
        }
    }

    void NewDock()
    {
        int n = 2;
        while (File.Exists(Path.Combine(store.Dir, $"dock{n}.json")) || All.Any(d => d.store.BaseName == $"dock{n}")) n++;
        var st = new ConfigStore(store.Dir, $"dock{n}");
        var used = All.Select(d => d.Cfg.Edge).ToHashSet();
        var c = new DockConfig { Name = $"Dok {n}", Items = new() };
        c.ApplyTheme(Cfg);
        c.Edge = new[] { "Left", "Right", "Top", "Bottom" }.FirstOrDefault(e => !used.Contains(e)) ?? "Left";
        st.Save(c);
        new DockWindow(st, st.Load(), Array.Empty<string>()).Show();
    }

    void RemoveDock()
    {
        if (MessageBox.Show($"Usunąć „{DockName}”?\nJego ustawienia zostaną zachowane w folderze kopii zapasowych.", "NovaDock", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        saveTimer.Stop();
        store.Save(Cfg);
        allowClose = true; Close();
        try { File.Move(store.MainPath, Path.Combine(store.BackupDir, $"{store.BaseName}-removed-{DateTime.Now:yyyyMMdd-HHmmss}.json")); } catch { }
    }

    bool allowClose;
    void Log(string m) { try { File.AppendAllText(Path.Combine(store.Dir, "error.log"), $"{DateTime.Now:s} [{DockName}] {m}\n"); } catch { } }

    public static bool AllAway => All.All(d => d.view.Away); static bool leaving;
    /// <summary>First the icons go away, in this process and in the other one.</summary>
    public static void ExitAll()
    {
        if (leaving || exiting) return; leaving = true; if (ShellTest.On || AllAway) ExitNow(); else IconShow.Leave(ShellHost.Cfg, false, ExitNow);
    }
    static void ExitNow()
    {
        exiting = true;
        Tray.Remove();
        foreach (var d in All.ToList()) d.Close();
        Application.Current.Shutdown();
    }

    // ---------- game mode ----------
    void CheckGameMode()
    {
        bool fs = Cfg.GameMode && FullscreenOnMyMonitor();
        if (fs == gameHidden) return;
        gameHidden = fs; if (fs && IsMain) Genie.ForgetAll(); if (!fs) GameRest.Set(false); // the graphics card first, then the dock
        ApplyVisibility(); if (fs && All.All(d => d.gameHidden)) GameRest.Set(true); if (!fs && openCb != null) RefreshOpen();
    }
    static GameFade fade;
    /// <summary>The dark moment between the desktop and a game; the switch in the settings takes effect at once.</summary>
    void Fade()
    {
        bool want = Cfg.GameMode && Cfg.GameFade && !ShellTest.On; if (want == (fade != null)) return; if (!want) { fade.Dispose(); fade = null; return; }
        fade = new GameFade(_ => Dispatcher.BeginInvoke(DispatcherPriority.Send, () => { foreach (var d in All.ToList()) d.CheckGameMode(); }));
        }

    void ApplyVisibility()
    {
        bool show = !gameHidden && !userHidden;
        if (show && !IsVisible) { Show(); runTimer.Start(); RefreshWidgets(true); }
        else if (!show && IsVisible) { ClosePreview(); Hide(); lens?.Rest(); backdrop?.Hide(); runTimer.Stop(); }
    }

    bool FullscreenOnMyMonitor()
    {
        if (SHQueryUserNotificationState(out int st) == 0 && st == 3) return true; // exclusive D3D fullscreen
        var fg = Win.GetForegroundWindow();
        if (fg == IntPtr.Zero || All.Any(d => new WindowInteropHelper(d).Handle == fg)) return false;
        if (SN.GetProp(fg, SN.Mark) != IntPtr.Zero) return false; // our own desktop covers the screen but is no game
        var cls = Win.ClassOf(fg);
        if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return false;
        if ((Win.GetWindowLong(fg, -16) & 0x00C00000) == 0x00C00000) return false; // has a title bar: a normal window
        Win.GetWindowRect(fg, out var r);
        var b = FindScreen(Cfg.Monitor).Bounds;
        return r.left <= b.Left && r.top <= b.Top && r.right >= b.Right && r.bottom >= b.Bottom;
    }

    // ---------- hotkeys (main dock only) ----------
    static readonly Dictionary<string, int> ModMap = new() { ["CtrlAlt"] = 0x2 | 0x1, ["WinAlt"] = 0x8 | 0x1, ["CtrlShift"] = 0x2 | 0x4, ["AltShift"] = 0x1 | 0x4 };
    public static string ModText(string m) => m switch { "CtrlAlt" => "Ctrl+Alt", "WinAlt" => "Win+Alt", "CtrlShift" => "Ctrl+Shift", "AltShift" => "Alt+Shift", _ => "" };

    void RegisterHotkeys()
    {
        UnregisterHotkeys();
        HotkeyErrors.Clear();
        if (!IsMain || !ModMap.TryGetValue(Cfg.HotkeyMods ?? "", out int mods)) return;
        var h = new WindowInteropHelper(this).Handle;
        if (h == IntPtr.Zero) return;
        for (int i = 0; i < 10; i++)
        {
            int id = 0xB000 + i, vk = i < 9 ? 0x31 + i : 0x30;
            if (RegisterHotKey(h, id, mods | 0x4000, vk)) hotkeyIds.Add(id);
            else HotkeyErrors.Add($"{ModText(Cfg.HotkeyMods)}+{(i < 9 ? i + 1 : 0)}");
        }
    }

    void UnregisterHotkeys()
    {
        var h = new WindowInteropHelper(this).Handle;
        foreach (var id in hotkeyIds) UnregisterHotKey(h, id);
        hotkeyIds.Clear();
    }

    public static void ToggleAll()
    {
        bool hide = !(All.FirstOrDefault()?.userHidden ?? false);
        foreach (var d in All) { d.userHidden = hide; d.ApplyVisibility(); }
    }

    void OnHotkey(int i)
    {
        if (i == 9) { ToggleAll(); return; }
        var own = view.Slots.Where(s => !s.Temp).ToList(); if (i < own.Count) OnSlotClick(own[i]);
    }

    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, int mods, int vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
    [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);
}
