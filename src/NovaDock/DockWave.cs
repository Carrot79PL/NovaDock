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
        // Where the place u of the resting dock is seen. With the mouse at the resting beginning of the dock or before it everything has gone out to that side and the other end stands still; from there to the resting end
        // the share of the other side grows evenly with the mouse. Counted from the two half waves and not from the icons one by one, so that nothing jumps at the gaps.
        Grow(start, out double left); Grow(end, out double right); double a = Math.Min(left, total * 0.4), b = Math.Min(right, total * 0.4);
        double Half(double d) => Math.Sin(Math.Clamp(d / reach, 0, 1) * Math.PI / 2);
        double Seen(double u)
        {
            double t = Math.Clamp((u - start - a) / (total - a - b), 0, 1), move = -left + (left + right) * t;
            return u + Math.Min(Math.Max(move, left * Half(u - start) - before), after - right * Half(end - u)); // an end stops at the edge of the screen, the rest goes to the other one
        }
        double lo = start, hi = end; if (mouse <= Seen(lo)) focus = lo; else if (mouse >= Seen(hi)) focus = hi; else { for (int i = 0; i < 30; i++) { double m = (lo + hi) / 2; if (Seen(m) < mouse) lo = m; else hi = m; } focus = (lo + hi) / 2; }
        return Seen(focus) - Grow(focus, out _);
    }
}
