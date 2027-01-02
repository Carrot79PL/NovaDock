using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using WF = System.Windows.Forms;

namespace NovaDock;

/// <summary>
/// Alt+Tab as on a Mac: a pane of glass in the middle of the screen with one large icon for every window, the last used first. It never takes the keyboard: the keys come from WinKey, and the window that is chosen comes forward when Alt is let go.
/// </summary>
sealed class SwitchPanel : GlassWindow
{
    static SwitchPanel one; readonly Row row = new(); readonly DispatcherTimer late; static List<OpenApps.Win_> list = new(); static int at; static bool on; static Action<IntPtr> go; internal static IReadOnlyList<OpenApps.Win_> Items => list; internal static int At => at; internal static SwitchPanel Shown => one;
    protected override bool Moves => false;

    SwitchPanel()
    {
        Title = "NovaDock – przełącznik"; ShowInTaskbar = false; ShowActivated = false; Topmost = true; ResizeMode = ResizeMode.NoResize; WindowStartupLocation = WindowStartupLocation.Manual; Left = -20000; Top = 0; Width = 400; Height = 200; var root = new Grid(); Frame(root, 0); root.Children.Add(tint); root.Children.Add(row); Content = root; Colors_();
        SourceInitialized += (_, _) => SN.SetWindowLong(hwnd, SN.GWL_EXSTYLE, SN.GetWindowLong(hwnd, SN.GWL_EXSTYLE) | SN.WS_EX_TOOLWINDOW | SN.WS_EX_NOACTIVATE); SN_Mark();
        late = new DispatcherTimer(DispatcherPriority.Send) { Interval = TimeSpan.FromMilliseconds(90) }; late.Tick += (_, _) => { late.Stop(); if (on) Open(); };
        row.Over += i => { if (on && i != at) { at = i; row.Set(list, at); } }; row.Hit += i => { at = i; End(true); };
    }
    void SN_Mark() => SourceInitialized += (_, _) => SN.MarkOurs(hwnd);

    /// <summary>The next window (or the one before); the first press opens the panel. how: what brings a window forward.</summary>
    public static void Step(bool back, Action<IntPtr> how)
    {
        go = how; if (!on) { list = OpenApps.All(); if (list.Count == 0) { WinKey.Switching = false; return; } on = true; bool first = SN.GetForegroundWindow() == list[0].Handle; at = back ? list.Count - 1 : first && list.Count > 1 ? 1 : 0; if (!WinKey.Switching) { on = false; if (at < list.Count) go(list[at].Handle); return; } one ??= new SwitchPanel(); one.late.Stop(); one.late.Start(); return; } // Alt is up again already; a quick press changes the window without showing anything
        at = (at + (back ? list.Count - 1 : 1)) % list.Count; if (one.IsVisible && one.Left > -10000) one.row.Set(list, at);
    }
    public static void End(bool change)
    {
        if (!on) return; on = false; WinKey.Switching = false; one.late.Stop(); one.Away(); if (change && at < list.Count && SN.IsWindow(list[at].Handle)) go?.Invoke(list[at].Handle);
    }
    public static void Drop() { on = false; var w = one; one = null; if (w != null) { w.late.Stop(); w.Close(); } }
    void Away() { if (IsVisible) { Hide(); Left = -20000; } }
    void Open()
    {
        var s = WF.Screen.FromPoint(WF.Cursor.Position).WorkingArea; double k = SN.Dpi, w = s.Width / k, h = s.Height / k; var z = row.Fit(list.Count, w * 0.86, h * 0.8); row.Set(list, at); Width = z.Width; Height = z.Height; Left = s.X / k + (w - z.Width) / 2; Top = s.Y / k + (h - z.Height) / 2; Show(); SN.SetWindowPos(hwnd, (IntPtr)(-1), 0, 0, 0, 0, 0x0013); Under();
    }

    /// <summary>The icons with the names below them, in as many rows as are needed.</summary>
    internal sealed class Row : FrameworkElement
    {
        double icon = 88, cell = 124, tall = 142; int cols = 1; List<OpenApps.Win_> l = new(); int on; Point still = new(double.NaN, 0); public event Action<int> Over, Hit; static readonly Dictionary<string, ImageSource> pics = new(StringComparer.OrdinalIgnoreCase);
        public Size Fit(int n, double w, double h)
        {
            foreach (var i in new[] { 88.0, 72, 56, 44, 34 }) { icon = i; cell = i + 36; tall = i + 54; cols = Math.Max(1, Math.Min(n, (int)((w - 28) / cell))); if (Math.Ceiling(n / (double)cols) * tall + 28 <= h) break; } still = new(double.NaN, 0); return new(Math.Max(cols * cell + 28, 180), Math.Ceiling(n / (double)cols) * tall + 28);
        }
        public void Set(List<OpenApps.Win_> w, int at) { l = w; on = at; InvalidateVisual(); }
        Rect Cell(int i) { int left = Math.Min(cols, l.Count - i / cols * cols); return new((ActualWidth - left * cell) / 2 + i % cols * cell, 14 + i / cols * tall, cell, tall); } // a last row that is not full stands in the middle
        protected override void OnRender(DrawingContext d)
        {
            d.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight)); double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip; var ink = (Brush)TryFindResource("Ink") ?? Brushes.White;
            for (int i = 0; i < l.Count; i++)
            {
                var c = Cell(i); if (i == on) d.DrawRoundedRectangle((Brush)TryFindResource("On"), new Pen((Brush)TryFindResource("Edge"), 0.8), new Rect(c.X + 4, c.Y + 2, c.Width - 8, c.Height - 6), 18, 18);
                var box = new Rect(c.X + (cell - icon) / 2, c.Y + 12, icon, icon); if (l[i].Key == OpenApps.Files) LiveIcon.Draw(d, "folder", box, 0, null, () => Dispatcher.BeginInvoke(InvalidateVisual)); else if (Picture(l[i]) is { } p) d.DrawImage(p, box); var t = new FormattedText(Short(l[i]), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(AppleFont.Ui, FontStyles.Normal, i == on ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal), 12, ink, dpi) { MaxTextWidth = cell - 20, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center };
                if (i != on) d.PushOpacity(0.62); d.DrawText(t, new Point(c.X + 10, c.Y + icon + 20)); if (i != on) d.Pop();
            }
        }
        static string Short(OpenApps.Win_ w) => w.Key == OpenApps.Files && w.Title.LastIndexOf(" – Nova Files", StringComparison.Ordinal) is > 0 and var i ? w.Title[..i] : w.Title;
        ImageSource Picture(OpenApps.Win_ w)
        {
            if (w.Key == OpenApps.Monitor) return Art.Get("activity", 256, () => Dispatcher.BeginInvoke(InvalidateVisual)); if (pics.TryGetValue(w.Key, out var i)) return i;
            try { i = IconLoader.Load(new DockItem { Path = w.Key.StartsWith("app:") ? @"shell:AppsFolder\" + w.Key[4..] : w.Path }); } catch { } return pics[w.Key] = i;
        }
        int At_(Point p) { for (int i = 0; i < l.Count; i++) if (Cell(i).Contains(p)) return i; return -1; }
        protected override void OnMouseMove(MouseEventArgs e) { var p = e.GetPosition(this); if (double.IsNaN(still.X)) { still = p; return; } if ((p - still).Length < 4) return; int i = At_(p); if (i >= 0) Over?.Invoke(i); } // a pointer that happens to lie there chooses nothing
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { int i = At_(e.GetPosition(this)); if (i >= 0) Hit?.Invoke(i); }
    }
}
