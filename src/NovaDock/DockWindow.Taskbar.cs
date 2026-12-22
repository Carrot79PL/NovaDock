using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;

namespace NovaDock;

/// <summary>
/// Keeps the dock clear of the Windows taskbar while it is on screen, including an auto-hide taskbar
/// that slides in: the dock moves up with it and back down when it hides again.
/// </summary>
public partial class DockWindow
{
    DispatcherTimer taskbarTimer;
    RECT lastTaskbar;

    void InitTaskbarWatch()
    {
        taskbarTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(25) };
        taskbarTimer.Tick += (_, _) =>
        {
            var tb = VisibleTaskbar();
            if (tb.Equals(lastTaskbar)) return;
            lastTaskbar = tb;
            var scr = FindScreen(Cfg.Monitor); double k = 96.0 / GetDpiForSystem(); var wa = scr.WorkingArea;
            view.LiftTarget = TaskbarLift(AdjustForAppBar(new Rect(wa.X * k, wa.Y * k, wa.Width * k, wa.Height * k), k), k);
            view.Kick();
            if (Environment.GetCommandLineArgs().Contains("--debug-taskbar")) Log($"taskbar {tb.left},{tb.top},{tb.right},{tb.bottom} lift={view.LiftTarget:F1} wa={wa}");
        };
        taskbarTimer.Start();
        Closed += (_, _) => taskbarTimer.Stop();
    }

    /// <summary>The part of a taskbar on the dock's monitor that is actually visible, in physical pixels.</summary>
    RECT VisibleTaskbar()
    {
        var b = FindScreen(Cfg.Monitor).Bounds;
        foreach (var cls in new[] { "Shell_TrayWnd", "Shell_SecondaryTrayWnd" })
        {
            IntPtr h = IntPtr.Zero;
            while ((h = FindWindowEx(IntPtr.Zero, h, cls, null)) != IntPtr.Zero)
            {
                if (!IsWindowVisible(h) || !GetWindowRect(h, out var r)) continue;
                int l = Math.Max(r.left, b.Left), t = Math.Max(r.top, b.Top), rr = Math.Min(r.right, b.Right), bb = Math.Min(r.bottom, b.Bottom);
                if (rr - l < 8 || bb - t < 8) continue; // hidden auto-hide taskbar leaves a 2 px sliver
                return new RECT { left = l, top = t, right = rr, bottom = bb };
            }
        }
        return default;
    }

    double TaskbarLift(Rect r, double k)
    {
        var a = AvoidTaskbar(r, k);
        return Cfg.Edge switch { "Top" => a.Top - r.Top, "Left" => a.Left - r.Left, "Right" => r.Right - a.Right, _ => r.Bottom - a.Bottom };
    }

    /// <summary>Full thickness of an auto-hide taskbar on the dock's edge (0 if it never overlaps the dock).</summary>
    double TaskbarReserve(double k)
    {
        var b = FindScreen(Cfg.Monitor).Bounds;
        foreach (var cls in new[] { "Shell_TrayWnd", "Shell_SecondaryTrayWnd" })
        {
            IntPtr h = IntPtr.Zero;
            while ((h = FindWindowEx(IntPtr.Zero, h, cls, null)) != IntPtr.Zero)
            {
                if (!GetWindowRect(h, out var r)) continue;
                int cx = (r.left + r.right) / 2, cy = (r.top + r.bottom) / 2;
                if (cx < b.Left || cx > b.Right || cy < b.Top - 200 || cy > b.Bottom + 200) continue;
                bool horiz = r.right - r.left > r.bottom - r.top;
                bool sameEdge = Cfg.Edge switch { "Top" => horiz && cy < b.Top + b.Height / 2, "Left" => !horiz && cx < b.Left + b.Width / 2, "Right" => !horiz && cx > b.Left + b.Width / 2, _ => horiz && cy > b.Top + b.Height / 2 };
                if (sameEdge) return (horiz ? r.bottom - r.top : r.right - r.left) * k;
            }
        }
        return 0;
    }

    /// <summary>Shrinks the usable area so it does not overlap a visible taskbar on the dock's edge.</summary>
    Rect AvoidTaskbar(Rect r, double k)
    {
        var tb = VisibleTaskbar();
        if (tb.right <= tb.left) return r;
        double l = tb.left * k, t = tb.top * k, rr = tb.right * k, bb = tb.bottom * k;
        bool horizBar = rr - l > bb - t;
        return Cfg.Edge switch
        {
            "Top" when horizBar && bb > r.Top && t <= r.Top + 4 => new Rect(r.X, bb, r.Width, Math.Max(1, r.Bottom - bb)),
            "Left" when !horizBar && rr > r.Left && l <= r.Left + 4 => new Rect(rr, r.Y, Math.Max(1, r.Right - rr), r.Height),
            "Right" when !horizBar && l < r.Right && rr >= r.Right - 4 => new Rect(r.X, r.Y, Math.Max(1, l - r.X), r.Height),
            "Bottom" or null or "" when horizBar && t < r.Bottom && bb >= r.Bottom - 4 => new Rect(r.X, r.Y, r.Width, Math.Max(1, t - r.Y)),
            _ when Cfg.Edge is not ("Top" or "Left" or "Right") && horizBar && t < r.Bottom && bb >= r.Bottom - 4 => new Rect(r.X, r.Y, r.Width, Math.Max(1, t - r.Y)),
            _ => r,
        };
    }

    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int left, top, right, bottom; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
}
