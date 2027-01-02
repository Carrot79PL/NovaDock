using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace NovaDock;

static partial class ShellTest
{
    /// <summary>Does the desktop follow files that appear, vanish and change, and does its drawing stay calm? Uses a folder of its own.</summary>
    static async Task Refresh(string cfg)
    {
        var desk = Path.Combine(cfg, "desk"); if (Directory.Exists(desk)) Directory.Delete(desk, true); Directory.CreateDirectory(desk); Directory.CreateDirectory(desk + "-public"); DesktopWindow.TestDesk = desk; var me = Process.GetCurrentProcess();
        for (int i = 0; i < 14; i++) File.WriteAllText(Path.Combine(desk, $"plik {i}.{new[] { "txt", "pdf", "zip", "docx", "mp3", "exe", "xyz" }[i % 7]}"), "x"); for (int i = 0; i < 6; i++) Directory.CreateDirectory(Path.Combine(desk, "folder " + i));
        var app = ShellApp.ForTest(cfg, c => { c.DeskStacks = false; c.DeskWave = true; c.DeskEntrance = true; c.DeskIcon = 84; }); var d = new DesktopWindow(app); d.Show(); for (int i = 0; i < 100 && d.Count == 0; i++) await Task.Delay(20); await Task.Delay(2500);
        async Task Look(string what, int want) { me.Refresh(); int h0 = me.HandleCount; var c0 = me.TotalProcessorTime; await Task.Delay(1500); me.Refresh(); int f0 = d.FrameCount; await Task.Delay(300); Log($"{(d.Items.Count(i => !i.IsVirtual) == want ? "PASS" : "FAIL")} {what}: {d.Items.Count(i => !i.IsVirtual)} of {want} icons, handles {h0} -> {me.HandleCount}, cpu {(me.TotalProcessorTime - c0).TotalMilliseconds:0} ms, frames after {d.FrameCount - f0}, drawing: {d.Trouble() ?? "fine"}"); if (d.Items.Count(i => !i.IsVirtual) != want) failed = true; }
        await Look("start", 20); File.Delete(Path.Combine(desk, "plik 3.docx")); await Look("deleted", 19); _ = FileOps.Recycle(IntPtr.Zero, new[] { Path.Combine(desk, "plik 2.zip") }); await Look("to the bin", 18);
        File.WriteAllText(Path.Combine(desk, "nowy.txt"), "x"); await Look("made", 19); Directory.Move(Path.Combine(desk, "folder 1"), Path.Combine(cfg, "away")); await Look("folder moved out", 18); Directory.Move(Path.Combine(cfg, "away"), Path.Combine(desk, "folder 1")); await Look("moved in", 19);
        { me.Refresh(); var c0 = me.TotalProcessorTime; var t0 = clock.ElapsedMilliseconds; int f0 = d.FrameCount; for (int i = 0; i < 260; i++) { d.FakeMouse(new Point(400 + 350 * Math.Sin(i * 0.06), 400 + 300 * Math.Cos(i * 0.045))); await Task.Delay(8); } me.Refresh(); double s = (clock.ElapsedMilliseconds - t0) / 1000.0; Log($"wave: {(d.FrameCount - f0) / s:0} frames/s, {(me.TotalProcessorTime - c0).TotalSeconds / s * 100:0} % of one core, render tier {RenderCapability.Tier >> 16}, mode {RenderOptions.ProcessRenderMode}, card libraries loaded: {me.Modules.Cast<ProcessModule>().Count(m => m.ModuleName is "d3d9.dll" or "nvd3dumx.dll")}"); }
        for (int i = 0; i < 40; i++) { d.FakeMouse(new Point(60 + i * 20, 80 + i * 14)); await Task.Delay(30); } d.FakeMouse(null); await Look("after the wave", 19);
        for (int i = 0; i < 6; i++) { File.WriteAllText(Path.Combine(desk, $"r{i}.pdf"), ""); await Task.Delay(90); } for (int i = 0; i < 6; i++) { File.Delete(Path.Combine(desk, $"r{i}.pdf")); await Task.Delay(60); } await Look("a burst", 19);
        var fo = Path.Combine(desk, "folder 2"); foreach (var k in new[] { "blue", "green", "green", null, "red", null }) { var err = FolderColor.Set(fo, k); await Task.Delay(700); var it = d.Items.First(x => x.Path == fo); var want = k == null ? "folder" : "folder:" + k; Log($"{(err == null && FolderColor.Get(fo) == k && it.Live == want ? "PASS" : "FAIL")} colour {k ?? "plain"}: {err ?? "saved"}, icon on the desktop {it.Live}"); }
        d.Close(); DesktopWindow.TestDesk = null;
    }
    /// <summary>The bar with icons of a few programs of Windows, on the wallpaper, next to what those icons looked like in colour.</summary>
    static async Task Bar(string cfg)
    {
        var app = ShellApp.ForTest(cfg, c => { c.MenuBar = true; c.Desktop = true; }); var b = new MenuBar(app); b.Show(); var ic = new[] { "explorer.exe", @"System32\mmc.exe", @"System32\taskmgr.exe", @"System32\SnippingTool.exe", @"System32\cmd.exe", @"System32\mspaint.exe", @"regedit.exe", @"System32\charmap.exe" }.Select(x => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), x)).Where(File.Exists).Concat(new[] { @"C:\Program Files\Google\Chrome\Application\chrome.exe", @"C:\Program Files (x86)\Steam\steam.exe", @"C:\Program Files\Avast Software\Avast\AvastUI.exe", @"C:\Program Files\LGHUB\lghub.exe" }.Where(File.Exists)).Select(x => IconLoader.Shell(x, 32)).Where(x => x != null).ToList();
        b.TestName("Google Chrome"); b.TestTray(ic); await Task.Delay(1800); var el = (FrameworkElement)b.Content; var s = Snap(el, 1.5); double w = el.ActualWidth;
        Save("bar-left.png", 900, 30, 1.5, dc => { if (wall != null) dc.DrawImage(wall, new Rect(0, 0, w, w * 9 / 16)); dc.DrawImage(s, new Rect(0, 0, w, 30)); }); Save("bar-right.png", 900, 74, 1.5, dc => { dc.PushTransform(new TranslateTransform(900 - w, 0)); if (wall != null) dc.DrawImage(wall, new Rect(0, 0, w, w * 9 / 16)); dc.DrawImage(s, new Rect(0, 0, w, 30)); dc.Pop(); for (int i = 0; i < ic.Count; i++) dc.DrawImage(ic[i], new Rect(20 + i * 34, 42, 24, 24)); });
        Want(w > 1000 && Math.Abs(el.ActualHeight - MenuBar.H) < 0.1, $"bar {w:0} x {el.ActualHeight}"); b.Close();
        var st = Stopwatch.StartNew(); var all = OpenApps.All(); Log($"open programs: {all.Count} windows of {all.Select(x => x.Key).Distinct().Count()} programs in {st.ElapsedMilliseconds} ms; names found for {all.Count(x => OpenApps.NameOf(x.Path) != "")}");
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr dc, int f);
    /// <summary>A film made here plays as the wallpaper: two pictures of its window must differ. And what does it cost.</summary>
    static async Task FilmTest(string cfg)
    {
        var f = Path.Combine(cfg, "film.mp4");
        if (!File.Exists(f))
        {
            var comp = new global::Windows.Media.Editing.MediaComposition(); for (int i = 0; i < 4; i++) { var v = new DrawingVisual(); using (var dc = v.RenderOpen()) { dc.DrawRectangle(new SolidColorBrush(new[] { Colors.Crimson, Colors.SeaGreen, Colors.RoyalBlue, Colors.Goldenrod }[i]), null, new Rect(0, 0, 1920, 1080)); dc.DrawEllipse(Brushes.White, null, new Point(300 + i * 400, 540), 150, 150); } var r = new System.Windows.Media.Imaging.RenderTargetBitmap(1920, 1080, 96, 96, PixelFormats.Pbgra32); r.Render(v); var e = new System.Windows.Media.Imaging.PngBitmapEncoder(); e.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(r)); var p = Path.Combine(cfg, $"k{i}.png"); using (var s = File.Create(p)) e.Save(s); comp.Clips.Add(await global::Windows.Media.Editing.MediaClip.CreateFromImageFileAsync(await global::Windows.Storage.StorageFile.GetFileFromPathAsync(p), TimeSpan.FromSeconds(1))); }
            var folder = await global::Windows.Storage.StorageFolder.GetFolderFromPathAsync(cfg); await comp.RenderToFileAsync(await folder.CreateFileAsync("film.mp4", global::Windows.Storage.CreationCollisionOption.ReplaceExisting)); Log($"film made, {new FileInfo(f).Length / 1024} KB");
        }
        string err = null; var me = Process.GetCurrentProcess(); var w = new VideoWall(f, new System.Drawing.Rectangle(-20000, 0, 1920, 1080)); w.Failed += m => err = m; for (int i = 0; i < 50 && !w.Playing && err == null; i++) await Task.Delay(100); await Task.Delay(700);
        System.Drawing.Color Dot() { using var b = new System.Drawing.Bitmap(1920, 1080); using (var g = System.Drawing.Graphics.FromImage(b)) { var dc = g.GetHdc(); PrintWindow(w.Handle, dc, 2); g.ReleaseHdc(dc); } return b.GetPixel(100, 100); }
        var seen = new List<System.Drawing.Color>(); me.Refresh(); var c0 = me.TotalProcessorTime; var t0 = clock.ElapsedMilliseconds; for (int i = 0; i < 6; i++) { seen.Add(Dot()); await Task.Delay(1000); } me.Refresh(); double k = (me.TotalProcessorTime - c0).TotalMilliseconds / (clock.ElapsedMilliseconds - t0) * 100;
        Want(w.Playing && err == null, $"film plays {w.Playing}, error {err ?? "none"}"); Log($"colours each second: {string.Join(" ", seen.Select(c => $"{c.R:X2}{c.G:X2}{c.B:X2}"))}; cpu {k:0.0} % of one core"); w.Dispose(); await Task.Delay(300); Log("closed");
        var bad = Path.Combine(cfg, "zly.mp4"); File.WriteAllText(bad, "to nie film"); string e2 = null; var w2 = new VideoWall(bad, new System.Drawing.Rectangle(-20000, 0, 640, 360)); w2.Failed += m => e2 = m; for (int i = 0; i < 40 && e2 == null; i++) await Task.Delay(100); Want(e2 != null, "a broken film is reported: " + e2); w2.Dispose();
    }

    /// <summary>Our typeface, and the copies that would stand in for Segoe UI, opened from their files only.</summary>
    static async Task FontTest(string cfg)
    {
        var d = Directory.CreateDirectory(Path.Combine(cfg, "fonts")).FullName; await Task.Yield(); var made = new[] { ("Regular", "Segoe UI", "Regular", (string)null), ("Bold", "Segoe UI", "Bold", null), ("Italic", "Segoe UI", "Italic", null), ("BoldItalic", "Segoe UI", "Bold Italic", null), ("SemiBold", "Segoe UI Semibold", "Regular", "Semibold"), ("Light", "Segoe UI Light", "Regular", "Light") };
        foreach (var (s, f, u, t) in made) File.WriteAllBytes(Path.Combine(d, s + ".ttf"), SystemFont.Renamed(File.ReadAllBytes(Path.Combine(AppleFont.Dir, $"Inter-{s}.ttf")), f, u, t));
        using (var c = new System.Drawing.Text.PrivateFontCollection()) { foreach (var (s, _, _, _) in made) c.AddFontFile(Path.Combine(d, s + ".ttf")); Want(c.Families.Select(x => x.Name).OrderBy(x => x).SequenceEqual(new[] { "Segoe UI", "Segoe UI Light", "Segoe UI Semibold" }), "GDI sees: " + string.Join(", ", c.Families.Select(x => x.Name))); }
        var fam = new FontFamily(new Uri(d + "\\"), "./#Segoe UI"); var faces = System.Windows.Media.Fonts.GetTypefaces(new Uri(d + "\\")).Where(x => x.TryGetGlyphTypeface(out var g) && g.StyleSimulations == StyleSimulations.None).Select(x => $"{x.FontFamily.FamilyNames.Values.First()} {x.Weight} {x.Style}").ToList(); Want(faces.Count(x => x.StartsWith("Segoe UI ")) >= 6, "WPF sees: " + string.Join("; ", faces));
        Save("font.png", 900, 250, 1.5, dc => { dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(30, 30, 34)), null, new Rect(0, 0, 900, 250)); double y = 10; foreach (var (f, n) in new[] { (new FontFamily("Segoe UI"), "Segoe UI"), (AppleFont.Ui, "Inter (NovaDock)"), (fam, "podmiana") }) { double x = 14; foreach (var q in new[] { FontWeights.Light, FontWeights.Normal, FontWeights.SemiBold, FontWeights.Bold }) { dc.DrawText(new FormattedText("Zażółć gęślą jaźń 123", System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(f, FontStyles.Normal, q, FontStretches.Normal), 19, Brushes.White, 1.5), new Point(x, y)); x += 220; } dc.DrawText(new FormattedText(n, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(f, FontStyles.Italic, FontWeights.Normal, FontStretches.Normal), 13, Brushes.Gray, 1.5), new Point(14, y + 30)); y += 78; } });
    }

    static FilesWindow View(string p) { var w = new FilesWindow(p) { ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0 }; w.Show(); return w; }
    static void Shot(FilesWindow w, string n) { var el = (FrameworkElement)w.Content; var s = Snap(el, 1.25); Save(n, el.ActualWidth, el.ActualHeight, 1.25, dc => { if (wall != null) { dc.PushClip(new RectangleGeometry(new Rect(0, 0, el.ActualWidth, el.ActualHeight))); dc.DrawImage(wall, new Rect(-200, -100, 1700, 956)); dc.Pop(); } dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(0x70, 20, 20, 26)), null, new Rect(0, 0, el.ActualWidth, el.ActualHeight)); dc.DrawImage(s, new Rect(0, 0, el.ActualWidth, el.ActualHeight)); }); }
    /// <summary>The field for a new name on the desktop and in Nova Files, and a real change of name of a file made here.</summary>
    static async Task Names(string cfg)
    {
        var root = Path.Combine(dir, "Nazwy"); if (Directory.Exists(root)) Directory.Delete(root, true); Directory.CreateDirectory(Path.Combine(root, "Zdjęcia z wakacji")); foreach (var n in new[] { "raport.txt", "Bardzo długa nazwa dokumentu z zeszłego roku.txt" }) File.WriteAllText(Path.Combine(root, n), "x");
        var app = ShellApp.ForTest(cfg, c => { c.DeskStacks = false; c.DeskIcon = 84; c.IconsIn = "None"; }); var d = new DesktopWindow(app); d.Show(); for (int i = 0; i < 100 && d.Count == 0; i++) await Task.Delay(20); await Task.Delay(1200); var el = (FrameworkElement)d.Content;
        void Shot(FrameworkElement e, string n, Rect part) { var s = Snap(e, 2); Save(n, part.Width, part.Height, 2, dc => { dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(52, 84, 122)), null, new Rect(0, 0, part.Width, part.Height)); dc.DrawImage(s, new Rect(-part.X, -part.Y, e.ActualWidth, e.ActualHeight)); }); }
        var it = d.Items.Where(i => !i.IsVirtual).OrderByDescending(i => i.Label.Length).First(); await Task.Delay(1500); Want(d.Items.Where(i => i.El != null && !i.Hidden).All(i => Math.Abs(i.El.Tr.Matrix.Transform(new Point(d.CellW / 2, 0)).X - i.X.Target) < 2), "without an animation every icon lies in its place"); d.Rename(it); await Task.Delay(400); Log($"desktop: {it.Label}, live {it.Live}, picture {it.Img != null}, waits {it.Waiting}, opacity {it.El.Opacity}"); Shot(el, "name-desktop.png", new Rect(it.X.Target - 190, it.Y.Target - 90, 380, 200)); d.Close();
        FilesApp.Dir = cfg;
        foreach (var l in new[] { false, true })
        {
            FilesApp.Cfg = new ShellConfig { FilesList = l }; var w = new FilesWindow(root) { ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0 }; w.Show(); await Task.Delay(1500); var e = (FrameworkElement)w.Content;
            NameBox Box() { IEnumerable<DependencyObject> T(DependencyObject o) { for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) { var c = VisualTreeHelper.GetChild(o, i); yield return c; foreach (var x in T(c)) yield return x; } } return T(e).OfType<NameBox>().FirstOrDefault(); }
            w.TestName(l ? "raport.txt" : "Bardzo długa nazwa dokumentu z zeszłego roku.txt"); await Task.Delay(300); Want(Box() != null, "the field is there"); Shot(e, l ? "name-list.png" : "name-tiles.png", new Rect(200, 40, 640, 300));
            void Key_(System.Windows.Input.Key k) => Box().RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, PresentationSource.FromVisual(w), 0, k) { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent });
            if (!l) { Key_(System.Windows.Input.Key.Escape); await Task.Delay(200); Want(Box() == null && File.Exists(Path.Combine(root, "raport.txt")), "Esc: nothing changed"); } else { Box().Text = "raport 2027.txt"; Key_(System.Windows.Input.Key.Enter); await Task.Delay(500); Want(Box() == null && File.Exists(Path.Combine(root, "raport 2027.txt")) && !File.Exists(Path.Combine(root, "raport.txt")), "Enter: the file has the new name"); } w.Close();
        }
        try { Directory.Delete(root, true); } catch { }
    }

    /// <summary>Every way the icons can appear and go away: a strip of moments for each, and how smoothly it runs.</summary>
    static async Task Shows(string cfg)
    {
        var app = ShellApp.ForTest(cfg, c => { c.DeskStacks = false; c.DeskWave = false; c.IconsIn = "Rise"; c.IconsOut = "Rise"; c.DeskIcon = 84; }); var d = new DesktopWindow(app); d.Show(); for (int i = 0; i < 100 && d.Count == 0; i++) await Task.Delay(20); await Task.Delay(1800); var el = (FrameworkElement)d.Content; Want(!d.Player.Running && !d.Player.Covered, "after the start all icons stand");
        double part = Math.Min(900, el.ActualWidth * 0.45), w = 330, h = w * el.ActualHeight / part * 0.9; var all = new DrawingVisual();
        foreach (var show in new[] { true, false })
        {
            var clips = show ? IconMove.In : IconMove.Out; var pics = new List<(int r, int c, ImageSource s)>();
            for (int r = 0; r < clips.Length; r++)
            {
                if (show) app.Cfg.IconsIn = clips[r].Key; else app.Cfg.IconsOut = clips[r].Key; d.Player.Play(clips[r], show); double total = d.Player.Total, at = 0; for (int c = 0; c < 6; c++) { double to = total * (c + (show ? 0.35 : 0.5)) / 6.2; d.Player.Step(to - at); at = to; d.DrawAll(); pics.Add((r, c, Snap(el, 0.37))); }
                d.Player.Step(9); d.DrawAll(); Want(d.Player.Covered == !show && !d.Player.Running && d.Items.All(i => i.El == null || i.El.Opacity == (show ? 1 : 0)), $"{(show ? "in" : "out")} {clips[r].Key}: ends with the icons {(show ? "standing" : "away")}");
            }
            double iw = pics[0].s.Width, ih = pics[0].s.Height, cw = Math.Min(iw, 330), ch = Math.Min(ih, 300);
            Save(show ? "shows-in.png" : "shows-out.png", 110 + 6 * (cw + 4), clips.Length * (ch + 4), 1, dc => { dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(38, 62, 92)), null, new Rect(0, 0, 4000, 6000)); foreach (var (r, c, s) in pics) { var box = new Rect(110 + c * (cw + 4), r * (ch + 4), cw, ch); dc.PushClip(new RectangleGeometry(box)); dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(52, 84, 122)), null, box); dc.DrawImage(s, new Rect(box.X, box.Y, iw, ih)); dc.Pop(); if (c == 0) dc.DrawText(new FormattedText(clips[r].Key, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 20, Brushes.White, 1), new Point(8, box.Y + 20)); } });
        }
        app.Cfg.IconsOut = "Drop"; app.Cfg.IconsIn = "Bounce"; d.Player.Play(null, true); int f0 = d.FrameCount; double w0 = d.WorkMs; var sw = Stopwatch.StartNew(); d.Play(false, 1); while (d.Player.Running) await Task.Delay(5); double ms = sw.ElapsedMilliseconds; Log($"out: {d.FrameCount - f0} frames in {ms:0} ms = {(d.FrameCount - f0) * 1000 / ms:0} per second, script {(d.WorkMs - w0) / Math.Max(1, d.FrameCount - f0):0.00} ms a frame"); Want(d.Away, "away"); d.Play(true, 1); await Task.Delay(1900); Want(!d.Away && !d.Player.Running, "and back");
        var seen = Enumerable.Range(0, 400).Select(i => IconMove.Pick(IconMove.In, "Random", i * 997).Key).Distinct().Count(); Want(seen == IconMove.In.Length, $"random reaches all {seen}"); d.Close();
    }
    static void Want(bool ok, string what) { Log((ok ? "PASS " : "FAIL ") + what); if (!ok) failed = true; }

    /// <summary>Hidden files, drives with their free space, the size slider of picture folders, the bin. Pictures are made here; nothing of the user is shown.</summary>
    static async Task BinView(string cfg)
    {
        FilesApp.Dir = cfg; FilesApp.Cfg = new ShellConfig(); var t = Path.Combine(cfg, "test-files"); if (Directory.Exists(t)) Directory.Delete(t, true); var pics = Directory.CreateDirectory(Path.Combine(t, "zdjecia")).FullName; var mix = Directory.CreateDirectory(Path.Combine(t, "rozne")).FullName;
        for (int i = 0; i < 24; i++) { var v = new DrawingVisual(); using (var dc = v.RenderOpen()) { dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb((byte)(i * 10), 90, 200), Color.FromRgb(250, (byte)(i * 9), 90), 40 + i * 9), null, new Rect(0, 0, 1200, 1200)); dc.DrawEllipse(Brushes.White, null, new Point(300 + i * 20, 300), 90, 90); } var r = new System.Windows.Media.Imaging.RenderTargetBitmap(1200, i % 3 == 0 ? 1200 : 800, 96, 96, PixelFormats.Pbgra32); r.Render(v); var e = new System.Windows.Media.Imaging.JpegBitmapEncoder(); e.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(r)); using var f = File.Create(Path.Combine(pics, $"zdjęcie {i + 1}.jpg")); e.Save(f); }
        foreach (var n in new[] { "a.txt", "b.pdf", "c.zip", "ukryty.txt" }) File.WriteAllText(Path.Combine(mix, n), "x"); File.SetAttributes(Path.Combine(mix, "ukryty.txt"), FileAttributes.Hidden); Directory.CreateDirectory(Path.Combine(mix, "folder"));
        var a = View(pics); var b = View(mix); var c = View("pc:"); var d = View("bin:"); await Task.Delay(3200);
        Want(b.TestNames.Count == 4 && !b.TestNames.Any(x => x.StartsWith("ukryty")), "hidden file is not shown: " + string.Join(", ", b.TestNames)); Want(a.TestSlider && b.TestSlider && c.TestSlider && d.TestSlider, $"slider: pictures {a.TestSlider}, mixed folder {b.TestSlider}, drives {c.TestSlider}");
        Shot(a, "new-photos.png"); Shot(c, "new-pc.png"); a.TestSize(330); await Task.Delay(1500); Shot(a, "new-photos-big.png"); Want(a.TestBox == 330 && b.TestBox == 84, $"sizes: pictures {a.TestBox}, others {b.TestBox}"); b.TestHidden(); await Task.Delay(700); Want(b.TestNames.Any(x => x.StartsWith("ukryty")), "Ctrl+H shows it: " + string.Join(", ", b.TestNames)); Shot(b, "new-mixed.png"); Log("bin: " + d.TestNames.Count + " items");
        // the slider down to the list with details and back; every folder keeps its own
        b.TestKnob.To(140); await Task.Delay(400); Want(!b.TestList && b.TestBox > 100, $"knob to the right: icons of {b.TestBox}"); Shot(b, "new-slider-large.png"); b.TestKnob.To(38); await Task.Delay(300); Want(!b.TestList && b.TestBox is >= 48 and < 60, $"knob near the left end: smallest icons {b.TestBox}"); Shot(b, "new-slider-small.png");
        b.TestKnob.To(22); await Task.Delay(500); Want(b.TestList && !a.TestList && !FilesApp.Cfg.FilesList, "knob at the left end: list, only in this folder"); Shot(b, "new-slider-list.png"); b.TestWheel(-1); Want(b.TestList, "wheel down in the list: still the list"); b.TestWheel(1); await Task.Delay(300); Want(!b.TestList && b.TestBox == 48, $"wheel up in the list: icons of {b.TestBox}"); b.TestWheel(-1); Want(b.TestList, "wheel down at the smallest icons: list");
        a.TestKnob.To(22); await Task.Delay(600); Want(a.TestList && a.TestBox == 330, "pictures: list, their size is remembered"); Shot(a, "new-photos-list.png"); c.TestSize(500); Want(c.TestBox == 120, $"drives end at {c.TestBox}"); c.TestSize(0); await Task.Delay(500); Shot(c, "new-pc-list.png");
        // kept with the folder: another window, going away and back at once, a new name, a coloured folder, its date
        var sub = Path.Combine(mix, "folder"); var date = Directory.GetLastWriteTimeUtc(sub); var e2 = View(sub); await Task.Delay(900); double plain = e2.TestBox; Want(!e2.TestList && plain == FilesApp.Cfg.FilesIcon, $"a folder nobody has set: {plain}"); e2.TestSize(150); e2.TestGo(mix); await Task.Delay(900); Want(e2.TestList, "the folder above is still a list"); e2.TestGo(sub); await Task.Delay(900); Want(!e2.TestList && e2.TestBox == 150, $"back at once: {e2.TestBox}"); e2.TestGo(t); await Task.Delay(600);
        Want(Directory.GetLastWriteTimeUtc(sub) == date && (File.GetAttributes(sub) & FileAttributes.ReadOnly) == 0, "date and marks of the folder are untouched"); FolderColor.Set(sub, "green"); var moved = Path.Combine(t, "nowa nazwa"); Directory.Move(sub, moved); e2.TestGo(moved); await Task.Delay(900); Want(e2.TestBox == 150, $"moved, renamed and coloured: {e2.TestBox}"); e2.TestSize(60); await Task.Delay(700); Want(FolderView.Get(moved, FilesApp.Cfg) is { size: 60, list: false } && FolderColor.Get(moved) == "green", "a coloured folder takes a new size and keeps its colour");
        e2.Close(); var c2 = View("pc:"); await Task.Delay(1200); Want(c2.TestList && ShellConfig.Load(cfg).FilesViews.ContainsKey("pc:") && ShellConfig.Load(cfg).FilesViews.Count == 1, "drives: kept in the settings, and only they"); c2.Close();
        foreach (var w in new[] { a, b, c, d }) w.Close();
    }

    /// <summary>The corners of the menus, dark and light, with a submenu, over a loud pattern; nothing of their glass may stay behind.</summary>
    static async Task Menus()
    {
        var back = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Topmost = true, Left = 300, Top = 250, Width = 760, Height = 420 }; var dr = new DrawingGroup(); using (var dc = dr.Open()) for (int i = 0; i < 40; i++) dc.DrawRectangle(i % 2 == 0 ? Brushes.OrangeRed : Brushes.White, null, new Rect(i * 20, 0, 20, 420)); back.Background = new DrawingBrush(dr) { Stretch = Stretch.Fill }; back.Show(); await Task.Delay(500);
        int Panes() => Application.Current.Windows.OfType<GlassBackdrop>().Count(w => w.IsVisible);
        foreach (var (dark, white) in new[] { (true, false), (false, false), (true, true) })
        {
            if (white) { back.Background = Brushes.White; await Task.Delay(300); }
            var cm = new ContextMenu { Placement = System.Windows.Controls.Primitives.PlacementMode.AbsolutePoint, HorizontalOffset = 350, VerticalOffset = 290, StaysOpen = true }; DockWindow.StyleMenu(cm, DockConfig.LiquidGlass(dark)); MenuItem sub = null;
            foreach (var n in new[] { "Otwórz", "Otwórz w nowym oknie", "Sortuj według", "Właściwości" }) { var m = new MenuItem { Header = n }; if (n.StartsWith("Sortuj")) { sub = m; foreach (var x in new[] { "Nazwa", "Data", "Rodzaj" }) m.Items.Add(new MenuItem { Header = x }); } cm.Items.Add(m); }
            cm.IsOpen = true; await Task.Delay(700); sub.IsSubmenuOpen = true; await Task.Delay(700); int open = Panes(); double k = SN.Dpi;
            using (var b = new System.Drawing.Bitmap((int)(760 * k), (int)(420 * k))) { using (var g = System.Drawing.Graphics.FromImage(b)) g.CopyFromScreen((int)(300 * k), (int)(250 * k), 0, 0, b.Size); b.Save(Path.Combine(dir, white ? "menu-white.png" : dark ? "menu-dark.png" : "menu-light.png"));
                double L(double r, double g, double bl) { double F(double v) => v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4); return 0.2126 * F(r) + 0.7152 * F(g) + 0.0722 * F(bl); }
                double R = 0, G = 0, B = 0; int cnt = 0; for (int x = (int)(62 * k); x < (int)(78 * k); x++) for (int y = (int)(52 * k); y < (int)(88 * k); y++) { var p = b.GetPixel(x, y); R += p.R; G += p.G; B += p.B; cnt++; } R /= cnt * 255; G /= cnt * 255; B /= cnt * 255; // the empty left margin of the menu
                var f = ((SolidColorBrush)cm.Resources["MenuFg"]).Color; double a = f.A / 255.0; double M(double back1, byte c) => back1 * (1 - a) + c / 255.0 * a; double l1 = L(R, G, B), l2 = L(M(R, f.R), M(G, f.G), M(B, f.B)), con = (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05);
                Want((dark ? l2 > l1 : l2 < l1) && con >= 4.5, $"{(dark ? "dark" : "light")} menu{(white ? " over white" : "")}: back {R * 255:0} {G * 255:0} {B * 255:0}, contrast of the text {con:0.0}"); }
            IntPtr H(DependencyObject o) => ((System.Windows.Interop.HwndSource)PresentationSource.FromDependencyObject(o)).Handle; var menu = H(cm); bool under = DockWindow.TestUnder(menu) && DockWindow.TestUnder(H((MenuItem)sub.Items[0])); DockWindow.TestMove(menu, -2); await Task.Delay(200); bool plain = DockWindow.TestUnder(menu); foreach (var x in Application.Current.Windows.OfType<GlassBackdrop>().ToList()) DockWindow.TestMove(x.Handle, -1); await Task.Delay(200); bool raised = DockWindow.TestUnder(menu); DockWindow.TestMove(menu, -1); await Task.Delay(200); Want(under && plain && raised && DockWindow.TestUnder(menu), $"glass directly under the menu: {under}, menu not topmost {plain}, glass pushed up {raised}, topmost again {DockWindow.TestUnder(menu)}");
            sub.IsSubmenuOpen = false; await Task.Delay(300); int one = Panes(); sub.IsSubmenuOpen = true; await Task.Delay(400); int again = Panes(); cm.IsOpen = false; await Task.Delay(400); Want(open == 2 && one == 1 && again == 2 && Panes() == 0, $"panes of glass: with submenu {open}, without {one}, again {again}, closed {Panes()}");
        }
        back.Close();
    }
    /// <summary>The Start menu: out of its icon and back, search, keys. Pictures of the way in start-way.png.</summary>
    static async Task StartMenu()
    {
        {   // the Windows key: alone, with others, held, off, after Ctrl, both of them
            const int W = 0x5B, E = 0x45; bool D(int v, bool on = true, bool rep = false, bool oth = false) => WinKey.Feed(v, false, on, rep, oth); bool U(int v, bool on = true) => WinKey.Feed(v, true, on, false, false);
            Want(!D(W) && U(W), "Win alone: opens"); Want(!D(W) && !D(E) && !U(E) && !U(W), "Win+E: left to Windows"); Want(!D(W) && !D(W, rep: true) && U(W), "Win held: opens once"); Want(!D(W) && !D(E) && !D(W, rep: true) && !U(W), "Win+E, held on: left to Windows"); Want(!D(W, false) && !U(W, false), "off (game, no dock): left to Windows");
            Want(!D(W, oth: true) && !U(W), "Ctrl, Alt or Shift first: left to Windows"); Want(!D(W) && !D(0x4C), "Win+L, releases lost"); Want(!D(W) && U(W), "and the next Win opens"); Want(!U(W) && !U(E), "a release without a press: nothing"); Want(!D(0x5C) && U(0x5C), "the right one too");
        }
        StartPanel.Stay = true; double k = SN.Dpi; var b = System.Windows.Forms.Screen.PrimaryScreen.Bounds; var icon = new Rect(b.Left + 1500, b.Bottom - 120, 74, 74); Rect at = icon; var zone = new System.Drawing.Rectangle(b.Left + 900, b.Bottom - 1250, 1400, 1250);
        var back = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Topmost = true, Left = zone.X / k, Top = zone.Y / k, Width = zone.Width / k, Height = zone.Height / k }; var dr = new DrawingGroup(); using (var dc = dr.Open()) for (int i = 0; i < 24; i++) dc.DrawRectangle(new SolidColorBrush(i % 3 == 0 ? Colors.Teal : i % 3 == 1 ? Colors.Goldenrod : Colors.White), null, new Rect(i * 40, 0, 40, 860)); back.Background = new DrawingBrush(dr) { Stretch = Stretch.Fill }; back.Show();
        StartApps.Refresh(); var w = Stopwatch.StartNew(); while (w.ElapsedMilliseconds < 15000 && (StartApps.All.Count == 0 || StartApps.All.Any(a => a.Img == null))) await Task.Delay(50); Want(StartApps.All.Count > 20 && StartApps.All.All(a => a.Img != null), $"{StartApps.All.Count} programs with icons in {w.ElapsedMilliseconds} ms"); Want(!StartApps.All.Any(a => a.Name.StartsWith("Uninstall") || a.Id.StartsWith("http")), "no uninstallers and no pages");
        System.Drawing.Bitmap Shot() { var p = new System.Drawing.Bitmap(zone.Width, zone.Height); using var g = System.Drawing.Graphics.FromImage(p); g.CopyFromScreen(zone.X, zone.Y, 0, 0, p.Size); return p; }
        int Panes() => Application.Current.Windows.OfType<GlassBackdrop>().Count(x => x.IsVisible); string Pace(List<double> d) { var t = d; d = t.Skip(2).ToList(); return d.Count == 0 ? "-" : $"{t.Count} pictures, mean {d.Average():0.0} ms, longest {d.Max():0.0} ms"; }
        foreach (bool dark in new[] { true, false })
        {
            string n = dark ? "dark" : "light"; StartPanel New() => new(DockConfig.LiquidGlass(dark), () => at, "Bottom", k, IntPtr.Zero, true); w.Restart(); var p = New(); p.Show(); double born = w.Elapsed.TotalMilliseconds; await Task.Delay(900); Log($"{n}: made in {born:0} ms; way out: {Pace(p.Beats)}"); Want(p.Settled && Panes() == 1, "open, one pane of glass");
            using (var s = Shot()) s.Save(Path.Combine(dir, $"start-{n}.png")); p.TestType("nota"); await Task.Delay(300); Want(p.TestShown.Length > 0 && p.TestChosen == p.TestShown[0] && StartApps.Plain(p.TestShown[0]).Contains("nota"), $"search nota: {p.TestShown.Length} found, first chosen"); using (var s = Shot()) s.Save(Path.Combine(dir, $"start-{n}-search.png"));
            p.TestType("qqxxzz"); await Task.Delay(100); Want(p.TestShown.Length == 0 && p.TestChosen == null, "nothing found"); p.TestKey(Key.Escape); await Task.Delay(100); Want(p.TestShown.Length == StartApps.All.Count && p.IsVisible, "Esc empties the search first"); p.TestKey(Key.Down); p.TestKey(Key.Down); Want(p.TestChosen == StartApps.All[6].Name, "down, down: second row"); p.Beats.Clear(); bool gone = false; p.Closed += (_, _) => gone = true; p.TestKey(Key.Escape); await Task.Delay(600); Want(gone && Panes() == 0, "Esc: back in the icon, nothing left"); Log($"{n}: way back: {Pace(p.Beats)}");
        }
        // the way itself: pictures taken on another thread while it moves
        var film = new List<(double t, System.Drawing.Bitmap b)>(); bool on = true; var clock = Stopwatch.StartNew(); var shooter = Task.Run(() => { while (on) { double t = clock.Elapsed.TotalMilliseconds; var x = Shot(); lock (film) film.Add((t, x)); } });
        var q = new StartPanel(DockConfig.LiquidGlass(true), () => at, "Bottom", k, IntPtr.Zero, true); q.Show(); await Task.Delay(700); double turn = clock.Elapsed.TotalMilliseconds; q.Back(); await Task.Delay(500); on = false; await shooter;
        var pick = film.Where((_, i) => i % Math.Max(1, film.Count / 24) == 0).Take(28).ToList(); int cw = zone.Width / 4, ch = zone.Height / 4; using (var sheet = new System.Drawing.Bitmap(cw * 7, ch * 4)) { using (var g = System.Drawing.Graphics.FromImage(sheet)) for (int i = 0; i < pick.Count; i++) { g.DrawImage(pick[i].b, i % 7 * cw, i / 7 * ch, cw, ch); g.DrawString($"{pick[i].t:0}{(pick[i].t > turn ? " back" : "")}", new System.Drawing.Font("Segoe UI", 20), System.Drawing.Brushes.Black, i % 7 * cw, i / 7 * ch); } sheet.Save(Path.Combine(dir, "start-way.png")); } foreach (var f in film) f.b.Dispose();
        // closed in the middle of opening
        var r = new StartPanel(DockConfig.LiquidGlass(true), () => at, "Bottom", k, IntPtr.Zero, true); bool over = false; r.Closed += (_, _) => over = true; r.Show(); await Task.Delay(110); r.Back(); await Task.Delay(500); Want(over && Panes() == 0, "sent back halfway: gone");
        // the other edges, and no movement
        foreach (var (edge, place) in new[] { ("Top", new Rect(b.Left + 1500, b.Top + 40, 74, 74)), ("Left", new Rect(b.Left + 30, b.Top + 900, 74, 74)), ("Right", new Rect(b.Right - 110, b.Top + 900, 74, 74)) }) { at = place; var e = new StartPanel(DockConfig.LiquidGlass(true), () => at, edge, k, IntPtr.Zero, false); e.Show(); await Task.Delay(250); var g = e.TestPlace; var o = new Rect(place.X / k, place.Y / k, place.Width / k, place.Height / k); Want(!g.IntersectsWith(o) && g.Left >= b.Left / k && g.Right <= b.Right / k && g.Top >= b.Top / k && g.Bottom <= b.Bottom / k && Panes() == 1, $"edge {edge}: {g.X:0},{g.Y:0} {g.Width:0}x{g.Height:0}"); e.Back(); await Task.Delay(200); Want(Panes() == 0, "gone"); }
        back.Close();
    }
    /// <summary>The ends of the dock while the mouse goes along it: the far one stays, nothing jumps, the highest icon is the one under the mouse.</summary>
    static Task Wave()
    {
        foreach (var (name, sp, gaps, before) in new[] { ("gap after the second icon", 0.0, new[] { 2, 7, 11, 16, 18 }, 498.0), ("as on this computer", 0.0, new[] { 2, 9, 20 }, 466.0), ("with room between", 4.0, new[] { 5 }, 504.0), ("at the edge of the screen", 4.0, new[] { 5 }, 0.0) })
        {
            int n = 25; double icon = 65, grow = 130, reach = 3.1 * (icon + sp), start = before + 14; var rest = new double[n]; var still = new bool[n]; for (int i = 0; i < n; i++) { still[i] = gaps.Contains(i); rest[i] = still[i] ? 20 : icon; } double total = rest.Sum() + (n - 1) * sp, end = start + total; var size = new double[n];
            (double l, double r, double f) At(double m) { double a = DockWave.Lay(rest, still, sp, start, m, reach, grow, before, before > 100 ? 466 : 620, size, out var f); return (a, a + size.Sum() + (n - 1) * sp, f); }
            var far = At(-9999); var near = At(99999); var mid = At((start + end) / 2); var tenth = At(start + 30); var edge = At(start); Log($"mouse over the first icon at rest: {tenth.l:0}..{tenth.r:0}"); Log($"{name}: at rest {start:0}..{end:0}; mouse left {far.l:0}..{far.r:0}, middle {mid.l:0}..{mid.r:0}, right {near.l:0}..{near.r:0}");
            if (before > 100) { Want(Math.Abs(far.r - end) < 1 && far.l < start - 60, "mouse at the left end: the right end stands still"); Want(Math.Abs(near.l - start) < 1 && near.r > end + 60, "mouse at the right end: the left end stands still"); Want(Math.Abs(start - mid.l - (mid.r - end)) < 60, "middle: both alike"); Want(tenth.r - end < 0.06 * (start - tenth.l) + Math.Max(0, 482 - before), "mouse over the first icon: the right end hardly moves"); Want(edge.r - end < 1 + Math.Max(0, 482 - before), $"mouse at the resting left edge: the right end moves by {edge.r - end:0.0}"); }
            else Want(far.l >= -0.01 || before > 0, "the near end does not leave the screen");
            double low = 9999, jl = 0, jr = 0, jf = 0, off = 0; var last = At(far.l); for (double m = far.l; m <= near.r; m += 0.5) { var x = At(m); low = Math.Min(low, x.l); jl = Math.Max(jl, Math.Abs(x.l - last.l)); jr = Math.Max(jr, Math.Abs(x.r - last.r)); jf = Math.Max(jf, Math.Abs(x.f - last.f)); last = x; double p = x.l; for (int i = 0; i < n; i++) { double w = size[i] + (i < n - 1 ? sp : 0); if (m >= p && m < p + w && !still[i] && size.Max() - size[i] is var d) off = Math.Max(off, d); p += w; } }
            Want(low > start - before - 6, $"stays on the screen (first icon at {low:0} at the least)");
            Want(jl < 2.5 && jr < 2.5 && jf < 2.5, $"half a point of the mouse moves the left end by at most {jl:0.00}, the right one {jr:0.00}, the wave {jf:0.00}"); Want(off < 12, $"the icon under the mouse is the largest (at most {off:0.0} short of it)");
        }
        return Task.CompletedTask;
    }
}
