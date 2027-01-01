using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace NovaDock;

/// <summary>Cards on a grid of equal cells: each takes as many as it wants, in the first place it fits.</summary>
class WidgetGrid : Panel
{
    public static readonly DependencyProperty SpanProperty = DependencyProperty.RegisterAttached("Span", typeof(Size), typeof(WidgetGrid), new PropertyMetadata(new Size(1, 1)));
    const double Min = 158, Gap = 14, RowH = 158; readonly List<Rect> spots = new();
    protected override Size MeasureOverride(Size a)
    {
        double w = double.IsInfinity(a.Width) ? 900 : a.Width; int cols = Math.Max(2, (int)((w + Gap) / (Min + Gap))); double u = (w - Gap * (cols - 1)) / cols; var used = new HashSet<(int, int)>(); spots.Clear(); int rows = 0;
        foreach (UIElement c in InternalChildren)
        {
            var s = (Size)c.GetValue(SpanProperty); int cw = Math.Min(cols, (int)s.Width), ch = (int)s.Height;
            for (int i = 0; ; i++)
            {
                int x = i % cols, y = i / cols; if (x + cw > cols) continue; bool free = true; for (int q = 0; q < cw * ch && free; q++) free = !used.Contains((x + q % cw, y + q / cw)); if (!free) continue;
                for (int q = 0; q < cw * ch; q++) used.Add((x + q % cw, y + q / cw)); rows = Math.Max(rows, y + ch);
                var r = new Rect(x * (u + Gap), y * (RowH + Gap), cw * u + (cw - 1) * Gap, ch * RowH + (ch - 1) * Gap); spots.Add(r); c.Measure(r.Size); break;
            }
        }
        return new Size(w, Math.Max(0, rows * (RowH + Gap) - Gap));
    }
    protected override Size ArrangeOverride(Size s) { for (int i = 0; i < InternalChildren.Count; i++) InternalChildren[i].Arrange(spots[i]); return s; }
}

public partial class FilesWindow
{
    readonly ScrollViewer home = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Visibility = Visibility.Collapsed, Focusable = false }; readonly WidgetGrid widgets = new() { Margin = new Thickness(6, 2, 12, 12) };
    readonly DispatcherTimer pulse = new() { Interval = TimeSpan.FromSeconds(1) }; Action everyPulse; int homeLoad;
    static readonly Brush Accent = Br(0xFF0A84FF), Green = Br(0xFF30D158), Red = Br(0xFFFF453A), Orange = Br(0xFFFF9F0A);
    static Brush Br(uint c) { var b = new SolidColorBrush(Color.FromArgb((byte)(c >> 24), (byte)(c >> 16), (byte)(c >> 8), (byte)c)); b.Freeze(); return b; }

    void InitHome() { home.Content = widgets; pulse.Tick += (_, _) => { if (WindowState != WindowState.Minimized) everyPulse?.Invoke(); }; }
    void ShowHome(bool on) { home.Visibility = on ? Visibility.Visible : Visibility.Collapsed; list.Visibility = on ? Visibility.Hidden : Visibility.Visible; listHead.Visibility = !on && Cfg.FilesList ? Visibility.Visible : Visibility.Collapsed; if (on) pulse.Start(); else { pulse.Stop(); everyPulse = null; } Info(); }

    static TextBlock Tx(string s, double size, double opacity = 1, FontWeight? w = null) => new() { Text = s, FontSize = size, Opacity = opacity, FontWeight = w ?? FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    static TextBlock Gl(string s, double size, Brush b) => new() { Text = s, FontFamily = Glyphs, FontSize = size, Foreground = b, VerticalAlignment = VerticalAlignment.Center };

    Border Card(string head, string glyph, UIElement body, int cw, int ch, Action click = null)
    {
        var dp = new DockPanel(); if (head != null) { var h = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10), Children = { Gl(glyph, 13, Accent), Tx(head, 12.5, 0.75, FontWeights.SemiBold) } }; ((TextBlock)h.Children[1]).Margin = new Thickness(7, 0, 0, 1); DockPanel.SetDock(h, Dock.Top); dp.Children.Add(h); }
        dp.Children.Add(body); var b = Pane(dp, 22); b.Padding = new Thickness(16, 14, 16, 14); b.SetValue(WidgetGrid.SpanProperty, new Size(cw, ch));
        var z = new ScaleTransform(1, 1); var m = new TranslateTransform(); b.RenderTransform = new TransformGroup { Children = { z, m } }; b.RenderTransformOrigin = new Point(0.5, 0.5);
        void To(double k) { foreach (var p in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty }) z.BeginAnimation(p, new DoubleAnimation(k, TimeSpan.FromMilliseconds(260)) { EasingFunction = new BackEase { Amplitude = 0.6, EasingMode = EasingMode.EaseOut } }); }
        if (click != null) { b.Cursor = Cursors.Hand; b.MouseEnter += (_, _) => To(1.02); b.MouseLeave += (_, _) => To(1); b.MouseLeftButtonUp += (_, e) => { if (!e.Handled) click(); }; }
        return b;
    }
    /// <summary>A row inside a card that reacts on its own.</summary>
    Border Row_(UIElement c, Action click, string tip) { var b = new Border { Child = c, CornerRadius = new CornerRadius(9), Padding = new Thickness(6, 4, 6, 4), Margin = new Thickness(-6, 0, -6, 0), Background = Brushes.Transparent, ToolTip = tip, Cursor = Cursors.Hand }; b.MouseEnter += (_, _) => b.SetResourceReference(Border.BackgroundProperty, "Hover"); b.MouseLeave += (_, _) => b.Background = Brushes.Transparent; b.MouseLeftButtonUp += (_, e) => { e.Handled = true; click(); }; return b; }

    void FillHome(bool fresh)
    {
        int id = ++homeLoad; widgets.Children.Clear(); everyPulse = null;
        widgets.Children.Add(Today()); if (WeatherCard(id) is { } wc) widgets.Children.Add(wc);
        foreach (var c in new[] { Bin(), ClockCard(), Places(), Machine(), Photo(id), Recent(id), Drives() }) widgets.Children.Add(c);
        if (fresh) { home.ScrollToTop(); int n = 0; foreach (Border b in widgets.Children) Enter_(b, n++); } everyPulse?.Invoke();
    }
    static void Enter_(Border b, int n)
    {
        var t = (TranslateTransform)((TransformGroup)b.RenderTransform).Children[1]; var at = TimeSpan.FromMilliseconds(28 * n); b.Opacity = 0; t.Y = 26;
        b.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(260)) { BeginTime = at }); t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(520)) { BeginTime = at, EasingFunction = new BackEase { Amplitude = 0.45, EasingMode = EasingMode.EaseOut } });
    }

    Border Today()
    {
        var day = Tx("", 13, 1, FontWeights.SemiBold); day.Foreground = Red; var num = Tx("", 54, 1, FontWeights.Light); num.Margin = new Thickness(-2, -8, 0, -4); var clock = Tx("", 15, 0.8, FontWeights.SemiBold);
        everyPulse += () => { var d = DateTime.Now; day.Text = d.ToString("dddd").ToUpperInvariant(); num.Text = d.Day.ToString(); clock.Text = d.ToString("MMMM, HH:mm"); };
        return Card(null, null, new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { day, num, clock } }, 1, 1, () => Shell_("ms-clock:"));
    }

    internal static (WeatherService.Report r, DateTime at) sky;
    Border WeatherCard(int id)
    {
        var place = ShellApp.WeatherPlace(FilesApp.Dir) ?? default; if (place == default && sky.r == null) return null;
        var im = new Image { Width = 52, Height = 52, HorizontalAlignment = HorizontalAlignment.Left }; var t = Tx("…", 32, 1, FontWeights.Light); var x = Tx("", 12, 0.75); void Put(WeatherService.Report r) { im.Source = WidgetArt.Weather(r.Code, double.NaN, r.IsDay); t.Text = $"{r.Temp:0}°"; var d = r.Days.FirstOrDefault(); x.Text = WidgetArt.WeatherText(r.Code) + (d == null ? "" : $"\n{d.Max:0}° / {d.Min:0}°"); }
        x.TextWrapping = TextWrapping.Wrap; if (sky.r != null) Put(sky.r);
        async void Get() { try { var r = await WeatherService.Get(place.Item1, place.Item2); sky = (r, DateTime.Now); if (id == homeLoad) Put(r); } catch { if (sky.r == null) x.Text = "brak połączenia"; } }
        if (place != default && (sky.r == null || DateTime.Now - sky.at > TimeSpan.FromMinutes(15))) Get(); t.Margin = new Thickness(10, 0, 0, 0);
        return Card(null, null, new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8), Children = { im, t } }, x } }, 1, 1);
    }

    Border Places()
    {
        var g = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1 }; string F(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
        foreach (var (n, p) in new[] { ("Pulpit", F(Environment.SpecialFolder.DesktopDirectory)), ("Pobrane", SN.Downloads), ("Dokumenty", F(Environment.SpecialFolder.MyDocuments)), ("Obrazy", F(Environment.SpecialFolder.MyPictures)) })
        {
            if (string.IsNullOrEmpty(p) || !Directory.Exists(p)) continue; var t = Tx(n, 12); t.HorizontalAlignment = HorizontalAlignment.Center; t.Margin = new Thickness(0, 2, 0, 0); var pic = new LiveImage { Kind = "folder", Symbol = MacFolder.Symbol(p), Width = 66, Height = 66 };
            var r = Row_(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { pic, t } }, () => Go(p), p); r.MouseEnter += (_, _) => pic.Play(true); r.MouseLeave += (_, _) => pic.Play(false); r.Margin = new Thickness(0); g.Children.Add(r);
        }
        return Card("Ulubione", "\uE734", g, 2, 1);
    }

    Border Drives()
    {
        var p = new StackPanel();
        foreach (var d in DriveInfo.GetDrives()) try
            {
                if (!d.IsReady) continue; double u = 1 - d.AvailableFreeSpace / (double)d.TotalSize; var n = Tx(DriveName(d), 12.5, 1, FontWeights.SemiBold); var f = Tx("wolne " + FileOps.Size(d.AvailableFreeSpace), 11.5, 0.6); DockPanel.SetDock(f, Dock.Right); var top = new DockPanel { Children = { f, n } };
                var bar = new Grid { Height = 5, Margin = new Thickness(0, 5, 0, 1) }; bar.ColumnDefinitions.Add(new() { Width = new GridLength(Math.Max(0.02, u), GridUnitType.Star) }); bar.ColumnDefinitions.Add(new() { Width = new GridLength(Math.Max(0.001, 1 - u), GridUnitType.Star) });
                var back_ = new Border { CornerRadius = new CornerRadius(2.5) }; back_.SetResourceReference(Border.BackgroundProperty, "Hover"); Grid.SetColumnSpan(back_, 2); bar.Children.Add(back_); bar.Children.Add(new Border { CornerRadius = new CornerRadius(2.5), Background = u > 0.9 ? Red : u > 0.8 ? Orange : Accent }); var path = d.RootDirectory.FullName;
                p.Children.Add(Row_(new StackPanel { Children = { top, bar } }, () => Go(path), $"Zajęte {u * 100:0}% z {FileOps.Size(d.TotalSize)}"));
            }
            catch { }
        return Card("Dyski", "\uEDA2", new ScrollViewer { Content = p, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 6, 0) }, 3, 2);
    }

    Border ClockCard()
    {
        var im = new Image { Stretch = Stretch.Uniform, Margin = new Thickness(-4) }; everyPulse += () => im.Source = WidgetArt.Clock(DateTime.Now); return Card(null, null, im, 1, 1, () => Shell_("ms-clock:"));
    }

    Border Recent(int id)
    {
        var p = new StackPanel(); var none = Tx("Szukam…", 12.5, 0.6); p.Children.Add(none);
        _ = Sta(() =>
        {
            var r = new List<string>(); dynamic sh = StaWorker.Wsh;
            foreach (var l in new DirectoryInfo(Environment.GetFolderPath(Environment.SpecialFolder.Recent)).EnumerateFiles("*.lnk").OrderByDescending(f => f.LastWriteTime).Take(60))
            { try { string t = sh.CreateShortcut(l.FullName).TargetPath; if (t.Length > 3 && !t.StartsWith(@"\\") && File.Exists(t) && !r.Contains(t, StringComparer.OrdinalIgnoreCase)) r.Add(t); } catch { } if (r.Count == 6) break; }
            return r;
        }).ContinueWith(t => Dispatcher.BeginInvoke(() =>
        {
            if (id != homeLoad) return; p.Children.Clear(); var r = t.IsCompletedSuccessfully ? t.Result : new(); if (r.Count == 0) { none.Text = "Brak ostatnio otwieranych plików"; p.Children.Add(none); return; }
            foreach (var f in r)
            {
                var im = new Image(); var li = new LiveImage { Symbol = LiveIcon.Sign(f, false) }; var pic = new Grid { Width = 30, Height = 30, Children = { im, li } }; var kind = Cfg.FilesMacFolders ? LiveIcon.For(f, false) : null;
                if (kind != null && !LiveIcon.MayHaveThumb(kind)) li.Kind = kind; else Thumbs.Request(f, 96, (s, th) => Dispatcher.BeginInvoke(() => { if (!th && kind != null) li.Kind = kind; else im.Source = s; })); var tx = new StackPanel { Margin = new Thickness(10, 0, 0, 0), Children = { Tx(Path.GetFileName(f), 12.5), Tx(Path.GetFileName(Path.GetDirectoryName(f)) is { Length: > 0 } q ? q : f[..3], 11, 0.55) } };
                DockPanel.SetDock(pic, Dock.Left); var row = Row_(new DockPanel { Children = { pic, tx } }, () => OpenPath(f), f); row.MouseEnter += (_, _) => li.Play(true); row.MouseLeave += (_, _) => li.Play(false); row.MouseRightButtonUp += (_, e) => { e.Handled = true; focusOn = f; Go(Path.GetDirectoryName(f)); }; row.ToolTip = f + "\nPrawy przycisk: pokaż w folderze"; p.Children.Add(row);
            }
        }));
        return Card("Ostatnie pliki", "\uE823", new ScrollViewer { Content = p, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 6, 0) }, 2, 2);
    }
    static Task<T> Sta<T>(Func<T> f) { var t = new TaskCompletionSource<T>(); StaWorker.Do(() => { try { t.SetResult(f()); } catch (Exception e) { t.SetException(e); } }); return t.Task; }

    Border Photo(int id)
    {
        var pic = new Border { CornerRadius = new CornerRadius(21) }; var cap = Tx("", 12.5, 1, FontWeights.SemiBold); cap.Foreground = Brushes.White; var foot = new Border { VerticalAlignment = VerticalAlignment.Bottom, CornerRadius = new CornerRadius(0, 0, 21, 21), Padding = new Thickness(16, 24, 16, 12), Background = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(170, 0, 0, 0), 90), Child = cap, Visibility = Visibility.Collapsed };
        string path = null; var c = Card(null, null, new Grid { Children = { pic, foot } }, 2, 2, () => { if (path != null) OpenPath(path); }); c.Padding = new Thickness(0); var none = Tx("Brak zdjęć w folderze Obrazy", 12.5, 0.6); none.HorizontalAlignment = HorizontalAlignment.Center;
        Task.Run(() =>
        {
            var o = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 2, IgnoreInaccessible = true };
            var f = new DirectoryInfo(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)).EnumerateFiles("*", o).Take(20000).Where(x => x.Extension.ToLowerInvariant() is ".jpg" or ".jpeg" or ".png" or ".webp" && x.Length > 40000).MaxBy(x => x.LastWriteTime); if (f == null) return (null, null);
            var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.DecodePixelWidth = 900; b.UriSource = new Uri(f.FullName); b.EndInit(); b.Freeze(); return (f.FullName, b);
        }).ContinueWith(t => Dispatcher.BeginInvoke(() =>
        {
            if (id != homeLoad) return; var (p, b) = t.IsCompletedSuccessfully ? t.Result : (null, null); if (p == null) { ((Grid)pic.Parent).Children.Add(none); return; }
            path = p; pic.Background = new ImageBrush(b) { Stretch = Stretch.UniformToFill }; cap.Text = "Najnowsze zdjęcie · " + File.GetLastWriteTime(p).ToString("d MMMM"); foot.Visibility = Visibility.Visible; c.ToolTip = p; pic.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(350)));
        }));
        return c;
    }

    Border Machine()
    {
        var a = new Ring { Width = 52, Height = 52, Thick = 5, Stroke = Green, Ink = Foreground }; var b = new Ring { Width = 52, Height = 52, Thick = 5, Stroke = Accent, Ink = Foreground }; var ta = Tx("CPU", 11.5, 0.65); var tb = Tx("RAM", 11.5, 0.65); foreach (var t in new[] { ta, tb }) { t.HorizontalAlignment = HorizontalAlignment.Center; t.Margin = new Thickness(0, 6, 0, 0); }
        everyPulse += () => { double c = SysStats.Cpu(), r = SysStats.Ram().pct; a.Value = c / 100; a.Caption = $"{c:0}%"; b.Value = r / 100; b.Caption = $"{r:0}%"; a.InvalidateVisual(); b.InvalidateVisual(); };
        return Card("Komputer", "\uE950", new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(-6, 0, -6, 0), Children = { new StackPanel { Children = { a, ta } }, new StackPanel { Children = { b, tb } } } }, 1, 1, () => Shell_("taskmgr.exe"));
    }

    Border Bin()
    {
        var (n, size) = SysStats.RecycleBin(); var im = new LiveImage { Kind = "trash", Symbol = n > 0 ? "full" : null, Width = 54, Height = 54, HorizontalAlignment = HorizontalAlignment.Left };
        var card = Card("Kosz", "\uE74D", new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { im, Tx(n <= 0 ? "Pusty" : $"{Count((int)n)}, {FileOps.Size(size)}", 12, 0.7) } }, 1, 1, () => Go("bin:")); card.MouseEnter += (_, _) => im.Play(true); card.MouseLeave += (_, _) => im.Play(false); return card;
    }
    static void Shell_(string s) { try { Process.Start(new ProcessStartInfo(s) { UseShellExecute = true }); } catch { } }

    // ---------- details on the right ----------
    readonly StackPanel infoBody = new() { Margin = new Thickness(18, 18, 18, 14) }; int infoId;
    void ToggleInfo() { Cfg.FilesInfo = !Cfg.FilesInfo; Save(); Info(); }
    void Info()
    {
        if (tab == null) return; bool on = Cfg.FilesInfo && Cur != "home:" && !InBin && ActualWidth >= 880; Mark(infoBtn, on); infoPanel.Visibility = on ? Visibility.Visible : Visibility.Collapsed; if (!on) return;
        var x = list.SelectedItem as FileEntry; string path = x?.Path ?? (Cur == "pc:" ? null : Cur); int id = ++infoId; infoBody.Children.Clear(); int many = list.SelectedItems.Count;
        var pic = new Border { Height = 180, Margin = new Thickness(0, 0, 0, 14) }; var im = new Image { MaxHeight = 180, MaxWidth = 226, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly }; pic.Child = im; infoBody.Children.Add(pic); bool dir = x?.IsDir ?? true;
        if (path == null) { im.Source = IconLoader.Shell(FileOps.ThisPC, 256); im.MaxHeight = 120; } else if (Cfg.FilesMacFolders && x?.OwnIcon != true && LiveIcon.For(path, dir) is { } lk && !LiveIcon.MayHaveThumb(lk)) { var li = new LiveImage { Kind = lk, Symbol = LiveIcon.Sign(path, dir), Width = 140, Height = 140 }; pic.Child = li; pic.Background = Brushes.Transparent; pic.MouseEnter += (_, _) => li.Play(true); pic.MouseLeave += (_, _) => li.Play(false); } else Thumbs.Request(path, 512, (s, _) => Dispatcher.BeginInvoke(() => { if (id == infoId) im.Source = s; }));
        var n = Tx(many > 1 ? "Zaznaczono: " + Count(many) : x?.Name ?? tab.Title, 15, 1, FontWeights.Bold); n.TextWrapping = TextWrapping.Wrap; n.MaxHeight = 62; infoBody.Children.Add(n);
        var k = Tx(many > 1 ? FileOps.Size(list.SelectedItems.Cast<FileEntry>().Sum(e => e.IsDir ? 0 : e.Size)) : x == null ? Count(entries.Count) : x.IsDrive ? "Dysk" : x.Kind + (x.IsDir ? "" : " · " + FileOps.Size(x.Size)), 12.5, 0.6); k.Margin = new Thickness(0, 3, 0, 14); infoBody.Children.Add(k);
        if (path == null || many > 1) return;
        void R(string a, string v) { if (string.IsNullOrEmpty(v)) return; var line = new Border { Height = 1, Margin = new Thickness(0, 0, 0, 8) }; line.SetResourceReference(Border.BackgroundProperty, "Edge"); infoBody.Children.Add(line); var l = Tx(a, 12, 0.55); DockPanel.SetDock(l, Dock.Left); var t = Tx(v, 12); t.HorizontalAlignment = HorizontalAlignment.Right; t.Margin = new Thickness(12, 0, 0, 0); t.ToolTip = v; infoBody.Children.Add(new DockPanel { Margin = new Thickness(0, 0, 0, 8), Children = { l, t } }); }
        if (x?.IsDrive == true) try { var d = new DriveInfo(path); R("Wolne", FileOps.Size(d.AvailableFreeSpace)); R("Pojemność", FileOps.Size(d.TotalSize)); R("System plików", d.DriveFormat); } catch { }
        else
        {
            try { R("Utworzono", File.GetCreationTime(path).ToString("d MMM yyyy, HH:mm")); R("Zmieniono", File.GetLastWriteTime(path).ToString("d MMM yyyy, HH:mm")); } catch { }
            if (!dir && FileOps.Kind(path, false) == "Obrazy") Task.Run(() => { try { using var f = File.OpenRead(path); var d = BitmapDecoder.Create(f, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0]; return $"{d.PixelWidth} × {d.PixelHeight}"; } catch { return null; } }).ContinueWith(t => Dispatcher.BeginInvoke(() => { if (id == infoId && t.Result != null) { int at = infoBody.Children.Count; R("Wymiary", t.Result); var b2 = infoBody.Children.Cast<UIElement>().Skip(at).ToList(); var btn = infoBody.Children.OfType<WrapPanel>().FirstOrDefault(); if (btn != null) { infoBody.Children.Remove(btn); infoBody.Children.Add(btn); } } }));
            R("Miejsce", Path.GetDirectoryName(path.TrimEnd('\\')) ?? path);
        }
        var bs = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) }; void B(string t, Action a) { var c = Capsule(new TextBlock { Text = t, FontSize = 12.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(13, 0, 13, 1), VerticalAlignment = VerticalAlignment.Center }); c.Height = 30; c.CornerRadius = new CornerRadius(15); c.Cursor = Cursors.Hand; c.Margin = new Thickness(0, 0, 6, 6); c.MouseLeftButtonUp += (_, e) => { e.Handled = true; a(); }; bs.Children.Add(c); }
        if (x != null) { B("Otwórz", () => OpenEntry(x)); B("Podgląd", () => Peek(true)); } B("Kopiuj ścieżkę", () => { try { Clipboard.SetText(path); } catch { } }); infoBody.Children.Add(bs);
    }

    void SortMenu()
    {
        var cm = new ContextMenu(); DockWindow.StyleMenu(cm, MenuCfg()); foreach (var (t, k) in new[] { ("Nazwa", "name"), ("Data zmiany", "date"), ("Rodzaj", "kind"), ("Rozmiar", "size") }) { var m = new MenuItem { Header = t + (sort == k ? desc ? "  ↓" : "  ↑" : ""), IsChecked = sort == k }; m.Click += (_, _) => SortBy(k); cm.Items.Add(m); }
        cm.PlacementTarget = this; cm.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint; cm.IsOpen = true;
    }
    DockConfig MenuCfg() => ConfigStore.TryRead(Path.Combine(FilesApp.Dir, "settings.json"), out var dc) ? dc : DockConfig.LiquidGlass(dark);
}
