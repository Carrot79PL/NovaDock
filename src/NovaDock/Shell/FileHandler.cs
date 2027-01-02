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
    static readonly System.Collections.Concurrent.ConcurrentDictionary<IntPtr, bool> held = new(); // windows invisible right now; true: not shown by Explorer yet
    const string Explorer = "CabinetWClass"; readonly Dispatcher ui = Dispatcher.CurrentDispatcher; readonly DispatcherTimer look; bool over;
    public Action<IntPtr> Freed;
    /// <summary>The window is invisible for now: nothing may be drawn around it.</summary>
    public static bool Holds(IntPtr h) => held.ContainsKey(h);

    public ExplorerTakeover(string dir)
    {
        this.dir = dir; var ready = new TaskCompletionSource<Dispatcher>(); var t = new Thread(() => { ready.SetResult(Dispatcher.CurrentDispatcher); Dispatcher.Run(); }) { IsBackground = true, Name = "explorer" }; t.SetApartmentState(ApartmentState.STA); t.Start(); com = ready.Task.Result;
        SN.EnumWindows((h, _) => { if (SN.IsWindowVisible(h) && SN.ClassOf(h) == "CabinetWClass") seen.Add(h); return true; }, IntPtr.Zero); // windows already open stay as they are; Explorer also keeps a hidden one ready, that one counts as new
        cb = OnShow; hook = SN.SetWinEventHook(0x8000, 0x8003, IntPtr.Zero, cb, 0, 0, 2); Look(); look = new DispatcherTimer(TimeSpan.FromSeconds(2), DispatcherPriority.Background, (_, _) => Look(), ui); Warm();
    }
    /// <summary>A game gets the memory of the waiting Nova Files; windows that are open stay and only rest. Afterwards it waits again.</summary>
    public void Game(bool on)
    {
        rest?.Stop(); rest = null; if (!on) { if (rested) Warm(); rested = false; return; }
        rest = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) }; rest.Tick += (_, _) => { rest?.Stop(); rest = null; rested = true; Task.Run(() => FilesApp.Ask("rest:")); }; rest.Start();
    }
    DispatcherTimer rest; bool rested;
    void Warm()
    {
        try { var psi = new ProcessStartInfo(Environment.ProcessPath) { UseShellExecute = false }; foreach (var a in new[] { "--files", "warm:", "--parent", Environment.ProcessId.ToString(), "--config-dir", dir }) psi.ArgumentList.Add(a); Process.Start(psi)?.Dispose(); } catch { }
    }

    void OnShow(IntPtr k, uint ev, IntPtr h, int obj, int child, uint th, uint time)
    {
        if (obj != 0 || h == IntPtr.Zero) return;
        if (ev == 0x8001) { seen.Remove(h); held.TryRemove(h, out _); return; }
        if (SN.ClassOf(h) != Explorer) return;
        if (ev == 0x8000) { Ready(h); return; }
        if (ev == 0x8003) { seen.Remove(h); _ = Later(h); return; } // shown again it is a new window
        Shown(h);
    }
    async Task Later(IntPtr h) { await Task.Delay(300); Ready(h); } // a closed window may be kept by Explorer for the next time, with its looks put back

    /// <summary>A window that Explorer has made but not shown yet is made invisible now: after it has been shown it would be too late, it would be seen for a moment.</summary>
    void Ready(IntPtr h)
    {
        if (over || !SN.IsWindow(h) || SN.IsWindowVisible(h) || held.TryGetValue(h, out bool early) && !early) return; held[h] = true; Veil(h);
    }
    static void Veil(IntPtr h) { int ex = SN.GetWindowLong(h, SN.GWL_EXSTYLE); if ((ex & SN.WS_EX_LAYERED) == 0) SN.SetWindowLong(h, SN.GWL_EXSTYLE, ex | SN.WS_EX_LAYERED); SN.SetLayeredWindowAttributes(h, 0, 0, 2); }

    void Shown(IntPtr h)
    {
        bool early = held.TryGetValue(h, out bool e) && e; if (!seen.Add(h) && !early) return;
        if (pass.WaitOne(0)) { if (early) Release(h); return; }
        held[h] = false; Veil(h); ExplorerGlass.Drop(h); // invisible until we know what it shows
        com.BeginInvoke(async () =>
        {
            bool taken = false; try { taken = await Take(h); } catch { }
            if (taken) held.TryRemove(h, out _); else Release(h);
        });
    }

    /// <summary>Every two seconds: windows kept ready that were missed, and, should the news of a window being shown ever get lost, that window.</summary>
    void Look() => SN.EnumWindows((h, _) => { if (SN.ClassOf(h) == Explorer) { if (!SN.IsWindowVisible(h)) Ready(h); else if (held.TryGetValue(h, out bool early) && early) Shown(h); } return true; }, IntPtr.Zero);

    void Release(IntPtr h)
    {
        if (!held.TryRemove(h, out _) || !SN.IsWindow(h)) return; byte a = ExplorerGlass.Alpha; int ex = SN.GetWindowLong(h, SN.GWL_EXSTYLE);
        SN.SetLayeredWindowAttributes(h, 0, a, 2); if (a == 255) SN.SetWindowLong(h, SN.GWL_EXSTYLE, ex & ~SN.WS_EX_LAYERED); ui.BeginInvoke(() => { ExplorerGlass.Again(h); Freed?.Invoke(h); });
    }

    /// <summary>After this process was ended by force: no window of Explorer may stay invisible. Called at the next start and by the copy of Nova Files that waits without a window.</summary>
    public static void Free() => SN.EnumWindows((h, _) =>
    {
        if (SN.ClassOf(h) == Explorer && (SN.GetWindowLong(h, SN.GWL_EXSTYLE) & SN.WS_EX_LAYERED) != 0 && SN.GetLayeredWindowAttributes(h, out int _, out byte a, out int _) && a == 0) { SN.SetLayeredWindowAttributes(h, 0, 255, 2); SN.SetWindowLong(h, SN.GWL_EXSTYLE, SN.GetWindowLong(h, SN.GWL_EXSTYLE) & ~SN.WS_EX_LAYERED); }
        return true;
    }, IntPtr.Zero);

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
            if (!FilesApp.Ask(open)) FileOps.StartFiles(open, dir); SN.ShowWindow(h, 0); w.Quit(); return true; // hidden first: while it closes, Explorer gives the window its looks back
        }
        return false;
    }

    public void Dispose() { over = true; look.Stop(); SN.UnhookWinEvent(hook); com.BeginInvokeShutdown(DispatcherPriority.Normal); pass.Dispose(); foreach (var h in held.Keys) Release(h); FilesApp.Ask("cool:"); }
}
