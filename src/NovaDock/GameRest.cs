using System.Diagnostics;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace NovaDock;

/// <summary>
/// While a game has the whole screen, this process gives back what it can: the graphics card (WPF draws without it meanwhile, which frees its device and every texture), the memory and the fast cores.
/// Every process of NovaDock does it for itself. Nothing is lost: all of it is made again when the game is over.
/// </summary>
static class GameRest
{
    public static bool On { get; private set; } public static event Action Changed;
    static DispatcherTimer wait; static bool mine; static ProcessPriorityClass before;
    /// <summary>after: seconds of a game before the rest begins, so that a short look at a full-screen picture costs nothing.</summary>
    public static void Set(bool game, double after = 3)
    {
        wait?.Stop(); wait = null; if (!game) { if (On) Wake(); return; } if (On) return;
        if (after <= 0) { Sleep(); return; } wait = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(after) }; wait.Tick += (_, _) => { wait?.Stop(); wait = null; Sleep(); }; wait.Start();
    }
    static async void Sleep()
    {
        On = true; mine = RenderOptions.ProcessRenderMode != RenderMode.SoftwareOnly; if (mine) RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly; // RenderGuard may have done it before for good
        using (var p = Process.GetCurrentProcess()) { before = p.PriorityClass; try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { } } Eco(true); Changed?.Invoke();
        await Task.Delay(1500); if (!On) return; await Task.Run(() => { GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce; GC.Collect(2, GCCollectionMode.Aggressive, true, true); GC.WaitForPendingFinalizers(); GC.Collect(2, GCCollectionMode.Aggressive, true, true); });
        if (On) SetProcessWorkingSetSize(GetCurrentProcess(), -1, -1);
    }
    static void Wake()
    {
        On = false; using (var p = Process.GetCurrentProcess()) try { p.PriorityClass = before; } catch { } Eco(false); if (mine) RenderOptions.ProcessRenderMode = RenderMode.Default; mine = false; Changed?.Invoke();
    }
    /// <summary>The efficiency mode of Windows 11: slower clock, economical cores.</summary>
    static void Eco(bool on) { var s = new Throttle { version = 1, control = on ? 1 : 0, state = on ? 1 : 0 }; SetProcessInformation(GetCurrentProcess(), 4, ref s, Marshal.SizeOf<Throttle>()); }
    [StructLayout(LayoutKind.Sequential)] struct Throttle { public int version, control, state; }
    [DllImport("kernel32.dll")] static extern bool SetProcessInformation(IntPtr p, int what, ref Throttle s, int size);
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess(); [DllImport("kernel32.dll")] static extern bool SetProcessWorkingSetSize(IntPtr p, nint min, nint max);
}
