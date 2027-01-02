namespace NovaDock;

/// <summary>
/// The wave of the dock the way macOS has it: the room that the icons take when they grow is made on the side of the mouse, and the opposite end stays in its place. With the mouse at one end that is so to the
/// point; on the way to the middle the other end takes its share little by little, and in the middle both have the same. The wave is always highest right under the mouse.
/// </summary>
static class DockWave
{
    /// <summary>Sets the sizes and gives back where the first icon begins.</summary>
    /// <param name="rest">sizes at rest</param><param name="still">true: does not grow (gaps and lines)</param><param name="start">where the first icon begins at rest</param><param name="grow">how much an icon right under the mouse grows</param>
    /// <param name="before">free room before the dock at rest, and after it: an end must not be pushed off the screen</param><param name="focus">the place under the mouse, counted in the dock at rest</param>
    public static double Lay(double[] rest, bool[] still, double sp, double start, double mouse, double reach, double grow, double before, double after, double[] size, out double focus)
    {
        int n = rest.Length; double total = 0; for (int i = 0; i < n; i++) total += rest[i] + (i < n - 1 ? sp : 0); double end = start + total; focus = mouse; if (n == 0) return start;
        // sizes for a wave around u; gives back how far u lies from the first icon when they have grown
        double Grow(double u, out double all)
        {
            double bp = start, z = 0, under = double.NaN; all = 0;
            for (int i = 0; i < n; i++) { size[i] = still[i] ? rest[i] : rest[i] + grow * Shrink.Wave(u - (bp + rest[i] / 2), reach); double gap = i < n - 1 ? sp : 0, lb = rest[i] + gap, lz = size[i] + gap; if (double.IsNaN(under) && u < bp + lb) under = z + (u - bp) / lb * lz; bp += lb; z += lz; all += size[i] - rest[i]; }
            return double.IsNaN(under) ? z : under;
        }
        // The share of the far end: none with the mouse at the resting beginning of the dock or before it, all of it at the other end, evenly in between.
        double one = rest.Max() + sp, half = Math.Min(grow * reach * 2 / Math.PI / one, total * 0.4); double Share(double u) => Math.Clamp((u - start - half) / (total - 2 * half), 0, 1);
        double Out(double all, double t) => Math.Min(Math.Max(all * (1 - t), all - after), before); // how far the beginning goes out; an end stops at the edge of the screen, the rest goes to the other one
        // Where the place u of the resting dock is seen, with the growth taken as the mean of the neighbourhood: counted exactly it would jump at the gaps, which do not grow. The ends themselves are exact.
        double Seen(double u) { double all = 0, l = 0; for (int i = -2; i <= 2; i++) { double x = Math.Clamp(u + i * one / 2, start, end); l += (Grow(x, out double g) - (x - start)) / 5; all += g / 5; } return u + l - Out(all, Share(u)); }
        double lo = start, hi = end; if (mouse <= Seen(lo)) focus = lo; else if (mouse >= Seen(hi)) focus = hi; else { for (int i = 0; i < 18; i++) { double m = (lo + hi) / 2; if (Seen(m) < mouse) lo = m; else hi = m; } focus = (lo + hi) / 2; }
        Grow(focus, out double sum); return start - Out(sum, Share(focus));
    }
}
