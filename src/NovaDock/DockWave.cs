namespace NovaDock;

/// <summary>
/// The wave of the dock the way macOS has it. Every edge of the resting dock is carried away from the mouse by a smooth amount that grows with its distance and is the same for everything beyond the reach of the wave.
/// So the icon that is pointed at grows where it is and never slides away from under the mouse, and the end of the dock far from the mouse stands still while the mouse moves, also when gaps and lines pass through the wave.
/// </summary>
static class DockWave
{
    /// <summary>Sets where every item begins and how long it is, and gives back where the last one ends.</summary>
    /// <param name="rest">lengths at rest</param><param name="start">where the first item begins at rest</param><param name="reach">how far from the mouse icons grow</param><param name="grow">1: an icon under the mouse is twice as large</param>
    public static double Lay(double[] rest, double sp, double start, double mouse, double reach, double grow, double[] at, double[] size)
    {
        int n = rest.Length; double end = start; for (int i = 0; i < n; i++) end += rest[i] + (i < n - 1 ? sp : 0);
        double m = Math.Clamp(mouse, start, end), push = grow * reach * 2 / Math.PI; // beside the dock the near end stays where it is
        double Seen(double x) => x + push * Math.Sin(Math.Clamp((x - m) / reach, -1, 1) * Math.PI / 2);
        double p = start; for (int i = 0; i < n; i++) { at[i] = Seen(p); size[i] = Seen(p + rest[i]) - at[i]; p += rest[i] + sp; } return Seen(end);
    }
}
