using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Path = System.IO.Path;

namespace NovaDock;

/// <summary>
/// The island: nothing at all until something happens, then a dark glass pill slides in from the top edge, says it and leaves.
/// Speaks at: a notification, a track that starts, volume, a finished download, a device battery, the end of a timer. A click opens the panel.
/// </summary>
public class Island : Window
{
    const double W = 560, H = 400;                         // room for the open panel and its overshoot
    static readonly FontFamily Ui = AppleFont.Ui, Glyph = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    static readonly Brush White = Brushes.White, Dim = Fz(0xFF98989F), Faint = Fz(0xFF2C2C2E), Orange = Fz(0xFFFF9F0A), Green = Fz(0xFF30D158), Blue = Fz(0xFF0A84FF);
    static Brush Fz(uint c) { var b = new SolidColorBrush(Color.FromArgb((byte)(c >> 24), (byte)(c >> 16), (byte)(c >> 8), (byte)c)); b.Freeze(); return b; }

    readonly ShellApp app;
    ShellConfig Cfg => app.Cfg;
    readonly MediaHub media = new();
    readonly Speaker speaker = new();
    readonly Border pill; readonly Grid stage = new(); readonly ScaleTransform zoom = new(1, 1); readonly TranslateTransform slide = new(); readonly Border shade; const double Room = 14;
    static readonly Brush Rim = Edge_(); static Brush Edge_() { var b = new LinearGradientBrush(Color.FromArgb(0x70, 255, 255, 255), Color.FromArgb(0x1C, 255, 255, 255), 90); b.Freeze(); return b; }
    /// <summary>Dark glass; c colours its left end (album cover, program).</summary>
    static Brush Glass(Color c)
    {
        Color M(double k) => c.A == 0 ? Color.FromArgb(0xF6, 0x1A, 0x1B, 0x20) : Color.FromArgb(0xF6, (byte)(0x1A + (c.R - 0x1A) * k), (byte)(0x1B + (c.G - 0x1B) * k), (byte)(0x20 + (c.B - 0x20) * k));
        var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0.25) }; b.GradientStops.Add(new(M(0.42), 0)); b.GradientStops.Add(new(M(0.12), 0.55)); b.GradientStops.Add(new(M(0), 1)); b.Freeze(); return b;
    }
    Spring w = new(120), h = new(34), r = new(17), pop = new(1), vis = new(0); bool resting = true, ready;
    FrameworkElement shown; string shownKey = "";
    readonly DispatcherTimer tick, fast;
    bool open, hover, looping, gone; DateTime leftAt = DateTime.MaxValue;
    long lastFrame; IntPtr hwnd;

    record Notice(string Key, double Width, Func<FrameworkElement> Build, DateTime Until, Color Tint = default, double Height = 60);
    Notice notice;
    (double level, bool mute, string device)? lastVol; string lastTrack = "";
    DateTime? timerEnd; TimeSpan timerLength;
    readonly List<string> shelf = new();
    FileSystemWatcher downloads;
    WeatherService.Report weather; DateTime weatherAt; (double lat, double lon)? place;
    Track fakeTrack; // --demo only
    Track Now => fakeTrack ?? (Cfg.IslandMusic ? media.Current : null);

    // live parts of the current view
    readonly List<Rectangle> bars = new(); readonly double[] barV = new double[5]; double loud;
    Action refresh;

    public Island(ShellApp app)
    {
        this.app = app;
        Title = "NovaDock – wyspa"; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; AllowsTransparency = true;
        Background = Brushes.Transparent; ShowInTaskbar = false; ShowActivated = false; Topmost = true; Width = W; Height = H;
        FontFamily = Ui; Foreground = White; UseLayoutRounding = true;
        TextOptions.SetTextRenderingMode(this, TextRenderingMode.Grayscale);
        pill = new Border
        {
            Background = Glass(default), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, Room, 0, 0), VerticalAlignment = VerticalAlignment.Top, Child = stage, ClipToBounds = false,
            RenderTransform = new TransformGroup { Children = { zoom, slide } }, RenderTransformOrigin = new Point(0.5, 0), Cursor = Cursors.Hand, AllowDrop = true,
            BorderBrush = Rim, BorderThickness = new Thickness(0.8), Opacity = 0
        };
        shade = new Border { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, Room + 5, 0, 0), Background = Brushes.Black, IsHitTestVisible = false, RenderTransform = slide, Opacity = 0, Effect = new System.Windows.Media.Effects.BlurEffect { Radius = 22, RenderingBias = System.Windows.Media.Effects.RenderingBias.Performance } };
        Content = new Grid { Children = { shade, pill } };
        SourceInitialized += (_, _) =>
        {
            hwnd = new WindowInteropHelper(this).Handle;
            SN.SetWindowLong(hwnd, SN.GWL_EXSTYLE, SN.GetWindowLong(hwnd, SN.GWL_EXSTYLE) | SN.WS_EX_TOOLWINDOW | SN.WS_EX_NOACTIVATE);
        };
        pill.MouseEnter += (_, _) => { hover = true; leftAt = DateTime.MaxValue; Decide(); };
        pill.MouseLeave += (_, _) => { hover = false; leftAt = DateTime.Now; Decide(); };
        pill.MouseLeftButtonUp += (_, e) => { if (!open) { open = true; notice = null; Decide(); e.Handled = true; } };
        pill.MouseRightButtonUp += (_, _) => Menu();
        pill.MouseWheel += (_, e) => { if (speaker.Read() is { } v) { speaker.Set(v.level + Math.Sign(e.Delta) * 0.02); PollVolume(); } };
        pill.DragEnter += (_, e) => { e.Effects = Accepts(e) ? DragDropEffects.Link : DragDropEffects.None; e.Handled = true; if (Accepts(e)) Say("drop", 300, () => Line("\uE8B7", Blue, "Upuść na półkę", "")); };
        pill.DragOver += (_, e) => { e.Effects = Accepts(e) ? (e.AllowedEffects.HasFlag(DragDropEffects.Link) ? DragDropEffects.Link : DragDropEffects.Copy) : DragDropEffects.None; e.Handled = true; };
        pill.DragLeave += (_, _) => { if (notice?.Key == "drop") { notice = null; Decide(); } };
        pill.Drop += (_, e) =>
        {
            if (!Accepts(e)) return;
            foreach (var f in (string[])e.Data.GetData(DataFormats.FileDrop)) if (!shelf.Contains(f, StringComparer.OrdinalIgnoreCase)) shelf.Add(f);
            e.Effects = DragDropEffects.None;  // the shelf only remembers: files stay where they are
            e.Handled = true; notice = null; shownKey = ""; Decide();
        };
        media.Changed += () => Dispatcher.BeginInvoke(OnMedia);
        Action bat = () => Dispatcher.BeginInvoke(OnBattery); Batteries.Changed += bat; Closed += (_, _) => Batteries.Changed -= bat; if (Cfg.IslandBattery && !ShellTest.On) Batteries.Start();
        tick = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => Second(), Dispatcher);
        fast = new DispatcherTimer(TimeSpan.FromMilliseconds(120), DispatcherPriority.Background, (_, _) => Fast(), Dispatcher);
        Loaded += async (_, _) =>
        {
            Place(); lastVol = speaker.Read();
            w.Jump(90); h.Jump(20); r.Jump(10); ready = true; if (!ShellTest.On) Hide(); Decide();
            WatchDownloads();
            if (!ShellTest.On) try { await media.Init(); } catch { }
        };
        Closed += (_, _) => { tick.Stop(); fast.Stop(); downloads?.Dispose(); CompositionTarget.Rendering -= Frame; };
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (_, _) => Dispatcher.BeginInvoke(Place);
        gone = !ShellTest.On && SN.Fullscreen(DockWindow.FindScreen(Cfg.Monitor).Bounds); if (gone) Place();
    }

    /// <summary>A game is on: the island shows itself when it ends.</summary>
    public bool Waiting => gone;
    bool Accepts(DragEventArgs e) => e.Data.GetDataPresent(DataFormats.FileDrop) && !dragging;

    public void Place()
    {
        var b = DockWindow.FindScreen(Cfg.Monitor).Bounds; double k = 1 / SN.Dpi;
        pill.LayoutTransform = new ScaleTransform(Cfg.IslandScale, Cfg.IslandScale);
        Width = W * Cfg.IslandScale; Height = (H + Room) * Cfg.IslandScale;
        Left = b.Left * k + (b.Width * k - Width) / 2; Top = b.Top * k + (Cfg.MenuBar ? MenuBar.H : 0) + Cfg.IslandTop - Room * Cfg.IslandScale; if (ShellTest.On) Left = -20000;
        WatchDownloads(); Decide();
    }

    // ---------- what happens around ----------
    void Second()
    {
        if (!gone) media.Poll(); _ = Toasts();
        bool fs = !ShellTest.On && SN.Fullscreen(DockWindow.FindScreen(Cfg.Monitor).Bounds);
        if (fs != gone) { gone = fs; if (fs) { notice = null; open = false; vis.Jump(0); resting = true; Hide(); fast.Stop(); } else fast.Start(); }
        if (gone) return; if (!ready) { Opacity = 0; Show(); Opacity = 1; return; } // started during a game
        if (timerEnd is { } end && DateTime.Now >= end)
        {
            timerEnd = null; System.Media.SystemSounds.Exclamation.Play();
            var len = timerLength;
            Say("timer-done", 300, () => Line("\uE916", Orange, "Czas minął", len.TotalMinutes >= 1 ? $"{len.TotalMinutes:0} min" : $"{len.TotalSeconds:0} s"), 8);
        }
        if (resting) return;
        if (open) _ = UpdateWeather();
        refresh?.Invoke(); Decide();
    }

    void Fast()
    {
        if (gone) return;
        PollVolume();
        bool over = notice != null && DateTime.Now > notice.Until && !(hover && notice.Key != "volume");
        if (over) { notice = null; Decide(); }
        if (open && !hover && DateTime.Now - leftAt > TimeSpan.FromMilliseconds(650)) { open = false; leftAt = DateTime.MaxValue; Decide(); }
        bool play = Now?.Playing == true && bars.Count > 0;
        if (play) { loud = fakeTrack != null ? 0.5 + 0.3 * Math.Sin(Environment.TickCount64 / 190.0) : speaker.Peak(); Loop(); }
    }

    void PollVolume()
    {
        var v = speaker.Read();
        bool changed = v != null && lastVol != null && v.Value.device == lastVol.Value.device && (Math.Abs(v.Value.level - lastVol.Value.level) > 0.004 || v.Value.mute != lastVol.Value.mute);
        lastVol = v;
        if (!changed || !Cfg.IslandVolume || open) return;
        ShowVolume(v.Value.level, v.Value.mute);
    }

    void ShowVolume(double level, bool mute)
    {
        if (notice?.Key == "volume" && volFill != null)
        {
            notice = notice with { Until = DateTime.Now.AddSeconds(1.4) };
            SetVolume(level, mute); return;
        }
        Say("volume", 290, () => VolumeView(level, mute), 1.4, default, 46);
    }

    bool wasPlaying; DateTime stoppedAt;
    void OnMedia()
    {
        var t = media.Current; if (!Cfg.IslandMusic) t = null;
        string key = t == null ? "" : t.Title + "|" + t.Artist;
        bool starts = t?.Playing == true && (key != lastTrack || !wasPlaying && DateTime.Now - stoppedAt > TimeSpan.FromSeconds(3)); if (wasPlaying && t?.Playing != true) stoppedAt = DateTime.Now; wasPlaying = t?.Playing == true;
        if (starts)
        {
            lastTrack = key; if (!open) Say("track", 380, () => TrackLine(media.Current ?? t), 4.5, t.Accent);
        }
        else if (notice?.Key == "track" && t != null && t.Art != null && shownArt == null) { notice = notice with { Tint = t.Accent, Until = notice.Until.AddMilliseconds(1) }; shownKey = ""; }
        if (open) shownKey = "";
        Decide();
    }

    // ---------- batteries ----------
    IReadOnlyList<Battery> Bat => Cfg.IslandBattery ? Batteries.Now : Array.Empty<Battery>();
    string BatKey => string.Concat(Bat.Select(b => b.Id + b.Percent + b.Charging)); Dictionary<string, Battery> batWas;
    void OnBattery()
    {
        var now = Bat.GroupBy(b => b.Id).ToDictionary(g => g.Key, g => g.First()); var was = batWas; batWas = now;
        static int Step(Battery b) => b.Charging || b.Percent < 0 ? 0 : b.Percent <= 10 ? 2 : b.Percent <= 20 ? 1 : 0;
        if (was != null && !open)
            foreach (var b in now.Values)
            {
                bool known = was.TryGetValue(b.Id, out var o);
                if (!known || Step(b) > Step(o) || b.Charging && !o.Charging) { var x = b; Say("battery", 360, () => BatteryLine(x), Step(b) > 0 ? 6 : 3.5); break; }
            }
        else if (was == null && !open && now.Values.Where(b => Step(b) == 2).FirstOrDefault() is { } low) Say("battery", 360, () => BatteryLine(low), 6);
        Decide();
    }
    FrameworkElement BatteryLine(Battery b)
    {
        return Message(Ring.Of(b, 40, 3.4), b.Name, b.Charging ? "Ładuje się" : b.Low ? "Słaba bateria" : "Połączono", T(b.Text, 16, Ring.For(b)));
    }
    FrameworkElement BatteryRow()
    {
        var g = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Height = 36, Margin = new Thickness(0, 13, 0, 0) };
        foreach (var b in Bat.Take(3))
        {
            var s = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(9, 0, 6, 0) }; s.Children.Add(T(b.Text, 12.5)); s.Children.Add(T(b.Name, 11, Dim, FontWeights.Normal));
            g.Children.Add(Cols(Ring.Of(b, 32, 3), false, s, true));
        }
        return g;
    }

    // ---------- notifications of Windows ----------
    HashSet<uint> seen; bool asking; readonly Dictionary<uint, DateTime> taken = new(); readonly Queue<Action<double>> next = new(); DateTime toastAt; static string Cut(string s, int n) => s.Length > n ? s[..n].TrimEnd() + "…" : s;
    async Task Toasts()
    {
        if (ShellTest.On || asking) return; if (!Cfg.IslandToasts || gone) WinToasts.Shown = null; if (!Cfg.IslandToasts) { next.Clear(); return; } asking = true;
        try
        {
            var l = Windows.UI.Notifications.Management.UserNotificationListener.Current; if (l.GetAccessStatus() != Windows.UI.Notifications.Management.UserNotificationListenerAccessStatus.Allowed) { WinToasts.Shown = null; return; }
            var all = await l.GetNotificationsAsync(Windows.UI.Notifications.NotificationKinds.Toast); var was = seen; seen = all.Select(n => n.Id).ToHashSet(); if (gone) { next.Clear(); return; } WinToasts.Shown = () => Dispatcher.InvokeAsync(Shows).Task.Unwrap(); if (was == null) return;
            foreach (var n in all.Where(x => !was.Contains(x.Id) && DateTimeOffset.Now - x.CreationTime < TimeSpan.FromSeconds(20)).OrderBy(x => x.CreationTime).TakeLast(6)) await Take(n);
        }
        catch { }
        finally { asking = false; if (!gone) NextToast(); }
    }
    /// <summary>The one Windows has just put up in the corner: is it here, or waiting its turn?</summary>
    async Task<bool> Shows()
    {
        await Toasts(); if (gone || !ready) return false; var now = DateTime.Now; foreach (var k in taken.Where(x => now - x.Value > TimeSpan.FromMinutes(1)).Select(x => x.Key).ToList()) taken.Remove(k);
        try { var all = await Windows.UI.Notifications.Management.UserNotificationListener.Current.GetNotificationsAsync(Windows.UI.Notifications.NotificationKinds.Toast); if (all.Any(n => DateTimeOffset.Now - n.CreationTime < TimeSpan.FromSeconds(10) && !taken.ContainsKey(n.Id))) return false; } catch { return false; }
        return taken.Values.Any(t => now - t < TimeSpan.FromSeconds(30));
    }
    /// <summary>Several at once come one after another; while the panel is open they wait.</summary>
    void NextToast()
    {
        if (next.Count == 0 || open || !ready || notice?.Key == "toast" && DateTime.Now - toastAt < TimeSpan.FromSeconds(2.5)) return;
        toastAt = DateTime.Now; next.Dequeue()(next.Count > 0 ? 3.5 : 6);
    }
    async Task Take(Windows.UI.Notifications.UserNotification n)
    {
        try
        {
            var text = n.Notification.Visual.GetBinding(Windows.UI.Notifications.KnownNotificationBindings.ToastGeneric)?.GetTextElements().Select(t => t.Text).Where(t => !string.IsNullOrWhiteSpace(t)).ToList(); if (text == null || text.Count == 0) return;
            string app = "", id = ""; try { app = n.AppInfo.DisplayInfo.DisplayName; id = n.AppInfo.AppUserModelId; } catch { }
            var icon = await Task.Run(() => id.Length > 0 ? IconLoader.Shell(@"shell:AppsFolder\" + id, 96) : null);
            next.Enqueue(Cut(string.Join(" ", text.Skip(1)).Replace("\r", "").Replace('\n', ' '), 200) is var body ? s => Notify(app, Cut(text[0], 120), body, icon, id, s) : null); taken[n.Id] = DateTime.Now; WinToasts.Taken();
        }
        catch { }
    }
    void Notify(string app, string title, string body, ImageSource icon, string id, double seconds = 6)
    {
        Say("toast", 430, () =>
        {
            FrameworkElement pic = icon != null ? new Image { Source = icon, Width = 42, Height = 42, VerticalAlignment = VerticalAlignment.Center } : Badge("\uEA8F", Blue); var v = Message(pic, title, body, null, app);
            v.MouseLeftButtonUp += (_, e) => { e.Handled = true; notice = null; Decide(); if (id.Length > 0) try { Process.Start(new ProcessStartInfo("explorer.exe", @"shell:AppsFolder\" + id) { UseShellExecute = true }); } catch { } };
            return v;
        }, seconds, default, body.Length > 52 ? 92 : body.Length > 0 ? 76 : 60);
    }

    string watching;
    void WatchDownloads()
    {
        string dir = Cfg.IslandDownloads ? SN.Downloads : null;
        if (dir == watching) return;
        watching = dir; downloads?.Dispose(); downloads = null;
        if (dir == null || !Directory.Exists(dir)) return;
        static bool Temp(string n) => Path.GetExtension(n).ToLowerInvariant() is ".crdownload" or ".part" or ".partial" or ".tmp" or ".download" or ".opdownload";
        try
        {
            downloads = new FileSystemWatcher(dir) { NotifyFilter = NotifyFilters.FileName, EnableRaisingEvents = true };
            downloads.Renamed += (_, e) => { if (Temp(e.OldName ?? "") && !Temp(e.Name)) Dispatcher.BeginInvoke(() => Downloaded(e.FullPath)); }; // browsers finish with a rename
        }
        catch { downloads = null; }
    }

    void Downloaded(string path)
    {
        if (open) return;
        Say("download", 390, () =>
        {
            var l = Line("\uE896", Green, Path.GetFileName(path), "Pobrano");
            l.MouseLeftButtonUp += (_, e) => { e.Handled = true; notice = null; Decide(); FileOps.Reveal(path); };
            return l;
        }, 6);
    }

    async Task UpdateWeather()
    {
        if (DateTime.Now - weatherAt < TimeSpan.FromMinutes(20)) return;
        weatherAt = DateTime.Now;
        place = app.WeatherPlace();
        if (place == null) return;
        try { weather = await WeatherService.Get(place.Value.lat, place.Value.lon); if (open) { shownKey = ""; Decide(); } } catch { }
    }

    void Say(string key, double width, Func<FrameworkElement> build, double seconds = 30, Color tint = default, double height = 60)
    {
        if (gone) return;
        notice = new Notice(key, width, build, DateTime.Now.AddSeconds(seconds), tint, height); shownKey = ""; Decide();
    }

    // ---------- which view ----------
    void Decide()
    {
        if (!ready || gone) return;
        if (open) { double ph = (shelf.Count > 0 ? 292 : 214) + (Bat.Count > 0 ? 49 : 0); Go("open" + (Now != null) + shelf.Count + BatKey, 440, ph, 38, OpenView, Now?.Accent ?? default); return; }
        if (notice != null) { Go("n:" + notice.Key + notice.Until.Ticks / (notice.Key == "volume" ? long.MaxValue : 1), notice.Width, notice.Height, Math.Min(30, notice.Height / 2), notice.Build, notice.Tint); return; }
        vis.Target = 0; shownKey = ""; if (!resting) Loop();            // nothing to say: leave
    }

    void Go(string key, double tw, double th, double tr, Func<FrameworkElement> build, Color tint)
    {
        if (resting)
        {
            resting = false; w.Jump(Math.Max(120, tw * 0.55)); h.Jump(th * 0.6); r.Jump(tr * 0.6); stage.Children.Clear(); shown = null; shownKey = "";
            if (!IsVisible) Show(); if (!ShellTest.On) { Topmost = false; Topmost = true; }
        }
        vis.Target = 1;
        w.Target = tw; h.Target = th; r.Target = tr;
        pop.Target = hover && !open ? 1.045 : 1;
        if (key != shownKey)
        {
            shownKey = key; pill.Background = Glass(tint); bars.Clear(); refresh = null; volFill = null; shownArt = null;
            var v = build();
            v.HorizontalAlignment = HorizontalAlignment.Center; v.VerticalAlignment = VerticalAlignment.Top; v.Width = tw; v.Height = th; v.ClipToBounds = true;
            var old = shown; shown = v; stage.Children.Add(v);
            v.Opacity = 0;
            v.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(1, TimeSpan.FromMilliseconds(220)) { BeginTime = TimeSpan.FromMilliseconds(60) });
            if (old != null)
            {
                old.IsHitTestVisible = false;
                var a = new System.Windows.Media.Animation.DoubleAnimation(0, TimeSpan.FromMilliseconds(110));
                a.Completed += (_, _) => stage.Children.Remove(old);
                old.BeginAnimation(OpacityProperty, a);
            }
        }
        Loop();
    }

    void Loop() { if (looping) return; looping = true; lastFrame = Stopwatch.GetTimestamp(); CompositionTarget.Rendering += Frame; }

    void Frame(object s, EventArgs e)
    {
        long n = Stopwatch.GetTimestamp(); double dt = Math.Min(0.04, (n - lastFrame) / (double)Stopwatch.Frequency); lastFrame = n;
        if (dt <= 0) return;
        bool grow = w.Target > w.X; double k = grow ? 330 : 300, c = grow ? 25 : 30;   // opens with a little bounce, closes calmly
        bool m = w.Step(dt, k, c) | h.Step(dt, k, c) | r.Step(dt, k, c + 6) | pop.Step(dt, 300, 20, 0.0005) | vis.Step(dt, 260, vis.Target > 0 ? 24 : 30, 0.003);
        pill.Width = Math.Max(4, w.X); pill.Height = Math.Max(4, h.X);
        pill.CornerRadius = new CornerRadius(Math.Clamp(r.X, 2, pill.Height / 2));
        stage.Clip = new RectangleGeometry(new Rect(0, 0, Math.Max(0, pill.Width - 1.6), Math.Max(0, pill.Height - 1.6)), pill.CornerRadius.TopLeft, pill.CornerRadius.TopLeft);
        zoom.ScaleX = zoom.ScaleY = pop.X; double a = Math.Clamp(vis.X, 0, 1); pill.Opacity = Math.Min(1, a * 1.6); shade.Opacity = a * 0.5; slide.Y = (vis.X - 1) * (pill.Height + 26); shade.Width = Math.Max(0, pill.Width - 10); shade.Height = pill.Height; shade.CornerRadius = pill.CornerRadius;
        if (vis.Target == 0 && a < 0.01) { resting = true; stage.Children.Clear(); shown = null; bars.Clear(); refresh = null; volFill = null; looping = false; CompositionTarget.Rendering -= Frame; if (!ShellTest.On) Hide(); return; }
        if (bars.Count > 0)
        {
            bool play = Now?.Playing == true; double t = Environment.TickCount64 / 1000.0;
            for (int i = 0; i < bars.Count; i++)
            {
                // height follows the real loudness; the phase only spreads it over the bars
                double wave = 0.55 + 0.45 * Math.Sin(t * (7.1 + i * 1.9) + i * 2.1), want = play ? 0.16 + 0.84 * Math.Pow(loud, 0.6) * wave : 0.16;
                barV[i] += (want - barV[i]) * Math.Min(1, dt * 16);
                bars[i].Height = Math.Max(3, 18 * barV[i]);
                if (Math.Abs(want - barV[i]) > 0.01) m = true;
            }
            m |= play;
        }
        if (!m) { looping = false; CompositionTarget.Rendering -= Frame; }
    }

    // ---------- pieces ----------
    static TextBlock T(string s, double size, Brush b = null, FontWeight? fw = null) => new()
    { Text = s, FontSize = size, Foreground = b ?? White, FontWeight = fw ?? FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    static TextBlock G(string s, double size, Brush b = null) => new() { Text = s, FontFamily = Glyph, FontSize = size, Foreground = b ?? White, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
    static Grid Cols(params object[] parts)   // element | star
    {
        var g = new Grid();
        for (int i = 0; i < parts.Length; i += 2)
        {
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = (bool)parts[i + 1] ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
            var e = (UIElement)parts[i]; Grid.SetColumn(e, i / 2); g.Children.Add(e);
        }
        return g;
    }
    static FrameworkElement Padded(FrameworkElement e, double l, double t, double r0, double b) { var g = new Grid { Background = Brushes.Transparent }; e.Margin = new Thickness(l, t, r0, b); g.Children.Add(e); return g; }

    Border Button(string glyph, double size, Action a, Brush fg = null)
    {
        var b = new Border { Width = size * 2.1, Height = size * 2.1, CornerRadius = new CornerRadius(size * 1.05), Background = Brushes.Transparent, Child = G(glyph, size, fg), Cursor = Cursors.Hand };
        b.MouseEnter += (_, _) => b.Background = Faint; b.MouseLeave += (_, _) => b.Background = Brushes.Transparent;
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; a(); };
        return b;
    }
    Border Chip(string text, Action a, Brush bg = null)
    {
        var b = new Border { Height = 30, CornerRadius = new CornerRadius(15), Background = bg ?? Faint, Padding = new Thickness(13, 0, 13, 0), Margin = new Thickness(0, 0, 6, 0), Child = T(text, 12.5), Cursor = Cursors.Hand };
        b.MouseEnter += (_, _) => b.Opacity = 0.8; b.MouseLeave += (_, _) => b.Opacity = 1;
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; a(); };
        return b;
    }

    ImageSource shownArt;
    Border Art(Track t, double size, double rad)
    {
        shownArt = t.Art;
        return new Border
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(rad), VerticalAlignment = VerticalAlignment.Center,
            Background = t.Art != null ? new ImageBrush(t.Art) { Stretch = Stretch.UniformToFill } : Faint,
            Child = t.Art != null ? null : G("\uE8D6", size * 0.45, Dim)
        };
    }
    FrameworkElement Bars(Color c)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, Height = 18, VerticalAlignment = VerticalAlignment.Center };
        var b = new SolidColorBrush(c); b.Freeze();
        for (int i = 0; i < 5; i++) { var q = new Rectangle { Width = 3, Height = 3, RadiusX = 1.5, RadiusY = 1.5, Fill = b, Margin = new Thickness(i == 0 ? 0 : 2.2, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }; bars.Add(q); p.Children.Add(q); }
        return p;
    }

    FrameworkElement Line(string glyph, Brush color, string text, string side) => Message(Badge(glyph, color), text, side);
    /// <summary>The shape of every notice: a picture, a bold line, a quiet line.</summary>
    static FrameworkElement Message(FrameworkElement pic, string text, string sub, FrameworkElement end = null, string from = null)
    {
        var s = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(13, 0, 10, 2) };
        if (!string.IsNullOrEmpty(from)) s.Children.Add(T(from, 11, Dim)); s.Children.Add(T(text, 14)); if (!string.IsNullOrEmpty(sub)) { var q = T(sub, 12.5, Soft, FontWeights.Normal); q.TextWrapping = TextWrapping.Wrap; q.MaxHeight = 34; q.Margin = new Thickness(0, 1, 0, 0); s.Children.Add(q); }
        return Padded(Cols(pic, false, s, true, end ?? new Grid(), false), 10, 0, 20, 0);
    }
    static readonly Brush Soft = Fz(0xFFC7C7CC);
    static Border Badge(string glyph, Brush color)
    {
        var c = ((SolidColorBrush)color).Color; var g = new LinearGradientBrush(Color.FromRgb((byte)Math.Min(255, c.R + 46), (byte)Math.Min(255, c.G + 46), (byte)Math.Min(255, c.B + 46)), c, 90); g.Freeze();
        return new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(12), Background = g, VerticalAlignment = VerticalAlignment.Center, Child = G(glyph, 19) };
    }
    FrameworkElement TrackLine(Track t)
    {
        return Message(Art(t, 42, 11), t.Title, t.Artist, Bars(t.Accent));
    }

    Border volFill; TextBlock volIcon, volText;
    FrameworkElement VolumeView(double level, bool mute)
    {
        volIcon = G("", 16); volText = T("", 12.5, Dim); volText.Width = 30; volText.TextAlignment = TextAlignment.Right;
        volFill = new Border { Background = White, CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left };
        var track = new Grid { Width = 184, Height = 6, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(13, 0, 6, 0) };
        track.Children.Add(new Border { Background = Faint, CornerRadius = new CornerRadius(3) }); track.Children.Add(volFill);
        SetVolume(level, mute);
        return Padded(Cols(volIcon, false, track, false, volText, false), 20, 0, 16, 0);
    }
    void SetVolume(double level, bool mute)
    {
        volFill.Width = mute ? 0 : Math.Max(level > 0 ? 6 : 0, 184 * level);
        volIcon.Text = mute || level <= 0 ? "\uE74F" : level < 0.34 ? "\uE993" : level < 0.67 ? "\uE994" : "\uE995";
        volText.Text = mute ? "–" : $"{level * 100:0}";
    }

    static string Fmt(TimeSpan t) => t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
    TimeSpan TimerLeft => timerEnd is { } e ? TimeSpan.FromSeconds(Math.Ceiling(Math.Max(0, (e - DateTime.Now).TotalSeconds))) : default;
    static TextBlock At(TextBlock t, double left) { t.Margin = new Thickness(left, 0, 0, 0); return t; }

    // ---------- the open panel ----------
    FrameworkElement OpenView()
    {
        var root = new StackPanel(); var t = Now;
        root.Children.Add(t != null ? Player(t) : Today());
        root.Children.Add(new Border { Height = 1, Background = Faint, Margin = new Thickness(0, 13, 0, 11) });
        root.Children.Add(TimerRow());
        if (Bat.Count > 0) root.Children.Add(BatteryRow());
        if (shelf.Count > 0) root.Children.Add(ShelfRow());
        return Padded(root, 22, 20, 22, 0);
    }

    FrameworkElement Player(Track t)
    {
        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(15, 0, 12, 0) };
        info.Children.Add(T(t.Title, 16)); info.Children.Add(T(t.Artist.Length > 0 ? t.Artist : t.App, 13.5, Dim, FontWeights.Normal));
        var head = Cols(Art(t, 58, 13), false, info, true, Bars(t.Accent), false);
        var a = T("", 11.5, Dim); var b = T("", 11.5, Dim); a.Width = b.Width = 38; b.TextAlignment = TextAlignment.Right;
        var fill = new Border { Background = White, CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left };
        var bar = new Grid { Height = 6, Children = { new Border { Background = Faint, CornerRadius = new CornerRadius(3) }, fill } };
        var hit = new Grid { Height = 20, Background = Brushes.Transparent, Cursor = Cursors.Hand }; bar.VerticalAlignment = VerticalAlignment.Center; hit.Children.Add(bar);
        hit.MouseLeftButtonUp += (_, e) => { e.Handled = true; var c = Now; if (c?.Duration > TimeSpan.Zero) media.Seek(c.Duration * Math.Clamp(e.GetPosition(hit).X / hit.ActualWidth, 0, 1)); };
        var line = Cols(a, false, hit, true, b, false); line.Margin = new Thickness(0, 9, 0, 0);
        refresh = () =>
        {
            var c = Now; if (c == null) return;
            bool known = c.Duration > TimeSpan.FromSeconds(1);
            a.Text = Fmt(c.Now); b.Text = known ? "-" + Fmt(c.Duration - c.Now) : "";
            fill.Width = known ? 320 * (c.Now / c.Duration) : 0;
        };
        refresh();
        var ctl = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, -1, 0, -6) };
        ctl.Children.Add(Button("\uF8AC", 16, media.Previous)); ctl.Children.Add(new Border { Width = 20 });
        ctl.Children.Add(Button(t.Playing ? "\uF8AE" : "\uF5B0", 20, media.PlayPause)); ctl.Children.Add(new Border { Width = 20 });
        ctl.Children.Add(Button("\uF8AD", 16, media.Next));
        return new StackPanel { Height = 128, Children = { head, line, ctl } };
    }

    FrameworkElement Today()
    {
        var clock = T("", 46, White, FontWeights.SemiBold); clock.Margin = new Thickness(0, -6, 0, 0);
        var date = T("", 14, Dim, FontWeights.Normal);
        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { clock, date } };
        UIElement right;
        if (weather != null)
        {
            var d = weather.Days.FirstOrDefault();
            var txt = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
            txt.Children.Add(T($"{weather.Temp:0}°", 26)); txt.Children.Add(T(d == null ? "" : $"{d.Max:0}° / {d.Min:0}°", 12.5, Dim, FontWeights.Normal));
            right = new StackPanel { Orientation = Orientation.Horizontal, Children = { new Image { Source = WidgetArt.Weather(weather.Code, double.NaN, weather.IsDay), Width = 62, Height = 62 }, txt } };
        }
        else
        {
            var cpu = new Ring { Width = 50, Height = 50, Stroke = Green, Thick = 5 }; var ram = new Ring { Width = 50, Height = 50, Stroke = Blue, Thick = 5, Margin = new Thickness(14, 0, 0, 0) };
            cpu.Caption = "CPU"; ram.Caption = "RAM";
            void Upd() { cpu.Value = SysStats.Cpu() / 100; ram.Value = SysStats.Ram().pct / 100; }
            Upd(); gauges = Upd;
            right = new StackPanel { Orientation = Orientation.Horizontal, Children = { cpu, ram } };
        }
        refresh = () => { clock.Text = DateTime.Now.ToString("HH:mm"); date.Text = DateTime.Now.ToString("dddd, d MMMM"); gauges?.Invoke(); };
        refresh();
        var g = Cols(left, true, right, false); g.Height = 128; return g;
    }
    Action gauges;

    FrameworkElement TimerRow()
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal };
        if (timerEnd != null)
        {
            var t = T("", 15, Orange); t.Width = 82; var prev = refresh;
            refresh = () => { prev?.Invoke(); t.Text = Fmt(TimerLeft); }; refresh();
            p.Children.Add(At(G("\uE916", 15, Orange), 0)); p.Children.Add(At(t, 10));
            p.Children.Add(Chip("+5 min", () => { timerEnd = timerEnd?.AddMinutes(5); timerLength += TimeSpan.FromMinutes(5); refresh?.Invoke(); }));
            p.Children.Add(Chip("Zakończ", () => { timerEnd = null; shownKey = ""; Decide(); }));
        }
        else
        {
            var l = T("Minutnik", 13, Dim); l.Width = 74; p.Children.Add(l);
            foreach (int m in new[] { 5, 10, 25, 60 }) p.Children.Add(Chip(m == 60 ? "1 godz." : $"{m} min", () => StartTimer(TimeSpan.FromMinutes(m))));
        }
        return p;
    }
    public void StartTimer(TimeSpan t) { timerLength = t; timerEnd = DateTime.Now + t; shownKey = ""; Decide(); }

    bool dragging;
    FrameworkElement ShelfRow()
    {
        shelf.RemoveAll(f => !File.Exists(f) && !Directory.Exists(f));
        var p = new StackPanel { Orientation = Orientation.Horizontal, Background = Brushes.Transparent, Cursor = Cursors.SizeAll, ToolTip = "Przeciągnij stąd wszystkie pliki naraz" };
        foreach (var f in shelf.Take(6))
        {
            var im = new Image { Width = 42, Height = 42, Margin = new Thickness(0, 0, 9, 0), ToolTip = Path.GetFileName(f) };
            Thumbs.Request(f, 96, (s, _) => Dispatcher.BeginInvoke(() => im.Source = s)); p.Children.Add(im);
        }
        if (shelf.Count > 6) p.Children.Add(T("+" + (shelf.Count - 6), 14, Dim));
        Point? down = null;
        p.PreviewMouseLeftButtonDown += (_, e) => down = e.GetPosition(p);
        p.MouseMove += (_, e) =>
        {
            if (down == null || e.LeftButton != MouseButtonState.Pressed || (e.GetPosition(p) - down.Value).Length < 5) return;
            down = null; dragging = true;
            try { if (DragDrop.DoDragDrop(p, FileOps.Data(shelf, false), DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link) != DragDropEffects.None) shelf.Clear(); }
            finally { dragging = false; shownKey = ""; Decide(); }
        };
        p.MouseLeftButtonUp += (_, e) => e.Handled = true;
        var g = Cols(p, true, Button("\uE711", 12, () => { shelf.Clear(); shownKey = ""; Decide(); }, Dim), false);
        g.Margin = new Thickness(0, 14, 0, 0); g.Height = 50; return g;
    }

    void Menu()
    {
        var cm = new ContextMenu(); DockWindow.StyleMenu(cm, app.MenuLook());
        void A(string s, Action a) { var m = new MenuItem { Header = s }; m.Click += (_, _) => a(); cm.Items.Add(m); }
        A("Ustawienia wyspy…", app.OpenSettings);
        A("Ukryj wyspę", () => { Cfg.Island = false; app.SaveConfig(); });
        cm.PlacementTarget = pill; cm.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint; cm.IsOpen = true;
    }

    /// <summary>Test hook: puts the island into a named state with made-up data, so every look can be checked without waiting for it.</summary>
    public void Demo(string state)
    {
        Track F()
        {
            var v = new DrawingVisual();
            using (var d = v.RenderOpen())
            {
                d.DrawRectangle(new LinearGradientBrush(Color.FromRgb(255, 94, 98), Color.FromRgb(88, 40, 190), 60), null, new Rect(0, 0, 200, 200));
                d.DrawEllipse(new SolidColorBrush(Color.FromArgb(210, 255, 214, 140)), null, new Point(128, 82), 42, 42);
            }
            var b = new System.Windows.Media.Imaging.RenderTargetBitmap(200, 200, 96, 96, PixelFormats.Pbgra32); b.Render(v); b.Freeze();
            return new Track("Utwór testowy", "Wykonawca testowy", "Demo", b, MediaHub.Accent(b), true, TimeSpan.FromSeconds(83), DateTimeOffset.Now, TimeSpan.FromSeconds(221));
        }
        switch (state)
        {
            case "toast": Notify("Poczta", "Testowa wiadomość", "To jest przykładowa treść powiadomienia, która zajmuje więcej niż jedną linijkę tekstu.", null, "", 60); break;
            case "done": Say("timer-done", 300, () => Line("\uE916", Orange, "Czas minął", "25 min"), 60); break;
            case "player": fakeTrack = F(); open = true; break;
            case "track": fakeTrack = F(); Say("track", 380, () => TrackLine(fakeTrack), 60, fakeTrack.Accent); break;
            case "volume": Say("volume", 290, () => VolumeView(0.62, false), 60, default, 46); break;
            case "download": Say("download", 390, () => Line("\uE896", Green, "raport-testowy.pdf", "Pobrano"), 60); break;
            case "today": open = true; break;
            case "battery": Say("battery", 360, () => BatteryLine(Batteries.Now[0]), 60); break;
            case "idle": break;
        }
        shownKey = ""; leftAt = DateTime.MaxValue; Decide();
    }
}

/// <summary>Thin progress ring.</summary>
class Ring : FrameworkElement
{
    double v; public double Value { get => v; set { v = Math.Clamp(value, 0, 1); InvalidateVisual(); } }
    public Brush Stroke = Brushes.White; public double Thick = 3; public string Caption, Glyph;
    static readonly Typeface GlyphFace = new(new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    public static Brush For(Battery b) => b.Percent is >= 0 and <= 10 && !b.Charging ? Red : b.Low ? Amber : Ok;
    static readonly Brush Red = F(0xFF, 0x45, 0x3A), Amber = F(0xFF, 0x9F, 0x0A), Ok = F(0x30, 0xD1, 0x58); static Brush F(byte r, byte g, byte b) { var x = new SolidColorBrush(Color.FromRgb(r, g, b)); x.Freeze(); return x; }
    public static Ring Of(Battery b, double size, double thick, Brush ink = null) => new() { Width = size, Height = size, Thick = thick, Stroke = For(b), Ink = ink ?? Brushes.White, Value = Math.Max(0.03, b.Percent / 100.0), Glyph = b.Charging ? "\uE945" : b.Glyph, ToolTip = b.Long };
    public Brush Ink = Brushes.White;
    protected override void OnRender(DrawingContext dc)
    {
        double rad = Math.Min(ActualWidth, ActualHeight) / 2 - Thick / 2; var c = new Point(ActualWidth / 2, ActualHeight / 2);
        dc.PushOpacity(0.25); dc.DrawEllipse(null, new Pen(Stroke, Thick), c, rad, rad); dc.Pop();
        if (v > 0.001)
        {
            double a = Math.Min(v, 0.9999) * Math.PI * 2; var g = new StreamGeometry();
            using (var s = g.Open()) { s.BeginFigure(new Point(c.X, c.Y - rad), false, false); s.ArcTo(new Point(c.X + rad * Math.Sin(a), c.Y - rad * Math.Cos(a)), new Size(rad, rad), 0, a > Math.PI, SweepDirection.Clockwise, true, false); }
            dc.DrawGeometry(null, new Pen(Stroke, Thick) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, g);
        }
        if (Glyph != null)
        {
            var gt = new FormattedText(Glyph, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, GlyphFace, (ActualWidth - 2 * Thick) * 0.52, Ink, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawText(gt, new Point(c.X - gt.Width / 2, c.Y - gt.Height / 2));
        }
        if (Caption == null) return;
        var ft = new FormattedText(Caption, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(AppleFont.Ui, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), 11, Ink, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(ft, new Point(c.X - ft.Width / 2, c.Y - ft.Height / 2));
    }
}
