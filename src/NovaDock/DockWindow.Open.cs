using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace NovaDock;

/// <summary>Programs that are open but have no icon of their own in the dock: shown after the pinned ones, as in macOS. They are tiles without an entry in the settings.</summary>
public partial class DockWindow
{
    List<OpenApps.Win_> opens = new(); readonly List<string> order = new(); readonly Dictionary<string, Slot> temps = new(StringComparer.OrdinalIgnoreCase); static readonly Dictionary<string, string> links = new(StringComparer.OrdinalIgnoreCase);
    readonly Slot line = new() { Item = new DockItem { Label = "Separator", Widget = "Separator" }, Temp = true }; DispatcherTimer openTimer; SN.WinEventProc openCb; IntPtr openHook, openHook2, openHook3, openHook4; readonly HashSet<IntPtr> known = new();

    void InitOpen()
    {
        openTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (_, _) => { openTimer.Stop(); if (!gameHidden) RefreshOpen(); }, Dispatcher); openTimer.Stop();
        Genie.RestoreAll(); if (IsMain) { Genie.Quiet(Motion); if (Motion) Genie.Warm(); var keep = new DispatcherTimer(TimeSpan.FromSeconds(2), DispatcherPriority.Background, (_, _) => { if (Motion) Genie.Quiet(true); }, Dispatcher); Closed += (_, _) => keep.Stop(); /* someone else, or the settings of Windows, may switch it on again: then both movements would be seen */ Closed += (_, _) => Genie.Quiet(false); } foreach (var w in OpenApps.All()) { known.Add(w.Handle); if (IsMain) WindowHome.Old(w.Handle); }
        openCb = (_, ev, h, obj, child, _, _) => { if (obj == 0 && child == 0 && h != IntPtr.Zero) Moves(ev, h); if (obj == 0 && child == 0 && h != IntPtr.Zero && !openTimer.IsEnabled && Win.GetWindow(h, 4) == IntPtr.Zero) openTimer.Start(); };
        openHook = SN.SetWinEventHook(0x8001, 0x8003, IntPtr.Zero, openCb, 0, 0, 2); openHook2 = SN.SetWinEventHook(3, 3, IntPtr.Zero, openCb, 0, 0, 2); openHook3 = SN.SetWinEventHook(0x16, 0x16, IntPtr.Zero, openCb, 0, 0, 2); openHook4 = SN.SetWinEventHook(0x8018, 0x8018, IntPtr.Zero, openCb, 0, 0, 2); // destroyed, shown, hidden; in front; no longer cloaked
        Closed += (_, _) => { SN.UnhookWinEvent(openHook); SN.UnhookWinEvent(openHook2); SN.UnhookWinEvent(openHook3); SN.UnhookWinEvent(openHook4); }; RefreshOpen();
    }

    /// <summary>What a pinned icon stands for, in the words of OpenApps; null: not a program.</summary>
    static string KeyOf(DockItem it)
    {
        if (!string.IsNullOrEmpty(it.Widget)) return null; if (it.Args?.Contains(FilesApp.Monitor) == true) return OpenApps.Monitor; var p = IconLoader.Expand(it.Path); if (p.StartsWith(@"shell:AppsFolder\", StringComparison.OrdinalIgnoreCase)) return "app:" + p[17..];
        if (p.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) { if (!links.TryGetValue(p, out var t)) { try { dynamic ws = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")); t = (string)ws.CreateShortcut(p).TargetPath; } catch { t = ""; } links[p] = t; } p = t; }
        return p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? p : null;
    }
    static bool Explorer(string k) => k != null && Path.GetFileName(k).Equals("explorer.exe", StringComparison.OrdinalIgnoreCase);
    static bool Same(string key, OpenApps.Win_ w) => key != null && (key.Equals(w.Key, StringComparison.OrdinalIgnoreCase) || key.Equals(w.Id, StringComparison.OrdinalIgnoreCase) || w.Key == OpenApps.Files && Explorer(key) || !key.StartsWith("app:") && key.Equals(w.Path, StringComparison.OrdinalIgnoreCase));

    /// <summary>The open windows behind an icon.</summary>
    List<OpenApps.Win_> WindowsOf(Slot s)
    {
        var all = OpenApps.All(); if (s.Temp) return all.Where(w => w.Key.Equals(s.State as string, StringComparison.OrdinalIgnoreCase)).ToList();
        var k = KeyOf(s.Item); if (k == null) return new(); var r = all.Where(w => Same(k, w)).ToList(); return r.Where(w => !view.Slots.Any(o => o != s && !o.Temp && w.Id != null && w.Id.Equals(KeyOf(o.Item), StringComparison.OrdinalIgnoreCase))).ToList(); // a web app with an icon of its own does not belong to the browser
    }

    public void RefreshOpen()
    {
        if (!IsLoaded && order.Count > 0) return; opens = OpenApps.All(); var keys = view.Slots.Where(s => !s.Temp).Select(s => KeyOf(s.Item)).Where(k => k != null).ToList();
        var mine = Cfg.ShowOpen && IsMain ? opens.Where(w => !keys.Any(k => Same(k, w))).GroupBy(w => w.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase) : new();
        bool ch = false; foreach (var k in order.Where(k => !mine.ContainsKey(k)).ToList()) { order.Remove(k); temps.Remove(k); ch = true; }
        foreach (var (k, w) in mine) { if (temps.ContainsKey(k)) continue; var it = new DockItem { Label = k == OpenApps.Files ? "Nova Files" : k == OpenApps.Monitor ? MonitorWindow.Name_ : k.StartsWith("app:") && Path.GetFileName(w.Path).Equals("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase) ? w.Title : OpenApps.NameOf(w.Path), Args = k == OpenApps.Monitor ? "--files " + FilesApp.Monitor : "", Path = k == OpenApps.Files ? "explorer.exe" : k.StartsWith("app:") ? @"shell:AppsFolder\" + k[4..] : w.Path }; ImageSource img = null; try { img = k == OpenApps.Monitor ? Art.Get("activity", 256, () => { if (temps.TryGetValue(k, out var m)) { m.Image = Art.Get("activity", 256, null); view.InvalidateVisual(); } }) : IconLoader.Load(it); } catch { } temps[k] = new Slot { Item = it, Temp = true, State = k, Image = img }; order.Add(k); ch = true; }
        var on = new HashSet<Slot>(view.Slots.Where(s => !s.Temp && KeyOf(s.Item) is { } k && (Explorer(k) || k.StartsWith("app:")) && opens.Any(w => Same(k, w)))); if (!on.SetEquals(lit)) { lit = on; view.InvalidateVisual(); }
        if (ch) { PlaceTemps(); if (Len_() != lastPositionedCount) { lastPositionedCount = Len_(); PositionWindow(); } view.Kick(); view.InvalidateVisual(); }
    }
    HashSet<Slot> lit = new();

    void PlaceTemps()
    {
        view.Slots.RemoveAll(s => s.Temp); if (order.Count == 0) return; int at = view.Slots.Count; if (at > 0 && view.Slots[at - 1].Item.Path == RecycleBin) at--;
        var add = order.Select(k => temps[k]).ToList(); if (at > 0 && !DockView.IsGap(view.Slots[at - 1])) add.Insert(0, line); view.Slots.InsertRange(at, add);
    }
    int ItemAt(int slot) => view.Slots.Take(slot).Count(s => !s.Temp);
    /// <summary>Length of the window in icons: grows in steps, so that it does not move with every program.</summary>
    int Len_() => Cfg.Items.Count + (order.Count == 0 ? 0 : (order.Count + 1 + 3) / 4 * 4);

    // ---------- movements of windows ----------
    static bool Motion => ShellHost.Cfg?.Motion == true;
    IntPtr Me => new System.Windows.Interop.WindowInteropHelper(this).Handle;
    /// <summary>The icon a window belongs to, in pixels; the middle of the dock when it has none.</summary>
    System.Drawing.Rectangle IconOf(OpenApps.Win_ w, bool home = false)
    {
        if (home && (w.Key == OpenApps.Files || Explorer(w.Path)) && WindowHome.Tile(w.Handle) is (DockWindow d, DockItem it) && d.IsLoaded && d.view.Slots.FirstOrDefault(x => x.Item == it) is { } own) return d.Place(own);
        return Place(w == null ? null : view.Slots.FirstOrDefault(x => x != line && (x.Temp ? w.Key.Equals(x.State as string, StringComparison.OrdinalIgnoreCase) : Same(KeyOf(x.Item), w))));
    }
    /// <summary>Where an icon is, in pixels; null: the middle of the dock.</summary>
    System.Drawing.Rectangle Place(Slot s)
    {
        var b = view.BarScreenRect(); var r = s != null ? view.ScreenRect(s) : new Rect(b.X + b.Width / 2 - b.Height / 2, b.Y, b.Height, b.Height); if (s != null) { var o = ShiftOffsetPx(); r.Offset(-o.X, -o.Y); }
        if (wantHidden) { var e = FindScreen(Cfg.Monitor).Bounds; if (Cfg.Edge == "Bottom") r.Y = e.Bottom - 2; else if (Cfg.Edge == "Top") r.Y = e.Top - r.Height + 2; } return new System.Drawing.Rectangle((int)r.X, (int)r.Y, Math.Max(8, (int)r.Width), Math.Max(4, (int)r.Height));
    }
    void Moves(uint ev, IntPtr h)
    {
        if (ev == 0x8001) { known.Remove(h); if (IsMain) { Genie.Forget(h); WindowHome.Gone(h); } return; } if (!IsMain || ev is not (0x16 or 0x8002) || !Motion || gameHidden || Genie.Busy(h)) return;
        if (ev == 0x16) { if (OpenApps.One(h) is { } m && !m.Key.Equals("")) Genie.Minimise(h, IconOf(m), Me, Cfg.Edge); return; }
        if (!known.Add(h)) return; if (OpenApps.One(h) is not { } n || SN.IsIconic(h)) { known.Remove(h); return; } if (OpenApps.Ours(n.Key) || Genie.Fits(h, n.Path)) { if (WindowHome.Claim(h, n.Path, OpenApps.Ours(n.Key)) is { } icon) Genie.Open(h, icon, Me, true); else Genie.Open(h, IconOf(n, true), Me); }
    }
    /// <summary>Where a window goes when it is closed: to the icon it was opened from, otherwise to its icon in the dock.</summary>
    IntPtr WayBack(IntPtr h) { if (!Motion || gameHidden) return IntPtr.Zero; var w = OpenApps.One(h); if (w == null) { SN.GetWindowThreadProcessId(h, out int pid); if (!string.Equals(OpenApps.PathOf(pid), Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)) return IntPtr.Zero; w = new(h, "", OpenApps.Files, Environment.ProcessPath, null); } /* a window of Nova Files that is still cloaked */ return WindowHome.Pack(WindowHome.Find(h) ?? IconOf(w, true)); }
    void Bring(IntPtr h) { if (Motion && SN.IsIconic(h) && OpenApps.One(h) is { } w) Genie.Restore(h, IconOf(w), Me, Cfg.Edge); else Win.Activate(h); }

    bool ClickWindows(Slot s)
    {
        if (Cfg.ClickRunning != "Activate" && !s.Temp) return false; var w = WindowsOf(s); if (w.Count == 0) return false; var fg = Win.GetForegroundWindow(); int i = w.FindIndex(x => x.Handle == fg);
        if (w.Count == 1 && i == 0) Win.ShowWindow(fg, 6); else Bring(w[(i + 1) % w.Count].Handle); return true;
    }

    void TempMenu(ContextMenu cm, Slot s)
    {
        var w = WindowsOf(s); cm.Items.Add(new MenuItem { Header = s.Item.Label, IsEnabled = false, FontWeight = FontWeights.SemiBold }); var fg = Win.GetForegroundWindow();
        foreach (var x in w.Take(15)) { var m = MI((x.Title.Length > 60 ? x.Title[..60] + "…" : x.Title).Replace("_", "__"), () => Bring(x.Handle)); m.IsChecked = x.Handle == fg; cm.Items.Add(m); }
        cm.Items.Add(new Separator()); cm.Items.Add(MI("Nowe okno", () => Launch(s))); cm.Items.Add(MI("Zatrzymaj w doku" + (Cfg.Locked ? " (dok jest zablokowany)" : ""), () => { int at = ItemAt(view.Slots.IndexOf(s)); Cfg.Items.Insert(at, s.Item); order.Remove((string)s.State); temps.Remove((string)s.State); PlaceTemps(); view.Slots.Insert(Math.Min(at, view.Slots.Count), new Slot { Item = s.Item, Image = s.Image }); Changed(); RefreshOpen(); }, !Cfg.Locked));
        cm.Items.Add(MI("Ukryj", () => { foreach (var x in w) Win.ShowWindow(x.Handle, 6); })); AddClose(cm, w);
    }
    /// <summary>Always the last entry: closes the program, also when it is minimised.</summary>
    static void AddClose(ContextMenu cm, List<OpenApps.Win_> w)
    {
        if (w.Count == 0) return; cm.Items.Add(new Separator()); cm.Items.Add(MI(w.Count == 1 ? "Zamknij" : $"Zamknij wszystkie okna ({w.Count})", () => { foreach (var x in w) { void Ask() => Win.PostMessage(x.Handle, 0x10, IntPtr.Zero, IntPtr.Zero); if (w.Count == 1 && Motion && !OpenApps.Ours(x.Key) && Genie.Fits(x.Handle, x.Path)) Genie.Close(x.Handle, Ask); else Ask(); } }));
    }
    /// <summary>For tests: writes the menus of running programs and of the dock itself to menu.log; "--debug-menu NAME" also presses the last entry of that program.</summary>
    void MenuLog(string press)
    {
        string All_(ContextMenu m) => string.Join(" | ", m.Items.OfType<object>().Select(i => i is MenuItem x ? x.Header + (x.IsEnabled ? "" : " (off)") : "-")); var l = new List<string> { "DOCK: " + All_(BuildMenu(null)) };
        foreach (var s in view.Slots.Where(x => x != line && (x.Temp || WindowsOf(x).Count > 0)).ToList()) { var m = BuildMenu(s); l.Add((s.Temp ? "OPEN " : "PINNED ") + s.Item.Label + ": " + All_(m)); if (press != null && s.Item.Label == press) { ((MenuItem)m.Items[^1]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); l.Add("pressed " + ((MenuItem)m.Items[^1]).Header); } }
        foreach (var s in view.Slots.Where(x => !x.Temp && WindowsOf(x).Count == 0).Take(3)) l.Add("IDLE " + s.Item.Label + ": " + All_(BuildMenu(s))); File.WriteAllLines(Path.Combine(store.Dir, "menu.log"), l);
    }

    StartPanel startWin; bool startOpen;
    /// <summary>A press on the dock takes the keyboard from the menu, which then goes back by itself; the click that ends that press must not open it again.</summary>
    public void NotePress() => startOpen = startWin != null;
    /// <summary>Our own menu, out of the icon; a second click sends it back. Should it ever fail, the menu of Windows opens instead.</summary>
    void StartMenu(Slot s)
    {
        if (startOpen || startWin != null) { startOpen = false; startWin?.Back(); return; }
        try
        {
            stackWin?.Close(); ClosePreview(); double k = PresentationSource.FromVisual(this).CompositionTarget.TransformToDevice.M11; Rect seen = view.ScreenRect(s);
            var w = startWin = new StartPanel(Cfg, () => view.Slots.Contains(s) ? seen = view.ScreenRect(s) : seen, Cfg.Edge, k, Me, Motion, view.BarScreenRect()); view.Calm = true; w.Leaving += () => view.Calm = false; w.Closed += (_, _) => { if (startWin == w) startWin = null; }; w.Show(); w.Activate();
        }
        catch { var w = startWin; startWin = null; view.Calm = false; try { w?.Close(); } catch { } WinKey.Original(); }
    }
    static DockWindow StartDock => All.FirstOrDefault(d => d.HasStart && !d.gameHidden && !d.userHidden);
    /// <summary>The Windows key: the same as a click on the Start icon.</summary>
    static void StartKey() { if (StartDock is { } d && d.view.Slots.FirstOrDefault(s => s.Item.Widget == "Start") is { } s) { d.startOpen = false; d.StartMenu(s); } else WinKey.Original(); }
    public bool HasStart { get => Cfg.Items.Any(i => i.Widget == "Start"); set { if (value == HasStart) return; if (value) Cfg.Items.Insert(0, new DockItem { Label = "Start", Widget = "Start" }); else Cfg.Items.RemoveAll(i => i.Widget == "Start"); BuildSlots(); Changed(); } }
}
