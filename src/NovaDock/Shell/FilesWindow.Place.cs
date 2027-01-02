using System.Windows;
using WF = System.Windows.Forms;

namespace NovaDock;

/// <summary>New windows of folders come in steps, as on a Mac: a little lower and to the right of the last one, so that the name of every folder under it can still be read and clicked.</summary>
public partial class FilesWindow
{
    internal const double StepX = 36, StepY = 48; // the bar with the name is 66 high, its text ends at 42

    /// <summary>The place for a window of this size. open: the others, oldest first; area: where windows may be.</summary>
    internal static Point Next(IReadOnlyList<Rect> open, Rect area, Size size)
    {
        double right = Math.Max(area.Left, area.Right - size.Width), bottom = Math.Max(area.Top, area.Bottom - size.Height); var centre = new Point((area.Left + right) / 2, (area.Top + bottom) / 2);
        bool Free(Point p) => !open.Any(r => Math.Abs(r.X - p.X) < StepX / 2 && Math.Abs(r.Y - p.Y) < StepY / 2); if (open.Count == 0 || Free(centre)) return centre;
        var p = open[^1].TopLeft; double first = area.Top + (centre.Y - area.Top) % StepY;
        for (int i = 0; i < 200; i++)
        {
            p.Offset(StepX, StepY); if (p.Y > bottom) p.Y = first; if (p.X > right) p.X = area.Left + StepX / 2; // below the edge: the next flight of steps starts at the top
            p = new Point(Math.Clamp(p.X, area.Left, right), Math.Clamp(p.Y, area.Top, bottom)); if (Free(p)) return p;
        }
        return p;
    }

    Size left_; // as the window was made or last left
    /// <summary>Its size is remembered with the folder that is open in it, like the size of the icons. A window over the whole screen is not a size.</summary>
    protected override void Resized()
    {
        var s = new Size(ActualWidth, ActualHeight); if (WindowState != WindowState.Normal || Math.Abs(s.Width - left_.Width) < 2 && Math.Abs(s.Height - left_.Height) < 2) return; left_ = s; if (FolderView.SetWindow(Cur, s.Width, s.Height, Cfg)) Save();
    }
    internal void TestResized() => Resized();
    void Step_()
    {
        var others = Application.Current?.Windows.OfType<FilesWindow>().Where(w => w != this && w.IsVisible && !w.gone && w.WindowState == WindowState.Normal && w.Left > -10000).Select(w => new Rect(w.Left, w.Top, w.ActualWidth, w.ActualHeight)).ToList(); if (others == null) return;
        double k = SN.Dpi; var l = others.LastOrDefault(); var s = others.Count == 0 ? WF.Screen.FromPoint(WF.Cursor.Position) : WF.Screen.FromRectangle(new System.Drawing.Rectangle((int)(l.X * k), (int)(l.Y * k), (int)(l.Width * k), (int)(l.Height * k))); var a = s.WorkingArea; var area = new Rect(a.X / k, a.Y / k, a.Width / k, a.Height / k);
        if (a.Bottom == s.Bounds.Bottom && area.Height > Height + 250) area.Height -= 96; if (a.Top == s.Bounds.Top && area.Height > Height + 200) { area.Y += 34; area.Height -= 34; } // the dock and the bar of NovaDock may lie over windows
        Width = Math.Max(MinWidth, Math.Min(Width, a.Width / k)); Height = Math.Max(MinHeight, Math.Min(Height, a.Height / k)); // left on a larger screen
        var p = Next(others, area, new Size(Width, Height)); WindowStartupLocation = WindowStartupLocation.Manual; Left = p.X; Top = p.Y;
    }
}
