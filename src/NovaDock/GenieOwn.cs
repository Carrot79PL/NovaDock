using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using WF = System.Windows.Forms;

namespace NovaDock;

/// <summary>
/// The same movements for a window of this very process. WPF takes the mark away that would let another process make its window transparent, so Nova Files hides itself: cloaked, which only the owner may do.
/// Its glass is a window of its own; here a pane of the same glass travels under the moving picture.
/// </summary>
static partial class Genie
{
    /// <summary>Everything an opening needs, once, far outside the screen: the first window after the start would otherwise be hidden a moment too late and be seen for one picture.</summary>
    static void Rehearse()
    {
        try
        {
            var r = new Rectangle(-32000, -32000, 80, 80); var w = new WF.NativeWindow(); w.CreateHandle(new WF.CreateParams { Caption = "NovaDock – próba", Style = unchecked((int)0x90000000), ExStyle = SN.WS_EX_TOOLWINDOW | SN.WS_EX_NOACTIVATE, X = r.X, Y = r.Y, Width = r.Width, Height = r.Height });
            try { WindowHome.Claim(w.Handle, "", false); Hide(w.Handle); using (var s = new Stage(Now(w.Handle), Small(r, r), IntPtr.Zero)) { s.Cut(w.Handle, 1, true); s.One(Mix(r, r, 1), 255); DwmFlush(); } Give(w.Handle); } finally { w.DestroyHandle(); }
        }
        catch { }
    }
    public static void Cloak(IntPtr h, bool on) { if (h != IntPtr.Zero) SN.Attr(h, 13, on ? 1 : 0); }

    /// <summary>The window is there, but cloaked. It grows out of the icon; whatever happens, it is shown.</summary>
    public static void OpenOwn(IntPtr h, Rectangle? icon) => Do(() =>
    {
        Pane g = null;
        try
        {
            var f = Now(h); if (f.Width < 60) return; var (tile, dock) = WindowHome.Ask(h); var from = icon ?? tile; var a = from.IsEmpty ? Rectangle.Inflate(f, -f.Width / 10, -f.Height / 10) : Small(from, f);
            using var s = new Stage(f, a, dock); s.Cut(h, 1, true); g = new Pane(a, s.Handle); var w = Stopwatch.StartNew(); const double ms = 340;
            while (true) { double t = Math.Min(1, w.Elapsed.TotalMilliseconds / ms), e = 1 - Math.Pow(1 - t, 3.2); var m = Mix(a, f, e); g.At(m, s.Handle); s.One(m, (byte)(255 * Math.Min(1, t * 2.6))); DwmFlush(); if (t >= 1) break; }
            g.At(f, h); Cloak(h, false); DwmFlush(); DwmFlush();
        }
        finally { Cloak(h, false); if (g != null) { Thread.Sleep(180); g.Dispose(); } } // until the window has put its own glass beneath itself
    });

    /// <summary>Goes back into the icon, or into its tile in the dock; then the window is really closed.</summary>
    public static void CloseOwn(IntPtr h, IntPtr glass, Rectangle? icon, Action close) => Do(() =>
    {
        try
        {
            var f = Now(h); var (tile, dock) = WindowHome.Ask(h); var goal = icon ?? tile; bool home = !goal.IsEmpty; var to = home ? Small(goal, f) : Rectangle.Inflate(f, -f.Width / 16, -f.Height / 16);
            using var s = new Stage(f, to, dock); s.Cut(h, 1, false); using var g = new Pane(f, s.Handle); s.One(f, 255); DwmFlush(); DwmFlush(); Cloak(h, true); Cloak(glass, true); var w = Stopwatch.StartNew(); double ms = home ? 300 : 170;
            while (true) { double t = Math.Min(1, w.Elapsed.TotalMilliseconds / ms), e = t * t * (3 - 2 * t), o = home ? Math.Clamp((1 - t) / 0.35, 0, 1) : 1 - e; var m = Mix(f, to, e); if (o > 0.45) g.At(m, s.Handle); else g.Off(); s.One(m, (byte)(255 * o)); DwmFlush(); if (t >= 1) break; }
        }
        finally { close(); }
    });

    /// <summary>A bare pane of the clear glass of Windows, without an edge, with the round corners of a window.</summary>
    sealed class Pane : WF.NativeWindow, IDisposable
    {
        public Pane(Rectangle r, IntPtr over)
        {
            CreateHandle(new WF.CreateParams { Caption = "NovaDock – ruch szkła", Style = unchecked((int)0x80000000), ExStyle = SN.WS_EX_TOOLWINDOW | SN.WS_EX_NOACTIVATE | 0x8 | 0x20 | 0x200000, X = r.X, Y = r.Y, Width = r.Width, Height = r.Height }); SN.Attr(Handle, 3, 1); SN.Attr(Handle, 33, 2); SN.Attr(Handle, 34, -2);
            var a = new ACCENT { state = 3 }; var p = Marshal.AllocHGlobal(16); Marshal.StructureToPtr(a, p, false); var d = new WCAD { attribute = 19, data = p, size = 16 }; SetWindowCompositionAttribute(Handle, ref d); Marshal.FreeHGlobal(p); At(r, over);
        }
        public void At(Rectangle r, IntPtr over) => SN.SetWindowPos(Handle, over, r.X, r.Y, Math.Max(2, r.Width), Math.Max(2, r.Height), 0x0050);
        public void Off() => SN.ShowWindow(Handle, 0);
        protected override void WndProc(ref WF.Message m) { if (m.Msg == 0x84) { m.Result = (IntPtr)(-1); return; } if (m.Msg == 0x14) { m.Result = (IntPtr)1; return; } base.WndProc(ref m); }
        public void Dispose() { if (Handle != IntPtr.Zero) DestroyHandle(); }
    }
    struct ACCENT { public int state, flags, colour, id; } struct WCAD { public int attribute; public IntPtr data; public int size; } [DllImport("user32.dll")] static extern int SetWindowCompositionAttribute(IntPtr h, ref WCAD d);
}
