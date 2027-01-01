using System.Diagnostics;
using System.IO;
using System.Windows.Threading;

namespace NovaDock;

/// <summary>
/// Nova Files in place of Windows Explorer, done only by a running process (<see cref="ExplorerTakeover"/>). Nothing is registered in Windows on purpose:
/// if NovaDock is closed, removed or quarantined, folders simply open in Explorer again.
/// </summary>
static class FileHandler
{
    const string Pass = "NovaDock.LetExplorerOpen";

    /// <summary>Opens a real Explorer window: the takeover lets the next one through.</summary>
    public static void Windows(string args) { if (EventWaitHandle.TryOpenExisting(Pass, out var h)) { h.Set(); h.Dispose(); } Process.Start("explorer.exe", args); }
    public static EventWaitHandle PassEvent() => new(false, EventResetMode.AutoReset, Pass);
}

/// <summary>A new Explorer window showing an ordinary folder is closed and opened again in Nova Files, with the same file selected.
/// Everything that is not a folder (Control Panel, libraries, archives, network places, phones) stays with Windows.</summary>
sealed class ExplorerTakeover : IDisposable
{
    readonly string dir; readonly SN.WinEventProc cb; readonly IntPtr hook; readonly HashSet<IntPtr> seen = new(); readonly EventWaitHandle pass = FileHandler.PassEvent();
    readonly Dispatcher com; // COM calls to Explorer can be slow: they get their own thread
    readonly System.Collections.Concurrent.ConcurrentDictionary<IntPtr, int> held = new(); // windows invisible right now, with their own style

    public ExplorerTakeover(string dir)
    {
        this.dir = dir; var ready = new TaskCompletionSource<Dispatcher>(); var t = new Thread(() => { ready.SetResult(Dispatcher.CurrentDispatcher); Dispatcher.Run(); }) { IsBackground = true, Name = "explorer" }; t.SetApartmentState(ApartmentState.STA); t.Start(); com = ready.Task.Result;
        SN.EnumWindows((h, _) => { if (SN.IsWindowVisible(h) && SN.ClassOf(h) == "CabinetWClass") seen.Add(h); return true; }, IntPtr.Zero); // windows already open stay as they are; Explorer also keeps a hidden one ready, that one counts as new
        cb = OnShow; hook = SN.SetWinEventHook(0x8001, 0x8003, IntPtr.Zero, cb, 0, 0, 2);
        try { var psi = new ProcessStartInfo(Environment.ProcessPath) { UseShellExecute = false }; foreach (var a in new[] { "--files", "warm:", "--parent", Environment.ProcessId.ToString(), "--config-dir", dir }) psi.ArgumentList.Add(a); Process.Start(psi)?.Dispose(); } catch { }
    }

    void OnShow(IntPtr k, uint ev, IntPtr h, int obj, int child, uint th, uint time)
    {
        if (obj == 0 && ev != 0x8002) { seen.Remove(h); return; } // closed or hidden: shown again it is a new window
        if (obj != 0 || h == IntPtr.Zero || SN.ClassOf(h) != "CabinetWClass" || !seen.Add(h)) return;
        if (pass.WaitOne(0)) return;
        int ex = SN.GetWindowLong(h, SN.GWL_EXSTYLE); held[h] = ex; SN.SetWindowLong(h, SN.GWL_EXSTYLE, ex | SN.WS_EX_LAYERED); SN.SetLayeredWindowAttributes(h, 0, 0, 2); // invisible until we know what it shows
        com.BeginInvoke(async () =>
        {
            bool taken = false; try { taken = await Take(h); } catch { }
            if (taken) held.TryRemove(h, out _); else Release(h);
        });
    }

    void Release(IntPtr h)
    {
        if (!held.TryRemove(h, out int ex) || !SN.IsWindow(h)) return; byte a = ExplorerGlass.Alpha;
        SN.SetLayeredWindowAttributes(h, 0, a, 2); SN.SetWindowLong(h, SN.GWL_EXSTYLE, a < 255 ? ex | SN.WS_EX_LAYERED : ex & ~SN.WS_EX_LAYERED);
    }

    async Task<bool> Take(IntPtr h)
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")); var t = Stopwatch.StartNew();
        while (t.ElapsedMilliseconds < 2500)
        {
            dynamic w = null; foreach (dynamic x in shell.Windows()) try { if ((long)x.HWND == (long)h) { w = x; break; } } catch { }
            string p = null; try { p = w?.Document.Folder.Self.Path; } catch { }
            if (string.IsNullOrEmpty(p)) { await Task.Delay(40); continue; }
            string open = p.Contains("20D04FE0-3AEA-1069-A2D8-08002B30309D", StringComparison.OrdinalIgnoreCase) ? "pc:" : p.Contains("F874310E-B6B7-47DC-BC84-B9E6B38F5903", StringComparison.OrdinalIgnoreCase) ? "home:" : p.Contains("645FF040-5081-101B-9F08-00AA002F954E", StringComparison.OrdinalIgnoreCase) ? "bin:" : Directory.Exists(p) && !p.StartsWith("::") ? p : null;
            if (open == null) { if (t.ElapsedMilliseconds < 500) { await Task.Delay(40); continue; } return false; }
            if (!open.EndsWith(':')) { await Task.Delay(90); try { if (w.Document.SelectedItems().Count == 1) { string s = w.Document.SelectedItems().Item(0).Path; if (File.Exists(s) || Directory.Exists(s)) open = "select:" + s; } } catch { } } // "show in folder"
            if (!FilesApp.Ask(open)) FileOps.StartFiles(open, dir); w.Quit(); return true;
        }
        return false;
    }

    public void Dispose() { SN.UnhookWinEvent(hook); com.BeginInvokeShutdown(DispatcherPriority.Normal); pass.Dispose(); foreach (var h in held.Keys) Release(h); FilesApp.Ask("cool:"); }
}
