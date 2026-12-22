using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace NovaDock;

public partial class DockWindow
{
    GlassBackdrop backdrop;

    void UpdateGlass()
    {
        var me = new WindowInteropHelper(this).Handle;
        if (me == IntPtr.Zero) return;
        bool want = Cfg.BackgroundStyle == "Glass" && Cfg.GlassBlur;
        if (want && backdrop == null)
        {
            backdrop = new GlassBackdrop();
            backdrop.Below = me;
            backdrop.Show();
            SetWindowLongPtr(me, -8, IntPtr.Zero);
        }
        else if (!want && backdrop != null)
        {
            backdrop.Dispose(); backdrop = null;
        }
        if (backdrop != null)
        {
            var c = DockView.C(Cfg.BackgroundColor, System.Windows.Media.Colors.White);
            backdrop.SetDark((c.R * 0.3 + c.G * 0.59 + c.B * 0.11) < 128);
            backdrop.SetKind(false); // frosted acrylic ignores the rounded shape on Windows 11, clear blur does not
        }
        view.InvalidateVisual();
    }

    /// <summary>Called by the view after every frame with the bar's screen rectangle.</summary>
    public void OnBarChanged(Rect px, double radiusPx, bool visible)
    {
        if (backdrop == null) return;
        if (!visible || !IsVisible) { if (backdrop.IsVisible) backdrop.Hide(); return; }
        if (!backdrop.IsVisible) backdrop.Show();
        backdrop.Place(px, radiusPx);
    }

    void CloseGlass() { backdrop?.Dispose(); backdrop = null; }

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr(IntPtr h, int i, IntPtr v);
}
