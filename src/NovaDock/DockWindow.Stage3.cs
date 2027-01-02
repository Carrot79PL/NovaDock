using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace NovaDock;

public partial class DockWindow
{
    DispatcherTimer hideTimer, previewDelay, previewWatch;
    bool wantHidden, menuOpen;
    DateTime lastBusy = DateTime.Now;
    Slot hoverSlot;
    PreviewWindow previewWin;
    StackWindow stackWin;
    public bool WantHidden => wantHidden || view?.BarAway == true;

    void InitStage3()
    {
        hideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        hideTimer.Tick += (_, _) => UpdateHide();
        hideTimer.Start();

        previewDelay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(420) };
        previewDelay.Tick += (_, _) => { previewDelay.Stop(); TryShowPreview(); };
        previewWatch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        int outside = 0;
        previewWatch.Tick += (_, _) =>
        {
            if (previewWin == null) { previewWatch.Stop(); return; }
            Win.GetCursorPos(out var pt);
            var p = new Point(pt.X, pt.Y);
            var sr = view.ScreenRect(previewWin.Slot); sr.Inflate(12, 12);
            if (previewWin.ScreenRect().Contains(p) || sr.Contains(p)) outside = 0;
            else if (++outside >= 3) { outside = 0; ClosePreview(); }
        };

        SourceInitialized += (_, _) =>
        {
            HwndSource.FromHwnd(new WindowInteropHelper(this).Handle).AddHook(WndProc);
            UpdateAppBar();
            PositionWindow();
        };
        EventHandler screens = (_, _) => Dispatcher.BeginInvoke(() => { UpdateAppBar(); PositionWindow(); });
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += screens; Closed += (_, _) => Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= screens; // a removed dock must not stay in memory
        AppDomain.CurrentDomain.ProcessExit += (_, _) => AppBarRemove();
    }

    // ---------- click on an icon ----------
    public void OnSlotClick(Slot s)
    {
        if (s == line) return;
        ClosePreview();
        if (WidgetClick(s)) return;
        var path = IconLoader.Expand(s.Item.Path);
        if (s.Item.FolderAsStack && Directory.Exists(path)) { ShowStack(s, path); return; }
        if (ClickWindows(s)) return;
        Launch(s);
    }

    void AddStage3Menu(ContextMenu cm, Slot s)
    {
        var path = IconLoader.Expand(s.Item.Path);
        if (KeyOf(s.Item) != null)
        {
            cm.Items.Add(MI("Nowe okno (nowa instancja)", () => Launch(s)));
        }
        if (Directory.Exists(path))
        {
            var st = new MenuItem { Header = "Pokazuj jako stos (rozwijany podgląd)", IsCheckable = true, IsChecked = s.Item.FolderAsStack };
            st.Click += (_, _) => { s.Item.FolderAsStack = st.IsChecked; Changed(); };
            cm.Items.Add(st);
        }
    }

    void TrackMenu(ContextMenu cm)
    {
        menuOpen = true;
        StyleMenu(cm);
        cm.Closed += (_, _) => menuOpen = false;
        ClosePreview();
    }

    // ---------- window previews ----------
    public void OnHoverSlot(Slot s)
    {
        hoverSlot = s;
        if (previewWin != null && s != null && s != previewWin.Slot) ClosePreview();
        previewDelay.Stop();
        if (s != null && previewWin == null) previewDelay.Start();
    }

    void TryShowPreview()
    {
        var s = hoverSlot;
        if (s == null || !Cfg.WindowPreviews || stackWin != null || startWin != null || menuOpen) return;
        var path = IconLoader.Expand(s.Item.Path);
        if (!s.Temp && KeyOf(s.Item) == null) return;
        var wins = WindowsOf(s).Select(w => new Win.AppWin(w.Handle, w.Title)).ToList();
        if (wins.Count == 0) return;
        previewWin = new PreviewWindow(this, s, wins.Take(6).ToList(), view.ScreenRect(s), Cfg.Edge);
        previewWin.Closed += (_, _) => previewWin = null;
        previewWin.Show();
        previewWatch.Start();
    }

    public void ClosePreview()
    {
        previewDelay?.Stop();
        previewWin?.Close();
        previewWin = null;
    }

    // ---------- folder stacks ----------
    void ShowStack(Slot s, string path)
    {
        stackWin?.Close();
        stackWin = new StackWindow(path, view.ScreenRect(s), Cfg.Edge) { Opening = () => WindowHome.Forget((this, s.Item)) };
        stackWin.Closed += (_, _) => stackWin = null;
        stackWin.Show();
        stackWin.Activate();
    }

    // ---------- auto-hide ----------
    DateTime overAt = DateTime.MaxValue;
    void UpdateHide()
    {
        CheckGameMode(); if (IsMain) { WinKey.On = StartDock != null; Fade(); KeysOn(); }
        bool want = false;
        if (Cfg.AutoHide is "Always" or "Smart")
        {
            bool busy = view.IsHovering || previewWin != null || stackWin != null || startWin != null || menuOpen || settingsWin != null;
            if (busy) lastBusy = DateTime.Now;
            else { bool over = Cfg.AutoHide == "Always" || OverlapsForeground(); if (!over) overAt = DateTime.MaxValue; else if (overAt == DateTime.MaxValue) overAt = DateTime.Now; want = over && (wantHidden || (DateTime.Now - lastBusy).TotalMilliseconds >= Cfg.HideDelayMs && (DateTime.Now - overAt).TotalMilliseconds >= Cfg.HideDelayMs); } // the delay counts from the last touch and from the moment a window came over it
        }
        if (want != wantHidden) { wantHidden = want; view.Kick(); }
    }

    bool OverlapsForeground()
    {
        var fg = Win.GetForegroundWindow();
        if (fg == IntPtr.Zero || fg == new WindowInteropHelper(this).Handle) return false;
        var cls = Win.ClassOf(fg);
        if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" || SN.GetProp(fg, SN.Mark) != IntPtr.Zero) return false; // our own desktop, film or bar: nothing to make room for
        if (!Win.IsWindowVisible(fg) || Win.IsIconic(fg)) return false;
        var wr = Win.FrameRect(fg);
        var bar = view.BarScreenRect();
        return !bar.IsEmpty && wr.IntersectsWith(bar);
    }

    // ---------- reserve the edge (AppBar) ----------
    bool abRegistered;
    Win.RECT abRect;
    static readonly int AbMsg = Win.RegisterWindowMessage("NovaDock.AppBar");

    void UpdateAppBar()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        if (!(Cfg.ReserveEdge && Cfg.AutoHide == "Off")) { AppBarRemove(); return; }
        var d = new Win.APPBARDATA { cbSize = Marshal.SizeOf<Win.APPBARDATA>(), hWnd = hwnd, uCallbackMessage = AbMsg };
        if (!abRegistered) { Win.SHAppBarMessage(0, ref d); abRegistered = true; }
        var b = FindScreen(Cfg.Monitor).Bounds;
        double scale = GetDpiForSystem() / 96.0;
        int thick = (int)Math.Round((Cfg.IconSize + 2 * Cfg.Padding + Cfg.BottomMargin) * scale);
        d.uEdge = Cfg.Edge switch { "Left" => 0, "Top" => 1, "Right" => 2, _ => 3 };
        d.rc = new Win.RECT { left = b.Left, top = b.Top, right = b.Right, bottom = b.Bottom };
        Win.SHAppBarMessage(2, ref d); // QUERYPOS: the system moves it off the taskbar
        switch (d.uEdge)
        {
            case 0: d.rc.right = d.rc.left + thick; break;
            case 1: d.rc.bottom = d.rc.top + thick; break;
            case 2: d.rc.left = d.rc.right - thick; break;
            default: d.rc.top = d.rc.bottom - thick; break;
        }
        Win.SHAppBarMessage(3, ref d); // SETPOS
        abRect = d.rc;
        if (args.Contains("--debug-appbar"))
            File.AppendAllText(Path.Combine(store.Dir, "appbar.log"), $"{DateTime.Now:HH:mm:ss} size={d.cbSize} edge={d.uEdge} rc={d.rc.left},{d.rc.top},{d.rc.right},{d.rc.bottom} thick={thick}\n");
    }

    void AppBarRemove()
    {
        if (!abRegistered) return;
        var d = new Win.APPBARDATA { cbSize = Marshal.SizeOf<Win.APPBARDATA>(), hWnd = new WindowInteropHelper(this).Handle };
        Win.SHAppBarMessage(1, ref d);
        abRegistered = false;
    }

    /// <summary>With a reserved edge the work area shrinks; the dock still sits in the reserved strip.</summary>
    Rect AdjustForAppBar(Rect r, double k)
    {
        if (!abRegistered) return r;
        double l = abRect.left * k, t = abRect.top * k, rr = abRect.right * k, bb = abRect.bottom * k;
        return Cfg.Edge switch
        {
            "Top" => new Rect(r.X, t, r.Width, Math.Max(1, r.Bottom - t)),
            "Left" => new Rect(l, r.Y, Math.Max(1, r.Right - l), r.Height),
            "Right" => new Rect(r.X, r.Y, Math.Max(1, rr - r.X), r.Height),
            _ => new Rect(r.X, r.Y, r.Width, Math.Max(1, bb - r.Y)),
        };
    }

    IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == AbMsg && abRegistered && wParam.ToInt32() == 1) // ABN_POSCHANGED
            Dispatcher.BeginInvoke(() => { UpdateAppBar(); PositionWindow(); });
        if (IsMain && WindowHome.Asked(msg)) { handled = true; return WayBack(wParam); }
        if (msg == (int)IconShow.Message) { int what = (int)wParam, seed = (int)lParam; Dispatcher.BeginInvoke(() => view.Shown(what, seed)); }
        if (msg == 0x0312 && (int)wParam is >= WinKey.Id and <= WinKey.IdClose) { handled = true; int id = (int)wParam; Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Send, () => Pressed(id)); return IntPtr.Zero; } if (msg == 0x0312) { OnHotkey(wParam.ToInt32() - 0xB000); handled = true; } // WM_HOTKEY
        return IntPtr.Zero;
    }
}

/// <summary>Popup above an icon with live DWM thumbnails of the app's windows.</summary>
public class PreviewWindow : Window
{
    public readonly Slot Slot;
    readonly List<Win.AppWin> wins;
    readonly List<(Border area, IntPtr thumb)> thumbs = new();
    readonly Rect anchor; readonly string edge;
    static readonly Brush CardHover = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255));

    public PreviewWindow(DockWindow host, Slot slot, List<Win.AppWin> wins, Rect anchorPx, string edge)
    {
        Slot = slot; this.wins = wins; anchor = anchorPx; this.edge = edge;
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true; ShowActivated = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        Background = new SolidColorBrush(Color.FromRgb(0x22, 0x25, 0x2D));
        Left = -20000; Top = -20000;
        var panel = new StackPanel { Orientation = edge is "Left" or "Right" ? Orientation.Vertical : Orientation.Horizontal, Margin = new Thickness(6) };
        foreach (var w in wins)
        {
            var title = new TextBlock { Text = w.Title, Foreground = Brushes.White, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 4, 0) };
            var close = new Button { Content = "✕", Width = 22, Height = 22, Padding = new Thickness(0), Background = Brushes.Transparent, Foreground = Brushes.LightGray, BorderThickness = new Thickness(0), Cursor = Cursors.Hand, ToolTip = "Zamknij okno" };
            var h = w.Handle;
            close.Click += (_, _) => { Win.PostMessage(h, 0x10, IntPtr.Zero, IntPtr.Zero); Close(); };
            var head = new DockPanel { Height = 24 };
            DockPanel.SetDock(close, Dock.Right);
            head.Children.Add(close); head.Children.Add(title);
            var area = new Border { Width = 220, Height = 132, Margin = new Thickness(0, 4, 0, 0), Background = new SolidColorBrush(Color.FromRgb(0x2C, 0x30, 0x3A)), CornerRadius = new CornerRadius(4) };
            area.Child = new TextBlock { Text = Win.IsIconic(h) ? "zminimalizowane" : "", Foreground = Brushes.Gray, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var card = new Border { Padding = new Thickness(8), Margin = new Thickness(3), CornerRadius = new CornerRadius(8), Background = Brushes.Transparent, Child = new StackPanel { Children = { head, area } }, Cursor = Cursors.Hand };
            card.MouseEnter += (_, _) => card.Background = CardHover;
            card.MouseLeave += (_, _) => card.Background = Brushes.Transparent;
            card.MouseLeftButtonUp += (_, e) => { if (e.OriginalSource is not Button) { Win.Activate(h); Close(); } };
            panel.Children.Add(card);
            thumbs.Add((area, IntPtr.Zero));
        }
        Content = panel;
        SourceInitialized += (_, _) => Win.RoundCorners(new WindowInteropHelper(this).Handle);
        ContentRendered += (_, _) => { Place(); Dispatcher.BeginInvoke(DispatcherPriority.Render, RegisterThumbs); };
        Closed += (_, _) => { foreach (var t in thumbs) if (t.thumb != IntPtr.Zero) Win.DwmUnregisterThumbnail(t.thumb); };
    }

    void Place()
    {
        var src = PresentationSource.FromVisual(this); if (src?.CompositionTarget == null) return; // closed before it was drawn
        double kx = src.CompositionTarget.TransformFromDevice.M11, ky = src.CompositionTarget.TransformFromDevice.M22;
        double cx = (anchor.Left + anchor.Width / 2) * kx, cy = (anchor.Top + anchor.Height / 2) * ky, gap = 14;
        double l, t;
        switch (edge)
        {
            case "Top": l = cx - ActualWidth / 2; t = anchor.Bottom * ky + gap; break;
            case "Left": l = anchor.Right * kx + gap; t = cy - ActualHeight / 2; break;
            case "Right": l = anchor.Left * kx - gap - ActualWidth; t = cy - ActualHeight / 2; break;
            default: l = cx - ActualWidth / 2; t = anchor.Top * ky - gap - ActualHeight; break;
        }
        var wa = SystemParameters.VirtualScreenWidth;
        Left = Math.Clamp(l, SystemParameters.VirtualScreenLeft + 4, SystemParameters.VirtualScreenLeft + wa - ActualWidth - 4);
        Top = Math.Clamp(t, SystemParameters.VirtualScreenTop + 4, SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - ActualHeight - 4);
    }

    void RegisterThumbs()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (PresentationSource.FromVisual(this)?.CompositionTarget == null) return;
        var toDev = PresentationSource.FromVisual(this).CompositionTarget.TransformToDevice;
        for (int i = 0; i < thumbs.Count; i++)
        {
            var (area, _) = thumbs[i];
            if (Win.DwmRegisterThumbnail(hwnd, wins[i].Handle, out var th) != 0) continue;
            thumbs[i] = (area, th);
            Win.DwmQueryThumbnailSourceSize(th, out var sz);
            var tl = toDev.Transform(area.TransformToAncestor(this).Transform(new Point(0, 0)));
            double aw = area.ActualWidth * toDev.M11, ah = area.ActualHeight * toDev.M22;
            double sc = sz.cx > 0 && sz.cy > 0 ? Math.Min(aw / sz.cx, ah / sz.cy) : 1;
            double w = sz.cx * sc, h = sz.cy * sc;
            int x0 = (int)(tl.X + (aw - w) / 2), y0 = (int)(tl.Y + (ah - h) / 2);
            var p = new Win.DWM_THUMBNAIL_PROPERTIES
            {
                dwFlags = 0x1 | 0x4 | 0x8 | 0x10,
                rcDestination = new Win.RECT { left = x0, top = y0, right = x0 + (int)w, bottom = y0 + (int)h },
                opacity = 255, fVisible = true, fSourceClientAreaOnly = false
            };
            Win.DwmUpdateThumbnailProperties(th, ref p);
        }
    }

    public Rect ScreenRect()
    {
        Win.GetWindowRect(new WindowInteropHelper(this).Handle, out var r);
        return new Rect(r.left, r.top, Math.Max(0, r.right - r.left), Math.Max(0, r.bottom - r.top));
    }
}

/// <summary>Folder contents as a grid that opens from the dock; navigates into subfolders.</summary>
public class StackWindow : Window
{
    public Action Opening; readonly Stack<string> history = new();
    readonly WrapPanel grid = new() { Width = 5 * 104 };
    readonly TextBlock title = new() { Foreground = Brushes.White, FontSize = 14, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly Button back;
    readonly Rect anchor; readonly string edge;
    string current;
    bool closing;
    static readonly Brush TileHover = new SolidColorBrush(Color.FromArgb(45, 255, 255, 255));

    public StackWindow(string path, Rect anchorPx, string edge)
    {
        anchor = anchorPx; this.edge = edge;
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        Background = new SolidColorBrush(Color.FromRgb(0x22, 0x25, 0x2D));
        Left = -20000; Top = -20000;
        FontFamily = AppleFont.Ui;

        back = HeadButton("‹", "Wstecz");
        back.FontSize = 18;
        back.Click += (_, _) => { if (history.Count > 0) Populate(history.Pop(), false); };
        var open = HeadButton("Otwórz w Eksploratorze", null);
        open.Click += (_, _) => { Process.Start("explorer.exe", $"\"{current}\""); Close(); };
        var head = new DockPanel { Margin = new Thickness(10, 8, 10, 6) };
        DockPanel.SetDock(back, Dock.Left); DockPanel.SetDock(open, Dock.Right);
        head.Children.Add(back); head.Children.Add(open); head.Children.Add(title);

        var scroll = new ScrollViewer { Content = grid, MaxHeight = 470, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(6, 0, 6, 8) };
        var root = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head); root.Children.Add(scroll);
        Content = root;

        SourceInitialized += (_, _) => Win.RoundCorners(new WindowInteropHelper(this).Handle);
        ContentRendered += (_, _) => Place();
        Deactivated += (_, _) => { if (!closing) { closing = true; Close(); } };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Populate(path, false);
    }

    static Button HeadButton(string text, string tip) => new()
    {
        Content = text, ToolTip = tip, Foreground = Brushes.White, Background = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)),
        BorderThickness = new Thickness(0), Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 8, 0), Cursor = Cursors.Hand
    };

    void Populate(string path, bool push)
    {
        if (push && current != null) history.Push(current);
        current = path;
        back.Visibility = history.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        title.Text = new DirectoryInfo(path).Name is { Length: > 0 } n ? n : path;
        grid.Children.Clear();
        List<string> entries;
        try
        {
            var di = new DirectoryInfo(path);
            entries = di.EnumerateFileSystemInfos()
                .Where(f => (f.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0)
                .OrderBy(f => f is FileInfo).ThenBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase)
                .Take(400).Select(f => f.FullName).ToList();
        }
        catch (Exception ex) { grid.Children.Add(new TextBlock { Text = "Brak dostępu: " + ex.Message, Foreground = Brushes.LightGray, Margin = new Thickness(10) }); return; }
        if (entries.Count == 0) grid.Children.Add(new TextBlock { Text = "Folder jest pusty", Foreground = Brushes.Gray, Margin = new Thickness(14) });
        foreach (var e in entries)
        {
            var img = new Image { Width = 48, Height = 48, Margin = new Thickness(0, 6, 0, 4) };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            var name = Directory.Exists(e) ? new DirectoryInfo(e).Name : Path.GetFileName(e);
            if (name.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".url", StringComparison.OrdinalIgnoreCase)) name = Path.GetFileNameWithoutExtension(name);
            var label = new TextBlock { Text = name, Foreground = Brushes.White, FontSize = 12, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = 34, Margin = new Thickness(4, 0, 4, 6) };
            var tile = new Border { Width = 100, Margin = new Thickness(2), CornerRadius = new CornerRadius(8), Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = name, Child = new StackPanel { Children = { img, label } } };
            tile.MouseEnter += (_, _) => tile.Background = TileHover;
            tile.MouseLeave += (_, _) => tile.Background = Brushes.Transparent;
            var target = e;
            tile.MouseLeftButtonUp += (_, _) =>
            {
                if (Directory.Exists(target)) { Populate(target, true); return; }
                if (FileOps.FolderOf(target) != null) Opening?.Invoke(); else WindowHome.Forget(); FileOps.Open(target, ShellHost.Cfg?.OwnFiles == true, ShellHost.Dir);
                Close();
            };
            grid.Children.Add(tile);
            Dispatcher.BeginInvoke(DispatcherPriority.Background, () => img.Source = IconLoader.Shell(target, 96));
        }
    }

    void Place()
    {
        var src = PresentationSource.FromVisual(this);
        if (src == null) return;
        var m = src.CompositionTarget.TransformFromDevice;
        double cx = (anchor.Left + anchor.Width / 2) * m.M11, cy = (anchor.Top + anchor.Height / 2) * m.M22, gap = 14, l, t;
        switch (edge)
        {
            case "Top": l = cx - ActualWidth / 2; t = anchor.Bottom * m.M22 + gap; break;
            case "Left": l = anchor.Right * m.M11 + gap; t = cy - ActualHeight / 2; break;
            case "Right": l = anchor.Left * m.M11 - gap - ActualWidth; t = cy - ActualHeight / 2; break;
            default: l = cx - ActualWidth / 2; t = anchor.Top * m.M22 - gap - ActualHeight; break;
        }
        Left = Math.Clamp(l, SystemParameters.VirtualScreenLeft + 4, SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - ActualWidth - 4);
        Top = Math.Clamp(t, SystemParameters.VirtualScreenTop + 4, SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - ActualHeight - 4);
    }
}

public static class Win
{
    public record AppWin(IntPtr Handle, string Title);

    public static List<AppWin> AppWindows(string exe)
    {
        var res = new List<AppWin>();
        var pidPath = new Dictionary<uint, string>();
        var sb = new StringBuilder(512);
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h) || GetWindow(h, 4) != IntPtr.Zero) return true;
            if ((GetWindowLong(h, -20) & 0x80) != 0) return true; // tool windows
            if (DwmGetWindowAttribute(h, 14, out int cloaked, 4) == 0 && cloaked != 0) return true;
            int len = GetWindowTextLength(h);
            if (len == 0) return true;
            var cls = ClassOf(h);
            if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return true;
            GetWindowThreadProcessId(h, out uint pid);
            if (!pidPath.TryGetValue(pid, out var p))
            {
                p = "";
                var ph = OpenProcess(0x1000, false, (int)pid);
                if (ph != IntPtr.Zero) { int n = sb.Capacity; if (QueryFullProcessImageName(ph, 0, sb, ref n)) p = sb.ToString(0, n); CloseHandle(ph); }
                pidPath[pid] = p;
            }
            if (string.Equals(p, exe, StringComparison.OrdinalIgnoreCase))
            {
                var t = new StringBuilder(len + 1);
                GetWindowText(h, t, t.Capacity);
                res.Add(new AppWin(h, t.ToString()));
            }
            return true;
        }, IntPtr.Zero);
        return res;
    }

    public static void Activate(IntPtr h)
    {
        if (IsIconic(h)) ShowWindow(h, 9); // SW_RESTORE
        SetForegroundWindow(h);
    }

    public static string ClassOf(IntPtr h) { var c = new StringBuilder(256); GetClassName(h, c, 256); return c.ToString(); }

    public static Rect FrameRect(IntPtr h)
    {
        if (DwmGetWindowAttribute(h, 9, out RECT r, Marshal.SizeOf<RECT>()) != 0) GetWindowRect(h, out r);
        return new Rect(r.left, r.top, Math.Max(0, r.right - r.left), Math.Max(0, r.bottom - r.top));
    }

    public static void RoundCorners(IntPtr h) { int v = 2; DwmSetWindowAttribute(h, 33, ref v, 4); }

    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int left, top, right, bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct PSIZE { public int cx, cy; }
    [StructLayout(LayoutKind.Sequential)]
    public struct DWM_THUMBNAIL_PROPERTIES
    {
        public int dwFlags; public RECT rcDestination; public RECT rcSource; public byte opacity;
        [MarshalAs(UnmanagedType.Bool)] public bool fVisible;
        [MarshalAs(UnmanagedType.Bool)] public bool fSourceClientAreaOnly;
    }
    [StructLayout(LayoutKind.Sequential)]
    public struct APPBARDATA { public int cbSize; public IntPtr hWnd; public int uCallbackMessage; public int uEdge; public RECT rc; public IntPtr lParam; }

    public delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc f, IntPtr l);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowTextLength(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder sb, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder sb, int n);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int RegisterWindowMessage(string s);
    [DllImport("shell32.dll")] public static extern IntPtr SHAppBarMessage(int msg, ref APPBARDATA d);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(int access, bool inherit, int pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder sb, ref int size);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int v, int size);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int attr, out RECT v, int size);
    [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);
    [DllImport("dwmapi.dll")] public static extern int DwmRegisterThumbnail(IntPtr dest, IntPtr src, out IntPtr thumb);
    [DllImport("dwmapi.dll")] public static extern int DwmUnregisterThumbnail(IntPtr thumb);
    [DllImport("dwmapi.dll")] public static extern int DwmUpdateThumbnailProperties(IntPtr thumb, ref DWM_THUMBNAIL_PROPERTIES p);
    [DllImport("dwmapi.dll")] public static extern int DwmQueryThumbnailSourceSize(IntPtr thumb, out PSIZE size);
}
