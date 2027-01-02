using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace NovaDock;

/// <summary>
/// A borderless window that sits exactly under the dock bar and lets Windows blur whatever is behind it
/// (system acrylic backdrop). The dock window draws its glass highlights on top.
/// The dock is made an owned window of this one, so it always stays above it.
/// </summary>
public class GlassBackdrop : Window
{
    IntPtr hwnd;
    Rect lastRect = Rect.Empty; double lastRadius = -1;
    public bool Dark { get; private set; }

    public GlassBackdrop()
    {
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; ShowActivated = false;
        Topmost = true; Background = Brushes.Transparent; Left = -30000; Top = -30000; Width = 10; Height = 10;
        SourceInitialized += (_, _) =>
        {
            hwnd = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(hwnd).CompositionTarget.BackgroundColor = Colors.Transparent;
            SetWindowLong(hwnd, -20, GetWindowLong(hwnd, -20) | 0x80 | 0x08000000 | 0x20); // tool, no-activate, transparent to clicks
            var m = new MARGINS { l = -1, r = -1, t = -1, b = -1 };
            DwmExtendFrameIntoClientArea(hwnd, ref m);
            int none = 1; DwmSetWindowAttribute(hwnd, 33, ref none, 4); // we shape it ourselves
            SetKind(frosted);
        };
    }

    bool frosted;
    /// <summary>frosted = system acrylic (milky); otherwise a clear blur, closer to "liquid glass".</summary>
    public void SetKind(bool frosted)
    {
        this.frosted = frosted;
        if (hwnd == IntPtr.Zero) return;
        int v = frosted ? 3 : 1; // DWMSBT_TRANSIENTWINDOW (acrylic) or DWMSBT_NONE
        bool ok = DwmSetWindowAttribute(hwnd, 38, ref v, 4) == 0;
        SetAccent(frosted && ok ? 0 : 3);
    }

    public void SetDark(bool dark)
    {
        Dark = dark;
        if (hwnd == IntPtr.Zero) return;
        int v = dark ? 1 : 0;
        DwmSetWindowAttribute(hwnd, 20, ref v, 4);
    }

    /// <summary>Follow the bar: rect in screen pixels.</summary>
    public IntPtr Below = IntPtr.Zero;
    /// <summary>The corners of an ordinary window: Windows rounds the blur itself. It does not cut the blur to a region, so a region leaves dark square corners.</summary>
    public bool SystemCorners; int corners = -1;
    bool disposing;
    /// <summary>Only the dock may close the backdrop; WM_CLOSE from outside is ignored.</summary>
    public void Dispose() { disposing = true; Close(); }
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e) { if (!disposing) e.Cancel = true; base.OnClosing(e); }
    public void Place(Rect px, double radiusPx)
    {
        if (hwnd == IntPtr.Zero || px.IsEmpty || px.Width < 2) return;
        var r = new Rect(Math.Round(px.X), Math.Round(px.Y), Math.Round(px.Width), Math.Round(px.Height));
        if (r == lastRect && Math.Abs(radiusPx - lastRadius) < 0.5) return;
        bool sizeChanged = r.Width != lastRect.Width || r.Height != lastRect.Height || Math.Abs(radiusPx - lastRadius) >= 0.5;
        lastRect = r; lastRadius = radiusPx;
        // keep the blur directly beneath the dock (no owner link: closing an owner would destroy the dock)
        SetWindowPos(hwnd, Below, (int)r.X, (int)r.Y, (int)r.Width, (int)r.Height, 0x0010 | 0x0200 | (Below == IntPtr.Zero ? 0x0004 : 0));
        if (SystemCorners)
        {
            int c = radiusPx > 0 ? 2 : 1; if (c == corners) return; corners = c; int none = -2; // DWMWCP_ROUND or DONOTROUND, no border line
            SetWindowRgn(hwnd, IntPtr.Zero, true); DwmSetWindowAttribute(hwnd, 33, ref c, 4); DwmSetWindowAttribute(hwnd, 34, ref none, 4);
        }
        else if (sizeChanged)
        {
            int d = (int)Math.Round(radiusPx * 2);
            var rgn = CreateRoundRectRgn(0, 0, (int)r.Width + 1, (int)r.Height + 1, d, d);
            SetWindowRgn(hwnd, rgn, true); // the system owns rgn now
        }
    }

    public IntPtr Handle => hwnd;
    /// <summary>Forget the last place, so the next Place() also restores the z-order and the shape.</summary>
    public void Reset() => lastRect = Rect.Empty;

    void SetAccent(int state)
    {
        var accent = new ACCENT { AccentState = state }; // 3 = ACCENT_ENABLE_BLURBEHIND, 0 = off
        int size = Marshal.SizeOf(accent);
        var p = Marshal.AllocHGlobal(size);
        Marshal.StructureToPtr(accent, p, false);
        var data = new WCAD { Attribute = 19, Data = p, SizeOfData = size };
        SetWindowCompositionAttribute(hwnd, ref data);
        Marshal.FreeHGlobal(p);
    }

    [StructLayout(LayoutKind.Sequential)] struct MARGINS { public int l, r, t, b; }
    [StructLayout(LayoutKind.Sequential)] struct ACCENT { public int AccentState, AccentFlags, GradientColor, AnimationId; }
    [StructLayout(LayoutKind.Sequential)] struct WCAD { public int Attribute; public IntPtr Data; public int SizeOfData; }
    [DllImport("dwmapi.dll")] static extern int DwmExtendFrameIntoClientArea(IntPtr h, ref MARGINS m);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int s);
    [DllImport("user32.dll")] static extern int SetWindowCompositionAttribute(IntPtr h, ref WCAD d);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, int f);
    [DllImport("gdi32.dll")] static extern IntPtr CreateRoundRectRgn(int x1, int y1, int x2, int y2, int w, int h);
    [DllImport("user32.dll")] static extern int SetWindowRgn(IntPtr h, IntPtr rgn, bool redraw);
}
