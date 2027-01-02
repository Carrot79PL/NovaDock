using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shell;
using System.Windows.Threading;

namespace NovaDock;

enum FileVerb { Copy, Move, Recycle, Delete, Empty }

/// <summary>One copying, moving or deleting: written by the thread that does the work, read by the window.</summary>
class FileJob
{
    public FileVerb Verb; public string What, Into, IconOf; public bool CanPause = true, CanStop = true;
    public long Size, Sizes, Items, AllItems, Points, AllPoints; public volatile string Item; public volatile bool Begun = true, Preparing, Asking, Over, Paused, Stopped;
    public double Part => AllPoints > 0 ? Math.Clamp((double)Interlocked.Read(ref Points) / AllPoints, 0, 1) : Sizes > 0 ? Math.Clamp((double)Interlocked.Read(ref Size) / Sizes, 0, 1) : AllItems > 0 ? Math.Clamp((double)Interlocked.Read(ref Items) / AllItems, 0, 1) : -1;
    public static FileJob For(FileVerb v, string[] from, string to) => new() { Verb = v, IconOf = from.FirstOrDefault(), What = from.Length == 1 ? $"„{Short(Name(from[0]))}”" : Things(from.Length), Into = to == null ? null : Name(to) };
    static string Name(string p) { var n = Path.GetFileName(p.TrimEnd('\\')); return n.Length == 0 ? p : n; }
    static string Short(string s) => s.Length <= 34 ? s : s[..20] + "…" + s[^12..];
    public static string Things(long n) => n == 1 ? "1 rzecz" : $"{n:N0} rzeczy";
    public string Title => Verb switch { FileVerb.Copy => $"Kopiowanie {What} do „{Into}”", FileVerb.Move => $"Przenoszenie {What} do „{Into}”", FileVerb.Recycle => $"Przenoszenie {What} do Kosza", FileVerb.Empty => "Opróżnianie Kosza", _ => $"Usuwanie {What}" };
    public string Short_ => Verb switch { FileVerb.Copy => "Kopiowanie", FileVerb.Move or FileVerb.Recycle => "Przenoszenie", FileVerb.Empty => "Opróżnianie Kosza", _ => "Usuwanie" };
}

/// <summary>The copying engine of Windows (IFileOperation) with our window in place of its own. Questions (replace, administrator, errors) stay those of Windows.
/// The layout of the interfaces was checked against Vanara (github.com/dahall/Vanara, MIT).</summary>
static class ShellOp
{
    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IShellItem { void BindToHandler(IntPtr bc, ref Guid h, ref Guid r, out IntPtr o); void GetParent(out IShellItem p); [PreserveSig] int GetDisplayName(uint kind, out IntPtr name); void GetAttributes(uint m, out uint a); void Compare(IShellItem i, uint h, out int o); }

    [ComImport, Guid("0C9FB851-E5C9-43EB-A370-F0677B13874C"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IOperationsProgressDialog
    {
        void StartProgressDialog(IntPtr owner, uint flags); void StopProgressDialog(); void SetOperation(int action); void SetMode(int mode);
        void UpdateProgress(ulong points, ulong allPoints, ulong size, ulong allSize, ulong items, ulong allItems);
        void UpdateLocations(IShellItem source, IShellItem target, IShellItem item);
        void ResetTimer(); void PauseTimer(); void ResumeTimer(); void GetMilliseconds(out ulong elapsed, out ulong left); void GetOperationStatus(out int status);
    }
    [ComImport, Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFileOperation
    {
        void Advise(IntPtr sink, out uint cookie); void Unadvise(uint cookie); void SetOperationFlags(uint f); void SetProgressMessage([MarshalAs(UnmanagedType.LPWStr)] string m);
        void SetProgressDialog(IOperationsProgressDialog d); void SetProperties(IntPtr p); void SetOwnerWindow(IntPtr h); void ApplyPropertiesToItem(IShellItem i); void ApplyPropertiesToItems(IntPtr i);
        void RenameItem(IShellItem i, [MarshalAs(UnmanagedType.LPWStr)] string n, IntPtr sink); void RenameItems(IntPtr i, [MarshalAs(UnmanagedType.LPWStr)] string n);
        void MoveItem(IShellItem i, IShellItem dir, [MarshalAs(UnmanagedType.LPWStr)] string n, IntPtr sink); void MoveItems(IntPtr i, IShellItem dir);
        void CopyItem(IShellItem i, IShellItem dir, [MarshalAs(UnmanagedType.LPWStr)] string n, IntPtr sink); void CopyItems(IntPtr i, IShellItem dir);
        void DeleteItem(IShellItem i, IntPtr sink); void DeleteItems(IntPtr i); void NewItem(IShellItem dir, uint attr, [MarshalAs(UnmanagedType.LPWStr)] string n, [MarshalAs(UnmanagedType.LPWStr)] string t, IntPtr sink);
        [PreserveSig] int PerformOperations(); void GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool any);
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)] static extern void SHCreateItemFromParsingName(string n, IntPtr bc, ref Guid r, [MarshalAs(UnmanagedType.Interface)] out IShellItem i);

    /// <summary>What Windows tells its progress window, kept in a FileJob; and what was pressed in ours, told to Windows.</summary>
    internal static string Modes = "";
    sealed class Ear : IOperationsProgressDialog
    {
        readonly FileJob j; readonly Stopwatch w = Stopwatch.StartNew(); public Ear(FileJob j) => this.j = j;
        public void StartProgressDialog(IntPtr owner, uint flags) { } public void StopProgressDialog() { } public void SetOperation(int action) { }
        public void SetMode(int mode) { j.Preparing = (mode & 2) != 0; j.Asking = (mode & 8) != 0; Modes += mode + " "; }
        public void UpdateProgress(ulong p, ulong ap, ulong s, ulong a, ulong i, ulong ai) { Interlocked.Exchange(ref j.Points, (long)p); j.AllPoints = (long)ap; Interlocked.Exchange(ref j.Size, (long)s); j.Sizes = (long)a; Interlocked.Exchange(ref j.Items, (long)i); j.AllItems = (long)ai; Wait(); }
        public void UpdateLocations(IShellItem source, IShellItem target, IShellItem item) { try { if ((item ?? source) is { } x && x.GetDisplayName(0, out var p) == 0) { j.Item = Marshal.PtrToStringUni(p); Marshal.FreeCoTaskMem(p); } } catch { } }
        public void ResetTimer() => w.Restart(); public void PauseTimer() => w.Stop(); public void ResumeTimer() => w.Start();
        public void GetMilliseconds(out ulong elapsed, out ulong left) { elapsed = (ulong)w.ElapsedMilliseconds; double p = j.Part; left = p > 0.01 ? (ulong)(elapsed * (1 - p) / p) : 0; }
        public void GetOperationStatus(out int s) { Wait(); s = j.Stopped ? 3 : 1; }
        /// <summary>Told "paused", Windows still finishes the file it is at; held here, it stands at once.</summary>
        void Wait() { while (j.Paused && !j.Stopped) Thread.Sleep(30); }
    }

    /// <summary>Returns null when Windows would not take the work this way; nothing was touched then and the older way can be used.</summary>
    public static bool? Run(IntPtr owner, FileJob j, string[] from, string to, uint flags)
    {
        IFileOperation op = null;
        try
        {
            op = (IFileOperation)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("3ad05575-8857-4850-9277-11b85bdb8e09")));
            var iid = typeof(IShellItem).GUID; IShellItem dir = null; if (to != null) SHCreateItemFromParsingName(to, IntPtr.Zero, ref iid, out dir);
            op.SetOperationFlags(flags); op.SetOwnerWindow(owner); op.SetProgressDialog(new Ear(j));
            foreach (var f in from) { SHCreateItemFromParsingName(f, IntPtr.Zero, ref iid, out var i); if (j.Verb == FileVerb.Copy) op.CopyItem(i, dir, null, IntPtr.Zero); else if (j.Verb == FileVerb.Move) op.MoveItem(i, dir, null, IntPtr.Zero); else op.DeleteItem(i, IntPtr.Zero); }
        }
        catch (Exception e) { Debug.WriteLine(e); if (op != null) Marshal.ReleaseComObject(op); return null; }
        try { FileProgress.Add(j); int hr = op.PerformOperations(); op.GetAnyOperationsAborted(out bool any); return hr >= 0 && !any && !j.Stopped; }
        finally { j.Over = true; Marshal.ReleaseComObject(op); }
    }
}

/// <summary>Our window of progress after the one of macOS: one window for everything that goes on, a row for each. It comes only when something takes longer than half a second.</summary>
class FileProgress : Window
{
    const double Wide = 460; static FileProgress shown; static readonly List<FileJob> waiting = new(); internal static FileProgress Shown => shown; internal static int Appeared;
    readonly StackPanel rows = new(); readonly Border tint; readonly TextBlock title; readonly DispatcherTimer beat; IntPtr hwnd; bool dark;

    /// <summary>From any thread.</summary>
    public static void Add(FileJob j)
    {
        var d = Application.Current?.Dispatcher; if (d == null || d.HasShutdownStarted) return;
        d.BeginInvoke(async () =>
        {
            waiting.Add(j); try { await Task.Delay(500); while ((!j.Begun || j.Asking) && !j.Over) await Task.Delay(100); } finally { waiting.Remove(j); } if (j.Over) return;
            try { if (shown == null) { shown = new FileProgress(); shown.Put(j); shown.Show(); Appeared++; shown.Rise(); } else shown.Put(j); } catch (Exception e) { Debug.WriteLine(e); }
        });
    }

    FileProgress()
    {
        Title = "Operacje na plikach"; Width = Wide; SizeToContent = SizeToContent.Height; WindowStartupLocation = WindowStartupLocation.Manual; ResizeMode = ResizeMode.CanMinimize; Background = Brushes.Transparent; ShowActivated = false; FontFamily = AppleFont.Ui; FontSize = 13; UseLayoutRounding = true;
        try { Icon = IconLoader.Shell(Environment.ProcessPath, 64, 0x1 | 0x4); } catch { }
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 32, GlassFrameThickness = new Thickness(-1), ResizeBorderThickness = new Thickness(0), UseAeroCaptionButtons = false, CornerRadius = new CornerRadius(0) });
        var wa = SystemParameters.WorkArea; Left = wa.Left + (wa.Width - Wide) / 2; Top = wa.Top + wa.Height * 0.2;
        SourceInitialized += (_, _) => { hwnd = new WindowInteropHelper(this).Handle; SN.SetWindowLong(hwnd, SN.GWL_STYLE, SN.GetWindowLong(hwnd, SN.GWL_STYLE) & ~0x00080000); HwndSource.FromHwnd(hwnd).AddHook(Hook); HwndSource.FromHwnd(hwnd).CompositionTarget.BackgroundColor = Colors.Transparent; SN.Attr(hwnd, 20, dark ? 1 : 0); SN.Attr(hwnd, 33, 2); SN.Attr(hwnd, 38, 3); };
        dark = SN.SystemDark(); Foreground = B(dark ? 0xD8FFFFFF : 0xD8000000); tint = new Border { Background = B(dark ? 0x8C1E1E22u : 0x8CF4F5F8u) };
        title = new TextBlock { FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var head = new Grid { Height = 32, Children = { title, Lights() } }; var all = new DockPanel { Margin = new Thickness(0, 0, 0, 8) }; DockPanel.SetDock(head, Dock.Top); all.Children.Add(head); all.Children.Add(rows); Content = new Grid { Children = { tint, all } };
        beat = new DispatcherTimer(TimeSpan.FromMilliseconds(200), DispatcherPriority.Normal, (_, _) => Beat(), Dispatcher); Closed += (_, _) => { beat.Stop(); if (shown == this) shown = null; };
    }
    /// <summary>On top of the other windows once, without taking the keyboard; never over a full-screen game.</summary>
    void Rise() { if (SHQueryUserNotificationState(out int s) == 0 && (s is 2 or 3 or 4)) return; foreach (var z in new[] { -1, -2 }) SN.SetWindowPos(hwnd, (IntPtr)z, 0, 0, 0, 0, 0x0013); }
    [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int s);
    static SolidColorBrush B(uint c) { var b = new SolidColorBrush(Color.FromArgb((byte)(c >> 24), (byte)(c >> 16), (byte)(c >> 8), (byte)c)); b.Freeze(); return b; }
    IntPtr Hook(IntPtr h, int m, IntPtr w, IntPtr l, ref bool done) { if (m == 0x86 && w == IntPtr.Zero) { done = true; return SN.DefWindowProc(h, m, (IntPtr)1, l); } return IntPtr.Zero; }

    /// <summary>As in Finder: only the yellow one works; the work is stopped with the button in its own row.</summary>
    UIElement Lights()
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(9, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, Background = Brushes.Transparent }; TextBlock minus = null;
        foreach (var on in new[] { false, true, false })
        {
            var t = new TextBlock { Text = on ? "–" : "", FontSize = 9, FontWeight = FontWeights.Bold, Foreground = B(0x96000000), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -1, 0, 0), Visibility = Visibility.Hidden };
            var b = new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(7), Margin = new Thickness(0, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center, Background = on ? B(dark ? 0xFFFBBF00 : 0xFFFCC623) : B(dark ? 0x30FFFFFFu : 0x24000000u), Child = t }; if (on) { minus = t; b.MouseLeftButtonUp += (_, _) => WindowState = WindowState.Minimized; WindowChrome.SetIsHitTestVisibleInChrome(b, true); } p.Children.Add(b);
        }
        p.MouseEnter += (_, _) => minus.Visibility = Visibility.Visible; p.MouseLeave += (_, _) => minus.Visibility = Visibility.Hidden; return p;
    }

    void Put(FileJob j) { rows.Children.Add(new Row(j, dark) { Margin = new Thickness(18, 6, 14, 10) }); Beat(); }
    void Beat()
    {
        foreach (var r in rows.Children.OfType<Row>().ToList()) if (r.Beat()) rows.Children.Remove(r);
        var left = rows.Children.OfType<Row>().ToList(); if (left.Count == 0) { Close(); return; }
        title.Text = left.Count == 1 ? left[0].Job.Short_ : "Operacje na plikach"; Title = left.Count == 1 && left[0].Job.Part is >= 0 and var p ? $"{title.Text} – {p * 100:0}%" : title.Text;
    }
    internal void Press(int row, bool first) => rows.Children.OfType<Row>().ElementAt(row).Press(first);
    internal FileJob[] Jobs => rows.Children.OfType<Row>().Select(r => r.Job).ToArray(); internal string[] Lines => rows.Children.OfType<Row>().Select(r => r.Said).ToArray();

    sealed class Row : Grid
    {
        public readonly FileJob Job; readonly TextBlock name, line; readonly Border fill, slide, track; readonly TextBlock pauseSign; readonly Border pause, stop; readonly TranslateTransform move = new(); readonly Stopwatch w = Stopwatch.StartNew(); double pace, done0, t0, to = -1; int ended; bool sliding; const double Long = 306;
        internal void Press(bool first) => (first ? pause : stop).RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = MouseLeftButtonUpEvent });
        public string Said => name.Text + " | " + line.Text;
        public Row(FileJob j, bool dark)
        {
            Job = j; ColumnDefinitions.Add(new() { Width = new GridLength(58) }); ColumnDefinitions.Add(new()); ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            Children.Add(Art(j)); name = new TextBlock { Text = j.Title, TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = FontWeights.Medium }; line = new TextBlock { FontSize = 11.5, Opacity = 0.62, TextTrimming = TextTrimming.CharacterEllipsis };
            fill = new Border { CornerRadius = new CornerRadius(4), Background = B(0xFF017DFF), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 }; slide = new Border { CornerRadius = new CornerRadius(3), Background = B(0xFF0A84FF), HorizontalAlignment = HorizontalAlignment.Left, Width = 90, RenderTransform = move, Visibility = Visibility.Collapsed };
            track = new Border { Height = 8, CornerRadius = new CornerRadius(4), Background = B(dark ? 0x2EFFFFFFu : 0x1F000000u), Margin = new Thickness(0, 7, 0, 6), Child = new Grid { Children = { fill, slide } } }; track.SizeChanged += (_, e) => track.Clip = new RectangleGeometry(new Rect(e.NewSize), 3, 3);
            var mid = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { name, track, line } }; SetColumn(mid, 1); Children.Add(mid);
            pause = Round("\uE769", "Wstrzymaj", dark, () => { j.Paused = !j.Paused; Beat(); }, out pauseSign); stop = Round("\uE711", "Anuluj", dark, () => { j.Stopped = true; j.Paused = false; Beat(); }, out _); pause.Visibility = j.CanPause ? Visibility.Visible : Visibility.Collapsed; stop.Visibility = j.CanStop ? Visibility.Visible : Visibility.Collapsed;
            var keys = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), Children = { pause, stop } }; SetColumn(keys, 2); Children.Add(keys);
        }
        static UIElement Art(FileJob j)
        {
            if (j.Verb is FileVerb.Recycle or FileVerb.Delete or FileVerb.Empty) return new LiveImage { Kind = "trash", Width = 46, Height = 46, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
            bool dir = Directory.Exists(j.IconOf); return new LiveImage { Kind = LiveIcon.For(j.IconOf, dir) ?? "folder", Symbol = LiveIcon.Sign(j.IconOf, dir), Width = 46, Height = 46, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        }
        static Border Round(string glyph, string tip, bool dark, Action a, out TextBlock sign)
        {
            sign = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 9, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            Brush calm = B(dark ? 0x2EFFFFFFu : 0x1A000000u), near = B(dark ? 0x52FFFFFFu : 0x33000000u); var b = new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Background = calm, Margin = new Thickness(6, 0, 0, 0), ToolTip = tip, Child = sign };
            b.MouseEnter += (_, _) => b.Background = near; b.MouseLeave += (_, _) => b.Background = calm; b.MouseLeftButtonUp += (_, e) => { e.Handled = true; a(); }; return b;
        }

        /// <summary>Five times a second; true when the row has nothing more to show.</summary>
        public bool Beat()
        {
            double p = Job.Part, t = w.Elapsed.TotalSeconds; if (Job.Over) { if (Job.Stopped) return true; p = 1; }
            bool unknown = p < 0 || Job.Preparing && !Job.Over; if (unknown != sliding) { sliding = unknown; slide.Visibility = unknown ? Visibility.Visible : Visibility.Collapsed; fill.Visibility = unknown ? Visibility.Collapsed : Visibility.Visible; move.BeginAnimation(TranslateTransform.XProperty, unknown ? new DoubleAnimation(-90, Long, TimeSpan.FromSeconds(1.3)) { RepeatBehavior = RepeatBehavior.Forever } : null); }
            if (!unknown && p != to) { to = p; double full = track.ActualWidth > 0 ? track.ActualWidth : Long; fill.BeginAnimation(WidthProperty, new DoubleAnimation(full * p, TimeSpan.FromMilliseconds(Job.Over ? 160 : 240))); }
            bool bytes = Job.Sizes > 0 && Job.Verb is (FileVerb.Copy or FileVerb.Move); double done = bytes ? Interlocked.Read(ref Job.Size) : p; if (Job.Paused || Job.Asking) { t0 = t; done0 = done; } else if (t - t0 >= 0.95) { double now = (done - done0) / (t - t0); pace = pace <= 0 ? now : pace * 0.7 + now * 0.3; t0 = t; done0 = done; }
            string amount = bytes ? $"{FileOps.Size((long)done)} z {FileOps.Size(Job.Sizes)}" : Job.AllItems > 0 ? $"{Math.Min(Interlocked.Read(ref Job.Items), Job.AllItems):N0} z {FileJob.Things(Job.AllItems)}" : Job.Item ?? "";
            line.Text = Job.Over ? "Gotowe" : Job.Stopped ? "Anulowanie…" : Job.Asking ? "Czeka na odpowiedź" : Job.Preparing ? "Przygotowywanie…" : Job.Paused ? "Wstrzymano — " + amount : t > 2.5 && pace > 0 ? amount + " — " + Left(((bytes ? Job.Sizes : 1) - done) / pace) : amount; line.ToolTip = Job.Item;
            pauseSign.Text = Job.Paused ? "\uE768" : "\uE769"; pause.ToolTip = Job.Paused ? "Wznów" : "Wstrzymaj"; fill.Opacity = Job.Paused ? 0.45 : 1; stop.IsEnabled = pause.IsEnabled = !Job.Stopped && !Job.Over; return Job.Over && ++ended > 2;
        }
        internal static string Left(double s) => s < 5 ? "jeszcze chwila" : s < 55 ? $"około {Math.Ceiling(s / 5) * 5:0} sekund" : s < 90 ? "około minuty" : s < 3300 ? Minutes(Math.Round(s / 60)) : s < 5400 ? "około godziny" : $"około {Math.Round(s / 3600):0} godzin";
        static string Minutes(double m) => $"około {m:0} minut";
    }
}
