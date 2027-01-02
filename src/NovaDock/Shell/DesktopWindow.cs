using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace NovaDock;

/// <summary>One icon (or one stack) on the desktop with the springs that move it.</summary>
class DeskItem
{
    public string Path, Label, Kind; public bool Waiting, IsFolder, IsVirtual, IsStack, Hidden, Selected, Thumb, Cut;
    public List<DeskItem> Members; public ImageSource Img;
    public int Col, Row; public DeskVisual El; public string Live, Symbol; public Spring Op = new(0); public double OpenFor;  // Live: animated icon, Op: how far it is open, OpenFor: seconds it stays open
    public Spring X, Y, S = new(1), O = new(1), R = new(0), Sh = new(0);
    public bool Naming; // its name is being changed: the field stands in its place
    public double Delay; public double Burst = -1;      // Burst: 0..1 while the "opening" zoom runs
    public Point Center => new(X.X, Y.X);
}

/// <summary>Draws an icon with its label. Cached as a bitmap on the GPU: moving and scaling it costs next to nothing.</summary>
class DeskVisual : FrameworkElement
{
    public readonly DeskItem It; readonly DesktopWindow w; public readonly MatrixTransform Tr = new();
    public DeskVisual(DeskItem it, DesktopWindow w)
    {
        It = it; this.w = w; RenderTransform = Tr; IsHitTestVisible = false; CacheMode = new BitmapCache(1.3) { EnableClearType = false };
        Width = w.CellW; Height = w.CellH;
    }
    static readonly Brush Shade = Frz(new SolidColorBrush(Color.FromArgb(95, 0, 0, 0))), SelFill = Frz(new SolidColorBrush(Color.FromArgb(70, 255, 255, 255))), SelLabel = Frz(new SolidColorBrush(Color.FromRgb(0x0A, 0x84, 0xFF)));
    static readonly Pen SelPen = FrzP(new Pen(new SolidColorBrush(Color.FromArgb(110, 255, 255, 255)), 1)), Hair = FrzP(new Pen(new SolidColorBrush(Color.FromArgb(120, 255, 255, 255)), 1));
    static Brush Frz(Brush b) { b.Freeze(); return b; }
    static Pen FrzP(Pen p) { p.Freeze(); return p; }

    string made; FormattedText text, halo; // an opening icon is redrawn every frame, its label need not be laid out again

    protected override void OnRender(DrawingContext dc)
    {
        double s = w.Icon, cx = Width / 2, top = 8;
        var box = new Rect(cx - s / 2, top, s, s);
        if (It.Selected) dc.DrawRoundedRectangle(SelFill, SelPen, new Rect(cx - s / 2 - 9, 1, s + 18, s + 14), 14, 14);
        if (It.Cut) dc.PushOpacity(0.5);
        if (It.IsStack)
        {
            var top3 = It.Members.Where(m => m.Img != null || m.Live != null).Take(3).Reverse().ToList(); double[] ang = top3.Count switch { 1 => new double[] { 0 }, 2 => new double[] { -8, 3 }, _ => new double[] { -11, 8, -1 } };
            for (int i = 0; i < top3.Count; i++)
            {
                dc.PushTransform(new RotateTransform(ang[i], cx, top + s * 0.8));
                var q = box; q.Inflate(-s * 0.07, -s * 0.07); q.Offset(0, (top3.Count - 1 - i) * -3 + 2);
                Picture(dc, top3[i], q); dc.Pop();
            }
        }
        else Picture(dc, It, box);
        if (It.Cut) dc.Pop(); if (It.Naming) return;

        var label = It.IsStack ? $"{It.Label} · {It.Members.Count}" : It.Label;
        FormattedText Ft(Brush b) => new(label, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, w.Face, 12.5, b, 1.5)
        { MaxTextWidth = Width - 10, MaxLineCount = 2, Trimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center };
        if (made != label + w.Icon) { made = label + w.Icon; text = Ft(Brushes.White); halo = Ft(Shade); } var ft = text; var at = new Point(5, top + s + 7);
        if (It.Selected) dc.DrawRoundedRectangle(SelLabel, null, new Rect(at.X + ft.OverhangLeading + (Width - 10 - ft.Width) / 2 - 6, at.Y - 1.5, ft.Width + 12, ft.Height + 3), 6, 6);
        else
        {
            // a soft dark halo keeps white text readable on any wallpaper
            var sh = halo;
            foreach (var (dx, dy) in new[] { (0, 1.4), (0, -0.6), (-1.0, 0.4), (1.0, 0.4), (0, 2.4) }) dc.DrawText(sh, new Point(at.X + dx, at.Y + dy));
        }
        dc.DrawText(ft, at);
    }

    void Picture(DrawingContext dc, DeskItem it, Rect box)
    {
        if (it.Live != null && !it.Thumb) { if (!it.Waiting) { box.Inflate(box.Width * 0.04, box.Height * 0.04); LiveIcon.Draw(dc, it.Live, box, it.Op.X, it.Symbol, InvalidateVisual); } return; }
        if (it.Img == null) return;
        double k = Math.Min(box.Width / it.Img.Width, box.Height / it.Img.Height); var r = new Rect(0, 0, it.Img.Width * k, it.Img.Height * k);
        r.Offset(box.X + (box.Width - r.Width) / 2, box.Y + (box.Height - r.Height) / 2);
        if (!it.Thumb) { dc.DrawImage(it.Img, r); return; }
        dc.DrawRoundedRectangle(Shade, null, new Rect(r.X - 0.5, r.Y + 1.5, r.Width + 1, r.Height + 1), 8, 8);
        dc.PushClip(new RectangleGeometry(r, 7, 7)); dc.DrawImage(it.Img, r); dc.Pop();
        dc.DrawRoundedRectangle(null, Hair, r, 7, 7);
    }
}

/// <summary>
/// The animated desktop: a transparent window lying on the wallpaper, under every other window. Shows the same files as the Windows
/// desktop (user + public), starts from the places Windows gave them and keeps its own layout file; Windows' layout is never changed.
/// </summary>
public class DesktopWindow : Window
{
    readonly ShellApp app; ShellConfig Cfg => app.Cfg;
    readonly Canvas canvas = new() { Background = Brushes.Transparent, Focusable = true, FocusVisualStyle = null };
    readonly List<DeskItem> items = new(); readonly List<DeskItem> stacks = new();
    readonly Dictionary<string, int[]> layout = new(StringComparer.OrdinalIgnoreCase);
    readonly List<FileSystemWatcher> watchers = new(); readonly DispatcherTimer rescan, saveLayout, binCheck;
    readonly System.Windows.Shapes.Rectangle band, slot; readonly System.Windows.Shapes.Ellipse ripple;
    public readonly Typeface Face = new(AppleFont.Ui, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    public new double Icon => Cfg.DeskIcon; public double CellW => Icon + 46; public double CellH => Icon + 56;
    const double PadX = 18, PadBottom = 96; double PadTop => Cfg.MenuBar ? MenuBar.H + 12 : 26;
    int Cols => Math.Max(1, (int)((ActualWidth - 2 * PadX) / CellW)); int Rows => Math.Max(1, (int)((ActualHeight - PadTop - PadBottom) / CellH));

    IntPtr hwnd; Point? mouse; bool looping; long last; string openStack; double rippleT = -1;
    Point downAt; DeskItem downOn; bool dragging, banding, collapseOnUp; Point dragMouse, dragPrev; double dragV; Dictionary<DeskItem, Vector> dragOff;
    HashSet<DeskItem> bandBase; readonly Dictionary<string, Point> landing = new(StringComparer.OrdinalIgnoreCase); TextBox editor; DeskItem naming;
    static readonly uint TaskbarCreated = SN.RegisterWindowMessage("TaskbarCreated");

    internal static string TestDesk; static string UserDesk => TestDesk ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    static string PublicDesk => TestDesk != null ? TestDesk + "-public" : Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
    string LayoutFile => Path.Combine(app.Dir, "desktop-layout.json");

    /// <summary>again: takes over from a desktop window that is replaced, without the entrance; shown is called when its icons are there.</summary>
    readonly bool again; readonly Action shown;
    public DesktopWindow(ShellApp app, bool again = false, Action shown = null)
    {
        this.app = app; this.again = again; this.shown = shown;
        Title = "NovaDock – pulpit"; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; ShowActivated = false; Background = Brushes.Transparent;
        Content = canvas; AllowDrop = true; UseLayoutRounding = false; Foreground = Brushes.White;
        slot = new() { RadiusX = 16, RadiusY = 16, Fill = new SolidColorBrush(Color.FromArgb(36, 255, 255, 255)), Stroke = new SolidColorBrush(Color.FromArgb(120, 255, 255, 255)), StrokeThickness = 1.2, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
        band = new() { RadiusX = 8, RadiusY = 8, Fill = new SolidColorBrush(Color.FromArgb(46, 10, 132, 255)), Stroke = new SolidColorBrush(Color.FromArgb(200, 110, 180, 255)), StrokeThickness = 1, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
        ripple = new() { Stroke = Brushes.White, StrokeThickness = 2, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
        canvas.Children.Add(slot); canvas.Children.Add(ripple); canvas.Children.Add(band); Panel.SetZIndex(band, 5000);
        Place();
        SourceInitialized += (_, _) => Init();
        Loaded += (_, _) => Dispatcher.BeginInvoke(Begin, DispatcherPriority.ApplicationIdle);
        rescan = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) }; rescan.Tick += (_, _) => { rescan.Stop(); Scan(false); };
        binCheck = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) }; binCheck.Tick += (_, _) => { binCheck.Stop(); BinState(); };
        saveLayout = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) }; saveLayout.Tick += (_, _) => { saveLayout.Stop(); SaveLayout(); };
        MouseMove += OnMove; MouseLeave += (_, _) => { mouse = null; Loop(); };
        MouseLeftButtonDown += OnDown; MouseLeftButtonUp += OnUp; MouseRightButtonUp += OnRight; KeyDown += OnKey;
        PreviewMouseWheel += (_, e) => { if (Keyboard.Modifiers == ModifierKeys.Control) { Cfg.DeskIcon = Math.Clamp(Cfg.DeskIcon + Math.Sign(e.Delta) * 8, 40, 128); app.SaveConfig(); } };
        DragOver += OnDragOver; Drop += OnDrop; DragLeave += (_, _) => { slot.Visibility = Visibility.Collapsed; };
        Closed += (_, _) => { foreach (var x in watchers) x.Dispose(); CompositionTarget.Rendering -= Frame; Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplay; if (saveLayout.IsEnabled) SaveLayout(); };
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplay;
    }
    void OnDisplay(object s, EventArgs e) => Dispatcher.BeginInvoke(() => { Place(); Dispatcher.BeginInvoke(() => Arrange(), DispatcherPriority.Loaded); });

    void Place()
    {
        var b = DockWindow.FindScreen(Cfg.Monitor).Bounds; double k = 1 / SN.Dpi;
        Left = b.Left * k; Top = b.Top * k; Width = b.Width * k; Height = (b.Height - 8) * k; // a little short: never "full screen" in the eyes of Windows, nor a game for Avast, which then holds up scheduled tasks (one pixel was not enough for it)
        if (ShellTest.On) Left = -20000;
    }

    void Init()
    {
        hwnd = new WindowInteropHelper(this).Handle;
        SN.SetWindowLong(hwnd, SN.GWL_EXSTYLE, SN.GetWindowLong(hwnd, SN.GWL_EXSTYLE) | SN.WS_EX_TOOLWINDOW);
        SN.Transparent(hwnd); SN.MarkOurs(hwnd);
        SN.SetWindowLongPtr(hwnd, -8, SN.FindWindow("Progman", null)); // owned by the wallpaper window: stays on it also after Win+D
        HwndSource.FromHwnd(hwnd).AddHook((IntPtr h, int m, IntPtr w, IntPtr l, ref bool handled) =>
        {
            if (m == (int)IconShow.Message) { int what = (int)w, seed = (int)l; Dispatcher.BeginInvoke(() => Shown(what, seed)); }
            else if (m == 0x46) // WM_WINDOWPOSCHANGING: whatever happens, go to the bottom
            {
                var p = Marshal.PtrToStructure<SN.WINDOWPOS>(l); p.after = (IntPtr)1; p.flags &= ~0x0004; Marshal.StructureToPtr(p, l, false);
            }
            else if (m == (int)TaskbarCreated) Dispatcher.BeginInvoke(() => { NativeIcons.Hide(app.Dir); SN.SetWindowLongPtr(hwnd, -8, SN.FindWindow("Progman", null)); });
            return IntPtr.Zero;
        });
        SN.SetWindowPos(hwnd, (IntPtr)1, 0, 0, 0, 0, 0x13);
    }

    void Begin()
    {
        LoadLayout();
        live = Cfg.FilesMacFolders; hiddenToo = Cfg.FilesHidden;
        if (!ShellTest.On) NativeIcons.Hide(app.Dir);
        if (!again && Cfg.IconsIn != "None") { play.Cover(); IconShow.WhenSeen(() => Play(true, IconShow.Seed)); }
        Scan(!again); if (again) foreach (var i in items.Concat(stacks)) { i.X.Jump(i.X.Target); i.Y.Jump(i.Y.Target); i.S.Jump(i.S.Target); i.O.Jump(i.O.Target); i.Delay = 0; } if (again) Loop();
        if (shown != null) { var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) }; t.Tick += (_, _) => { t.Stop(); shown(); }; t.Start(); }
        foreach (var d in new[] { UserDesk, PublicDesk })
            try
            {
                var w = new FileSystemWatcher(d) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName, EnableRaisingEvents = true };
                FileSystemEventHandler hit = (_, _) => Dispatcher.BeginInvoke(() => { rescan.Stop(); rescan.Start(); });
                w.Created += hit; w.Deleted += hit; w.NotifyFilter |= NotifyFilters.Attributes; w.Changed += (_, e) => Dispatcher.BeginInvoke(() => { if (items.FirstOrDefault(x => x.IsFolder && string.Equals(x.Path, e.FullPath, StringComparison.OrdinalIgnoreCase)) is { } c) Recolour(c); }); // coloured in Nova Files
                w.Renamed += (_, e) => Dispatcher.BeginInvoke(() => { if (layout.Remove(e.OldFullPath, out var c)) layout[e.FullPath] = c; rescan.Stop(); rescan.Start(); });
                watchers.Add(w);
            }
            catch { }
        try
        {
            var bin = Path.Combine(Path.GetPathRoot(Environment.SystemDirectory), "$Recycle.Bin", System.Security.Principal.WindowsIdentity.GetCurrent().User.Value); var w = new FileSystemWatcher(bin) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName, EnableRaisingEvents = true };
            FileSystemEventHandler hit = (_, _) => Dispatcher.BeginInvoke(() => { binCheck.Stop(); binCheck.Start(); }); w.Created += hit; w.Deleted += hit; watchers.Add(w);
        }
        catch { }
    }

    public void Under(IntPtr film) { SN.SetWindowLongPtr(hwnd, -8, film != IntPtr.Zero ? film : SN.FindWindow("Progman", null)); SN.SetWindowPos(hwnd, (IntPtr)1, 0, 0, 0, 0, 0x13); }
    public void Restore() => NativeIcons.Restore(app.Dir);

    double builtFor; bool builtStacks, live, hiddenToo;
    public void ApplyConfig()
    {
        if (hiddenToo != Cfg.FilesHidden) { hiddenToo = Cfg.FilesHidden; Scan(false); }
        Place();
        if (live != Cfg.FilesMacFolders) { live = Cfg.FilesMacFolders; foreach (var i in items.ToList()) { canvas.Children.Remove(i.El); i.El = null; } items.Clear(); Scan(false); }
        if (builtFor != Icon) foreach (var i in items.Concat(stacks).ToList()) { canvas.Children.Remove(i.El); i.El = null; }
        UpdateLayout(); Arrange(); Loop();
    }

    // ---------- content ----------
    IEnumerable<string> Files()
    {
        var o = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.System | (Cfg.FilesHidden ? 0 : FileAttributes.Hidden) };
        foreach (var d in new[] { UserDesk, PublicDesk }) { if (!Directory.Exists(d)) continue; foreach (var f in Directory.EnumerateFileSystemEntries(d, "*", o)) yield return f; }
        const string k = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\HideDesktopIcons\NewStartPanel";
        if (Microsoft.Win32.Registry.GetValue(k, "{20D04FE0-3AEA-1069-A2D8-08002B30309D}", 1) is int a && a == 0) yield return FileOps.ThisPC;
        if (!(Microsoft.Win32.Registry.GetValue(k, "{645FF040-5081-101B-9F08-00AA002F954E}", 0) is int b && b == 1)) yield return FileOps.RecycleBin;
    }

    void Scan(bool first)
    {
        List<string> now; try { now = Files().ToList(); } catch { return; }
        foreach (var gone in items.Where(i => !now.Contains(i.Path, StringComparer.OrdinalIgnoreCase)).ToList()) { items.Remove(gone); Vanish(gone); }
        bool fresh = first && layout.Count == 0;
        foreach (var p in now)
        {
            if (items.Any(i => string.Equals(i.Path, p, StringComparison.OrdinalIgnoreCase))) continue;
            bool v = p.StartsWith("::"), dir = !v && Directory.Exists(p);
            var it = new DeskItem { Path = p, IsVirtual = v, IsFolder = dir, Kind = v ? "" : FileOps.Kind(p, dir), Label = p == FileOps.RecycleBin ? "Kosz" : p == FileOps.ThisPC ? "Ten komputer" : FileOps.DisplayName(p) };
            if (Cfg.FilesMacFolders && !(dir && MacFolder.Custom(new DirectoryInfo(p)))) { it.Live = LiveIcon.For(p, dir); it.Symbol = LiveIcon.Sign(p, dir); if (p.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) LiveIcon.Shortcut(p, (k, s) => Dispatcher.BeginInvoke(() => { it.Live = k; it.Symbol = s; it.Waiting = it.Thumb = false; it.El?.InvalidateVisual(); })); }
            items.Add(it);
            if (it.Live != null && !LiveIcon.MayHaveThumb(it.Live)) continue; it.Waiting = it.Live != null;
            Thumbs.Request(p, 256, (img, th) => Dispatcher.BeginInvoke(() => { it.Waiting = false; if (it.Live != null && !LiveIcon.MayHaveThumb(it.Live)) return; it.Img = img; it.Thumb = th; it.El?.InvalidateVisual(); foreach (var s in stacks) if (s.Members.Contains(it)) s.El?.InvalidateVisual(); }));
        }
        BinState(); if (fresh) ImportWindowsLayout();
        Arrange(first);
    }

    /// <summary>Paper looks out of the bin while there is something in it.</summary>
    void BinState()
    {
        var b = items.FirstOrDefault(i => i.Path == FileOps.RecycleBin); if (b?.Live == null) return;
        Task.Run(() => SysStats.RecycleBin().count > 0).ContinueWith(t => Dispatcher.BeginInvoke(() => { var s = t.Result ? "full" : null; if (b.Symbol != s) { b.Symbol = s; b.El?.InvalidateVisual(); } }), TaskContinuationOptions.OnlyOnRanToCompletion);
    }

    void Vanish(DeskItem i)
    {
        if (i.El == null) return;
        i.S.Target = 0.3; i.O.Target = 0; dying.Add(i); Loop();
    }
    readonly List<DeskItem> dying = new();

    /// <summary>First start: read the places Explorer uses, so the new desktop looks arranged the way the old one was.</summary>
    void ImportWindowsLayout()
    {
        try
        {
            var pos = DesktopPositions.Read(); if (pos.Count == 0) return;
            double k = 1 / SN.Dpi; var taken = new HashSet<(int, int)>();
            foreach (var it in items.Select(i => (i, p: pos.TryGetValue(i.IsVirtual ? i.Label : i.Path, out var q) ? (Point?)q : null)).Where(x => x.p != null).OrderBy(x => x.p.Value.X).ThenBy(x => x.p.Value.Y))
            {
                var c = Free(Cell(new Point(it.p.Value.X * k + CellW / 2, it.p.Value.Y * k + CellH / 2)), taken); taken.Add(c); layout[it.i.Path] = new[] { c.Item1, c.Item2 };
            }
        }
        catch (Exception e) { try { File.AppendAllText(Path.Combine(app.Dir, "error.log"), $"{DateTime.Now:s} [desktop] layout import: {e.Message}\n"); } catch { } }
    }

    (int, int) Cell(Point p) => (Math.Clamp((int)Math.Floor((p.X - PadX) / CellW), 0, Cols - 1), Math.Clamp((int)Math.Floor((p.Y - PadTop) / CellH), 0, Rows - 1));
    Point CellCenter(int c, int r) => new(PadX + (c + 0.5) * CellW, PadTop + (r + 0.5) * CellH);
    /// <summary>The nearest free cell.</summary>
    (int, int) Free((int c, int r) want, HashSet<(int, int)> taken)
    {
        if (!taken.Contains(want)) return want;
        var best = want; double bd = 1e9;
        for (int c = 0; c < Cols; c++) for (int r = 0; r < Rows; r++)
            { if (taken.Contains((c, r))) continue; double d = Math.Pow((c - want.c) * CellW, 2) + Math.Pow((r - want.r) * CellH, 2); if (d < bd) { bd = d; best = (c, r); } }
        return best;
    }

    void Arrange(bool entrance = false)
    {
        if (ActualWidth < 50) return;
        builtFor = Icon;
        if (Cfg.DeskStacks) ArrangeStacks();
        else
        {
            if (builtStacks) { foreach (var s in stacks) Vanish(s); stacks.Clear(); openStack = null; }
            var taken = new HashSet<(int, int)>(); var later = new List<DeskItem>();
            foreach (var i in items)
            {
                i.Hidden = false;
                if (layout.TryGetValue(i.Path, out var c)) { var q = Free((Math.Clamp(c[0], 0, Cols - 1), Math.Clamp(c[1], 0, Rows - 1)), taken); taken.Add(q); (i.Col, i.Row) = q; }
                else later.Add(i);
            }
            foreach (var i in later.OrderBy(x => !x.IsVirtual).ThenBy(x => !x.IsFolder).ThenBy(x => x.Label, StringComparer.CurrentCultureIgnoreCase))
            {
                (int, int) q = (-1, 0);
                if (landing.Remove(i.Path, out var at)) q = Free(Cell(at), taken);
                else for (int c = 0; c < Cols && q.Item1 < 0; c++) for (int r = 0; r < Rows; r++) if (!taken.Contains((c, r))) { q = (c, r); break; }
                if (q.Item1 < 0) q = (Cols - 1, Rows - 1);
                taken.Add(q); (i.Col, i.Row) = q; layout[i.Path] = new[] { i.Col, i.Row }; saveLayout.Stop(); saveLayout.Start();
            }
        }
        builtStacks = Cfg.DeskStacks;
        foreach (var i in items.Concat(stacks))
        {
            var c = CellCenter(i.Col, i.Row); bool born = i.El == null;
            if (born)
            {
                i.El = new DeskVisual(i, this); canvas.Children.Add(i.El);
                if (i.X.X == 0 && i.Y.X == 0) { i.X.Jump(c.X); i.Y.Jump(c.Y); }
                if (i.O.Target == 1 && !entrance) { i.S.X = 0.4; i.O.X = 0; }
            }
            if (born) Draw(i); // also when nothing moves it: otherwise it would lie in the corner
            if (dragOff?.ContainsKey(i) == true) continue;
            i.X.Target = c.X; i.Y.Target = c.Y; i.O.Target = i.Hidden ? 0 : 1;
            Panel.SetZIndex(i.El, i.IsStack ? 20 : 10);
        }
        Loop();
    }

    static readonly string[] Order = { "Foldery", "Programy", "Dokumenty", "Obrazy", "Filmy", "Muzyka", "Archiwa", "Inne" };
    void ArrangeStacks()
    {
        foreach (var old in stacks.Where(s => items.Count(i => i.Kind == s.Kind) == 0).ToList()) { stacks.Remove(old); Vanish(old); }
        int n = 0; (int, int) Next() { var q = (n / Rows, n % Rows); n++; return q; }
        foreach (var v in items.Where(i => i.IsVirtual)) { v.Hidden = false; (v.Col, v.Row) = Next(); }
        foreach (var k in Order)
        {
            var mem = items.Where(i => i.Kind == k).OrderBy(i => i.Label, StringComparer.CurrentCultureIgnoreCase).ToList(); if (mem.Count == 0) continue;
            var st = stacks.FirstOrDefault(s => s.Kind == k);
            if (st == null) stacks.Add(st = new DeskItem { Kind = k, Label = k, IsStack = true, Path = "stack:" + k });
            st.Members = mem; st.El?.InvalidateVisual(); (st.Col, st.Row) = Next();
            int j = 0;
            foreach (var m in mem)
            {
                m.Hidden = openStack != k; if (m.Hidden) m.Selected = false;
                (m.Col, m.Row) = m.Hidden ? (st.Col, st.Row) : Next();
                m.Delay = m.Hidden ? 0 : Math.Min(0.35, j++ * 0.018);   // the stack fans out card by card
            }
        }
    }

    void LoadLayout()
    {
        try { if (File.Exists(LayoutFile)) foreach (var (k, v) in JsonSerializer.Deserialize<Dictionary<string, int[]>>(File.ReadAllText(LayoutFile))) if (v?.Length == 2) layout[k] = v; } catch { }
    }
    void SaveLayout()
    {
        foreach (var dead in layout.Keys.Where(k => !k.StartsWith("::") && !File.Exists(k) && !Directory.Exists(k)).ToList()) layout.Remove(dead);
        try { ConfigStore.WriteAtomic(LayoutFile, JsonSerializer.Serialize(layout, new JsonSerializerOptions { WriteIndented = true })); } catch { }
    }

    // ---------- motion ----------
    void Loop() { if (looping) return; looping = true; last = Stopwatch.GetTimestamp(); CompositionTarget.Rendering += Frame; }
    public int FrameCount; public double WorkMs;

    void Frame(object s, EventArgs e)
    {
        long n = Stopwatch.GetTimestamp(); double dt = Math.Min(0.034, (n - last) / (double)Stopwatch.Frequency); last = n; if (dt <= 0) return;
        bool m = play.Running, all = m; play.Step(dt); double reach = CellW * 1.5; var hot = mouse is { } at && !banding && editor == null ? Hit(at, dragging) : null; if (dragging && hot != null && !DropsInto(hot)) hot = null;
        if (dragging)
        {
            double v = (dragMouse.X - dragPrev.X) / dt; dragPrev = dragMouse; dragV += (v - dragV) * Math.Min(1, dt * 14); m = Math.Abs(dragV) > 2;
        }
        foreach (var i in items.Concat(stacks).Concat(dying))
        {
            if (i.El == null) continue;
            if (i.Delay > 0) { i.Delay -= dt; m = true; if (i.Delay > 0) { Draw(i); continue; } }
            bool held = dragging && dragOff.ContainsKey(i); double tx = 0, ty = 0, sc = i.O.Target == 0 && !held ? (i.Hidden ? 0.8 : 0.3) : 1;
            if (held)
            {
                var o = dragOff[i]; i.X.Target = dragMouse.X + o.X; i.Y.Target = dragMouse.Y + o.Y; sc = 1.12; i.R.Target = Math.Clamp(dragV * 0.012, -16, 16);
            }
            else
            {
                i.R.Target = 0;
                if (Cfg.DeskWave && mouse is { } p && !banding && !dragging && i.O.Target > 0)
                {
                    var d = new Vector(i.X.Target - p.X, i.Y.Target - p.Y); double q = d.Length / reach, g = Math.Exp(-q * q * 2.6);
                    sc = 1 + 0.24 * g;                                               // the dock's wave, in two dimensions
                    if (d.Length > 1) { double push = 34 * g * Math.Min(1, q * 1.4) * 0.5; tx = d.X / d.Length * push; ty = d.Y / d.Length * push; }
                }
                if (!Cfg.DeskWave && i == hot) sc = 1.07; if (downOn == i && !dragging) sc *= 0.94;
            }
            i.S.Target = sc; i.Sh.Target = held ? 1 : 0;
            if (i.Live != null)
            {
                if (i.OpenFor > 0) { i.OpenFor -= dt; m = true; }
                i.Op.Target = i.OpenFor > 0 || i == hot && !held ? 1 : 0;
                if (i.Op.Step(dt, 190, i.Op.Target > 0 ? 15 : 24, 0.004)) { m = true; i.El.InvalidateVisual(); }
            }
            var X = i.X; var Y = i.Y; X.Target += tx; Y.Target += ty;
            bool mv = X.Step(dt, held ? 520 : 210, held ? 34 : 23) | Y.Step(dt, held ? 520 : 210, held ? 34 : 23);
            X.Target = i.X.Target; Y.Target = i.Y.Target; i.X = X; i.Y = Y;
            mv |= i.S.Step(dt, 320, 21, 0.001) | i.O.Step(dt, 170, 26, 0.004) | i.R.Step(dt, 200, 15, 0.05);
            if (i.Burst >= 0) { i.Burst += dt / 0.42; mv = true; if (i.Burst >= 1) { i.Burst = -1; i.S.X = 0.55; i.O.X = 0; } }
            if (mv || all) Draw(i);
            m |= mv;
        }
        foreach (var d in dying.Where(x => x.O.X < 0.02).ToList()) { dying.Remove(d); canvas.Children.Remove(d.El); d.El = null; }
        if (rippleT >= 0)
        {
            rippleT += dt / 0.5; m = true;
            if (rippleT >= 1) { rippleT = -1; ripple.Visibility = Visibility.Collapsed; }
            else { double q = 1 - Math.Pow(1 - rippleT, 3), d = Icon * (0.9 + 1.7 * q); ripple.Width = ripple.Height = d; Canvas.SetLeft(ripple, rippleAt.X - d / 2); Canvas.SetTop(ripple, rippleAt.Y - d / 2); ripple.Opacity = 0.55 * (1 - q); }
        }
        FrameCount++; WorkMs += (Stopwatch.GetTimestamp() - n) * 1000.0 / Stopwatch.Frequency;
        if (!m) { looping = false; CompositionTarget.Rendering -= Frame; }
    }
    Point rippleAt;

    // ---------- how all of them appear and go away ----------
    readonly IconShow play = new(); internal IconShow Player => play; public bool Away => play.Covered || play.Running && !play.Showing;
    internal void Play(bool show, int seed)
    {
        if (show && play.Showing && !play.Running) return; play.Play(show ? IconMove.Pick(IconMove.In, Cfg.IconsIn, seed) : IconMove.Pick(IconMove.Out, Cfg.IconsOut, seed + 7), show); foreach (var i in items.Concat(stacks)) if (i.El != null) Draw(i); Loop();
    }
    async void Shown(int what, int seed)
    {
        if (what == IconShow.Show) Play(true, seed); else Play(false, seed); if (what != IconShow.Preview) return;
        await Task.Delay((int)(play.Left * 1000) + 500); Play(true, seed);
    }
    internal void DrawAll() { foreach (var i in items.Concat(stacks)) if (i.El != null) Draw(i); }

    void Draw(DeskItem i)
    {
        double s = i.S.X, o = i.O.X;
        if (i.Burst >= 0) { double q = 1 - Math.Pow(1 - i.Burst, 2); s *= 1 + 1.1 * q; o *= 1 - q; }
        var m = Matrix.Identity;
        double cy = 8 + Icon / 2;  // scale around the picture, not around the label
        m.Translate(-CellW / 2, -cy); if (play.Of((i.Col + i.Row * 0.6) / Math.Max(1, items.Max(x => x.Col + x.Row * 0.6)), Icon, new Vector(ActualWidth / 2 - i.X.X, ActualHeight - i.Y.X)) is { } z) { m.Append(z.At(Icon, play.Now?.Ox ?? 0, play.Now?.Oy ?? 0)); o *= z.O; }
        m.Scale(s, s); m.Rotate(i.R.X); m.Translate(i.X.X, i.Y.X - CellH / 2 + cy);
        i.El.Tr.Matrix = m; i.El.Opacity = Math.Clamp(o, 0, 1);
    }

    // ---------- mouse ----------
    DeskItem Hit(Point p, bool notHeld = false) => items.Concat(stacks).Where(i => !i.Hidden && !(notHeld && dragOff?.ContainsKey(i) == true) && Math.Abs(i.X.Target - p.X) < CellW / 2 - 5 && Math.Abs(i.Y.Target - p.Y) < CellH / 2 - 3).OrderBy(i => (i.Center - p).Length).FirstOrDefault();
    IEnumerable<DeskItem> Sel => items.Where(i => i.Selected);
    void Select(DeskItem i, bool on) { if (i.Selected == on) return; i.Selected = on; i.El?.InvalidateVisual(); }
    void Clear() { foreach (var i in items) Select(i, false); }

    void OnDown(object s, MouseButtonEventArgs e)
    {
        CommitEdit(); Activate(); canvas.Focus();
        downAt = e.GetPosition(canvas); downOn = Hit(downAt);
        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control); collapseOnUp = false;
        if (downOn == null)
        {
            if (!ctrl) Clear();
            banding = true; bandBase = Sel.ToHashSet(); CaptureMouse(); Loop(); return;
        }
        if (downOn.IsStack) { CaptureMouse(); Loop(); return; }
        if (e.ClickCount == 2) { var it = downOn; downOn = null; OpenItem(it); return; }
        if (ctrl) Select(downOn, !downOn.Selected);
        else if (!downOn.Selected) { Clear(); Select(downOn, true); }
        else collapseOnUp = true;
        CaptureMouse(); Loop();
    }

    void OnMove(object s, MouseEventArgs e)
    {
        var p = e.GetPosition(canvas); mouse = p;
        if (banding)
        {
            var r = new Rect(downAt, p); band.Visibility = Visibility.Visible; Canvas.SetLeft(band, r.X); Canvas.SetTop(band, r.Y); band.Width = r.Width; band.Height = r.Height;
            foreach (var i in items.Where(i => !i.Hidden)) Select(i, bandBase.Contains(i) || r.IntersectsWith(new Rect(i.X.Target - Icon / 2, i.Y.Target - CellH / 2 + 8, Icon, CellH - 20)));
        }
        else if (dragging)
        {
            dragMouse = p; SN.GetCursorPos(out var c); var over = SN.GetAncestor(SN.WindowFromPoint(c), 2);
            if (over != hwnd && over != IntPtr.Zero) { DragOut(); return; }   // over another program: hand the files to real drag and drop
            var h = Hit(p); bool into = h != null && !dragOff.ContainsKey(h) && DropsInto(h);
            if (Cfg.DeskStacks && !into) slot.Visibility = Visibility.Collapsed;
            else { var q = into ? (h.Col, h.Row) : Cell(p); ShowSlot(q); }
        }
        else if (downOn != null && !downOn.IsStack && e.LeftButton == MouseButtonState.Pressed && (p - downAt).Length > 6)
        {
            if (!downOn.Selected) { Clear(); Select(downOn, true); }
            collapseOnUp = false; dragging = true; dragMouse = dragPrev = p; dragV = 0; dragOff = new(); int n = 0;
            foreach (var i in Sel.OrderBy(i => i != downOn)) { dragOff[i] = i == downOn ? i.Center - downAt : new Vector(14 * ++n, 10 * n); Panel.SetZIndex(i.El, 1000 - n); } // the rest gathers behind the one under the cursor
            downOn = null;
        }
        Loop();
    }
    void ShowSlot((int c, int r) q) { var at = CellCenter(q.c, q.r); slot.Width = CellW - 8; slot.Height = CellH - 6; Canvas.SetLeft(slot, at.X - slot.Width / 2); Canvas.SetTop(slot, at.Y - slot.Height / 2); slot.Visibility = Visibility.Visible; }

    static bool DropsInto(DeskItem h) => h.IsFolder || h.Path == FileOps.RecycleBin;
    static void Into(IntPtr hwnd, DeskItem h, string[] files, bool copy) { if (h.Path == FileOps.RecycleBin) _ = FileOps.Recycle(hwnd, files); else _ = copy ? FileOps.Copy(hwnd, files, h.Path) : FileOps.Move(hwnd, files, h.Path); }

    void OnUp(object s, MouseButtonEventArgs e)
    {
        var p = e.GetPosition(canvas); var was = downOn; downOn = null; ReleaseMouseCapture();
        if (banding) { banding = false; band.Visibility = Visibility.Collapsed; }
        else if (dragging)
        {
            var held = dragOff.Keys.ToList(); dragging = false; dragOff = null; slot.Visibility = Visibility.Collapsed;
            var h = items.Where(i => !held.Contains(i) && !i.Hidden).FirstOrDefault(i => (new Point(i.X.Target, i.Y.Target) - p) is var d && Math.Abs(d.X) < CellW / 2 - 5 && Math.Abs(d.Y) < CellH / 2 - 3);
            if (h != null && DropsInto(h)) { Into(hwnd, h, held.Where(i => !i.IsVirtual).Select(i => i.Path).ToArray(), Keyboard.Modifiers.HasFlag(ModifierKeys.Control)); Arrange(); }
            else if (!Cfg.DeskStacks) DropCells(held, Cell(p));
            else Arrange();
        }
        else if (was?.IsStack == true) { openStack = openStack == was.Kind ? null : was.Kind; Clear(); Arrange(); }
        else if (was != null && collapseOnUp) { Clear(); Select(was, true); }
        Loop();
    }

    void DropCells(List<DeskItem> held, (int c, int r) at)
    {
        var taken = items.Where(i => !held.Contains(i)).Select(i => (i.Col, i.Row)).ToHashSet();
        var occupant = held.Count == 1 ? items.FirstOrDefault(i => !held.Contains(i) && (i.Col, i.Row) == at) : null;
        if (occupant != null) { (occupant.Col, occupant.Row) = (held[0].Col, held[0].Row); layout[occupant.Path] = new[] { occupant.Col, occupant.Row }; taken.Remove(at); taken.Add((occupant.Col, occupant.Row)); } // two icons simply swap
        foreach (var i in held) { var q = Free(at, taken); taken.Add(q); (i.Col, i.Row) = q; layout[i.Path] = new[] { q.Item1, q.Item2 }; }
        saveLayout.Stop(); saveLayout.Start(); Arrange();
    }

    void DragOut()
    {
        var held = dragOff.Keys.ToList(); dragging = false; dragOff = null; slot.Visibility = Visibility.Collapsed; ReleaseMouseCapture(); mouse = null; Arrange();
        var files = held.Where(i => !i.IsVirtual).Select(i => i.Path).ToArray(); if (files.Length == 0) return;
        ownDrag = held; try { DragDrop.DoDragDrop(this, FileOps.Data(files, false), DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link); } catch { } finally { ownDrag = null; }
        rescan.Stop(); rescan.Start();
    }
    List<DeskItem> ownDrag;

    void OnDragOver(object s, DragEventArgs e)
    {
        e.Handled = true; e.Effects = DragDropEffects.None; if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        var f = (string[])e.Data.GetData(DataFormats.FileDrop); var p = e.GetPosition(canvas); var h = Hit(p); bool into = h != null && DropsInto(h) && !f.Contains(h.Path);
        e.Effects = ownDrag != null && !into ? DragDropEffects.Move : FileOps.EffectFor(f, into && h.IsFolder ? h.Path : UserDesk, e.KeyStates, e.AllowedEffects);
        ShowSlot(into ? (h.Col, h.Row) : Cell(p));
    }

    void OnDrop(object s, DragEventArgs e)
    {
        OnDragOver(s, e); slot.Visibility = Visibility.Collapsed; if (e.Effects == DragDropEffects.None) return;
        var f = (string[])e.Data.GetData(DataFormats.FileDrop); var p = e.GetPosition(canvas); var h = Hit(p); bool copy = e.Effects == DragDropEffects.Copy;
        if (h != null && DropsInto(h) && !f.Contains(h.Path)) Into(hwnd, h, f, copy);
        else if (ownDrag != null) { if (!Cfg.DeskStacks) DropCells(ownDrag, Cell(p)); }
        else { foreach (var x in f) landing[Path.Combine(UserDesk, Path.GetFileName(x))] = p; _ = copy ? FileOps.Copy(hwnd, f, UserDesk) : FileOps.Move(hwnd, f, UserDesk); }
        e.Effects = copy ? DragDropEffects.Copy : DragDropEffects.None; // we move the files ourselves; the source must not delete anything
    }

    // ---------- actions ----------
    void OpenItem(DeskItem i, bool admin = false)
    {
        try { var c = new Point(i.X.Target, i.Y.Target - CellH / 2 + 8 + Icon / 2); var a = PointToScreen(new Point(c.X - Icon / 2, c.Y - Icon / 2)); var b = PointToScreen(new Point(c.X + Icon / 2, c.Y + Icon / 2)); WindowHome.Clicked(i.Path, new((int)a.X, (int)a.Y, (int)(b.X - a.X), (int)(b.Y - a.Y)), IntPtr.Zero); } catch (InvalidOperationException) { }
        if (i.Live != null && !i.Thumb) { i.OpenFor = 0.9; i.Op.V = 9; i.S.V = 3; Loop(); FileOps.Open(i.Path, Cfg.OwnFiles, app.Dir, admin); return; } // the icon itself opens
        i.Burst = 0; rippleAt = new Point(i.X.Target, i.Y.Target - CellH / 2 + 8 + Icon / 2); rippleT = 0; ripple.Visibility = Visibility.Visible; Loop();
        FileOps.Open(i.Path, Cfg.OwnFiles, app.Dir, admin);
    }
    string[] SelPaths => Sel.Where(i => !i.IsVirtual).Select(i => i.Path).ToArray();
    void Cut(bool cut) { var p = SelPaths; if (p.Length == 0) return; FileOps.ToClipboard(p, cut); foreach (var i in items) { bool c = cut && i.Selected; if (i.Cut != c) { i.Cut = c; i.El?.InvalidateVisual(); } } }

    void OnKey(object s, KeyEventArgs e)
    {
        if (editor != null) return;
        bool ctrl = Keyboard.Modifiers == ModifierKeys.Control; var one = Sel.FirstOrDefault();
        switch (e.Key)
        {
            case Key.Enter: foreach (var i in Sel.ToList()) OpenItem(i); break;
            case Key.F2 when one != null: Rename(one); break;
            case Key.F5: Scan(false); break;
            case Key.Delete when SelPaths.Length > 0: _ = FileOps.Recycle(hwnd, SelPaths); break;
            case Key.Escape: Clear(); if (openStack != null) { openStack = null; Arrange(); } break;
            case Key.A when ctrl: foreach (var i in items.Where(i => !i.Hidden)) Select(i, true); break;
            case Key.C when ctrl: Cut(false); break;
            case Key.X when ctrl: Cut(true); break;
            case Key.V when ctrl: _ = FileOps.Paste(hwnd, UserDesk); break;
            case Key.Left or Key.Right or Key.Up or Key.Down:
                var from = one != null ? new Point(one.X.Target, one.Y.Target) : new Point(0, 0);
                var dir = e.Key switch { Key.Left => new Vector(-1, 0), Key.Right => new Vector(1, 0), Key.Up => new Vector(0, -1), _ => new Vector(0, 1) };
                var to = items.Where(i => i != one && !i.Hidden).Select(i => (i, d: new Point(i.X.Target, i.Y.Target) - from)).Where(x => x.d * dir > 5)
                    .OrderBy(x => x.d * dir + 2.5 * Math.Abs(x.d.X * dir.Y + x.d.Y * dir.X)).Select(x => x.i).FirstOrDefault();
                if (to != null) { Clear(); Select(to, true); }
                break;
            default: return;
        }
        e.Handled = true;
    }

    internal void Rename(DeskItem i)
    {
        if (i.IsVirtual) return;
        CommitEdit();
        int dot = i.IsFolder ? -1 : i.Label.LastIndexOf('.'); TextBox tb = null; tb = editor = new NameBox(i.Label, i.X.Target, i.Y.Target - CellH / 2 + 8 + Icon + 7, CellW + 16, 12.5, false, SN.SystemDark(), dot > 0 ? dot : i.Label.Length, t => { if (t == null) commit = null; if (editor == tb) CommitEdit(); });
        naming = i; i.Naming = true; i.El?.InvalidateVisual(); Panel.SetZIndex(tb, 6000); canvas.Children.Add(tb);
        commit = () =>
        {
            var text = tb.Text; var real = Path.GetFileName(i.Path); string hiddenExt = real != i.Label && !i.IsFolder ? Path.GetExtension(real) : "";
            if (text == i.Label) return;
            var err = FileOps.Rename(i.Path, text + hiddenExt, out _);
            if (err != null) MessageBox.Show(err, "NovaDock", MessageBoxButton.OK, MessageBoxImage.Information);
        };
    }
    Action commit;
    void CommitEdit() { if (editor == null) return; var t = editor; var c = commit; editor = null; commit = null; canvas.Children.Remove(t); if (naming != null) { naming.Naming = false; naming.El?.InvalidateVisual(); naming = null; } c?.Invoke(); canvas.Focus(); }

    void OnRight(object s, MouseButtonEventArgs e)
    {
        CommitEdit(); Activate(); var p = e.GetPosition(canvas); var i = Hit(p); SN.GetCursorPos(out var scr);
        var cm = new ContextMenu(); DockWindow.StyleMenu(cm, app.MenuLook());
        MenuItem A(ItemsControl to, string t, Action a, bool on = true, bool? check = null) { var m = new MenuItem { Header = t, IsEnabled = on }; if (check != null) m.IsChecked = check.Value; if (a != null) m.Click += (_, _) => a(); to.Items.Add(m); return m; }
        if (i != null && !i.IsStack)
        {
            if (!i.Selected) { Clear(); Select(i, true); }
            bool real = !i.IsVirtual, many = Sel.Count() > 1;
            A(cm, "Otwórz", () => { foreach (var x in Sel.ToList()) OpenItem(x); });
            if (i.Kind == "Programy" && !many) A(cm, "Uruchom jako administrator", () => OpenItem(i, true));
            if (i.IsFolder && !many) A(cm, Cfg.OwnFiles ? "Otwórz w Eksploratorze Windows" : "Otwórz w Nova Files", () => FileOps.Open(i.Path, !Cfg.OwnFiles, app.Dir));
            if (i.Path == FileOps.RecycleBin) A(cm, "Opróżnij kosz…", () => SysStats.EmptyRecycleBin(IntPtr.Zero));
            if (real)
            {
                cm.Items.Add(new Separator());
                A(cm, "Wytnij", () => Cut(true)); A(cm, "Kopiuj", () => Cut(false)); if (!many) A(cm, "Zmień nazwę", () => Rename(i));
                A(cm, "Przenieś do kosza", () => _ = FileOps.Recycle(hwnd, SelPaths));
                cm.Items.Add(new Separator());
                var dirs = Sel.Where(x => x.IsFolder).ToList();
                if (dirs.Count > 0 && Cfg.FilesMacFolders) { cm.Items.Add(new SwatchRow(FolderColor.Get(dirs[0].Path), Brushes.White, k => { foreach (var x in dirs) { if (FolderColor.Set(x.Path, k) is { } err) MessageBox.Show(err, "NovaDock", MessageBoxButton.OK, MessageBoxImage.Information); Recolour(x); } })); cm.Items.Add(new Separator()); }
                if (!many && (Wallpaper.Fits(i.Path) || Wallpaper.Film(i.Path))) { A(cm, "Ustaw jako tło pulpitu", () => { Cfg.Plexus = false; Cfg.VideoWall = Wallpaper.Film(i.Path) ? i.Path : ""; app.SaveConfig(); if (Cfg.VideoWall == "" && Wallpaper.Picture(i.Path) is { } bad) MessageBox.Show(bad, "NovaDock", MessageBoxButton.OK, MessageBoxImage.Information); }); cm.Items.Add(new Separator()); }
                if (!many) A(cm, "Właściwości", () => NativeMenu.Properties(i.Path, hwnd));
            }
            A(cm, "Więcej opcji Windows…", () => Dispatcher.BeginInvoke(() =>
                NativeMenu.Show(HwndSource.FromHwnd(hwnd), real ? SelPaths : new[] { i.Path }, scr.X, scr.Y, () => Dispatcher.BeginInvoke(() => Rename(i))), DispatcherPriority.ApplicationIdle));
        }
        else
        {
            Clear();
            void New(string name, string ext, Action<string> make) { try { var f = FileOps.Unique(UserDesk, name, ext); landing[f] = p; make(f); } catch (Exception x) { MessageBox.Show(x.Message, "NovaDock"); } }
            A(cm, "Nowy folder", () => New("Nowy folder", "", f => Directory.CreateDirectory(f)));
            A(cm, "Nowy dokument tekstowy", () => New("Nowy dokument tekstowy", ".txt", f => File.WriteAllText(f, "")));
            A(cm, "Wklej", () => _ = FileOps.Paste(hwnd, UserDesk), FileOps.CanPaste());
            cm.Items.Add(new Separator());
            A(cm, "Układaj w stosy", () => { Cfg.DeskStacks = !Cfg.DeskStacks; openStack = null; app.SaveConfig(); }, true, Cfg.DeskStacks);
            A(cm, "Fala pod kursorem", () => { Cfg.DeskWave = !Cfg.DeskWave; app.SaveConfig(); }, true, Cfg.DeskWave);
            var size = A(cm, "Rozmiar ikon", null);
            foreach (var (t, v) in new[] { ("Małe", 48), ("Średnie", 64), ("Duże", 84), ("Bardzo duże", 112) }) A(size, t, () => { Cfg.DeskIcon = v; app.SaveConfig(); }, true, Cfg.DeskIcon == v);
            A(cm, "Uporządkuj według rodzaju", Tidy, !Cfg.DeskStacks); A(cm, "Odśwież", () => Scan(false));
            cm.Items.Add(new Separator());
            A(cm, "Animowana sieć w tle", () => { Cfg.Plexus = !Cfg.Plexus; app.SaveConfig(); }, true, Cfg.Plexus);
            if (Cfg.VideoWall != "" && !Cfg.Plexus) A(cm, "Wyłącz tło wideo", () => { Cfg.VideoWall = ""; app.SaveConfig(); }); A(cm, "Zmień tapetę…", () => Open("ms-settings:personalization-background")); A(cm, "Ustawienia ekranu…", () => Open("ms-settings:display"));
            cm.Items.Add(new Separator());
            A(cm, "Ustawienia pulpitu i wyspy…", app.OpenSettings);
        }
        cm.PlacementTarget = canvas; cm.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint; cm.IsOpen = true;
    }
    void Recolour(DeskItem i) { bool own = MacFolder.Custom(new DirectoryInfo(i.Path)); i.Live = own ? null : LiveIcon.For(i.Path, true); i.Symbol = own ? null : LiveIcon.Sign(i.Path, true); if (own && i.Img == null) Thumbs.Request(i.Path, 256, (img, th) => Dispatcher.BeginInvoke(() => { i.Img = img; i.Thumb = th; i.El?.InvalidateVisual(); })); i.El?.InvalidateVisual(); }
    static void Open(string u) { try { Process.Start(new ProcessStartInfo(u) { UseShellExecute = true }); } catch { } }

    void Tidy()
    {
        int n = 0;
        foreach (var i in items.OrderBy(i => !i.IsVirtual).ThenBy(i => Array.IndexOf(Order, i.Kind)).ThenBy(i => i.Label, StringComparer.CurrentCultureIgnoreCase)) { layout[i.Path] = new[] { Math.Min(n / Rows, Cols - 1), n % Rows }; i.Delay = n * 0.008; n++; }
        SaveLayout(); Arrange();
    }

    // ---------- is it really on the screen? ----------
    internal bool Busy => editor != null || dragging || banding;
    /// <summary>null: all is well. Otherwise what is wrong: after hours of a full-screen game the window was there, but empty.</summary>
    internal string Trouble()
    {
        if (hwnd == IntPtr.Zero || !IsLoaded) return null;
        if (!SN.IsWindow(hwnd)) return "window gone"; if (!SN.IsWindowVisible(hwnd)) return "hidden"; if (SN.DwmGetWindowAttribute(hwnd, 14, out SN.RECT c, 4) == 0 && c.L != 0) return "cloaked";
        var b = DockWindow.FindScreen(Cfg.Monitor).Bounds; SN.GetWindowRect(hwnd, out var r); if (!ShellTest.On && (Math.Abs(r.L - b.Left) > 4 || Math.Abs(r.T - b.Top) > 4 || Math.Abs(r.R - b.Right) > 4 || Math.Abs(r.B - b.Bottom) > 12)) return $"wrong place {r.L},{r.T},{r.R},{r.B}";
        for (var h = SN.FindWindow("Progman", null); h != IntPtr.Zero; h = GetWindow(h, 3)) { if (h == hwnd) break; if (GetWindow(h, 3) == IntPtr.Zero) return "under the wallpaper"; }
        if (items.Count > 0 && !Drawn()) return "empty picture"; return null;
    }
    /// <summary>Asks Windows for the picture of our window and looks for icons where they should be.</summary>
    bool Drawn()
    {
        try
        {
            SN.GetWindowRect(hwnd, out var r); using var bmp = new System.Drawing.Bitmap(r.R - r.L, r.B - r.T, System.Drawing.Imaging.PixelFormat.Format32bppRgb); bool ok; using (var g = System.Drawing.Graphics.FromImage(bmp)) { var dc = g.GetHdc(); ok = PrintWindow(hwnd, dc, 2); g.ReleaseHdc(dc); } if (!ok) return true;
            double k = SN.Dpi; int n = 0; foreach (var i in items.Where(i => i.O.Target == 1).Take(12)) for (int y = 0; y < 9; y++) for (int x = 0; x < 9; x++) { int px = (int)((i.X.X + (x - 4) * Icon / 11) * k), py = (int)((i.Y.X - CellH / 2 + 8 + Icon / 2 + (y - 4) * Icon / 11) * k); if (px >= 0 && py >= 0 && px < bmp.Width && py < bmp.Height && (bmp.GetPixel(px, py).ToArgb() & 0xFFFFFF) != 0) n++; }
            return n > 0;
        }
        catch { return true; }
    }
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, int c); [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr dc, int flags);

    // ---------- test hooks ----------
    internal int Count => items.Count; internal IEnumerable<DeskItem> Items => items;
    internal void FakeMouse(Point? p) { mouse = p; Loop(); }
    internal void ToggleStack(string k) { openStack = k; Arrange(); }
}

/// <summary>Reads icon places from the live Windows desktop (documented shell interfaces, read only).</summary>
static class DesktopPositions
{
    [ComImport, Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39")] class ShellWindows { }
    [ComImport, Guid("6d5140c1-7436-11ce-8034-00aa006009fa"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IServiceProvider { [PreserveSig] int QueryService(ref Guid s, ref Guid r, [MarshalAs(UnmanagedType.IUnknown)] out object o); }
    [ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellBrowser { void a1(); void a2(); void a3(); void a4(); void a5(); void a6(); void a7(); void a8(); void a9(); void a10(); void a11(); void a12(); [PreserveSig] int QueryActiveShellView([MarshalAs(UnmanagedType.IUnknown)] out object v); }
    [ComImport, Guid("cde725b0-ccc9-4519-917e-325d72fab4ce"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFolderView
    {
        void GetCurrentViewMode(out uint m); void SetCurrentViewMode(uint m); [PreserveSig] int GetFolder(ref Guid r, [MarshalAs(UnmanagedType.IUnknown)] out object o);
        [PreserveSig] int Item(int i, out IntPtr pidl); [PreserveSig] int ItemCount(uint f, out int n); [PreserveSig] int Items(uint f, ref Guid r, out IntPtr o);
        void GetSelectionMarkedItem(out int i); void GetFocusedItem(out int i); [PreserveSig] int GetItemPosition(IntPtr pidl, out SN.POINT p);
    }
    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItem { void Bind(); void GetParent(); [PreserveSig] int GetDisplayName(uint n, [MarshalAs(UnmanagedType.LPWStr)] out string s); }
    [DllImport("shell32.dll")] static extern int SHCreateItemWithParent(IntPtr parentPidl, [MarshalAs(UnmanagedType.IUnknown)] object folder, IntPtr child, ref Guid r, [MarshalAs(UnmanagedType.Interface)] out IShellItem i);

    /// <summary>File path (or display name for things like the recycle bin) → position in screen pixels.</summary>
    public static Dictionary<string, Point> Read()
    {
        var d = new Dictionary<string, Point>(StringComparer.OrdinalIgnoreCase);
        dynamic sw = new ShellWindows(); object loc = 0, root = null; int h = 0;
        object disp = sw.FindWindowSW(ref loc, ref root, 8, ref h, 1); // SWC_DESKTOP, SWFO_NEEDDISPATCH
        var sid = new Guid("4C96BE40-915C-11CF-99D3-00AA004AE837"); var ib = typeof(IShellBrowser).GUID;
        if (((IServiceProvider)disp).QueryService(ref sid, ref ib, out var bo) != 0 || ((IShellBrowser)bo).QueryActiveShellView(out var vo) != 0) return d;
        var fv = (IFolderView)vo; var isf = new Guid("000214E6-0000-0000-C000-000000000046"); fv.GetFolder(ref isf, out var folder); fv.ItemCount(2, out int n);
        for (int i = 0; i < n; i++)
        {
            if (fv.Item(i, out var pidl) != 0) continue;
            try
            {
                var iid = typeof(IShellItem).GUID;
                if (fv.GetItemPosition(pidl, out var p) != 0 || SHCreateItemWithParent(IntPtr.Zero, folder, pidl, ref iid, out var si) != 0) continue;
                if (si.GetDisplayName(0x80058000, out var path) == 0) d[path] = new Point(p.X, p.Y); else if (si.GetDisplayName(0, out var nm) == 0) d[nm] = new Point(p.X, p.Y);
            }
            finally { Marshal.FreeCoTaskMem(pidl); }
        }
        return d;
    }
}
