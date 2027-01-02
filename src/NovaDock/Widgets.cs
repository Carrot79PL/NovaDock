using System.Globalization;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;

namespace NovaDock;

/// <summary>Live tiles drawn as vectors (DrawingImage): sharp at every zoom level.</summary>
static class WidgetArt
{
    static readonly CultureInfo PL = new("pl-PL");
    static readonly Typeface Bold = new(AppleFont.Ui, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    static readonly Typeface Semi = new(AppleFont.Ui, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    static ImageSource Make(Action<DrawingContext> draw)
    {
        var g = new DrawingGroup();
        using (var dc = g.Open())
        {
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 256, 256)); // fixed bounds
            draw(dc);
        }
        // rasterize once per update: drawing a cached bitmap each frame is far cheaper than re-tessellating vectors
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen()) dc.DrawDrawing(g);
        var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(256, 256, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        rtb.Freeze();
        return rtb;
    }

    static void Tile(DrawingContext dc, Color a, Color b) =>
        dc.DrawRoundedRectangle(new LinearGradientBrush(a, b, 90), null, new Rect(16, 16, 224, 224), 52, 52);

    static void Text(DrawingContext dc, string t, double size, Brush br, Typeface tf, double cx, double cy)
    {
        var ft = new FormattedText(t, PL, FlowDirection.LeftToRight, tf, size, br, 1.0);
        dc.DrawText(ft, new Point(cx - ft.Width / 2, cy - ft.Height / 2));
    }

    public static ImageSource Clock(DateTime now)
    {
        return Make(dc =>
        {
            Tile(dc, Color.FromRgb(0x3A, 0x3F, 0x4D), Color.FromRgb(0x16, 0x18, 0x1F));
            var c = new Point(128, 128);
            dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(0xF7, 0xF7, 0xF9)), null, c, 92, 92);
            var tick = new Pen(new SolidColorBrush(Color.FromRgb(0x50, 0x55, 0x60)), 5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            for (int i = 0; i < 12; i++)
            {
                double a = i * Math.PI / 6, r1 = i % 3 == 0 ? 68 : 76;
                dc.DrawLine(tick, P(c, a, r1), P(c, a, 82));
            }
            double h = (now.Hour % 12 + now.Minute / 60.0) * Math.PI / 6, m = (now.Minute + now.Second / 60.0) * Math.PI / 30, s = now.Second * Math.PI / 30;
            var dark = new SolidColorBrush(Color.FromRgb(0x1C, 0x1F, 0x26));
            dc.DrawLine(new Pen(dark, 11) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, c, P(c, h, 48));
            dc.DrawLine(new Pen(dark, 7) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, c, P(c, m, 72));
            var orange = new SolidColorBrush(Color.FromRgb(0xFF, 0x6A, 0x2B));
            dc.DrawLine(new Pen(orange, 3.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, P(c, s + Math.PI, 18), P(c, s, 80)); // second hand
            dc.DrawEllipse(orange, null, c, 8, 8);
        });
    }

    static Point P(Point c, double ang, double r) => new(c.X + Math.Sin(ang) * r, c.Y - Math.Cos(ang) * r);

    public static ImageSource Calendar(DateTime d)
    {
        return Make(dc =>
        {
            dc.DrawRoundedRectangle(Brushes.White, null, new Rect(16, 16, 224, 224), 52, 52);
            var head = new RectangleGeometry(new Rect(16, 16, 224, 70));
            dc.PushClip(new RectangleGeometry(new Rect(16, 16, 224, 224), 52, 52));
            dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(0xE5, 0x3E, 0x3E)), null, head);
            dc.Pop();
            Text(dc, d.ToString("MMM", PL).TrimEnd('.').ToUpper(PL), 40, Brushes.White, Bold, 128, 52);
            Text(dc, d.Day.ToString(), 104, new SolidColorBrush(Color.FromRgb(0x1C, 0x1F, 0x26)), Bold, 128, 150);
            Text(dc, d.ToString("dddd", PL), 26, new SolidColorBrush(Color.FromRgb(0x80, 0x85, 0x90)), Semi, 128, 212);
        });
    }

    public static ImageSource Gauge(string caption, double pct, string sub = null)
    {
        return Make(dc =>
        {
            Tile(dc, Color.FromRgb(0x2E, 0x33, 0x40), Color.FromRgb(0x14, 0x16, 0x1C));
            var c = new Point(128, 120);
            dc.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)), 18), c, 76, 76);
            var col = pct < 60 ? Color.FromRgb(0x3D, 0xD6, 0x8C) : pct < 85 ? Color.FromRgb(0xFF, 0xB0, 0x3D) : Color.FromRgb(0xFF, 0x4D, 0x4D);
            double frac = Math.Clamp(pct / 100, 0.001, 0.999), a = frac * 2 * Math.PI;
            var fig = new PathFigure { StartPoint = P(c, 0, 76) };
            fig.Segments.Add(new ArcSegment(P(c, a, 76), new Size(76, 76), 0, frac > 0.5, SweepDirection.Clockwise, true));
            dc.DrawGeometry(null, new Pen(new SolidColorBrush(col), 18) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, new PathGeometry(new[] { fig }));
            Text(dc, $"{pct:0}%", sub == null ? 50 : 44, Brushes.White, Bold, 128, sub == null ? 116 : 104);
            if (sub == null) Text(dc, caption, 26, new SolidColorBrush(Color.FromRgb(0xB8, 0xBD, 0xC8)), Semi, 128, 218);
            else
            {
                Text(dc, sub, 24, new SolidColorBrush(Color.FromRgb(0x9F, 0xD8, 0xFF)), Semi, 128, 146);          // e.g. clock speed, inside the ring under the percentage
                Text(dc, caption, 26, new SolidColorBrush(Color.FromRgb(0xB8, 0xBD, 0xC8)), Semi, 128, 218);
            }
        });
    }

    /// <summary>Up to four devices as rings, like the widget on a phone; one device gets the whole tile with its percentage.</summary>
    public static ImageSource Batteries(IReadOnlyList<Battery> all)
    {
        return Make(dc =>
        {
            Tile(dc, Color.FromRgb(0x2E, 0x33, 0x40), Color.FromRgb(0x14, 0x16, 0x1C));
            var gf = new Typeface(new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal); int n = Math.Min(4, all.Count);
            if (n == 0) { Text(dc, "\uE83F", 96, new SolidColorBrush(Color.FromArgb(120, 255, 255, 255)), gf, 128, 128); return; }
            for (int i = 0; i < n; i++)
            {
                var b = all[i]; double r = n == 1 ? 76 : n == 2 ? 42 : 38, w = n == 1 ? 18 : 11; var c = n == 1 ? new Point(128, 128) : n == 2 ? new Point(76 + i * 104, 108) : n == 3 && i == 2 ? new Point(128, 178) : new Point(78 + i % 2 * 100, 78 + i / 2 * 100);
                dc.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)), w), c, r, r);
                double frac = Math.Clamp(b.Percent / 100.0, 0.03, 0.999), a = frac * 2 * Math.PI; var fig = new PathFigure { StartPoint = P(c, 0, r) }; fig.Segments.Add(new ArcSegment(P(c, a, r), new Size(r, r), 0, frac > 0.5, SweepDirection.Clockwise, true));
                dc.DrawGeometry(null, new Pen(Ring.For(b), w) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, new PathGeometry(new[] { fig }));
                var g = b.Charging ? "\uE945" : b.Glyph; string t = b.Percent < 0 ? "?" : b.Percent == 0 ? "<10%" : b.Percent + "%";
                if (n == 1) { Text(dc, g, 52, Brushes.White, gf, c.X, c.Y - 18); Text(dc, t, 36, Brushes.White, Bold, c.X, c.Y + 34); }
                else { Text(dc, g, n == 2 ? 40 : 36, Brushes.White, gf, c.X, c.Y); if (n == 2) Text(dc, t, 34, Brushes.White, Bold, c.X, 196); }
            }
        });
    }

    /// <param name="day">true/false from the forecast (sun or moon); null = guess from the clock</param>
    public static ImageSource Weather(int code, double? temp, bool? day = null)
    {
        return Make(dc =>
        {
            bool night = !(day ?? DateTime.Now.Hour is >= 6 and < 20);
            bool gloomy = code is 3 or 45 or 48 or >= 51;
            var top = night ? Color.FromRgb(0x2A, 0x3A, 0x6A) : gloomy ? Color.FromRgb(0x7D, 0x93, 0xB2) : Color.FromRgb(0x4A, 0xA3, 0xF0);
            var bot = night ? Color.FromRgb(0x10, 0x16, 0x30) : gloomy ? Color.FromRgb(0x3E, 0x52, 0x70) : Color.FromRgb(0x1D, 0x5F, 0xC9);
            if (code >= 95) { top = night ? Color.FromRgb(0x2C, 0x26, 0x48) : Color.FromRgb(0x55, 0x52, 0x78); bot = Color.FromRgb(0x1A, 0x16, 0x2E); }
            Tile(dc, top, bot);
            bool bare = temp is double.NaN; Symbol(dc, code, night, new Point(128, bare ? 118 : code is 45 or 48 or >= 51 ? 76 : 98)); // falling weather needs room above the temperature
            if (!bare) Text(dc, temp.HasValue ? $"{Math.Round(temp.Value):0}°" : "…", 62, Brushes.White, Bold, 128, 192);
        });
    }

    public static void WeatherSheet(string path)
    {
        int[] codes = { 0, 1, 2, 3, 45, 48, 51, 53, 55, 56, 57, 61, 63, 65, 66, 67, 71, 73, 75, 77, 80, 81, 82, 85, 86, 95, 96, 99 };
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 14 * 140, 4 * 160));
            for (int i = 0; i < codes.Length; i++)
                for (int n = 0; n < 2; n++)
                {
                    double x = (i % 14) * 140 + 6, y = (i / 14 * 2 + n) * 160 + 4;
                    dc.DrawImage(Weather(codes[i], 5, n == 0), new Rect(x, y, 128, 128));
                    var ft = new FormattedText($"{codes[i]} {WeatherText(codes[i])}", System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 10, Brushes.Black, 1);
                    ft.MaxTextWidth = 136; dc.DrawText(ft, new Point(x, y + 130));
                }
        }
        var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap(14 * 140, 4 * 160, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(dv);
        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder(); enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
        using var fs = System.IO.File.Create(path); enc.Save(fs);
    }

    static void Symbol(DrawingContext dc, int code, bool night, Point c)
    {
        var sun = new SolidColorBrush(Color.FromRgb(0xFF, 0xD3, 0x4D));
        var cloudW = new SolidColorBrush(Color.FromRgb(0xF2, 0xF5, 0xFA));
        var cloudG = new SolidColorBrush(Color.FromRgb(0xB4, 0xBE, 0xCE));
        var cloudD = new SolidColorBrush(Color.FromRgb(0x7E, 0x88, 0x9C));
        var rain = new SolidColorBrush(Color.FromRgb(0x8C, 0xCF, 0xFF));
        var ice = new SolidColorBrush(Color.FromRgb(0xD8, 0xF3, 0xFF));
        Pen RP(Brush b, double w) => new(b, w) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };

        void Cloud(double dx, double dy, double k, Brush b)
        {
            dc.DrawEllipse(b, null, new Point(c.X - 22 * k + dx, c.Y + 8 * k + dy), 26 * k, 22 * k);
            dc.DrawEllipse(b, null, new Point(c.X + 4 * k + dx, c.Y - 6 * k + dy), 32 * k, 30 * k);
            dc.DrawEllipse(b, null, new Point(c.X + 30 * k + dx, c.Y + 10 * k + dy), 24 * k, 20 * k);
            dc.DrawRectangle(b, null, new Rect(c.X - 22 * k + dx, c.Y + 8 * k + dy, 52 * k, 22 * k));
        }
        void Stars()
        {
            var st = new SolidColorBrush(Color.FromArgb(230, 255, 255, 255));
            foreach (var (x, y, r) in new[] { (-48.0, -40.0, 3.5), (44.0, -46.0, 2.5), (52.0, 4.0, 3.0), (-54.0, 14.0, 2.2), (20.0, -58.0, 2.0) })
                dc.DrawEllipse(st, null, new Point(c.X + x, c.Y + y), r, r);
        }
        void Orb(double dx, double dy, double r)
        {
            var o = new Point(c.X + dx, c.Y + dy);
            if (night)
            {
                // crescent moon: a full disc with a bite taken out of it
                var moon = new CombinedGeometry(GeometryCombineMode.Exclude, new EllipseGeometry(o, r, r), new EllipseGeometry(new Point(o.X + r * 0.55, o.Y - r * 0.35), r * 0.85, r * 0.85));
                dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(0xF4, 0xEE, 0xC8)), null, moon);
                return;
            }
            var p = RP(sun, 7);
            for (int i = 0; i < 8; i++) { double a = i * Math.PI / 4; dc.DrawLine(p, P(o, a, r + 9), P(o, a, r + 20)); }
            dc.DrawEllipse(sun, null, o, r, r);
        }
        void Flake(double x, double y, double s, Brush b)
        {
            var p = RP(b, 3.2);
            for (int i = 0; i < 3; i++) { double a = i * Math.PI / 3 + Math.PI / 6; var o = new Point(x, y); dc.DrawLine(p, P(o, a, s), P(o, a + Math.PI, s)); }
        }
        // n items under the cloud: 'r' rain streak, 'd' drizzle dot, 's' snowflake, 'g' snow grain, 'h' hail, 'i' freezing drop
        void Fall(string kinds, int n)
        {
            for (int i = 0; i < n; i++)
            {
                double x = c.X - (n - 1) * 11 + i * 22, y = c.Y + 38 + (i % 2) * 10;
                switch (kinds[i % kinds.Length])
                {
                    case 'r': dc.DrawLine(RP(rain, 5), new Point(x + 5, y), new Point(x - 5, y + 18)); break;
                    case 'd': dc.DrawEllipse(rain, null, new Point(x, y + 6), 3.5, 4.5); break;
                    case 's': Flake(x, y + 8, 9, Brushes.White); break;
                    case 'g': dc.DrawEllipse(Brushes.White, null, new Point(x, y + 6), 4, 4); break;
                    case 'h': dc.DrawEllipse(ice, new Pen(Brushes.White, 2), new Point(x, y + 8), 6.5, 6.5); break;
                    case 'i': dc.DrawLine(RP(ice, 5), new Point(x + 4, y), new Point(x - 4, y + 14)); Flake(x + 1, y + 24, 5, ice); break;
                }
            }
        }
        void Bolt(double dx, double dy)
        {
            double x = c.X + dx, y = c.Y + dy;
            dc.DrawGeometry(sun, new Pen(new SolidColorBrush(Color.FromRgb(0xFF, 0xA8, 0x00)), 1.5),
                Geometry.Parse($"M {x + 6},{y} L {x - 12},{y + 30} L {x + 1},{y + 30} L {x - 8},{y + 54} L {x + 18},{y + 20} L {x + 5},{y + 20} Z"));
        }
        void Fog(double y0, int lines, Brush b)
        {
            var p = RP(b, 7);
            for (int i = 0; i < lines; i++) dc.DrawLine(p, new Point(c.X - 50 + (i % 2) * 12, y0 + i * 17), new Point(c.X + 44 + (i % 2) * 8, y0 + i * 17));
        }

        switch (code)
        {
            case 0: if (night) Stars(); Orb(0, 0, 34); break;
            case 1: if (night) Stars(); Orb(-8, -8, 32); Cloud(26, 24, 0.5, cloudW); break;
            case 2: Orb(-18, -16, 26); Cloud(10, 10, 0.8, cloudW); break;
            case 3: Cloud(-14, -14, 0.7, cloudG); Cloud(6, 6, 0.9, cloudW); break;
            case 45: Cloud(0, -24, 0.8, cloudG); Fog(c.Y + 14, 3, cloudW); break;
            case 48: Cloud(0, -24, 0.8, cloudG); Fog(c.Y + 14, 3, cloudW); Flake(c.X + 44, c.Y - 38, 9, ice); break;   // rime fog
            case 51: Cloud(0, -12, 0.95, cloudW); Fall("d", 2); break;
            case 53: Cloud(0, -12, 0.95, cloudW); Fall("d", 3); break;
            case 55: Cloud(0, -12, 0.95, cloudG); Fall("d", 5); break;
            case 56 or 57: Cloud(0, -12, 0.95, cloudG); Fall("di", code == 56 ? 2 : 4); break;   // freezing drizzle
            case 61: Cloud(0, -12, 0.95, cloudW); Fall("r", 2); break;
            case 63: Cloud(0, -12, 0.95, cloudG); Fall("r", 3); break;
            case 65: Cloud(0, -12, 0.95, cloudD); Fall("r", 5); break;
            case 66 or 67: Cloud(0, -12, 0.95, cloudG); Fall("ri", code == 66 ? 2 : 4); break;   // freezing rain
            case 71: Cloud(0, -12, 0.95, cloudW); Fall("s", 2); break;
            case 73: Cloud(0, -12, 0.95, cloudW); Fall("s", 3); break;
            case 75: Cloud(0, -12, 0.95, cloudG); Fall("s", 5); break;
            case 77: Cloud(0, -12, 0.95, cloudW); Fall("g", 5); break;   // snow grains
            case 80 or 81 or 82: Orb(-26, -24, 22); Cloud(8, -6, 0.85, code == 82 ? cloudD : cloudW); Fall("r", code - 78); break;   // showers
            case 85 or 86: Orb(-26, -24, 22); Cloud(8, -6, 0.85, cloudW); Fall("s", code == 85 ? 2 : 4); break;   // snow showers
            case 95: Cloud(0, -14, 0.95, cloudD); Bolt(2, 14); Fall("r", 2); break;
            case 96 or 99: Cloud(0, -14, 0.95, cloudD); Bolt(2, 14); Fall("h", code == 96 ? 2 : 4); break;   // storm with hail
            default: Cloud(0, -12, 0.95, cloudW); Fall("r", 3); break;
        }
    }

    public static string WeatherText(int code) => code switch
    {
        0 => "bezchmurnie", 1 => "przeważnie pogodnie", 2 => "częściowe zachmurzenie", 3 => "pochmurno",
        45 => "mgła", 48 => "mgła osadzająca szadź",
        51 => "lekka mżawka", 53 => "mżawka", 55 => "gęsta mżawka", 56 => "marznąca mżawka", 57 => "gęsta marznąca mżawka",
        61 => "lekki deszcz", 63 => "deszcz", 65 => "ulewa", 66 => "marznący deszcz", 67 => "silny marznący deszcz",
        71 => "lekki śnieg", 73 => "śnieg", 75 => "intensywny śnieg", 77 => "ziarna śniegu",
        80 => "przelotny deszcz", 81 => "przelotne opady deszczu", 82 => "gwałtowne ulewy",
        85 => "przelotny śnieg", 86 => "silne opady śniegu przelotne",
        95 => "burza", 96 => "burza z gradem", 99 => "silna burza z gradem", _ => "—"
    };
}
static class SysStats
{
    static ulong lastIdle, lastTotal;

    static double ghz; static bool ghzStarted;
    /// <summary>Current CPU clock in GHz (base clock x "% Processor Performance"), refreshed every 2 s off the UI thread; 0 until known.</summary>
    static long ghzAsked;
    public static double CpuGhz()
    {
        Volatile.Write(ref ghzAsked, Environment.TickCount64);
        if (!ghzStarted)
        {
            ghzStarted = true;
            new Thread(() =>
            {
                try
                {
                    using var s = new System.Management.ManagementObjectSearcher(
                        "SELECT PercentProcessorPerformance, ProcessorFrequency FROM Win32_PerfFormattedData_Counters_ProcessorInformation WHERE Name='_Total'");
                    while (true)
                    {
                        if (Environment.TickCount64 - Volatile.Read(ref ghzAsked) > 6000) { Thread.Sleep(1000); continue; } // nobody looks: a game runs, or the widget is gone
                        foreach (System.Management.ManagementObject o in s.Get())
                        {
                            double perf = Convert.ToDouble(o["PercentProcessorPerformance"]), mhz = Convert.ToDouble(o["ProcessorFrequency"]);
                            if (mhz > 0 && perf > 0) ghz = mhz * perf / 100 / 1000;
                            o.Dispose();
                        }
                        Thread.Sleep(2000);
                    }
                }
                catch { }
            }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "cpu clock" }.Start();
        }
        return ghz;
    }

    public static double Cpu()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user)) return 0;
        ulong i = idle, t = kernel + user;
        double r = lastTotal == 0 || t == lastTotal ? 0 : (1 - (double)(i - lastIdle) / (t - lastTotal)) * 100;
        lastIdle = i; lastTotal = t;
        return Math.Clamp(r, 0, 100);
    }

    public static (double pct, double usedGb, double totalGb) Ram()
    {
        var m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        GlobalMemoryStatusEx(ref m);
        double tot = m.ullTotalPhys / 1073741824.0, used = (m.ullTotalPhys - m.ullAvailPhys) / 1073741824.0;
        return (m.dwMemoryLoad, used, tot);
    }

    public static (long count, long bytes) RecycleBin()
    {
        var q = new SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() };
        return SHQueryRecycleBin(null, ref q) == 0 ? (q.i64NumItems, q.i64Size) : (-1, 0);
    }

    /// <summary>For tests: how much the bin holds and what emptying does, so that the real bin is never touched.</summary>
    internal static (long Count, Action Empty)? FakeBin;
    /// <summary>The question and the progress are ours; how far it is, is read from how much is still in the bin. An owner only when it is an ordinary window (not the dock or the desktop).</summary>
    public static async Task EmptyRecycleBin(IntPtr owner)
    {
        long n = FakeBin?.Count ?? RecycleBin().count; if (n == 0) return;
        if (await Question.Ask(owner, n < 0 ? "Opróżnić Kosz?" : n == 1 ? "Czy na pewno chcesz trwale usunąć 1 rzecz z Kosza?" : $"Czy na pewno chcesz trwale usunąć {FileJob.Things(n)} z Kosza?", "Tej operacji nie można cofnąć.", "trash", new Question.Key[] { new("Anuluj"), new("Opróżnij Kosz", true) }, 1, 0) != 1) return;
        if (FakeBin is { } fake) fake.Empty(); else await EmptyNow(owner);
    }
    static Task EmptyNow(IntPtr owner)
    {
        var done = new TaskCompletionSource(); var all = RecycleBin().Item1; var j = new FileJob { Verb = FileVerb.Empty, AllItems = all, Begun = false, CanPause = false, CanStop = false }; if (all > 0) FileProgress.Add(j);
        var t = new Thread(() => { try { SHEmptyRecycleBin(owner, null, 3); } finally { j.Over = true; done.SetResult(); } }) { Name = "empty the bin" }; t.SetApartmentState(ApartmentState.STA); t.Start();
        if (all > 0) Task.Run(async () => { while (!j.Over) { var n = RecycleBin().Item1; if (n >= 0 && n < all) { j.Items = all - n; j.Begun = true; } await Task.Delay(250); } }); return done.Task;
    }

    [StructLayout(LayoutKind.Sequential)] struct MEMORYSTATUSEX { public uint dwLength, dwMemoryLoad; public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual; }
    [StructLayout(LayoutKind.Sequential)] struct SHQUERYRBINFO /* x64: natural alignment, 24 bytes */ { public int cbSize; public long i64Size; public long i64NumItems; }
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHQueryRecycleBin(string root, ref SHQUERYRBINFO info);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHEmptyRecycleBin(IntPtr hwnd, string root, int flags);
}

/// <summary>Open-Meteo (free, no key). Only the city name / coordinates the user typed are sent.</summary>
static class WeatherService
{
    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(10) };
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public record Day(DateTime Date, int Code, double Max, double Min);
    public record Report(double Temp, int Code, List<Day> Days, bool? IsDay = null);

    public static async Task<(string name, double lat, double lon)?> Geocode(string city)
    {
        var url = $"https://geocoding-api.open-meteo.com/v1/search?count=1&language=pl&name={Uri.EscapeDataString(city)}";
        using var doc = JsonDocument.Parse(await http.GetStringAsync(url));
        if (!doc.RootElement.TryGetProperty("results", out var res) || res.GetArrayLength() == 0) return null;
        var r = res[0];
        return (r.GetProperty("name").GetString(), r.GetProperty("latitude").GetDouble(), r.GetProperty("longitude").GetDouble());
    }

    public static async Task<Report> Get(double lat, double lon)
    {
        var url = $"https://api.open-meteo.com/v1/forecast?latitude={lat.ToString(Inv)}&longitude={lon.ToString(Inv)}&current=temperature_2m,weather_code,is_day&daily=weather_code,temperature_2m_max,temperature_2m_min&timezone=auto&forecast_days=5";
        using var doc = JsonDocument.Parse(await http.GetStringAsync(url));
        var cur = doc.RootElement.GetProperty("current");
        var d = doc.RootElement.GetProperty("daily");
        var days = new List<Day>();
        for (int i = 0; i < d.GetProperty("time").GetArrayLength(); i++)
            days.Add(new Day(DateTime.Parse(d.GetProperty("time")[i].GetString(), Inv), d.GetProperty("weather_code")[i].GetInt32(),
                d.GetProperty("temperature_2m_max")[i].GetDouble(), d.GetProperty("temperature_2m_min")[i].GetDouble()));
        return new Report(cur.GetProperty("temperature_2m").GetDouble(), cur.GetProperty("weather_code").GetInt32(), days, cur.TryGetProperty("is_day", out var dd) ? dd.GetInt32() == 1 : null);
    }
}
