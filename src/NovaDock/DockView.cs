using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NovaDock;

public class Slot
{
    public DockItem Item; public bool Temp; // Temp: an open program without an icon of its own
    public ImageSource Image;
    public Rect Rect;          // screen rect
    public double A, Len;      // along-edge position and size
    public double Bounce = -1;
    public string Live, Symbol; public Spring Open = new(0); // Live: the animated icon of the desktop (the bin), Open: how far it is open
    // widgets
    public string DynLabel;
    public object State;
    public DateTime LastUpdate;
    public bool Fetching;
    public string Key, KeyPath; // see DockWindow.KeyFor
}

/// <summary>
/// Draws the whole dock in one OnRender pass; animates only while something moves.
/// Layout is computed in edge space (A = along the edge, D = distance from the edge) and mapped to the screen.
/// </summary>
public class DockView : FrameworkElement
{
    readonly DockWindow host;
    public List<Slot> Slots = new();
    DockConfig Cfg => host.Cfg;

    double mouseA = -1, mouseD = -1, smoothA = -1, strength;
    bool hover;
    readonly Stopwatch clock = Stopwatch.StartNew();
    double lastT; bool animating;

    Slot pressSlot; Point pressPt; bool dragging; Point dragPt;
    bool externalDrag; Slot iconTarget;
    int insertIndex = -1;
    public Slot HoverSlot;
    Rect bar; double barA0, barA1;
    double unit;

    Brush bgBrush, labelBg, labelFg; Pen bgPen; Typeface tf;
    bool glass, glassDark; Brush glassSheen, dotBrush = DotBrush; Pen glassRim, glassOuter, labelRim, gapPen;
    static readonly Brush HitBrush = Frozen(new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)));
    static readonly Brush TargetBrush = Frozen(new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)));
    static readonly Brush DotBrush = Frozen(new SolidColorBrush(Color.FromArgb(220, 255, 255, 255)));

    public static string StatsPath, AnimLog;
    int frames; double renderMs; double statT;

    public DockView(DockWindow host)
    {
        this.host = host;
        AllowDrop = true;
        RenderOptions.SetBitmapScalingMode(this, !IconLevels.Off || Environment.GetCommandLineArgs().Contains("--linear") ? BitmapScalingMode.Linear : BitmapScalingMode.HighQuality);
        if (AnimLog != null) File.AppendAllText(AnimLog, $"tier={RenderCapability.Tier >> 16}\n");
        ApplyStyle();
    }

    static T Frozen<T>(T f) where T : Freezable { f.Freeze(); return f; }
    public static Color C(string s, Color d) { try { return (Color)ColorConverter.ConvertFromString(s); } catch { return d; } }

    string Edge => Cfg.Edge ?? "Bottom";
    bool Horizontal => Edge is not ("Left" or "Right");
    double L => Horizontal ? ActualWidth : ActualHeight;
    double Along(Point p) => Horizontal ? p.X : p.Y;
    double Depth(Point p) => Edge switch { "Top" => p.Y, "Left" => p.X, "Right" => ActualWidth - p.X, _ => ActualHeight - p.Y };
    public double HideT;      // 0 = shown, 1 = slid off the edge
    double dShift;            // slide of the content inside the window (0: the window itself moves)
    public double WinShift;   // how far the window is pushed toward its screen edge (negative = raised)
    bool oldShiftHidden;
    public double Lift, LiftTarget; // raise above a visible taskbar (animated, window itself does not move)
    bool calm; /// <summary>No wave and no names while the Start menu stands right above the icons.</summary>
    public bool Calm { get => calm; set { if (calm == value) return; calm = value; Kick(); InvalidateVisual(); } }
    public bool IsHovering => hover || dragging || externalDrag || pressSlot != null;
    Slot notifiedHover;

    Rect Map(double a, double d0, double len, double thick) => MapRaw(a, d0 - dShift, len, thick);
    Rect MapRaw(double a, double d0, double len, double thick) => Edge switch
    {
        "Top" => new Rect(a, d0, len, thick),
        "Left" => new Rect(d0, a, thick, len),
        "Right" => new Rect(ActualWidth - d0 - thick, a, thick, len),
        _ => new Rect(a, ActualHeight - d0 - thick, len, thick),
    };
    Vector Up => Edge switch { "Top" => new Vector(0, 1), "Left" => new Vector(1, 0), "Right" => new Vector(-1, 0), _ => new Vector(0, -1) };

    public void ApplyStyle()
    {
        var c1 = C(Cfg.BackgroundColor, Color.FromArgb(150, 30, 30, 36));
        bgBrush = Cfg.BackgroundStyle switch
        {
            "None" => null,
            "Gradient" => Frozen(new LinearGradientBrush(c1, C(Cfg.BackgroundColor2, c1), Horizontal ? 0 : 90)),
            "Image" => ImageBg() ?? Frozen(new SolidColorBrush(c1)),
            _ => Frozen(new SolidColorBrush(c1)),
        };
        glass = Cfg.BackgroundStyle == "Glass";
        if (glass)
        {
            var tint = C(Cfg.BackgroundColor, Color.FromArgb(48, 255, 255, 255));
            bool dark = glassDark = tint.R * 0.3 + tint.G * 0.59 + tint.B * 0.11 < 128;
            bgBrush = Frozen(new SolidColorBrush(tint));
            var sheen = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            byte lit = (byte)(dark ? 14 : 60); double fade = Horizontal ? 4.5 / Math.Max(10, Cfg.IconSize + 2 * Cfg.Padding) : 0.01; // light only along the edges, gone after 4.5 px
            foreach (var (at, a) in new[] { (0, lit), (fade, (byte)0), (1 - fade, (byte)0), (1, lit) }) sheen.GradientStops.Add(new GradientStop(Color.FromArgb(a, 255, 255, 255), at));
            glassSheen = Frozen(sheen);
            var rim = C(Cfg.BorderColor, Color.FromArgb(180, 255, 255, 255));
            var rimBrush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            rimBrush.GradientStops.Add(new GradientStop(rim, 0));
            rimBrush.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(rim.A * 0.15), rim.R, rim.G, rim.B), 0.5));
            rimBrush.GradientStops.Add(new GradientStop(Color.FromArgb(rim.A, rim.R, rim.G, rim.B), 1));
            glassRim = Frozen(new Pen(Frozen(rimBrush), Math.Max(0.8, Cfg.BorderThickness * 1.2)));
            glassOuter = Frozen(new Pen(Frozen(new SolidColorBrush(Color.FromArgb((byte)(dark ? 110 : 40), 0, 0, 0))), 1));
            labelRim = Frozen(new Pen(Frozen(new SolidColorBrush(Color.FromArgb((byte)(dark ? 60 : 150), 255, 255, 255))), 1));
        }
        else { labelRim = null; glassDark = false; }
        dotBrush = glassDark ? Frozen(new SolidColorBrush(Color.FromArgb(133, 255, 255, 255))) : DotBrush;
        gapPen = null; labelText = null;
        if (glass) { } else
        bgPen = Cfg.BorderThickness > 0 && Cfg.BackgroundStyle != "None"
            ? Frozen(new Pen(Frozen(new SolidColorBrush(C(Cfg.BorderColor, Color.FromArgb(60, 255, 255, 255)))), Cfg.BorderThickness)) : null;
        labelBg = Frozen(new SolidColorBrush(C(Cfg.LabelBackground, Color.FromArgb(220, 30, 30, 36))));
        labelFg = Frozen(new SolidColorBrush(C(Cfg.LabelColor, Colors.White)));
        tf = new Typeface(AppleFont.Of(Cfg.FontFamily),
            FontStyles.Normal, Cfg.BoldLabels ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal);
        InvalidateVisual();
    }

    Brush ImageBg()
    {
        try
        {
            var p = IconLoader.Expand(Cfg.BackgroundImage);
            if (!File.Exists(p)) return null;
            var bi = new BitmapImage();
            bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.UriSource = new Uri(p); bi.EndInit(); bi.Freeze();
            var b = new ImageBrush(bi) { Stretch = Stretch.UniformToFill, Opacity = C(Cfg.BackgroundColor, Colors.Black).A / 255.0 };
            RenderOptions.SetBitmapScalingMode(b, BitmapScalingMode.HighQuality);
            return Frozen(b);
        }
        catch { return null; }
    }

    // ---------- animation ----------
    public void Kick()
    {
        if (animating) return;
        animating = true;
        lastT = clock.Elapsed.TotalSeconds;
        CompositionTarget.Rendering += OnFrame;
    }

    // ---------- how the icons appear and go away ----------
    readonly IconShow play = new(); public bool BarAway { get; private set; } public bool Away => play.Covered || play.Running && !play.Showing;
    public void WaitForStart() { if (ShellHost.Cfg.IconsIn == "None") return; play.Cover(); BarAway = true; HideT = 1; IconShow.WhenSeen(() => Play(true, IconShow.Seed)); }
    void Play(bool show, int seed)
    {
        if (show && play.Showing && !play.Running) return; var c = show ? IconMove.Pick(IconMove.In, ShellHost.Cfg.IconsIn, seed) : IconMove.Pick(IconMove.Out, ShellHost.Cfg.IconsOut, seed + 7); if (show) BarAway = false; play.Play(c, show); if (c == null && !show) BarAway = true; InvalidateVisual(); Kick();
    }
    internal async void Shown(int what, int seed)
    {
        if (what == IconShow.Show) { Play(true, seed); return; } Play(false, seed); if (what != IconShow.Preview) return; await Task.Delay((int)(play.Left * 1000) + 500); Play(true, seed);
    }

    void OnFrame(object s, EventArgs e)
    {
        double t = clock.Elapsed.TotalSeconds;
        if (t - lastT < 0.002) return; // only drops duplicate callbacks; every display refresh gets a frame (179 Hz screens too)
        double dt = Math.Clamp(t - lastT, 0, 0.05) * Math.Clamp(Cfg.AnimSpeed, 0.2, 4);
        lastT = t;
        double target = (hover && !Calm || dragging || externalDrag) ? 1 : 0;
        strength += (target - strength) * (1 - Math.Exp(-dt * 13));
        if (mouseA >= 0) smoothA += (mouseA - smoothA) * (1 - Math.Exp(-dt * 28));
        bool playing = play.Running; play.Step(dt / Math.Clamp(Cfg.AnimSpeed, 0.2, 4)); if (!play.Showing && play.Left < 0.15) BarAway = true; // the bar follows the last icons
        double ht = host.WantHidden ? 1 : 0;
        HideT += (ht - HideT) * (1 - Math.Exp(-dt * (ht > HideT ? 5 : 11))); // leaves slowly, comes at once
        if (Math.Abs(ht - HideT) < 0.003) HideT = ht;
        Lift += (LiftTarget - Lift) * (1 - Math.Exp(-dt * 16));
        if (Math.Abs(LiftTarget - Lift) < 0.2) Lift = LiftTarget;
        bool bouncing = HideT != ht || Lift != LiftTarget || play.Running;
        foreach (var sl in Slots)
            if (sl.Bounce >= 0) { sl.Bounce += dt; if (sl.Bounce > 1.1) sl.Bounce = -1; else bouncing = true; }
        bool opens = false; foreach (var sl in Slots) if (sl.Live != null) { sl.Open.Target = Opens(sl) ? 1 : 0; opens |= sl.Open.Step(Math.Min(0.05, dt / Math.Clamp(Cfg.AnimSpeed, 0.2, 4)), 190, sl.Open.Target > 0 ? 15 : 24, 0.004); } bouncing |= opens; // the motion of the desktop
        WinShift = HideT * (Cfg.IconSize + 2 * Cfg.Padding + Cfg.BottomMargin + 6) - Lift;
        host.ApplyShift(WinShift);
        bool contentMoves = playing || opens || Math.Abs(target - strength) >= 0.002 || Math.Abs(mouseA - smoothA) >= 0.3 || dragging || Slots.Any(x => x.Bounce >= 0)
                            || (HideT > 0.5) != (oldShiftHidden) ;
        oldShiftHidden = HideT > 0.5;
        if (contentMoves) InvalidateVisual();
        if (AnimLog != null) File.AppendAllText(AnimLog, $"{t:F3} dt={dt * 1000:F1} hide={HideT:F3}/{ht} lift={Lift:F1}/{LiftTarget:F1}\n");
        frames++;
        if (StatsPath != null && t - statT >= 1)
        {
            File.AppendAllText(StatsPath, $"{DateTime.Now:HH:mm:ss} fps={frames / (t - statT):F0} render={renderMs / Math.Max(1, frames):F2}ms\n");
            frames = 0; renderMs = 0; statT = t;
        }
        if (Math.Abs(target - strength) < 0.002 && Math.Abs(mouseA - smoothA) < 0.3 && !bouncing && !dragging)
        {
            strength = target; smoothA = mouseA;
            CompositionTarget.Rendering -= OnFrame;
            animating = false;
            InvalidateVisual();
        }
    }

    // ---------- layout ----------
    List<Slot> LayoutList()
    {
        var list = new List<Slot>(Slots);
        if (dragging && pressSlot != null) list.Remove(pressSlot);
        if ((dragging || (externalDrag && iconTarget == null)) && insertIndex >= 0)
            list.Insert(Math.Min(insertIndex, list.Count), null); // gap
        return list;
    }

    /// <summary>Set by the window when it is sized to the dock (not the whole edge): dock centre relative to window centre.</summary>
    public double? CenterOffset;

    public static bool IsGap(Slot sl) => sl != null && sl.Item.Widget is "Separator" or "Spacer";

    /// <summary>Resting width of a slot along the edge: icons are square, separators and spacers are narrower.</summary>
    double BaseW(Slot sl)
    {
        double s = Cfg.IconSize;
        if (sl == null) return s;
        return sl.Item.Widget switch
        {
            "Separator" => Math.Max(6, s * 0.41),
            "Spacer" => s * Math.Clamp(sl.Item.Gap, 0.1, 4),
            _ => s,
        };
    }

    double BaseStart(double total)
    {
        if (CenterOffset.HasValue) return (L - total) / 2 + CenterOffset.Value;
        double edgeGap = Cfg.Padding + 16;
        double zoomRoom = (Cfg.ZoomSize - Cfg.IconSize) * 0.6; // keep the wave on screen at the ends
        return Cfg.Alignment switch
        {
            "Start" => edgeGap + zoomRoom + Cfg.AlongOffset,
            "End" => L - total - edgeGap - zoomRoom - Cfg.AlongOffset,
            _ => (L - total) / 2 + Cfg.AlongOffset,
        };
    }

    void Layout()
    {
        double s = Cfg.IconSize, sp = Cfg.Spacing, pad = Cfg.Padding, m = Cfg.BottomMargin;
        var list = LayoutList();
        int n = list.Count;
        unit = s + sp;
        // hide / taskbar lift move the whole window (cheap) instead of redrawing the layered bitmap every frame
        WinShift = HideT * (s + 2 * pad + m + 6) - Lift;
        dShift = 0;
        var bw = new double[n];
        double totalBase = Math.Max(0, n - 1) * sp;
        for (int i = 0; i < n; i++) { bw[i] = BaseW(list[i]); totalBase += bw[i]; }
        double baseStart = BaseStart(totalBase);
        double maxScale = Math.Max(1, Cfg.ZoomSize / s), r = Math.Max(0.5, Cfg.ZoomRange) * unit;
        var w = new double[n];
        double bp = baseStart;
        for (int i = 0; i < n; i++)
        {
            if (IsGap(list[i])) w[i] = bw[i]; // separators and spacers do not magnify
            else
            {
                double d = smoothA - (bp + bw[i] / 2);
                double g = Shrink.Wave(d, r);
                w[i] = s * (1 + (maxScale - 1) * strength * g);
            }
            bp += bw[i] + sp;
        }
        // anchor: the point under the cursor stays under the cursor
        double p;
        if (n == 0 || smoothA <= baseStart) p = smoothA - baseStart;
        else
        {
            double zp = 0; bp = baseStart; p = double.NaN;
            for (int i = 0; i < n; i++)
            {
                double lb = bw[i] + sp, lz = w[i] + sp;
                if (smoothA < bp + lb) { p = zp + (smoothA - bp) / lb * lz; break; }
                bp += lb; zp += lz;
            }
            if (double.IsNaN(p)) p = zp + (smoothA - bp);
        }
        double a = strength > 0 ? smoothA - p : baseStart;
        double first = a, last = a;
        for (int i = 0; i < n; i++)
        {
            if (list[i] != null) { var sl = list[i]; sl.A = a; sl.Len = w[i]; sl.Rect = IsGap(sl) ? Map(a, m + pad, w[i], s) : Map(a, m + pad, w[i], w[i]); }
            a += w[i] + (i < n - 1 ? sp : 0);
            last = a;
        }
        if (n == 0) { double half = Horizontal ? 130 : s; first = L / 2 - half; last = L / 2 + half; }
        barA0 = first - pad; barA1 = last + pad;
        bar = Map(barA0, m, barA1 - barA0, s + 2 * pad);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var sw = Stopwatch.StartNew();
        Layout();
        if (hover && !dragging && mouseD >= 0) HoverSlot = SlotAt(mouseA, mouseD);
        double s = Cfg.IconSize, thick = Horizontal ? ActualHeight : ActualWidth;
        if (HideT > 0.5)
            dc.DrawRectangle(HitBrush, null, MapRaw(barA0, Math.Max(0, WinShift), barA1 - barA0, 4)); // edge strip that brings the dock back
        if (hover || strength > 0.01 || externalDrag)
            { if (hover || externalDrag) dc.DrawRectangle(HitBrush, null, Map(barA0 - 4, 0, barA1 - barA0 + 8, externalDrag ? thick : Cfg.BottomMargin + Cfg.Padding + Math.Max(Cfg.ZoomSize, s) + 8)); } // keeps the mouse while zoomed
        else if (bgBrush == null)
            dc.DrawRectangle(HitBrush, null, bar); // bar must stay hoverable even without a background
        if (glass) DrawGlass(dc);
        else if (bgBrush != null || bgPen != null)
            dc.DrawRoundedRectangle(bgBrush, bgPen, bar, Cfg.CornerRadius, Cfg.CornerRadius);

        if (Slots.Count == 0 && !externalDrag)
        {
            var hint = new FormattedText(Horizontal ? "Przeciągnij tutaj programy" : "+", System.Globalization.CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight, tf, Horizontal ? 14 : 30, labelFg, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.PushOpacity(0.7);
            dc.DrawText(hint, new Point(bar.X + bar.Width / 2 - hint.Width / 2, bar.Y + bar.Height / 2 - hint.Height / 2));
            dc.Pop();
        }
        var away = Up; int n = 0; bool still = strength < 0.002;
        foreach (var sl in Slots)
        {
            if (dragging && sl == pressSlot) continue;
            var r = sl.Rect;
            if (sl.Bounce >= 0)
            {
                double b = sl.Bounce, h = Math.Abs(Math.Sin(b * Math.PI * 2.7)) * s * 0.5 * (1 - b / 1.1);
                r.Offset(away * h);
            }
            if (sl == iconTarget) dc.DrawRoundedRectangle(TargetBrush, null, Rect.Inflate(r, 4, 4), 12, 12);
            if (IsGap(sl)) { DrawGap(dc, sl); continue; }
            if (play.Of(n++ / (double)Math.Max(1, Slots.Count - 1), r.Width, away * -(s + Cfg.Padding + Cfg.BottomMargin)) is { } z)
            {
                var q = Matrix.Identity; q.Translate(-r.X - r.Width / 2, -r.Y - r.Height / 2); q.Append(z.At(r.Width, play.Now?.Ox ?? 0, play.Now?.Oy ?? 0)); q.Translate(r.X + r.Width / 2, r.Y + r.Height / 2);
                if (sl.Image != null && z.O > 0) { dc.PushOpacity(z.O); dc.PushTransform(new MatrixTransform(q)); DrawIcon(dc, sl, r, false); dc.Pop(); dc.Pop(); } continue;
            }
            if (sl.Live != null && Opens(sl) != sl.Open.Target > 0) Kick(); if (sl.Image != null) DrawIcon(dc, sl, r, still && sl.Bounce < 0);
            if (Cfg.ShowRunning && host.IsRunning(sl))
            {
                var c = Map(sl.A + sl.Len / 2, Cfg.BottomMargin + Math.Min(5.7, Cfg.Padding * 0.57), 0, 0).TopLeft;
                dc.DrawEllipse(dotBrush, null, c, 2, 2);
            }
        }

        if (dragging && pressSlot != null)
        {
            double z = s * 1.15;
            bool remove = Depth(dragPt) > thick;
            var c = new Point(Math.Clamp(dragPt.X, z / 2, ActualWidth - z / 2), Math.Clamp(dragPt.Y, z / 2, ActualHeight - z / 2));
            dc.PushOpacity(remove ? 0.45 : 0.9);
            if (pressSlot.Image != null) DrawIcon(dc, pressSlot, new Rect(c.X - z / 2, c.Y - z / 2, z, z), false);
            else dc.DrawRoundedRectangle(TargetBrush, null, new Rect(c.X - z / 4, c.Y - z / 2, z / 2, z), 6, 6);
            dc.Pop();
        }
        else if (HoverSlot != null && !IsGap(HoverSlot) && hover && strength > 0.3 && !externalDrag && Cfg.LabelMode != "Never")
            DrawLabel(dc, HoverSlot);
        // what part of the window can be hit: the rest lets clicks through to the windows below
        var area = Rect.Inflate(bar, 10, 10);
        foreach (var sl in Slots) area.Union(Rect.Inflate(sl.Rect, 8, 8));
        if (hover || strength > 0.01 || externalDrag) area.Union(Map(barA0 - 24, 0, barA1 - barA0 + 48, thick));
        if (HideT > 0.5) area.Union(MapRaw(barA0, Math.Max(0, WinShift), barA1 - barA0, 4));
        if (dragging) area = new Rect(0, 0, ActualWidth, ActualHeight);
        host.SetHitArea(area);
        var hs = hover && !dragging ? HoverSlot : null;
        if (hs != notifiedHover) { notifiedHover = hs; host.OnHoverSlot(hs); }
        renderMs += sw.Elapsed.TotalMilliseconds;
    }

    bool Opens(Slot sl) => sl == iconTarget || sl == HoverSlot && hover && !dragging;
    void DrawIcon(DrawingContext dc, Slot sl, Rect r, bool still)
    {
        double size = Math.Max(Cfg.ZoomSize, Cfg.IconSize * 1.15) * (1 - 2 * Inset); // drawn at one size and scaled, or every step of the wave would ask for a picture of its own
        if (sl.Live == null || Math.Abs(sl.Open.X) < 0.004 || LiveIcon.Bin(sl.Symbol == "full", size, InvalidateVisual) == null) { DrawIcon(dc, sl.Image, r, still); return; }
        double z = r.Width * (1 - 2 * Inset) / size; dc.PushTransform(new MatrixTransform(z, 0, 0, z, r.X + r.Width * Inset, r.Y + r.Height * Inset)); LiveIcon.Draw(dc, sl.Live, new Rect(0, 0, size, size), sl.Open.X, sl.Symbol, InvalidateVisual); dc.Pop();
    }
    /// <summary>Draws an icon from the nearest ready-made size; at rest on whole pixels, one to one.</summary>
    void DrawIcon(DrawingContext dc, ImageSource img, Rect r, bool still)
    {
        double k = VisualTreeHelper.GetDpi(this).PixelsPerDip, art = 1 - 2 * Inset; r.Inflate(-r.Width * Inset, -r.Height * Inset);
        int rest = (int)Math.Round(Cfg.IconSize * art * k), largest = (int)Math.Ceiling(Math.Max(Cfg.ZoomSize, Cfg.IconSize * 1.15) * art * k);
        if (still) r = new Rect(Math.Round(r.X * k) / k, Math.Round(r.Y * k) / k, rest / k, rest / k);
        dc.DrawImage(IconLevels.Pick(img, r.Width * k, rest, largest), r);
    }
    double Inset => Math.Clamp(Cfg.IconInset, 0, 0.3);

    static readonly Brush GapHint = Frozen(new SolidColorBrush(Color.FromArgb(28, 255, 255, 255)));

    /// <summary>Separator: thin vertical (or horizontal) line like the macOS divider. Spacer: empty, outlined only while hovered.</summary>
    void DrawGap(DrawingContext dc, Slot sl)
    {
        var r = sl.Rect;
        if (sl.Item.Widget == "Separator")
        {
            var col = glassDark ? Color.FromArgb(69, 255, 255, 255) : labelRim != null ? Color.FromArgb(110, 255, 255, 255) : Color.FromArgb(90, labelFg is SolidColorBrush b ? b.Color.R : (byte)255, 255, 255);
            var pen = gapPen ??= Frozen(new Pen(Frozen(new SolidColorBrush(col)), 1));
            double inset = -1; // as tall as the tiles and a pixel more at each end
            if (Horizontal) dc.DrawLine(pen, new Point(r.X + r.Width / 2, r.Top + inset), new Point(r.X + r.Width / 2, r.Bottom - inset));
            else { dc.DrawLine(pen, new Point(r.Left + inset, r.Y + r.Height / 2), new Point(r.Right - inset, r.Y + r.Height / 2)); }
        }
        else if (hover && strength > 0.3)
            dc.DrawRoundedRectangle(GapHint, null, Rect.Inflate(r, -2, -4), 8, 8);
    }

    /// <summary>Slot rectangle in screen pixels (unhidden position).</summary>
    public Rect ScreenRect(Slot sl) => ToScreen(sl.Rect);
    public Rect BarScreenRect() // resting position: neither hidden nor lifted
    {
        var r = ToScreen(MapRaw(barA0, Cfg.BottomMargin, barA1 - barA0, Cfg.IconSize + 2 * Cfg.Padding));
        if (!r.IsEmpty) { var o = host.ShiftOffsetPx(); r.Offset(-o.X, -o.Y); }
        return r;
    }
    Rect ToScreen(Rect r)
    {
        if (PresentationSource.FromVisual(this) == null) return Rect.Empty;
        return new Rect(PointToScreen(r.TopLeft), PointToScreen(r.BottomRight));
    }

    /// <summary>After the window moved: put the blur backdrop under the bar again without redrawing.</summary>
    public void SyncBackdrop()
    {
        if (!glass || bar.IsEmpty) return;
        var px = ToScreen(bar);
        host.OnBarChanged(px, GlassRadius * (px.Width / Math.Max(1, bar.Width)), HideT < 0.98 && IsVisible);
    }

    double GlassRadius => Math.Max(0, Math.Min(Cfg.CornerRadius, Math.Min(bar.Width, bar.Height) / 2));

    void DrawGlass(DrawingContext dc)
    {
        double r = GlassRadius;
        if (host.LensOn) { dc.DrawRoundedRectangle(HitBrush, null, bar, r, r); SyncBackdrop(); return; } // the glass below draws itself, colour and edges too
        dc.DrawRoundedRectangle(bgBrush, null, bar, r, r);          // tint over the blurred backdrop
        dc.DrawRoundedRectangle(glassSheen, null, bar, r, r);       // specular sheen
        dc.DrawRoundedRectangle(null, glassOuter, Rect.Inflate(bar, 0.5, 0.5), r + 0.5, r + 0.5);
        dc.DrawRoundedRectangle(null, glassRim, Rect.Inflate(bar, -0.7, -0.7), Math.Max(0, r - 0.7), Math.Max(0, r - 0.7)); // lit rim
        var px = ToScreen(bar);
        host.OnBarChanged(px, r * (px.Width / Math.Max(1, bar.Width)), HideT < 0.98 && IsVisible);
    }

    FormattedText labelText; string labelFor; Geometry pill; (double w, double h, double tip) pillFor;
    const double Tail = 6;

    void DrawLabel(DrawingContext dc, Slot sl)
    {
        var text = sl.DynLabel ?? sl.Item.Label ?? "";
        if (labelText == null || labelFor != text)
        {
            labelFor = text; labelText = new FormattedText(text, System.Globalization.CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight, tf, Math.Max(6, Cfg.FontSize), labelFg, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        }
        var ft = labelText; var r = sl.Rect; double art = r.Width * Inset;
        double bw = Math.Round(ft.Width + 26), bh = Math.Round(ft.Height + 10), gap = Math.Max(Tail + 2, 21 - art); // 21 from the picture itself, not from its tile
        Point o = Edge switch
        {
            "Top" => new Point(r.X + r.Width / 2 - bw / 2, r.Bottom + gap),
            "Left" => new Point(r.Right + gap, r.Y + r.Height / 2 - bh / 2),
            "Right" => new Point(r.Left - gap - bw, r.Y + r.Height / 2 - bh / 2),
            _ => new Point(r.X + r.Width / 2 - bw / 2, r.Top - gap - bh),
        };
        o.X = Math.Clamp(o.X, 2, Math.Max(2, ActualWidth - bw - 2));
        o.Y = Math.Clamp(o.Y, 2, Math.Max(2, ActualHeight - bh - 2));
        double tip = Math.Round(Horizontal ? r.X + r.Width / 2 - o.X : r.Y + r.Height / 2 - o.Y);
        if (pill == null || pillFor != (bw, bh, tip)) { pill = Pill(bw, bh, tip, Edge); pillFor = (bw, bh, tip); }
        dc.PushOpacity(Math.Clamp((strength - 0.3) / 0.5, 0, 1));
        dc.PushTransform(new TranslateTransform(o.X, o.Y));
        dc.DrawGeometry(labelBg, Cfg.LabelBorder ? labelRim : null, pill);
        dc.DrawText(ft, new Point((bw - ft.Width) / 2, (bh - ft.Height) / 2));
        dc.Pop(); dc.Pop();
    }

    /// <summary>A rounded label with a small tail toward its icon.</summary>
    static Geometry Pill(double w, double h, double tip, string edge)
    {
        bool side = edge is "Left" or "Right"; double rad = Math.Min(w, h) / 2, half = 8;
        var body = new RectangleGeometry(new Rect(0, 0, w, h), rad, rad);
        // drawn for a label above its icon (tail down), then turned to the side where the icon is
        double len = side ? h : w, thick = side ? w : h; tip = side ? len / 2 : Math.Clamp(tip, rad + half, Math.Max(rad + half, len - rad - half)); if (side) half = Math.Min(half, len / 2 - 4);
        Point P(double a, double d) => edge switch { "Top" => new Point(a, -d), "Left" => new Point(-d, a), "Right" => new Point(thick + d, a), _ => new Point(a, thick + d) };
        var tail = new StreamGeometry();
        using (var c = tail.Open())
        {
            c.BeginFigure(P(tip - half, -1), true, true); c.LineTo(P(tip - half, 0), true, true);
            c.BezierTo(P(tip - half * 0.45, 0), P(tip - half * 0.3, Tail), P(tip, Tail), true, true);
            c.BezierTo(P(tip + half * 0.3, Tail), P(tip + half * 0.45, 0), P(tip + half, 0), true, true);
            c.LineTo(P(tip + half, -1), true, true);
        }
        var g = Geometry.Combine(body, tail, GeometryCombineMode.Union, null, 0.05, ToleranceType.Absolute); g.Freeze(); return g;
    }

    Slot SlotAt(double a, double d)
    {
        double half = Cfg.Spacing / 2;
        foreach (var sl in Slots)
        {
            if (dragging && sl == pressSlot) continue;
            double depth = Math.Max(sl.Len, Cfg.IconSize);
            if (a >= sl.A - half && a < sl.A + sl.Len + half && d <= Cfg.BottomMargin + Cfg.Padding + depth + 12) return sl;
        }
        return null;
    }
    /// <summary>The dock wakes only when the mouse is on the icons themselves, and lets go as soon as it is above them.</summary>
    bool Near(Point p)
    {
        if (dragging || pressSlot != null || externalDrag) return true; double a = Along(p), d = Depth(p), h = Cfg.IconSize; if (a < barA0 || a > barA1) return false;
        if (hover) foreach (var sl in Slots) if (a >= sl.A - Cfg.Spacing / 2 && a < sl.A + sl.Len + Cfg.Spacing / 2) { h = Math.Max(h, IsGap(sl) ? 0 : sl.Len) + 4; break; }
        return d <= Cfg.BottomMargin + Cfg.Padding + h;
    }
    Slot SlotAt(Point p) => SlotAt(Along(p), Depth(p));

    int ComputeInsert(double a)
    {
        var vis = Slots.Where(x => !(dragging && x == pressSlot)).ToList();
        double sp = Cfg.Spacing, total = vis.Sum(BaseW) + Cfg.IconSize + sp * vis.Count;
        double bp = BaseStart(total);
        int idx = 0;
        foreach (var v in vis) { if (a > bp + BaseW(v) / 2) idx++; bp += BaseW(v) + sp; }
        return idx;
    }

    // ---------- mouse ----------
    void Track(Point p)
    {
        if (strength < 0.05 && !hover) smoothA = Along(p); // no sweep-in from the old position
        mouseA = Along(p); mouseD = Depth(p);
        hover = true;
        Kick();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        if (!Near(p)) { if (hover) { hover = false; HoverSlot = null; Kick(); InvalidateVisual(); } return; }
        Track(p);
        if (pressSlot != null && !dragging && !Cfg.Locked && (p - pressPt).Length > 6) dragging = true;
        if (dragging) { dragPt = p; insertIndex = ComputeInsert(Along(p)); }
        HoverSlot = dragging ? null : SlotAt(p);
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        if (IsMouseCaptured) return;
        hover = false; HoverSlot = null; Kick();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        var p = e.GetPosition(this);
        host.NotePress(); pressSlot = SlotAt(p); pressPt = p;
        if (pressSlot != null) CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        var p = e.GetPosition(this);
        var ps = pressSlot;
        bool wasDrag = dragging;
        pressSlot = null; dragging = false;
        ReleaseMouseCapture();
        if (ps != null)
        {
            if (wasDrag)
            {
                if (Depth(p) > (Horizontal ? ActualHeight : ActualWidth)) host.RemoveItem(ps);
                else host.MoveItem(ps, insertIndex);
            }
            else if (SlotAt(p) == ps) host.OnSlotClick(ps);
        }
        insertIndex = -1;
        if (!IsMouseOver) { hover = false; HoverSlot = null; }
        Kick();
        e.Handled = true;
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle) // middle click = always a new instance
        {
            var sl = SlotAt(e.GetPosition(this));
            if (sl != null) host.Launch(sl);
            e.Handled = true;
        }
        base.OnMouseUp(e);
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        host.ShowMenu(SlotAt(e.GetPosition(this)));
        e.Handled = true;
    }

    // ---------- external drag & drop ----------
    static string[] Files(DragEventArgs e) => e.Data.GetDataPresent(DataFormats.FileDrop) ? (string[])e.Data.GetData(DataFormats.FileDrop) : null;

    /// <summary>A link dragged from a browser (address bar, tab or a link on a page).</summary>
    static string Link(DragEventArgs e)
    {
        try
        {
            foreach (var fmt in new[] { "UniformResourceLocatorW", "UniformResourceLocator", DataFormats.UnicodeText, DataFormats.Text })
            {
                if (!e.Data.GetDataPresent(fmt)) continue;
                var o = e.Data.GetData(fmt);
                string s = o switch
                {
                    string str => str,
                    MemoryStream ms => fmt.EndsWith("W") ? System.Text.Encoding.Unicode.GetString(ms.ToArray()) : System.Text.Encoding.Default.GetString(ms.ToArray()),
                    _ => null,
                };
                s = s?.Split('\0', '\r', '\n')[0].Trim();
                if (DockWindow.IsUrl(s)) return s;
            }
        }
        catch { }
        return null;
    }

    void UpdateDrop(DragEventArgs e)
    {
        var files = Files(e);
        if ((files == null || files.Length == 0) && Link(e) is string lk) files = new[] { lk };
        if (Cfg.Locked) files = null;
        if (files == null || files.Length == 0) { e.Effects = DragDropEffects.None; e.Handled = true; return; }
        var p = e.GetPosition(this);
        externalDrag = true;
        Track(p);
        iconTarget = null;
        if (files.Length == 1 && IconLoader.IsImageFile(files[0]))
        {
            var sl = SlotAt(p);
            double a = Along(p);
            if (sl != null && a > sl.A + sl.Len * 0.2 && a < sl.A + sl.Len * 0.8) iconTarget = sl;
        }
        insertIndex = iconTarget == null ? ComputeInsert(Along(p)) : -1;
        e.Effects = DragDropEffects.Copy | DragDropEffects.Link;
        e.Handled = true;
        InvalidateVisual();
    }

    protected override void OnDragEnter(DragEventArgs e) => UpdateDrop(e);
    protected override void OnDragOver(DragEventArgs e) => UpdateDrop(e);
    protected override void OnDragLeave(DragEventArgs e)
    {
        externalDrag = false; iconTarget = null; insertIndex = -1; hover = false; Kick();
    }
    protected override void OnDrop(DragEventArgs e)
    {
        var files = Files(e);
        var target = iconTarget; int idx = insertIndex;
        externalDrag = false; iconTarget = null; insertIndex = -1;
        if (files == null && Link(e) is string url) { if (!Cfg.Locked) host.AddLink(url, null, idx); }
        else if (files != null && !Cfg.Locked) host.HandleDrop(files, target, idx);
        Kick();
        e.Handled = true;
    }

    // ---------- test hook ----------
    /// <summary>Test: the pointer goes there and back along the dock, 4 s each way, as if moved by hand.</summary>
    public void Sweep()
    {
        var w = System.Diagnostics.Stopwatch.StartNew();
        CompositionTarget.Rendering += (_, _) =>
        {
            double total = Slots.Sum(BaseW) + Math.Max(0, Slots.Count - 1) * Cfg.Spacing, f = 0.5 - 0.5 * Math.Cos(w.Elapsed.TotalSeconds * Math.PI / 4);
            mouseA = BaseStart(total) + f * total; mouseD = Cfg.BottomMargin + Cfg.Padding + Cfg.IconSize / 2; hover = true; Kick();
        };
    }

    public void ForceHover(double fraction)
    {
        int n = Slots.Count;
        double total = Slots.Sum(BaseW) + Math.Max(0, n - 1) * Cfg.Spacing;
        mouseA = smoothA = BaseStart(total) + fraction * total;
        mouseD = Cfg.BottomMargin + Cfg.Padding + Cfg.IconSize / 2;
        hover = true; strength = 1;
        InvalidateVisual();
    }
}
