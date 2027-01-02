namespace NovaDock;

/// <summary>Plain arithmetic behind the dock, free of WPF so that it can be tested on its own.</summary>
public static class Shrink
{
    /// <summary>Averages a premultiplied 32-bit picture down to n × n (every source pixel counts by the area it covers).</summary>
    public static byte[] Area(byte[] src, int w, int h, int n)
    {
        var (x0, wx) = Spans(w, n); var (y0, wy) = Spans(h, n);
        var mid = new float[n * h * 4]; // first along the rows, then down the columns
        for (int y = 0; y < h; y++)
            for (int x = 0; x < n; x++)
            {
                float a = 0, b = 0, c = 0, d = 0; int o = (y * w + x0[x]) * 4; var ws = wx[x];
                for (int i = 0; i < ws.Length; i++, o += 4) { float k = ws[i]; a += src[o] * k; b += src[o + 1] * k; c += src[o + 2] * k; d += src[o + 3] * k; }
                int t = (y * n + x) * 4; mid[t] = a; mid[t + 1] = b; mid[t + 2] = c; mid[t + 3] = d;
            }
        var res = new byte[n * n * 4]; var row = new float[n * 4];
        for (int y = 0; y < n; y++)
        {
            Array.Clear(row); var ws = wy[y];
            for (int i = 0; i < ws.Length; i++) { float k = ws[i]; int o = (y0[y] + i) * n * 4; for (int x = 0; x < row.Length; x++) row[x] += mid[o + x] * k; }
            int t = y * n * 4; for (int x = 0; x < row.Length; x++) res[t + x] = (byte)Math.Clamp((int)(row[x] + 0.5f), 0, 255);
        }
        return res;
    }

    static (int[], float[][]) Spans(int from, int to)
    {
        var first = new int[to]; var weights = new float[to][]; double step = (double)from / to;
        for (int i = 0; i < to; i++)
        {
            double a = i * step, b = Math.Min(from, a + step); int s = (int)a, e = Math.Clamp((int)Math.Ceiling(b - 1e-9), s + 1, from);
            var k = new float[e - s]; for (int j = s; j < e; j++) k[j - s] = (float)((Math.Min(b, j + 1) - Math.Max(a, j)) / (b - a));
            first[i] = s; weights[i] = k;
        }
        return (first, weights);
    }

    /// <summary>The ready-made sizes of an icon: the resting size exactly, then steps of a quarter up to the largest one needed.</summary>
    public static List<int> Sizes(int rest, int largest)
    {
        var l = new List<int> { Math.Max(1, rest) };
        while (l[^1] < largest) l.Add(Math.Min(largest, Math.Max(l[^1] + 1, (int)Math.Ceiling(l[^1] * 1.25))));
        return l;
    }

    /// <summary>The wave of macOS 27.4, measured: how much of the full magnification an icon gets, d and range in the same unit.</summary>
    public static double Wave(double d, double range) => Math.Abs(d) < range ? Math.Cos(Math.Abs(d) / range * Math.PI / 2) : 0;
}
