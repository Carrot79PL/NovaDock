using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace NovaDock;

/// <summary>
/// Hiding, showing and rising above the taskbar move the dock window itself.
/// Moving a layered window is nearly free for Windows; redrawing its whole bitmap every frame is not,
/// and that redraw is what made the slide stutter when switching between applications.
/// </summary>
public partial class DockWindow
{
    int baseX, baseY, shiftX, shiftY;
    bool baseSet;

    /// <summary>Called at the end of PositionWindow: the resting (unshifted) place of the window.</summary>
    void RememberBase()
    {
        var h = new WindowInteropHelper(this).Handle;
        if (h == IntPtr.Zero) { baseSet = false; return; }
        double s = GetDpiForSystem() / 96.0;
        baseX = (int)Math.Round(Left * s); baseY = (int)Math.Round(Top * s);
        baseSet = true;
        shiftX = shiftY = int.MinValue; // force the next ApplyShift to move
        ApplyShift(view.WinShift); LensStrip();
    }

    public void ApplyShift(double shiftDip)
    {
        var h = new WindowInteropHelper(this).Handle;
        if (h == IntPtr.Zero) return;
        if (!baseSet) RememberBase();
        if (!baseSet) return;
        int p = (int)Math.Round(shiftDip * GetDpiForSystem() / 96.0);
        int dx = 0, dy = 0;
        switch (Cfg.Edge)
        {
            case "Top": dy = -p; break;
            case "Left": dx = -p; break;
            case "Right": dx = p; break;
            default: dy = p; break;
        }
        if (dx == shiftX && dy == shiftY) return;
        shiftX = dx; shiftY = dy;
        SetWindowPos(h, IntPtr.Zero, baseX + dx, baseY + dy, 0, 0, 0x0001 | 0x0004 | 0x0010); // no size, no z-order, no activate
        view.SyncBackdrop();
    }

    /// <summary>Current displacement of the window from its resting place, in screen pixels.</summary>
    public Point ShiftOffsetPx() => baseSet && shiftX != int.MinValue ? new Point(shiftX, shiftY) : new Point(0, 0);

    // --gpu: experimental DWM-transparent window; measured slower than the layered window, so off by default
    public static readonly bool Layered = !Environment.GetCommandLineArgs().Contains("--gpu");

    void MakeDwmTransparent(IntPtr h)
    {
        HwndSource.FromHwnd(h).CompositionTarget.BackgroundColor = System.Windows.Media.Colors.Transparent;
        var m = new MARGINS { l = -1, r = -1, t = -1, b = -1 };
        DwmExtendFrameIntoClientArea(h, ref m);
        int v = 1; DwmSetWindowAttribute(h, 33, ref v, 4);              // no rounded window corners
        v = unchecked((int)0xFFFFFFFE); DwmSetWindowAttribute(h, 34, ref v, 4); // no window border
        v = 1; DwmSetWindowAttribute(h, 3, ref v, 4);                   // no open/move transitions
        v = 1; DwmSetWindowAttribute(h, 2, ref v, 4);                   // DWMNCRP_DISABLED: no frame shadow
    }

    int rgnL = int.MinValue, rgnT, rgnR, rgnB;
    /// <summary>Clip the (non-layered) window to the part the dock uses, so clicks elsewhere reach the windows below.</summary>
    public void SetHitArea(Rect dip)
    {
        if (Layered) return; // layered windows already let clicks through transparent pixels
        var h = new WindowInteropHelper(this).Handle;
        if (h == IntPtr.Zero || dip.IsEmpty) return;
        double s = GetDpiForSystem() / 96.0;
        // snap outward to a 16 px grid so the region does not change on every frame of the wave
        int l = (int)Math.Floor(dip.Left * s / 16) * 16, t = (int)Math.Floor(dip.Top * s / 16) * 16;
        int r = (int)Math.Ceiling(dip.Right * s / 16) * 16, b = (int)Math.Ceiling(dip.Bottom * s / 16) * 16;
        if (l == rgnL && t == rgnT && r == rgnR && b == rgnB) return;
        rgnL = l; rgnT = t; rgnR = r; rgnB = b;
        SetWindowRgn(h, CreateRectRgn(l, t, r, b), false);
    }

    [StructLayout(LayoutKind.Sequential)] struct MARGINS { public int l, r, t, b; }
    [DllImport("dwmapi.dll")] static extern int DwmExtendFrameIntoClientArea(IntPtr h, ref MARGINS m);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int s);
    [DllImport("gdi32.dll")] static extern IntPtr CreateRectRgn(int l, int t, int r, int b);
    [DllImport("user32.dll", EntryPoint = "SetWindowPos")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, int f);
}
