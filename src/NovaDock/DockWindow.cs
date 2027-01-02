using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace NovaDock;

public partial class DockWindow : Window
{
    public DockConfig Cfg;
    readonly ConfigStore store;
    readonly DockView view;
    readonly DispatcherTimer saveTimer, runTimer;
    readonly string[] args;
    HashSet<string> running = new(StringComparer.OrdinalIgnoreCase);
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public DockWindow(ConfigStore store, DockConfig cfg, string[] args)
    {
        this.store = store; Cfg = cfg; this.args = args;
        Title = "NovaDock";
        WindowStyle = WindowStyle.None;
        // per-pixel layered window (see Layered)
        AllowsTransparency = Layered;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        view = new DockView(this);
        Content = view;
        Topmost = cfg.AlwaysOnTop;
        int ei = Array.IndexOf(args, "--edge");
        if (ei >= 0 && ei + 1 < args.Length) Cfg.Edge = args[ei + 1];
        if (IsMain && !Cfg.StartGiven) { Cfg.StartGiven = true; if (!HasStart) Cfg.Items.Insert(0, new DockItem { Label = "Start", Widget = "Start" }); store.Save(Cfg); }
        BuildSlots();
        PositionWindow();

        saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        saveTimer.Tick += (_, _) => { saveTimer.Stop(); store.Save(Cfg); };
        runTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        runTimer.Tick += (_, _) => { RefreshRunning(); if (openCb != null && !gameHidden) RefreshOpen(); };
        runTimer.Start();
        RefreshRunning();
        SourceInitialized += (_, _) => InitOpen();

        UserPreferenceChangedEventHandler look = (_, _) => Dispatcher.BeginInvoke(MatchLook); SystemEvents.UserPreferenceChanged += look; Closed += (_, _) => SystemEvents.UserPreferenceChanged -= look;
        Loaded += (_, _) => MatchLook();
        SystemParameters.StaticPropertyChanged += (_, e) => { if (e.PropertyName == "WorkArea") Dispatcher.BeginInvoke(PositionWindow); };
        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x80 | 0x08000000); // TOOLWINDOW | NOACTIVATE
            if (!Layered) MakeDwmTransparent(h);
        };
        Loaded += OnLoaded;
        InitStage3();
        InitStage4();
    }

    /// <summary>While the program starts: the docks made now show their icons the way the user picked.</summary>
    public static bool Starting;
    void OnLoaded(object s, RoutedEventArgs e)
    {
        if (Starting) view.WaitForStart();
        int si = Array.IndexOf(args, "--snapshot");
        if (si >= 0 && si + 1 < args.Length)
        {
            double f = 0.5;
            int hi = Array.IndexOf(args, "--hover");
            if (hi >= 0 && hi + 1 < args.Length) f = double.Parse(args[hi + 1], System.Globalization.CultureInfo.InvariantCulture);
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
            {
                if (f >= 0) view.ForceHover(f);
                view.UpdateLayout();
                var dpi = VisualTreeHelper.GetDpi(view);
                var rtb = new RenderTargetBitmap((int)(view.ActualWidth * dpi.DpiScaleX), (int)(view.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
                var bgv = new DrawingVisual();
                using (var dc = bgv.RenderOpen())
                    dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(40, 90, 140), Color.FromRgb(150, 110, 160), 0), null, new Rect(0, 0, view.ActualWidth, view.ActualHeight));
                rtb.Render(bgv);
                rtb.Render(view);
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(rtb));
                using (var fs = File.Create(args[si + 1])) enc.Save(fs);
                saveTimer.Stop();
                Close();
            });
            return;
        }
        if (args.Contains("--sweep")) view.Sweep(); // test: the wave runs along the dock without the mouse
        int gs = Array.IndexOf(args, "--captures-after"); // test: switches "Pokazuj dok na zrzutach" on after SECONDS, and off again after as many
        if (gs >= 0) { int n = 0; var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(double.Parse(args[gs + 1], System.Globalization.CultureInfo.InvariantCulture)) }; t.Tick += (_, _) => { if (++n == 2) t.Stop(); Cfg.ShowInCaptures = n == 1; UpdateGlass(); Log($"glass: in captures {Cfg.ShowInCaptures}, lens {lens != null}"); }; t.Start(); }
        int bl = Array.IndexOf(args, "--blink"); // test: --blink SECONDS: out of sight, as for a game, and back after as many
        if (bl >= 0) { int n = 0; var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(double.Parse(args[bl + 1], System.Globalization.CultureInfo.InvariantCulture)) }; t.Tick += (_, _) => { if (++n == 2) t.Stop(); userHidden = n == 1; ApplyVisibility(); Log($"glass: hidden {userHidden} drawn {lens?.Drawn} compared {lens?.Compared}"); }; t.Start(); }
        int gf = Array.IndexOf(args, "--glass-freeze"); // test: --glass-freeze SECONDS FRACTION: the glass keeps its last picture and lets itself be photographed
        if (gf >= 0) { double G(int k) => double.Parse(args[gf + k], System.Globalization.CultureInfo.InvariantCulture); var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(G(1)) }; t.Tick += (_, _) => { t.Stop(); if (G(2) >= 0) view.ForceHover(G(2)); var me = new WindowInteropHelper(this).Handle; if (lens != null) { lens.Frozen = true; System.Threading.Thread.Sleep(300); lens.Uncover(); } GlassLens.Hide_(me, false); if (!args.Contains("--no-redraw")) view.InvalidateVisual(); Log($"glass: frozen, working {LensOn}"); }; t.Start(); }
        int gd = Array.IndexOf(args, "--glass-dump"); // test: --glass-dump DIR SECONDS
        if (gd >= 0) { int n = 0; var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(double.Parse(args[gd + 2], System.Globalization.CultureInfo.InvariantCulture)) }; t.Tick += (_, _) => { if (lens == null) { Log("glass: no lens"); return; } if (n == 0 && args.Contains("--glass-all")) lens.DumpAll = Path.Combine(args[gd + 1], "all.png"); lens.Dump(Path.Combine(args[gd + 1], $"seen{n}.png"), Path.Combine(args[gd + 1], $"made{n}.png")); if (++n == 3) t.Stop(); }; t.Start(); }
        if (args.Contains("--settings")) OpenSettings();
        if (IsMain && !ShellTest.On) { WinKey.Ended = ok => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Send, () => SwitchPanel.End(ok)); WinKey.Moved = b => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Send, () => SwitchPanel.Step(b, Bring)); WinKey.Listen(new WindowInteropHelper(this).Handle); WindowHome.Listen(new WindowInteropHelper(this).Handle); }
        if (HasStart) { var ready = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(8) }; ready.Tick += (_, _) => { ready.Stop(); StartApps.Refresh(); }; ready.Start(); } // the programs are known before the Start menu is opened for the first time
        if (args.Contains("--debug-menu")) { int mi = Array.IndexOf(args, "--debug-menu"); var mt = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) }; mt.Tick += (_, _) => { mt.Stop(); MenuLog(mi + 1 < args.Length ? args[mi + 1] : null); }; mt.Start(); }
        int al = Array.IndexOf(args, "--add-link"); // test hook / scripting: NovaDock --add-link https://...
        if (al >= 0 && al + 1 < args.Length) AddLink(args[al + 1]);
        // scripting: NovaDock --add-item PATH LABEL [AFTER-LABEL] (ignores the lock; skips if PATH is already in the dock)
        int ai = Array.IndexOf(args, "--add-item");
        if (ai >= 0 && ai + 2 < args.Length && !Cfg.Items.Any(x => string.Equals(x.Path, args[ai + 1], StringComparison.OrdinalIgnoreCase)))
        {
            var it = new DockItem { Path = args[ai + 1], Label = args[ai + 2] };
            int after = ai + 3 < args.Length ? Cfg.Items.FindIndex(x => x.Label == args[ai + 3]) : -1;
            int at = after >= 0 ? after + 1 : Cfg.Items.Count;
            Cfg.Items.Insert(at, it);
            BuildSlots();
            Changed();
        }
        if (store.LastLoadMessage != null)
            Dispatcher.BeginInvoke(() => MessageBox.Show(store.LastLoadMessage, "NovaDock", MessageBoxButton.OK, MessageBoxImage.Information));
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (saveTimer.IsEnabled) { saveTimer.Stop(); store.Save(Cfg); }
        AppBarRemove();
        base.OnClosing(e);
    }

    public static System.Windows.Forms.Screen FindScreen(string device) =>
        System.Windows.Forms.Screen.AllScreens.FirstOrDefault(s => s.DeviceName == device) ?? System.Windows.Forms.Screen.PrimaryScreen;

    public void PositionWindow()
    {
        var scr = FindScreen(Cfg.Monitor);
        double k = 96.0 / GetDpiForSystem();
        var wa = scr.WorkingArea;
        var r = AdjustForAppBar(new Rect(wa.X * k, wa.Y * k, wa.Width * k, wa.Height * k), k);
        double extra = TaskbarReserve(k); // room to rise above an auto-hide taskbar without moving the window
        view.LiftTarget = TaskbarLift(r, k);
        double core = Math.Max(Cfg.ZoomSize, Cfg.IconSize) + Cfg.Padding * 2 + Cfg.BottomMargin;

        // The window covers only the stretch the dock can use (zoom + labels), not the whole edge:
        // a layered window repaints all its pixels, so a smaller one costs far less CPU per frame.
        bool horiz = Cfg.Edge is not ("Left" or "Right");
        double full = horiz ? r.Width : r.Height, start = horiz ? r.Left : r.Top;
        int n = Len_() + 1; // +1: room for the gap while dragging in
        double s = Cfg.IconSize, total = n * s + (n - 1) * Cfg.Spacing;
        double side = Math.Max(0, Cfg.ZoomSize - s) * Math.Max(1, Cfg.ZoomRange) + Cfg.Padding + (horiz ? 220 : 80);
        double len = Math.Min(full, Math.Max(total + 2 * side, horiz ? 520 : 300));
        double edgeGap = Cfg.Padding + 16, zoomRoom = (Cfg.ZoomSize - s) * 0.6;
        double center = Cfg.Alignment switch
        {
            "Start" => start + edgeGap + zoomRoom + Cfg.AlongOffset + total / 2,
            "End" => start + full - total / 2 - edgeGap - zoomRoom - Cfg.AlongOffset,
            _ => start + full / 2 + Cfg.AlongOffset,
        };
        double winStart = Math.Clamp(center - len / 2, start, start + full - len);
        view.CenterOffset = center - (winStart + len / 2);

        switch (Cfg.Edge)
        {
            case "Top": { double h = core + Cfg.FontSize * 1.6 + 40 + extra; Left = winStart; Top = r.Top; Width = len; Height = h; break; }
            case "Left": { double w = core + 60 + Cfg.FontSize * 14 + extra; Left = r.Left; Top = winStart; Width = w; Height = len; break; }
            case "Right": { double w = core + 60 + Cfg.FontSize * 14 + extra; Left = r.Right - w; Top = winStart; Width = w; Height = len; break; }
            default: { double h = core + Cfg.FontSize * 1.6 + 40 + extra; Left = winStart; Top = r.Bottom - h; Width = len; Height = h; break; }
        }
        RememberBase();
    }

    /// <summary>Called by the settings window after any change: live preview + delayed save.</summary>
    public void ApplyAll()
    {
        Cfg.MatchSystem(SystemLook.Dark);
        Topmost = Cfg.AlwaysOnTop;
        UpdateAppBar();
        RegisterHotkeys();
        PositionWindow();
        view.ApplyStyle();
        UpdateGlass();
        Changed();
    }

    /// <summary>Windows went light or dark: so does the dock.</summary>
    void MatchLook() { if (!Cfg.MatchSystem(SystemLook.Dark)) return; view.ApplyStyle(); UpdateGlass(); Changed(); }

    public void ReplaceConfig(DockConfig c)
    {
        Cfg = c; BuildSlots(); ApplyAll();
    }

    SettingsWindow settingsWin;
    public void OpenSettings() => OpenSettings(-1);
    public void OpenSettings(int page)
    {
        if (settingsWin != null) { if (page >= 0) settingsWin.ShowPage(page); settingsWin.Activate(); return; }
        settingsWin = new SettingsWindow(this, store);
        settingsWin.Closed += (_, _) => settingsWin = null;
        settingsWin.Show();
        if (page >= 0) settingsWin.ShowPage(page);
        settingsWin.Activate();
    }

    [DllImport("user32.dll")] static extern uint GetDpiForSystem();

    public void BuildSlots()
    {
        view.Slots = Cfg.Items.Select(i => new Slot { Item = i, Image = string.IsNullOrEmpty(i.Widget) ? IconLoader.Load(i) : null }).ToList();
        PlaceTemps(); RefreshWidgets(true);
        view.ApplyStyle();
    }

    void Changed()
    {
        saveTimer.Stop(); saveTimer.Start();
        if (!Wanted().SetEquals(wanted)) RefreshRunning(); // a program just pinned gets its dot at once
        PlaceTemps(); if (Len_() != lastPositionedCount) { lastPositionedCount = Len_(); PositionWindow(); }
        view.Kick(); view.InvalidateVisual();
    }
    int lastPositionedCount = -1;

    // ---------- running indicator ----------
    public bool IsRunning(Slot s)
    {
        if (s.Temp || lit.Contains(s)) return true; var p = KeyFor(s) ?? ""; if (Explorer(p)) return false;
        return p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && running.Contains(p);
    }

    /// <summary>KeyOf, worked out again only when the path of the icon changes: this is asked for every icon in every frame.</summary>
    static string KeyFor(Slot s)
    {
        if (s.KeyPath != s.Item.Path) { s.Key = KeyOf(s.Item); s.KeyPath = s.Item.Path; }
        return s.Key;
    }

    HashSet<string> wanted = new(StringComparer.OrdinalIgnoreCase); bool scanning, scanAgain;
    HashSet<string> Wanted() => view.Slots.Where(s => !s.Temp).Select(KeyFor).Where(k => k != null && !k.StartsWith("app:")).Select(Path.GetFileNameWithoutExtension).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Which pinned programs run. Looks only at processes with the name of a pinned program, and not on the thread that draws.</summary>
    void RefreshRunning()
    {
        if (scanning) { scanAgain = true; return; }
        var names = wanted = Wanted();
        if (args.Contains("--snapshot")) { Took(Scan(names)); return; }
        scanning = true;
        Task.Run(() =>
        {
            HashSet<string> set = null; try { set = Scan(names); } catch { }
            Dispatcher.BeginInvoke(() => { scanning = false; if (set != null) Took(set); if (scanAgain) { scanAgain = false; RefreshRunning(); } });
        });
    }
    void Took(HashSet<string> set) { if (!set.SetEquals(running)) { running = set; view.InvalidateVisual(); } }

    static HashSet<string> Scan(HashSet<string> names)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var sb = new System.Text.StringBuilder(1024);
        foreach (var pr in Process.GetProcesses())
        {
            try
            {
                if (!names.Contains(pr.ProcessName)) continue;
                var h = OpenProcess(0x1000, false, pr.Id);
                if (h == IntPtr.Zero) continue;
                int len = sb.Capacity;
                if (QueryFullProcessImageName(h, 0, sb, ref len)) set.Add(sb.ToString(0, len));
                CloseHandle(h);
            }
            catch { }
            finally { pr.Dispose(); }
        }
        return set;
    }

    // ---------- actions ----------
    public void Launch(Slot s, bool forceAdmin = false)
    {
        if (!string.IsNullOrEmpty(s.Item.Widget)) { WidgetClick(s); return; }
        WindowHome.Forget(); if (Cfg.BounceOnLaunch) { s.Bounce = 0; view.Kick(); }
        var it = s.Item;
        var psi = new ProcessStartInfo { UseShellExecute = true };
        var path = IconLoader.Expand(it.Path);
        if (path.StartsWith("::")) { psi.FileName = "explorer.exe"; psi.Arguments = "shell:" + path; }
        else
        {
            psi.FileName = path;
            psi.Arguments = IconLoader.Expand(it.Args);
            // Explorer without arguments always opens "Ten komputer"
            if (string.IsNullOrWhiteSpace(psi.Arguments) && Path.GetFileName(path).Equals("explorer.exe", StringComparison.OrdinalIgnoreCase))
                psi.Arguments = "shell:MyComputerFolder";
            if (File.Exists(path)) psi.WorkingDirectory = Path.GetDirectoryName(path);
        }
        if (it.RunAsAdmin || forceAdmin) psi.Verb = "runas";
        if (ShellHost.Cfg.OwnFiles && !it.RunAsAdmin && !forceAdmin)
        {
            string folder = path == FileOps.ThisPC || psi.Arguments == "shell:MyComputerFolder" ? "pc:" : path == RecycleBin ? "bin:" : FileOps.Folder(path, psi.Arguments) ?? FileOps.FolderOf(path);
            if (folder != null) { WindowHome.Forget((this, s.Item)); FileOps.StartFiles(folder, ShellHost.Dir); return; }
        }
        if (Explorer(psi.FileName) || Directory.Exists(path) || FileOps.FolderOf(path) != null) WindowHome.Forget((this, s.Item));
        try { Process.Start(psi); }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { } // UAC cancelled
        catch (Exception ex) { MessageBox.Show($"Nie można uruchomić:\n{path}\n\n{ex.Message}", "NovaDock", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    public void RemoveItem(Slot s)
    {
        if (Cfg.Locked || s.Temp) return;
        Cfg.Items.Remove(s.Item); view.Slots.Remove(s); Changed();
    }

    public void MoveItem(Slot s, int index)
    {
        if (index < 0) return;
        view.Slots.Remove(s); Cfg.Items.Remove(s.Item);
        index = Math.Clamp(index, 0, view.Slots.Count);
        int at = ItemAt(index); if (s.Temp) { order.Remove((string)s.State); temps.Remove((string)s.State); s.Temp = false; s.State = null; } view.Slots.Insert(index, s); Cfg.Items.Insert(at, s.Item); // a tile of an open program, dragged into place, stays
        Changed();
    }

    public void HandleDrop(string[] files, Slot iconTarget, int index)
    {
        if (Cfg.Locked) return;
        if (iconTarget != null) { SetIcon(iconTarget, files[0]); return; }
        if (index < 0) index = view.Slots.Count;
        foreach (var f in files)
        {
            var label = Directory.Exists(f) ? new DirectoryInfo(f).Name : Path.GetFileNameWithoutExtension(f);
            if (string.IsNullOrEmpty(label)) label = f;
            var it = new DockItem { Label = label, Path = f };
            index = Math.Clamp(index, 0, view.Slots.Count);
            Cfg.Items.Insert(ItemAt(index), it);
            view.Slots.Insert(index, new Slot { Item = it, Image = IconLoader.Load(it) });
            index++;
        }
        Changed();
    }

    void SetIcon(Slot s, string iconPath)
    {
        s.Item.IconPath = iconPath ?? "";
        s.Image = IconLoader.Load(s.Item);
        Changed();
    }

    // ---------- menu ----------
    static MenuItem MI(string header, Action a, bool enabled = true)
    {
        var m = new MenuItem { Header = header, IsEnabled = enabled };
        m.Click += (_, _) => a();
        return m;
    }

    public void ShowMenu(Slot s)
    {
        var cm = BuildMenu(s);
        Activate();
        cm.PlacementTarget = view;
        cm.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
        if (Cfg.Locked)
            foreach (var mi in cm.Items.OfType<MenuItem>())
                if (mi.Header is string hd && (hd.StartsWith("Dodaj") || hd.StartsWith("Wstaw") || hd.StartsWith("Usuń z"))) mi.IsEnabled = false;
        TrackMenu(cm);
        cm.IsOpen = true;
    }

    /// <summary>The menu of an icon, or of the dock itself (null). The last entry of a running program closes that program; NovaDock is closed from the menu with the apple or from its tray icon.</summary>
    ContextMenu BuildMenu(Slot s)
    {
        var cm = new ContextMenu();
        if (s?.Temp == true) { if (s != line) { TempMenu(cm, s); return cm; } s = null; }
        if (s != null)
        {
            var it = s.Item;
            var p = IconLoader.Expand(it.Path);
            cm.Items.Add(new MenuItem { Header = it.Label, IsEnabled = false, FontWeight = FontWeights.SemiBold });
            cm.Items.Add(MI("Otwórz", () => OnSlotClick(s)));
            AddStage3Menu(cm, s);
            cm.Items.Add(MI("Uruchom jako administrator", () => Launch(s, true)));
            cm.Items.Add(MI("Pokaż w folderze", () => FileOps.Reveal(p), File.Exists(p) || Directory.Exists(p)));
            cm.Items.Add(new Separator());
            cm.Items.Add(MI("Zmień nazwę…", () =>
            {
                var n = InputDialog.Ask("Nazwa skrótu:", it.Label);
                if (n != null) { it.Label = n; Changed(); }
            }));
            cm.Items.Add(MI("Właściwości skrótu…", () => EditItem(s)));
            cm.Items.Add(MI("Zmień ikonę…", () =>
            {
                var d = new OpenFileDialog { Title = "Wybierz ikonę", Filter = "Obrazy i ikony|*.png;*.ico;*.svg;*.webp;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff|Programy i biblioteki|*.exe;*.dll|Wszystkie pliki|*.*" };
                if (d.ShowDialog() == true) SetIcon(s, d.FileName);
            }));
            cm.Items.Add(MI("Przywróć oryginalną ikonę", () => SetIcon(s, ""), !string.IsNullOrEmpty(it.IconPath)));
            var adm = new MenuItem { Header = "Zawsze jako administrator", IsCheckable = true, IsChecked = it.RunAsAdmin };
            adm.Click += (_, _) => { it.RunAsAdmin = adm.IsChecked; Changed(); };
            cm.Items.Add(adm);
            cm.Items.Add(MI("Usuń z doku", () => RemoveItem(s), !Cfg.Locked));
            cm.Items.Add(new Separator());
        }
        var lk = new MenuItem { Header = "Zablokuj dok (bez dodawania, przesuwania i usuwania)", IsCheckable = true, IsChecked = Cfg.Locked };
        lk.Click += (_, _) => { Cfg.Locked = lk.IsChecked; Changed(); };
        cm.Items.Add(lk);
        var dk = new MenuItem { Header = "Tryb ciemny (cały Windows)", IsCheckable = true, IsChecked = SystemLook.Dark };
        dk.Click += (_, _) => SystemLook.Set(dk.IsChecked);
        cm.Items.Add(dk);
        if (Cfg.BackgroundStyle == "Glass" && Cfg.GlassBlur)
        {
            var sc = new MenuItem { Header = "Pokazuj dok na zrzutach i nagraniach", IsCheckable = true, IsChecked = Cfg.ShowInCaptures };
            sc.Click += (_, _) => { Cfg.ShowInCaptures = sc.IsChecked; UpdateGlass(); Changed(); };
            cm.Items.Add(sc);
        }
        cm.Items.Add(MI("Ustawienia…", OpenSettings));
        cm.Items.Add(new Separator());
        cm.Items.Add(MI("Dodaj program lub plik…", () =>
        {
            var d = new OpenFileDialog { Title = "Dodaj do doku", Multiselect = true, DereferenceLinks = false, Filter = "Programy i skróty|*.exe;*.lnk;*.url;*.bat;*.cmd|Wszystkie pliki|*.*" };
            if (d.ShowDialog() == true) HandleDrop(d.FileNames, null, -1);
        }));
        cm.Items.Add(MI("Dodaj folder…", () =>
        {
            var d = new OpenFolderDialog { Title = "Dodaj folder do doku" };
            if (d.ShowDialog() == true) HandleDrop(new[] { d.FolderName }, null, -1);
        }));
        cm.Items.Add(MI("Dodaj stronę WWW…", () =>
        {
            var u = InputDialog.Ask("Adres strony (link):", "https://");
            if (string.IsNullOrWhiteSpace(u) || u == "https://") return;
            int at = s != null ? view.Slots.IndexOf(s) + 1 : -1;
            AddLink(u, null, at);
        }));
        AddStage4Menu(cm, s);
        cm.Items.Add(new Separator());
        var rest = new MenuItem { Header = "Przywróć z kopii zapasowej" };
        foreach (var b in store.Backups().Take(15))
        {
            if (!ConfigStore.TryRead(b, out var bc)) continue;
            var file = b;
            rest.Items.Add(MI($"{File.GetLastWriteTime(file):dd.MM.yyyy HH:mm:ss}  ({bc.Items.Count} elementów)", () =>
            {
                if (!ConfigStore.TryRead(file, out var c)) return;
                Cfg = c; BuildSlots(); PositionWindow(); store.Save(Cfg);
            }));
        }
        rest.IsEnabled = rest.Items.Count > 0;
        cm.Items.Add(rest);
        cm.Items.Add(MI("Otwórz folder ustawień", () => Process.Start("explorer.exe", $"\"{store.Dir}\"")));
        var auto = new MenuItem { Header = "Uruchamiaj razem z Windows", IsCheckable = true, IsChecked = IsAutostart() };
        auto.Click += (_, _) => SetAutostart(auto.IsChecked);
        cm.Items.Add(auto);
        if (s != null) AddClose(cm, WindowsOf(s));
        else if (ShellHost.Cfg is { HideTaskbar: true, MenuBar: false }) { cm.Items.Add(new Separator()); cm.Items.Add(MI("Zamknij NovaDock", ExitAll)); } // no tray and no bar: there must be a way out
        return cm;
    }

    void EditItem(Slot s)
    {
        var it = s.Item;
        var path = InputDialog.Ask("Ścieżka (program, plik, folder lub adres):", it.Path);
        if (path == null) return;
        var a = InputDialog.Ask("Parametry uruchomienia (opcjonalnie):", it.Args);
        if (a == null) return;
        it.Path = path; it.Args = a;
        s.Image = IconLoader.Load(it);
        Changed();
    }

    // Autostart is a Task Scheduler "at log on" task: on this PC Windows silently skipped the Run-key entry
    // (approved or not), while tasks are not filtered by startup optimisers.
    internal static bool IsAutostart() => Schtasks("/query /tn NovaDock") == 0;

    /// <summary>The task of an older version started the dock five seconds late and without the start screen.</summary>
    internal static void RenewAutostart() => Task.Run(() => { try { using var p = Process.Start(new ProcessStartInfo("schtasks.exe", "/query /tn NovaDock /xml") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true }); var x = p.StandardOutput.ReadToEnd(); if (p.WaitForExit(5000) && p.ExitCode == 0 && x.Contains(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase) && (!x.Contains("--login") || File.Exists(StartScreen) && Schtasks("/query /tn \"NovaDock Start\"") != 0)) SetAutostart(true); } catch { } });
    internal static void SetAutostart(bool on)
    {
        // old Run-key entry: remove it, the task replaces it
        using (var k = Registry.CurrentUser.CreateSubKey(RunKey)) k.DeleteValue("NovaDock", false);
        using (var a = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run")) a.DeleteValue("NovaDock", false);
        if (!on) { Schtasks("/delete /tn NovaDock /f"); Schtasks("/delete /tn \"NovaDock Start\" /f"); return; }
        if (File.Exists(StartScreen)) { AddTask("NovaDock Start", StartScreen, "", 2); try { Process.Start(new ProcessStartInfo(StartScreen, "--check") { UseShellExecute = false })?.Dispose(); } catch { } } // first of all, and on its own: should it fail, the dock starts all the same
        AddTask("NovaDock", Environment.ProcessPath, "--login", 4);
    }
    /// <summary>The small native program that covers the screen from the first moment.</summary>
    static string StartScreen => Path.Combine(AppContext.BaseDirectory, "NovaStart.exe");
    static void AddTask(string name, string exe, string args, int priority)
    {
        string user = System.Security.Principal.WindowsIdentity.GetCurrent().Name;
        string xml = $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo><Description>NovaDock autostart</Description></RegistrationInfo>
              <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>{System.Security.SecurityElement.Escape(user)}</UserId></LogonTrigger></Triggers>
              <Principals><Principal id="Author"><UserId>{System.Security.SecurityElement.Escape(user)}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal></Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit><Priority>{priority}</Priority>
              </Settings>
              <Actions Context="Author"><Exec><Command>{System.Security.SecurityElement.Escape(exe)}</Command><Arguments>{args}</Arguments></Exec></Actions>
            </Task>
            """;
        var path = Path.Combine(Path.GetTempPath(), "NovaDock-task.xml");
        File.WriteAllText(path, xml, System.Text.Encoding.Unicode);
        Schtasks($"/create /tn \"{name}\" /xml \"{path}\" /f");
        try { File.Delete(path); } catch { }
    }

    static int Schtasks(string args)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("schtasks.exe", args) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true });
            p.WaitForExit(10000);
            return p.ExitCode;
        }
        catch { return -1; }
    }
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(int access, bool inherit, int pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr h, int flags, System.Text.StringBuilder sb, ref int size);
}

static class InputDialog
{
    public static string Ask(string prompt, string value) => Question.Text(prompt, value);
}
