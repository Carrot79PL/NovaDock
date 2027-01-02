using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace NovaDock;

/// <summary>The activity monitor: every process with its share of the processor, memory, disk and network, as on a Mac. It looks only while it can be seen.</summary>
public sealed class MonitorWindow : GlassWindow
{
    public const string Name_ = "Monitor aktywności"; static readonly CultureInfo PL = new("pl-PL"); static readonly string[] Tabs = { "Procesor", "Pamięć", "Dysk", "Sieć" };
    readonly SysInfo info = new(); internal readonly ProcTable table; readonly DispatcherTimer beat; readonly Border[] tabs = new Border[4]; readonly TextBox search; readonly TextBlock sub; readonly Border stop, show, ask; readonly Graph graph; readonly StackPanel left = new(), right = new(); readonly TextBlock head; readonly Grid root = new();
    internal int tab; bool looking, denied; readonly CancellationTokenSource end = new(); Dictionary<int, (long i, long o)> moved, before; double movedAt, beforeAt; readonly Stopwatch clock = Stopwatch.StartNew(); readonly Queue<(double a, double b)>[] past = { new(), new(), new(), new() };
    internal SysInfo Info => info;

    public MonitorWindow()
    {
        Title = Name_; Width = 980; Height = 680; MinWidth = 760; MinHeight = 440; WindowStartupLocation = WindowStartupLocation.CenterScreen; Frame(root, 66); Icon = Art.Get("activity", 64, () => Icon = Art.Get("activity", 64, null));
        root.Children.Add(tint); var main = new DockPanel(); root.Children.Add(main);

        var bar = new DockPanel { Height = 66, Margin = new Thickness(0, 0, 12, 0) }; DockPanel.SetDock(bar, Dock.Top); main.Children.Add(bar); var lights = (FrameworkElement)Lights(); lights.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(lights, Dock.Left); bar.Children.Add(lights);
        sub = new TextBlock { FontSize = 11.5, Opacity = 0.6 }; var name = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 18, 0), Width = 168, Children = { new TextBlock { Text = Name_, FontSize = 15, FontWeight = FontWeights.Bold }, sub } }; DockPanel.SetDock(name, Dock.Left); bar.Children.Add(name);
        stop = Btn("\uE711", () => _ = Finish(), "Zakończ wybrany proces (Delete)"); show = Btn("\uE838", Reveal, "Pokaż plik w folderze"); var acts = Group(stop, show); DockPanel.SetDock(acts, Dock.Left); bar.Children.Add(acts);
        search = new TextBox { Style = (Style)FindResource("Field"), Width = 130, Margin = new Thickness(6, 0, 12, 0) }; var hint = new TextBlock { Text = "Szukaj", Opacity = 0.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0), IsHitTestVisible = false };
        search.TextChanged += (_, _) => { hint.Visibility = search.Text == "" ? Visibility.Visible : Visibility.Hidden; Fill(); }; var find = Capsule(new StackPanel { Orientation = Orientation.Horizontal, Children = { new TextBlock { Text = "\uE721", FontFamily = Glyphs, FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), Opacity = 0.6 }, new Grid { Children = { hint, search } } } }); DockPanel.SetDock(find, Dock.Right); bar.Children.Add(find);
        for (int i = 0; i < 4; i++) { int n = i; var t = Btn("", () => Tab(n), $"Ctrl+{i + 1}"); t.Width = double.NaN; t.Padding = new Thickness(13, 0, 13, 0); t.Child = new TextBlock { Text = Tabs[i], FontSize = 12.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center }; tabs[i] = t; }
        var seg = Group(tabs); seg.HorizontalAlignment = HorizontalAlignment.Center; bar.Children.Add(seg);

        // below: numbers, the graph, numbers
        var foot = new Grid { Height = 128, Margin = new Thickness(12, 8, 12, 12) }; DockPanel.SetDock(foot, Dock.Bottom); main.Children.Add(foot); foreach (var w in new[] { 1.0, 1.25, 1.0 }) foot.ColumnDefinitions.Add(new() { Width = new GridLength(w, GridUnitType.Star) });
        head = new TextBlock { FontSize = 11, FontWeight = FontWeights.SemiBold, Opacity = 0.55, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 5) }; graph = new Graph(); DockPanel.SetDock(head, Dock.Top); var mid = new DockPanel { Children = { head, graph } };
        ask = new Border { CornerRadius = new CornerRadius(13), Padding = new Thickness(14, 5, 14, 6), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 10), Cursor = Cursors.Hand, Visibility = Visibility.Collapsed, Background = new SolidColorBrush(Color.FromRgb(10, 132, 255)), Child = new TextBlock { Text = "Pokaż zużycie sieci przez programy", Foreground = Brushes.White, FontSize = 12, FontWeight = FontWeights.SemiBold }, ToolTip = "Windows podaje te liczby tylko administratorowi i zapyta o zgodę" }; ask.MouseLeftButtonUp += (_, _) => _ = Watch();
        foreach (var (e, c) in new (UIElement, int)[] { (left, 0), (mid, 1), (right, 2) }) { var p = Pane(e, 14); p.Padding = new Thickness(16, 11, 16, 11); p.Margin = new Thickness(c == 0 ? 0 : 5, 0, c == 2 ? 0 : 5, 0); Grid.SetColumn(p, c); foot.Children.Add(p); } left.VerticalAlignment = right.VerticalAlignment = VerticalAlignment.Center;

        table = new ProcTable { Focusable = true, FocusVisualStyle = null }; var scroll = new ScrollBar { Orientation = Orientation.Vertical, Margin = new Thickness(0, 28, 2, 2) }; table.Attach(scroll); DockPanel.SetDock(scroll, Dock.Right); main.Children.Add(new DockPanel { Margin = new Thickness(0, 0, 4, 0), Children = { scroll, new Grid { Children = { table, ask } } } });
        table.Picked += Buttons; table.Opened += () => _ = Finish(); table.Menu += Menu; table.Sorted += Fill;
        PreviewKeyDown += (_, e) =>
        {
            bool ctrl = Keyboard.Modifiers == ModifierKeys.Control; if (ctrl && e.Key is >= Key.D1 and <= Key.D4) { Tab(e.Key - Key.D1); e.Handled = true; } else if (ctrl && e.Key == Key.F) { search.Focus(); e.Handled = true; } else if (ctrl && e.Key is Key.W or Key.Q) Close();
            else if (e.Key == Key.Escape && search.IsFocused) { search.Text = ""; table.Focus(); e.Handled = true; } else if (e.Key == Key.Delete && !search.IsFocused) { _ = Finish(); e.Handled = true; }
        };
        beat = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2) }; beat.Tick += (_, _) => Look(); IsVisibleChanged += (_, _) => Rest(); StateChanged += (_, _) => Rest(); Closed += (_, _) => { beat.Stop(); end.Cancel(); };
        Content = root; Colors_(); Tab(0); Loaded += async (_, _) => { table.Focus(); Look(); await Task.Delay(700); Look(); }; // rates need two looks
    }
    void Rest() { bool on = IsVisible && WindowState != WindowState.Minimized; if (on && !beat.IsEnabled) { beat.Start(); Look(); } else if (!on) beat.Stop(); }

    // ---------- looking ----------
    async void Look()
    {
        if (looking) return; looking = true;
        try { await Task.Run(() => { info.Look(); foreach (var p in info.All.Values) SysInfo.Describe(p); foreach (var g in Hands()) if (info.All.TryGetValue(g.Key, out var q)) q.Windows = g.Value; }); if (end.IsCancellationRequested) return; Remember(); Fill(); Numbers(); } catch (Exception e) { Debug.WriteLine(e); } finally { looking = false; }
    }
    static Dictionary<int, int> Hands() { var d = new Dictionary<int, int>(); SN.EnumWindows((h, _) => { if (SN.IsWindowVisible(h) && (SN.GetWindowLong(h, SN.GWL_EXSTYLE) & 0x80) == 0 && OpenApps.Text(h).Length > 0) { SN.GetWindowThreadProcessId(h, out int pid); d[pid] = d.GetValueOrDefault(pid) + 1; } return true; }, IntPtr.Zero); return d; }
    void Remember() { void Add(int i, double a, double b) { past[i].Enqueue((a, b)); while (past[i].Count > 90) past[i].Dequeue(); } Add(0, info.System_, info.User); Add(1, info.Total == 0 ? 0 : 100.0 * info.Used / info.Total, 0); Add(2, info.ReadRate, info.WriteRate); Add(3, info.InRate, info.OutRate); }

    void Tab(int n)
    {
        tab = n; for (int i = 0; i < 4; i++) Mark(tabs[i], i == n); var c = new List<Column> { new("Nazwa procesu", 0, false, p => p.Name, p => p.Name) };
        void N(string t, double w, Func<Proc_, string> s, Func<Proc_, double> v) => c.Add(new(t, w, true, s, p => v(p)));
        if (n == 0) { N("% CPU", 84, p => p.Cpu.ToString("0.0", PL), p => p.Cpu); N("Czas CPU", 104, p => Span(p.CpuTime), p => p.CpuTime); N("Wątki", 78, p => p.Threads.ToString(PL), p => p.Threads); N("Uchwyty", 88, p => p.Handles.ToString(PL), p => p.Handles); }
        else if (n == 1) { N("Pamięć", 104, p => Bytes(p.Memory), p => p.Memory); N("Zarezerwowana", 124, p => Bytes(p.Private), p => p.Private); N("Wątki", 78, p => p.Threads.ToString(PL), p => p.Threads); N("Uchwyty", 88, p => p.Handles.ToString(PL), p => p.Handles); }
        else if (n == 2) { N("Odczyt", 104, p => Rate(p.ReadRate), p => p.ReadRate); N("Zapis", 104, p => Rate(p.WriteRate), p => p.WriteRate); N("Odczytano", 108, p => Bytes(p.Read), p => p.Read); N("Zapisano", 108, p => Bytes(p.Write), p => p.Write); }
        else { if (moved != null) { N("Pobieranie", 108, p => Rate(Flow(p).i), p => Flow(p).i); N("Wysyłanie", 108, p => Rate(Flow(p).o), p => Flow(p).o); N("Razem", 104, p => Bytes(Sum(p)), p => Sum(p)); } N("Połączenia", 104, p => p.Conns.ToString(PL), p => p.Conns); N("Otwarte porty", 118, p => p.Ports.ToString(PL), p => p.Ports); }
        N("PID", 72, p => p.Pid.ToString(), p => p.Pid); table.Set(c, n); ask.Visibility = n == 3 && moved == null && !denied ? Visibility.Visible : Visibility.Collapsed; Fill(); Numbers();
    }
    internal void RaiseTab(int n) => Tab(n);
    void Fill()
    {
        if (table == null || search == null) return; var q = search.Text.Trim(); IEnumerable<Proc_> l = info.All.Values; if (q != "") l = l.Where(p => p.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase) || p.File.Contains(q, StringComparison.OrdinalIgnoreCase) || p.Pid.ToString() == q);
        table.Show(l.ToList()); sub.Text = q == "" ? "Wszystkie procesy" : $"Znaleziono: {table.Count}"; Buttons();
    }
    void Numbers()
    {
        void Row(StackPanel p, string t, string v, Brush b = null) { var d = new DockPanel { Margin = new Thickness(0, 2.5, 0, 2.5) }; var x = new TextBlock { Text = v, FontWeight = FontWeights.SemiBold, FontSize = 12.5 }; if (b != null) x.Foreground = b; DockPanel.SetDock(x, Dock.Right); d.Children.Add(x); d.Children.Add(new TextBlock { Text = t, FontSize = 12.5, Opacity = 0.75 }); p.Children.Add(d); }
        left.Children.Clear(); right.Children.Clear(); var (a, b) = Graph.Inks[tab]; Brush A = new SolidColorBrush(a), B = new SolidColorBrush(b); string Pc(double v) => v.ToString("0.0", PL) + "%";
        if (tab == 0) { Row(left, "System:", Pc(info.System_), A); Row(left, "Użytkownik:", Pc(info.User), B); Row(left, "Bezczynny:", Pc(info.Idle)); Row(right, "Procesy:", info.All.Count.ToString("N0", PL)); Row(right, "Wątki:", info.Threads.ToString("N0", PL)); var u = TimeSpan.FromMilliseconds(Environment.TickCount64); Row(right, "Komputer działa:", (u.Days > 0 ? $"{u.Days} d " : "") + $"{u.Hours} h {u.Minutes} min"); }
        else if (tab == 1) { Row(left, "Pamięć fizyczna:", Bytes(info.Total)); Row(left, "Używana:", Bytes(info.Used), A); Row(left, "Dostępna:", Bytes(info.Total - info.Used)); Row(right, "Podręczna plików:", Bytes(info.Cached)); Row(right, "Zarezerwowana:", Bytes(info.Commit)); Row(right, "Jądro systemu:", Bytes(info.Kernel)); }
        else if (tab == 2) { Row(left, "Odczyt:", Rate(info.ReadRate), A); Row(left, "Zapis:", Rate(info.WriteRate), B); Row(right, "Odczytano od startu:", Bytes(info.DiskRead)); Row(right, "Zapisano od startu:", Bytes(info.DiskWrite)); }
        else { Row(left, "Pobieranie:", Rate(info.InRate), A); Row(left, "Wysyłanie:", Rate(info.OutRate), B); Row(right, "Odebrano:", Bytes(info.In)); Row(right, "Wysłano:", Bytes(info.Out)); }
        head.Text = new[] { "OBCIĄŻENIE PROCESORA", "UŻYCIE PAMIĘCI", "DANE DYSKÓW NA SEKUNDĘ", "DANE SIECI NA SEKUNDĘ" }[tab]; graph.Set(past[tab].ToArray(), tab);
    }

    // ---------- network of each program ----------
    (double i, double o) Flow(Proc_ p) { if (moved == null || before == null || movedAt <= beforeAt || !moved.TryGetValue(p.Pid, out var n)) return default; before.TryGetValue(p.Pid, out var b); double t = movedAt - beforeAt; return (Math.Max(0, n.i - b.i) / t, Math.Max(0, n.o - b.o) / t); }
    double Sum(Proc_ p) => moved != null && moved.TryGetValue(p.Pid, out var n) ? n.i + n.o : 0;
    async Task Watch()
    {
        ask.Visibility = Visibility.Collapsed; bool ok = await NetWatch.Start(d => Dispatcher.BeginInvoke(() => { bool first = moved == null; (before, beforeAt) = (moved, movedAt); moved = d; movedAt = clock.Elapsed.TotalSeconds; if (tab == 3) { if (first) Tab(3); else Fill(); } }), () => Dispatcher.BeginInvoke(() => { moved = before = null; if (!end.IsCancellationRequested && tab == 3) Tab(3); }), end.Token); if (!ok && !end.IsCancellationRequested && tab == 3) ask.Visibility = Visibility.Visible;
    }

    // ---------- what can be done with a process ----------
    void Buttons() { var p = table.Chosen; stop.IsEnabled = p is { Critical: false }; show.IsEnabled = p != null && p.Path != ""; stop.Opacity = stop.IsEnabled ? 1 : 0.35; show.Opacity = show.IsEnabled ? 1 : 0.35; stop.ToolTip = p is { Critical: true } ? "Bez tego procesu Windows przestałby działać" : "Zakończ wybrany proces (Delete)"; }
    void Reveal() { if (table.Chosen is { Path: not "" } p) new FilesWindow("select:" + p.Path).Show(); }
    void Menu()
    {
        if (table.Chosen is not { } p) return; var m = new ContextMenu(); DockWindow.StyleMenu(m, Cfg_()); MenuItem I(string t, Action a, bool on) { var i = new MenuItem { Header = t, IsEnabled = on }; i.Click += (_, _) => a(); m.Items.Add(i); return i; }
        I("Zakończ proces…", () => _ = Finish(), !p.Critical); I("Pokaż plik w folderze", Reveal, p.Path != ""); m.PlacementTarget = table; m.Placement = PlacementMode.MousePoint; m.IsOpen = true;
    }
    static DockConfig Cfg_() { try { return new ConfigStore(FilesApp.Dir, "settings").Load(); } catch { return new DockConfig(); } }
    static string Art_(Proc_ p) => p.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? "app:" + p.Path : null;
    async Task Finish()
    {
        if (table.Chosen is not { Critical: false } p) return; bool polite = p.Windows > 0; var keys = polite ? new Question.Key[] { new("Anuluj"), new("Wymuś koniec", true), new("Zakończ") } : new Question.Key[] { new("Anuluj"), new("Wymuś koniec", true) };
        int a = await Question.Ask(hwnd, $"Zakończyć „{p.Name}”?", polite ? "„Zakończ” zamyka program zwykłą drogą i pozwala zapisać pracę. „Wymuś koniec” przerywa go od razu, a niezapisane zmiany przepadną." : "Ten proces nie ma okna, więc można go tylko przerwać. Niezapisane dane przepadną.", Art_(p), keys, keys.Length - 1, 0); if (a == 0) return;
        if (a == 2) { foreach (var h in Windows_(p.Pid)) Win.PostMessage(h, 0x10, IntPtr.Zero, IntPtr.Zero); await Task.Delay(600); Look(); return; }
        var r = await Task.Run(() => SysInfo.Kill(p)); if (r == SysInfo.End.Denied) await Admin(p); else if (r == SysInfo.End.Vital) { p.Critical = true; Buttons(); await Question.Ask(hwnd, $"„{p.Name}” musi działać", "Bez tego procesu Windows natychmiast by się zatrzymał.", Art_(p), new Question.Key[] { new("OK") }, 0, 0); } await Task.Delay(250); Look();
    }
    async Task Admin(Proc_ p)
    {
        if (await Question.Ask(hwnd, $"„{p.Name}” wymaga administratora", "Ten proces należy do systemu albo działa jako administrator. Windows zapyta o zgodę.", Art_(p), new Question.Key[] { new("Anuluj"), new("Zakończ jako administrator", true) }, 1, 0) != 1) return;
        try { await Task.Run(() => { if (!SysInfo.Alive(p)) return; using var k = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "taskkill.exe"), $"/F /PID {p.Pid}") { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden }); k?.WaitForExit(10000); }); } catch (System.ComponentModel.Win32Exception) { return; } // no consent
        if (SysInfo.Alive(p)) await Question.Ask(hwnd, $"„{p.Name}” nadal działa", "Windows albo antywirus chroni ten proces przed zakończeniem.", Art_(p), new Question.Key[] { new("OK") }, 0, 0);
    }
    static List<IntPtr> Windows_(int pid) { var l = new List<IntPtr>(); SN.EnumWindows((h, _) => { SN.GetWindowThreadProcessId(h, out int q); if (q == pid && SN.IsWindowVisible(h) && (SN.GetWindowLong(h, SN.GWL_EXSTYLE) & 0x80) == 0) l.Add(h); return true; }, IntPtr.Zero); return l; }

    internal static string Bytes(double b) { string[] u = { "B", "KB", "MB", "GB", "TB" }; int i = 0; while (b >= 1000 && i < 4) { b /= 1024; i++; } return b.ToString(i == 0 || b >= 100 ? "0" : b >= 10 ? "0.0" : "0.00", PL) + " " + u[i]; }
    static string Rate(double b) => b < 1 ? "0" : Bytes(b) + "/s"; static string Span(double s) => s >= 3600 ? $"{(int)(s / 3600)}:{(int)(s / 60) % 60:00}:{(int)s % 60:00}" : $"{(int)(s / 60)}:{(s % 60).ToString("00.00", PL)}";
}

sealed record Column(string Title, double Width, bool Right, Func<Proc_, string> Text, Func<Proc_, IComparable> Key);

/// <summary>The list, drawn by hand: several hundred rows with new numbers every two seconds cost nothing this way, and the chosen row stays chosen.</summary>
sealed class ProcTable : FrameworkElement
{
    const double Row = 26, Head = 28, Pad = 14; List<Proc_> rows = new(); List<Column> cols = new(); int sort = 1, set; bool desc = true; readonly (int, bool)[] kept = { (1, true), (1, true), (1, true), (1, true) }; double offset, goal; bool gliding; int chosen = -1; long born; ScrollBar bar; static readonly Dictionary<string, ImageSource> icons = new(StringComparer.OrdinalIgnoreCase); static readonly HashSet<string> asked = new(StringComparer.OrdinalIgnoreCase);
    public event Action Picked, Opened, Menu, Sorted; public int Count => rows.Count; public Proc_ Chosen => rows.FirstOrDefault(p => p.Pid == chosen && p.Born == born); internal IReadOnlyList<Proc_> Rows => rows;
    public ProcTable() { ClipToBounds = true; }
    public void Attach(ScrollBar b) { bar = b; b.ValueChanged += (_, e) => { if (Math.Abs(e.NewValue - offset) > 0.6) { offset = goal = e.NewValue; InvalidateVisual(); } }; SizeChanged += (_, _) => Scroll(offset); }
    public void Set(List<Column> c, int which) { kept[set] = (sort, desc); set = which; (sort, desc) = kept[which]; cols = c; if (sort >= c.Count) sort = 1; offset = goal = 0; InvalidateVisual(); }
    public void Show(List<Proc_> l) { if (cols.Count == 0) return; var k = cols[Math.Min(sort, cols.Count - 1)].Key; var o = desc ? l.OrderByDescending(k) : l.OrderBy(k); rows = o.ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(p => p.Pid).ToList(); Scroll(goal); InvalidateVisual(); }
    double Most => Math.Max(0, rows.Count * Row - Math.Max(0, ActualHeight - Head));
    void Scroll(double to) { goal = Math.Clamp(to, 0, Most); if (!gliding) offset = Math.Min(offset, Most); if (bar == null) return; bar.Maximum = Most; bar.ViewportSize = Math.Max(1, ActualHeight - Head); bar.LargeChange = bar.ViewportSize; bar.Value = offset; bar.Visibility = Most > 0 ? Visibility.Visible : Visibility.Hidden; }
    void Glide() { if (gliding) return; gliding = true; CompositionTarget.Rendering += Step; }
    void Step(object s, EventArgs e) { offset += (goal - offset) * 0.28; if (Math.Abs(goal - offset) < 0.5) { offset = goal; gliding = false; CompositionTarget.Rendering -= Step; } if (bar != null) bar.Value = offset; InvalidateVisual(); }

    Brush Ink(string n) => (Brush)TryFindResource(n) ?? Brushes.Gray;
    protected override void OnRender(DrawingContext d)
    {
        double w = ActualWidth, h = ActualHeight, dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip; d.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h)); if (cols.Count == 0) return; var ink = Ink("Ink"); var face = new Typeface(AppleFont.Ui, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal); var bold = new Typeface(AppleFont.Ui, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        FormattedText T(string s, Typeface f, double size, double max) => new(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, f, size, ink, dpi) { MaxTextWidth = Math.Max(8, max), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
        double first = First(w); d.PushClip(new RectangleGeometry(new Rect(0, Head, w, Math.Max(0, h - Head)))); int from = (int)(offset / Row);
        for (int i = from; i < rows.Count && Head + i * Row - offset < h; i++)
        {
            double y = Head + i * Row - offset; var p = rows[i]; var r = new Rect(8, y, Math.Max(1, w - 12), Row); bool on = p.Pid == chosen && p.Born == born; if (on) d.DrawRoundedRectangle(Ink("Select"), new Pen(Ink("SelectEdge"), 0.8), new Rect(r.X, r.Y + 1, r.Width, r.Height - 2), 7, 7); else if (i % 2 == 1) { d.PushOpacity(0.55); d.DrawRoundedRectangle(Ink("Hover"), null, r, 7, 7); d.Pop(); }
            if (Picture(p.Path) is { } pic) d.DrawImage(pic, new Rect(Pad + 4, y + 4, 18, 18)); double x = Pad + 30; d.DrawText(T(cols[0].Text(p), face, 13, first - 38), new Point(x, y + 4)); x = Pad + first;
            foreach (var c in cols.Skip(1)) { var t = T(c.Text(p), face, 13, c.Width - 12); d.DrawText(t, new Point(x + c.Width - 10 - t.Width, y + 4)); x += c.Width; }
        }
        d.Pop(); double at = Pad; d.PushOpacity(0.62);
        for (int i = 0; i < cols.Count; i++) { double cw = i == 0 ? first : cols[i].Width; var t = T(cols[i].Title + (i == sort ? desc ? " ↓" : " ↑" : ""), i == sort ? bold : face, 11.5, cw - 6); d.DrawText(t, new Point(i == 0 ? at + 4 : at + cw - 10 - t.Width, 7)); at += cw; }
        d.Pop(); d.DrawRectangle(Ink("Edge"), null, new Rect(8, Head - 1, Math.Max(1, w - 12), 1));
    }
    double First(double w) => Math.Max(120, w - Pad * 2 - cols.Skip(1).Sum(c => c.Width));
    ImageSource Picture(string path)
    {
        if (path == "") return null; lock (icons) { if (icons.TryGetValue(path, out var i)) return i; if (!asked.Add(path)) return null; }
        Task.Run(() => { ImageSource i = null; try { i = IconLoader.Shell(path, 48, 0x4); } catch { } lock (icons) icons[path] = i; Dispatcher.BeginInvoke(DispatcherPriority.Background, InvalidateVisual); }); return null;
    }

    int At(Point p) { int i = (int)((p.Y - Head + offset) / Row); return p.Y >= Head && i >= 0 && i < rows.Count ? i : -1; }
    internal void Choose(int i) { if (i < 0 || i >= rows.Count) { chosen = -1; } else { chosen = rows[i].Pid; born = rows[i].Born; } InvalidateVisual(); Picked?.Invoke(); }
    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        Focus(); var p = e.GetPosition(this); if (p.Y < Head) { double x = Pad; for (int i = 0; i < cols.Count; i++) { x += i == 0 ? First(ActualWidth) : cols[i].Width; if (p.X < x) { desc = i == sort ? !desc : i != 0; sort = i; Sorted?.Invoke(); return; } } return; }
        Choose(At(p)); if (chosen >= 0 && e.ChangedButton == MouseButton.Left && e.ClickCount == 2) Opened?.Invoke();
    }
    protected override void OnMouseUp(MouseButtonEventArgs e) { if (e.ChangedButton == MouseButton.Right && e.GetPosition(this).Y >= Head) Menu?.Invoke(); }
    protected override void OnMouseWheel(MouseWheelEventArgs e) { Scroll(goal - e.Delta / 120.0 * Row * 3); Glide(); e.Handled = true; }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        int i = rows.FindIndex(p => p.Pid == chosen), page = Math.Max(1, (int)((ActualHeight - Head) / Row) - 1); int? n = e.Key switch { Key.Down => i + 1, Key.Up => i - 1, Key.PageDown => i + page, Key.PageUp => i - page, Key.Home => 0, Key.End => rows.Count - 1, _ => null }; if (n == null || rows.Count == 0) return;
        int k = Math.Clamp(n.Value, 0, rows.Count - 1); Choose(k); if (k * Row < goal) Scroll(k * Row); else if ((k + 1) * Row > goal + ActualHeight - Head) Scroll((k + 1) * Row - ActualHeight + Head); Glide(); e.Handled = true;
    }
}

/// <summary>The last three minutes; percentages have a fixed top, the others grow with what there is.</summary>
sealed class Graph : FrameworkElement
{
    public static readonly (Color a, Color b)[] Inks = { (Color.FromRgb(255, 69, 58), Color.FromRgb(10, 132, 255)), (Color.FromRgb(48, 209, 88), Color.FromRgb(48, 209, 88)), (Color.FromRgb(10, 132, 255), Color.FromRgb(255, 69, 58)), (Color.FromRgb(10, 132, 255), Color.FromRgb(255, 69, 58)) };
    (double a, double b)[] v = Array.Empty<(double, double)>(); int kind; public void Set((double, double)[] p, int k) { v = p; kind = k; InvalidateVisual(); }
    protected override void OnRender(DrawingContext d)
    {
        double w = ActualWidth, h = ActualHeight; if (w < 4 || h < 4) return; d.PushClip(new RectangleGeometry(new Rect(0, 0, w, h), 7, 7)); d.DrawRectangle(new SolidColorBrush(Color.FromArgb(38, 128, 128, 128)), null, new Rect(0, 0, w, h)); var grid = new Pen(new SolidColorBrush(Color.FromArgb(40, 160, 160, 160)), 0.7); for (int i = 1; i < 4; i++) d.DrawLine(grid, new Point(0, h * i / 4), new Point(w, h * i / 4));
        if (v.Length > 1)
        {
            double top = kind < 2 ? 100 : Math.Max(10240, v.Max(x => Math.Max(x.a, x.b)) * 1.15), step = w / 89; double X(int i) => w - (v.Length - 1 - i) * step;
            void Area(Func<(double a, double b), double> lo, Func<(double a, double b), double> hi, Color c)
            {
                var g = new StreamGeometry(); var line = new StreamGeometry(); double Y(double q) => h - h * Math.Min(1, q / top); using (var s = g.Open()) { s.BeginFigure(new Point(X(0), Y(lo(v[0]))), true, true); for (int i = 0; i < v.Length; i++) s.LineTo(new Point(X(i), Y(hi(v[i]))), false, true); for (int i = v.Length - 1; i >= 0; i--) s.LineTo(new Point(X(i), Y(lo(v[i]))), false, true); }
                using (var s = line.Open()) { s.BeginFigure(new Point(X(0), Y(hi(v[0]))), false, false); for (int i = 1; i < v.Length; i++) s.LineTo(new Point(X(i), Y(hi(v[i]))), true, true); } d.DrawGeometry(new SolidColorBrush(Color.FromArgb(96, c.R, c.G, c.B)), null, g); d.DrawGeometry(null, new Pen(new SolidColorBrush(c), 1.6), line);
            }
            var (a, b) = Inks[kind]; if (kind == 0) { Area(x => x.a, x => x.a + x.b, b); Area(_ => 0, x => x.a, a); } else { Area(_ => 0, x => x.a, a); if (kind > 1) Area(_ => 0, x => x.b, b); }
        }
        d.Pop();
    }
}
