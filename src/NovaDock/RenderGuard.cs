using System.Diagnostics;
using System.IO;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace NovaDock;

/// <summary>
/// Seen on 2027-01-01: the drawing thread of WPF made its Direct3D device anew several dozen times a second and drew nothing more, the handles of the process grew by 95 a second.
/// Each leftover is a handle, so a pile of them gives the loop away; drawing without the graphics card ends it.
/// </summary>
static class RenderGuard
{
    static DispatcherTimer t;
    public static void Start(string dir, string who)
    {
        t = new DispatcherTimer(TimeSpan.FromSeconds(30), DispatcherPriority.Background, (_, _) =>
        {
            using var p = Process.GetCurrentProcess(); if (p.HandleCount < 5000 || RenderOptions.ProcessRenderMode == RenderMode.SoftwareOnly) return; RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
            try { File.AppendAllText(Path.Combine(dir, "error.log"), $"{DateTime.Now:s} [{who}] drawing was stuck ({p.HandleCount} handles), now without the graphics card\n"); } catch { }
        }, Dispatcher.CurrentDispatcher);
    }
}
