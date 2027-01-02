using System.Runtime.InteropServices;
namespace PlexusTapeta;

[StructLayout(LayoutKind.Sequential)] public struct NodeGpu { public float X, Y, R, Coc, Bright, Elong, Dx, Dy; }
[StructLayout(LayoutKind.Sequential)] public struct LinkGpu { public float Ax, Ay, Bx, By, Ya, Yb, Alpha, Th; }

/// <summary>
/// Siec punktow lezaca na pochylonej plaszczyznie. Polozenia sa czysta funkcja czasu, wiec obraz dla danego t jest zawsze taki sam.
/// Jednostki: 1 = 2000 px wzorca na glebokosci Z = 1; horyzont lezy nad kadrem (y = -0.33), co daje slaba perspektywe jak na grafice.
/// </summary>
public sealed class Scene
{
    const double Horizon = -0.33, ZNear = 0.94, ZFar = 2.55, DepthScale = 0.7, MaxReach = 0.195;
    struct Home { public double X, Z, H, Reach, Size; public double Ax, Az, Ah, Px, Pz, Ph, Wx, Wz, Wh; }

    readonly Home[] homes; readonly double halfX;
    readonly double[] x, z, h, sx, sy, yd; readonly int[] order;
    public readonly NodeGpu[] Nodes; public readonly LinkGpu[] Links = new LinkGpu[12000];
    public int NodeCount, LinkCount;

    public Scene(double aspect)
    {
        double wide = Math.Max(1, aspect / (2000 / 1100.0)); halfX = 1.5 * wide;
        int n = (int)(840 * wide); homes = new Home[n]; var rnd = new Random(20270102);
        double R(double a, double b) => a + (b - a) * rnd.NextDouble();
        for (int i = 0; i < n; i++)
        {
            ref var o = ref homes[i];
            if (i > 20 && rnd.NextDouble() < 0.20) { var near = homes[rnd.Next(i)]; o.X = near.X + R(-.035, .035); o.Z = near.Z + R(-.05, .05); o.H = near.H + R(-.03, .03); } // zageszczenia
            else
            {   // z kilku losowych miejsc to najdalsze od sasiadow: rownomierna siec bez dziur
                double best = -1; for (int k = 0; k < 5; k++)
                {
                    double X = R(-halfX, halfX), Z = 1 / (1 / ZFar + (1 / ZNear - 1 / ZFar) * Math.Pow(rnd.NextDouble(), 1.45)), d = 9; for (int j = 0; j < i; j++) d = Math.Min(d, (Math.Pow(homes[j].X - X, 2) + Math.Pow((homes[j].Z - Z) * DepthScale, 2)) / Math.Pow(Z, 1.0));
                    if (d > best) { best = d; o.X = X; o.Z = Z; }
                }
                o.H = R(-.055, .055);
            }
            o.Z = Math.Clamp(o.Z, ZNear, ZFar);
            o.Reach = rnd.NextDouble() < .10 ? R(.05, .11) : R(.125, MaxReach); o.Size = R(.9, 1.1);
            o.Ax = R(.015, .045); o.Az = R(.02, .06); o.Ah = R(.006, .02);
            o.Px = R(0, 6.28); o.Pz = R(0, 6.28); o.Ph = R(0, 6.28); o.Wx = R(.10, .26); o.Wz = R(.10, .24); o.Wh = R(.15, .35);
        }
        x = new double[n]; z = new double[n]; h = new double[n]; sx = new double[n]; sy = new double[n]; yd = new double[n];
        order = Enumerable.Range(0, n).ToArray(); Nodes = new NodeGpu[n];
    }

    public static double Coc(double y) => Math.Max(0, y - .855) * 165 + Math.Max(0, .435 - y) * 290;
    static double Smooth(double a, double b, double v) { v = Math.Clamp((v - a) / (b - a), 0, 1); return v * v * (3 - 2 * v); }
    static double Fog(double y) => (.10 + .90 * Smooth(.18, .60, y)) * (1 - .30 * Smooth(.84, 1.02, y));

    public void Update(double t, double width, double height)
    {
        double px = height / 1100, span = 2 * halfX; int n = homes.Length;
        for (int i = 0; i < n; i++)
        {
            ref var o = ref homes[i];
            double X = o.X + t * .0045 + o.Ax * (Math.Sin(t * o.Wx + o.Px) + .5 * Math.Sin(t * o.Wx * 1.73 + o.Pz));
            X -= span * Math.Floor((X + halfX) / span);
            double Z = o.Z + o.Az * (Math.Sin(t * o.Wz + o.Pz) + .4 * Math.Sin(t * o.Wz * 1.61 + o.Ph));
            double H = o.H + o.Ah * Math.Sin(t * o.Wh + o.Ph) + .020 * Math.Sin(X * 7 + Z * 4 - t * .32) + .012 * Math.Sin(X * -4 + Z * 9 + t * .23); // fala
            x[i] = X; z[i] = Z; h[i] = H;
            double ground = Horizon + (1 - Horizon) / Z, y = ground - H / Z * (2000 / 1100.0);
            sx[i] = width / 2 + X / Z * 2000 * px; sy[i] = y * height; yd[i] = .25 * ground + .75 * y;
        }

        NodeCount = 0;
        for (int i = 0; i < n; i++)
        {
            double coc = Coc(yd[i]), r = 6.9 / z[i] * homes[i].Size, m = (r * 6 + coc) * 1.5 * px;
            if (sx[i] < -m || sx[i] > width + m || sy[i] < -m || sy[i] > height + m) continue;
            // krazki rozciagniete promieniscie jak w szerokim obiektywie
            double dx = (sx[i] - width / 2) / px, dy = (sy[i] / px - 250), len = Math.Max(1, Math.Sqrt(dx * dx + dy * dy));
            Nodes[NodeCount++] = new NodeGpu { X = (float)sx[i], Y = (float)sy[i], R = (float)r, Coc = (float)coc, Bright = (float)Fog(yd[i]), Elong = (float)(1 + .42 * Smooth(150, 1000, len)), Dx = (float)(dx / len), Dy = (float)(dy / len) };
        }

        // przeglad po X: kolejnosc prawie sie nie zmienia miedzy klatkami, wiec sortowanie przez wstawianie jest tanie
        for (int i = 1; i < n; i++) { int k = order[i], j = i - 1; double v = x[k]; while (j >= 0 && x[order[j]] > v) { order[j + 1] = order[j]; j--; } order[j + 1] = k; }
        LinkCount = 0;
        for (int ii = 0; ii < n; ii++)
        {
            int i = order[ii];
            for (int jj = ii + 1; jj < n; jj++)
            {
                int j = order[jj]; double dx = x[j] - x[i]; if (dx > MaxReach) break;
                double reach = Math.Min(homes[i].Reach, homes[j].Reach), dz = (z[j] - z[i]) * DepthScale, dh = h[j] - h[i], d2 = dx * dx + dz * dz + dh * dh;
                if (d2 >= reach * reach) continue;
                double m = 90 * px; if (Math.Max(sx[i], sx[j]) < -m || Math.Min(sx[i], sx[j]) > width + m || Math.Min(sy[i], sy[j]) > height + m || Math.Max(sy[i], sy[j]) < -m) continue;
                double near = 1 - Math.Sqrt(d2) / reach, fade = Smooth(0, .30, near); // polaczenia pojawiaja sie i gasna lagodnie
                uint q = (uint)(Math.Min(i, j) * 73856093 ^ Math.Max(i, j) * 19349663); q ^= q >> 13; q *= 0x5bd1e995; q ^= q >> 15; double rnd = (q & 0xffff) / 65535.0;
                double a = fade * (.14 + .42 * rnd * rnd + .18 * near);
                if (a < .004 || LinkCount == Links.Length) continue;
                Links[LinkCount++] = new LinkGpu { Ax = (float)sx[i], Ay = (float)sy[i], Bx = (float)sx[j], By = (float)sy[j], Ya = (float)yd[i], Yb = (float)yd[j], Alpha = (float)a, Th = (float)(1.2 / ((z[i] + z[j]) * .5) * (.85 + .5 * rnd)) };
            }
        }
    }
}
