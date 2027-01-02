using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NovaDock;

/// <summary>File operations through the Windows shell: our progress window (FileProgress), its conflict questions, its undo, its recycle bin.</summary>
static class FileOps
{
    public const string RecycleBin = "::{645FF040-5081-101B-9F08-00AA002F954E}";
    public const string ThisPC = "::{20D04FE0-3AEA-1069-A2D8-08002B30309D}";

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SHFILEOPSTRUCT { public IntPtr hwnd; public uint wFunc; public string pFrom, pTo; public ushort fFlags; public bool aborted; public IntPtr map; public string title; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHFileOperation(ref SHFILEOPSTRUCT op);

    internal static bool OldWay; static Task<bool> Run(IntPtr owner, uint func, IEnumerable<string> from, string to, ushort flags)
    {
        var all = from.ToArray(); var list = string.Join("\0", all) + "\0\0"; var verb = func switch { 1 => FileVerb.Move, 2 => FileVerb.Copy, _ => (flags & ALLOWUNDO) != 0 ? FileVerb.Recycle : FileVerb.Delete };
        var tcs = new TaskCompletionSource<bool>();
        var t = new Thread(() =>   // own STA thread: a long copy must not freeze the window
        {
            try
            {
                uint more = (flags & ALLOWUNDO) != 0 ? 0x20000000u | (verb == FileVerb.Recycle ? 0x00080000u : 0) : 0; // can be undone in Explorer; to the bin
                if (!OldWay && ShellOp.Run(owner, FileJob.For(verb, all, to), all, to, flags | more | 0x00040000u) is bool ok) { tcs.SetResult(ok); return; }
                var op = new SHFILEOPSTRUCT { hwnd = owner, wFunc = func, pFrom = list, pTo = to == null ? null : to + "\0\0", fFlags = flags };
                tcs.SetResult(SHFileOperation(ref op) == 0 && !op.aborted);
            }
            catch (Exception e) { tcs.SetException(e); }
        }) { IsBackground = false, Name = "file operation" };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        return tcs.Task;
    }

    const ushort ALLOWUNDO = 0x40, RENAMEONCOLLISION = 0x8, NOCONFIRMMKDIR = 0x200, WANTNUKEWARNING = 0x4000;
    /// <summary>To the recycle bin; Windows asks first when something would be erased for good (too big, network drive).</summary>
    public static Task<bool> Recycle(IntPtr owner, IEnumerable<string> p) => Run(owner, 3, p, null, ALLOWUNDO | WANTNUKEWARNING);
    internal static Task<bool> Erase(IntPtr owner, IEnumerable<string> p) => Run(owner, 3, p, null, 0x10);
    public static Task<bool> Copy(IntPtr owner, IEnumerable<string> p, string dir)
    {
        var a = p.ToArray();
        bool same = a.Length > 0 && string.Equals(Path.GetDirectoryName(a[0]), dir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        return Run(owner, 2, a, dir, (ushort)(ALLOWUNDO | NOCONFIRMMKDIR | (same ? RENAMEONCOLLISION : 0)));
    }
    public static Task<bool> Move(IntPtr owner, IEnumerable<string> p, string dir)
    {
        var a = p.Where(x => !string.Equals(Path.GetDirectoryName(x), dir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
                          && !string.Equals(x, dir, StringComparison.OrdinalIgnoreCase)).ToArray();
        return a.Length == 0 ? Task.FromResult(false) : Run(owner, 1, a, dir, ALLOWUNDO | NOCONFIRMMKDIR);
    }

    /// <summary>Same rule as Explorer: move inside a drive, copy between drives; Ctrl copies, Shift moves.</summary>
    public static DragDropEffects EffectFor(string[] files, string dir, DragDropKeyStates keys, DragDropEffects allowed)
    {
        bool sameDrive = files.Length > 0 && string.Equals(Path.GetPathRoot(files[0]), Path.GetPathRoot(dir), StringComparison.OrdinalIgnoreCase);
        var want = keys.HasFlag(DragDropKeyStates.ControlKey) ? DragDropEffects.Copy : keys.HasFlag(DragDropKeyStates.ShiftKey) ? DragDropEffects.Move
            : sameDrive ? DragDropEffects.Move : DragDropEffects.Copy;
        return allowed.HasFlag(want) ? want : allowed.HasFlag(DragDropEffects.Copy) ? DragDropEffects.Copy : DragDropEffects.None;
    }

    public static DataObject Data(IEnumerable<string> paths, bool cut)
    {
        var d = new DataObject();
        var l = new StringCollection(); l.AddRange(paths.Where(p => !p.StartsWith("::")).ToArray());
        d.SetFileDropList(l);
        d.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes(cut ? 2 : 5)));
        return d;
    }
    public static void ToClipboard(IEnumerable<string> paths, bool cut) { try { Clipboard.SetDataObject(Data(paths, cut), true); } catch { } }
    public static bool CanPaste() { try { return Clipboard.ContainsFileDropList(); } catch { return false; } }
    public static async Task Paste(IntPtr owner, string dir)
    {
        string[] files; bool cut = false;
        try
        {
            files = Clipboard.GetFileDropList().Cast<string>().ToArray();
            if (Clipboard.GetData("Preferred DropEffect") is MemoryStream ms) { var b = new byte[4]; if (ms.Read(b, 0, 4) == 4) cut = (BitConverter.ToInt32(b) & 2) != 0; }
        }
        catch { return; }
        if (files.Length == 0) return;
        if (cut) { if (await Move(owner, files, dir)) try { Clipboard.Clear(); } catch { } }
        else await Copy(owner, files, dir);
    }

    public static string Unique(string dir, string name, string ext)
    {
        var p = Path.Combine(dir, name + ext);
        for (int i = 2; File.Exists(p) || Directory.Exists(p); i++) p = Path.Combine(dir, $"{name} ({i}){ext}");
        return p;
    }

    /// <summary>Renames; returns an explanation when it cannot be done, null when it worked.</summary>
    public static string Rename(string path, string newName, out string result)
    {
        result = path;
        newName = newName.Trim();
        if (newName.Length == 0) return null;
        if (newName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return "Nazwa nie może zawierać znaków \\ / : * ? \" < > |";
        var to = Path.Combine(Path.GetDirectoryName(path), newName);
        if (to == path) return null;
        try
        {
            bool caseOnly = string.Equals(to, path, StringComparison.OrdinalIgnoreCase);
            if (!caseOnly && (File.Exists(to) || Directory.Exists(to))) return $"„{newName}” już tu jest.";
            if (Directory.Exists(path)) Directory.Move(path, to); else File.Move(path, to);
            result = to; return null;
        }
        catch (Exception e) { return e.Message; }
    }

    public static string DisplayName(string p)
    {
        var ext = Path.GetExtension(p).ToLowerInvariant();
        if (Directory.Exists(p)) return Path.GetFileName(p);
        return ext is ".lnk" or ".url" or ".appref-ms" || SN.HideExtensions ? Path.GetFileNameWithoutExtension(p) : Path.GetFileName(p);
    }

    /// <summary>Opens files with their program; folders in Nova Files when the user chose it, otherwise in Explorer.</summary>
    /// <summary>The folder a shortcut leads to; null when it leads to something else, or nowhere, or to a place in the network that does not answer at once.</summary>
    public static string FolderOf(string path) => Target(path) is { } l ? Folder(l.path, l.args) : null;
    /// <summary>The program or file a shortcut leads to; null when it says nothing.</summary>
    public static string TargetOf(string path) => Target(path) is { path: { Length: > 0 } p } ? Environment.ExpandEnvironmentVariables(p) : null;
    static (string path, string args)? Target(string path)
    {
        if (path == null || !path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || !File.Exists(path)) return null;
        try
        {
            var l = (IShellLink)new ShellLink(); ((System.Runtime.InteropServices.ComTypes.IPersistFile)l).Load(path, 0); string t, args; try { var b = new System.Text.StringBuilder(1024); l.GetPath(b, b.Capacity, IntPtr.Zero, 0); t = b.ToString(); b.Clear(); l.GetArguments(b, b.Capacity); args = b.ToString().Trim(); } finally { Marshal.ReleaseComObject(l); }
            return (t, args);
        }
        catch { return null; }
    }
    /// <summary>A folder itself, or Explorer told to show one.</summary>
    public static string Folder(string path, string args = "")
    {
        static bool Is(string p) => p.StartsWith(@"\") ? Task.Run(() => Directory.Exists(p)) is var t && t.Wait(700) && t.Result : Directory.Exists(p); if (string.IsNullOrWhiteSpace(path)) return null; path = Environment.ExpandEnvironmentVariables(path);
        if (Path.GetFileName(path).Equals("explorer.exe", StringComparison.OrdinalIgnoreCase)) { var a = Environment.ExpandEnvironmentVariables(args ?? "").Trim().Trim('"'); return Path.IsPathFullyQualified(a) && Is(a) ? a : null; } return Is(path) ? path : null;
    }
    /// <summary>Shows a file in its folder, in Nova Files when folders open there.</summary>
    public static void Reveal(string path) { if (ShellHost.Cfg?.OwnFiles == true) StartFiles("select:" + path, ShellHost.Dir); else Process.Start("explorer.exe", $"/select,\"{path}\""); }
    [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class ShellLink { }
    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellLink
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder f, int n, IntPtr data, int flags); void GetIDList(out IntPtr l); void SetIDList(IntPtr l); void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder s, int n); void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string s);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder s, int n); void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string s); void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder s, int n);
    }

    public static void Open(string path, bool novaFiles, string dir = null, bool admin = false)
    {
        try
        {
            if (novaFiles && !admin && FolderOf(path) is { } lead) { StartFiles(lead, dir); return; } // given to Windows it would show its own window first, for a moment
            if (path == RecycleBin || path == ThisPC)
            {
                if (novaFiles) StartFiles(path == ThisPC ? "home:" : "bin:", dir);
                else FileHandler.Windows("shell:" + path);
                return;
            }
            if (Directory.Exists(path)) { if (novaFiles) StartFiles(path, dir); else FileHandler.Windows($"\"{path}\""); return; }
            var psi = new ProcessStartInfo(path) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(path) ?? "" };
            if (admin) psi.Verb = "runas";
            Process.Start(psi)?.Dispose();
        }
        catch (System.ComponentModel.Win32Exception e) when (e.NativeErrorCode == 1223) { } // cancelled by the user
        catch (Exception e) { MessageBox.Show($"Nie można otworzyć:\n{path}\n\n{e.Message}", "NovaDock", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    public static void StartFiles(string path, string configDir)
    {
        bool own = configDir == null || string.Equals(configDir, ShellConfig.DefaultDir, StringComparison.OrdinalIgnoreCase); if (own && FilesApp.Ask(path)) return;
        var psi = new ProcessStartInfo(Environment.ProcessPath) { UseShellExecute = false };
        psi.ArgumentList.Add("--files"); psi.ArgumentList.Add(path);
        if (configDir != null && !string.Equals(configDir, ShellConfig.DefaultDir, StringComparison.OrdinalIgnoreCase)) { psi.ArgumentList.Add("--config-dir"); psi.ArgumentList.Add(configDir); }
        Process.Start(psi)?.Dispose();
    }

    public static string Kind(string p, bool dir)
    {
        if (dir) return "Foldery";
        return Path.GetExtension(p).ToLowerInvariant() switch
        {
            ".lnk" or ".url" or ".exe" or ".appref-ms" or ".rdp" or ".msi" or ".bat" or ".cmd" => "Programy",
            ".jpg" or ".jpeg" or ".png" or ".gif" or ".webp" or ".bmp" or ".svg" or ".heic" or ".tif" or ".tiff" or ".psd" or ".avif" => "Obrazy",
            ".pdf" or ".doc" or ".docx" or ".odt" or ".txt" or ".rtf" or ".xls" or ".xlsx" or ".ods" or ".csv" or ".ppt" or ".pptx" or ".md" or ".epub" => "Dokumenty",
            ".mp4" or ".mkv" or ".avi" or ".mov" or ".webm" or ".wmv" => "Filmy",
            ".mp3" or ".flac" or ".wav" or ".m4a" or ".ogg" or ".aac" => "Muzyka",
            ".zip" or ".rar" or ".7z" or ".tar" or ".gz" or ".iso" => "Archiwa",
            _ => "Inne",
        };
    }

    public static string Size(long b) => b < 1024 ? $"{b} B" : b < 1048576 ? $"{b / 1024.0:0} KB" : b < 1073741824 ? $"{b / 1048576.0:0.0} MB" : $"{b / 1073741824.0:0.0} GB";
}

/// <summary>Thumbnails and icons on a few STA threads, newest request first (what is on screen now matters most).</summary>
static class Thumbs
{
    static readonly Stack<Action> work = new();
    static bool started;

    public static void Request(string path, int size, Action<ImageSource, bool> done)
    {
        lock (work)
        {
            work.Push(() => { var (img, thumb) = Load(path, size); done(img, thumb); });
            Monitor.Pulse(work);
            if (started) return;
            started = true;
        }
        for (int i = 0; i < 3; i++)
        {
            var t = new Thread(() =>
            {
                while (true)
                {
                    Action a;
                    lock (work) { while (work.Count == 0) Monitor.Wait(work); a = work.Pop(); }
                    try { a(); } catch { }
                }
            }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "thumbs" };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }
    }

    public static (ImageSource img, bool thumb) Load(string path, int size)
    {
        bool media = FileOps.Kind(path, false) is "Obrazy" or "Filmy" && !path.EndsWith(".svg", StringComparison.OrdinalIgnoreCase);
        ImageSource img = null;
        try { img = IconLoader.Shell(path, size, media ? 0x1 : 0x1 | 0x4); } catch { }
        if (media && img is BitmapSource b && (HasTransparentCorner(b) || b.PixelWidth == b.PixelHeight && b.PixelWidth >= size && !LooksOpaque(b))) media = false; // only the file-type icon came back
        if (img is BitmapSource bs && !media) img = TrimSmall(bs);
        return (img ?? IconLoader.Letter(FileOps.DisplayName(path)), media && img != null);
    }

    static byte[] Alpha(BitmapSource b, out int stride)
    {
        stride = b.PixelWidth * 4;
        var c = b.Format == PixelFormats.Pbgra32 || b.Format == PixelFormats.Bgra32 ? b : new FormatConvertedBitmap(b, PixelFormats.Bgra32, null, 0);
        var px = new byte[stride * b.PixelHeight];
        c.CopyPixels(px, stride, 0);
        return px;
    }
    static bool HasTransparentCorner(BitmapSource b) { var p = Alpha(b, out int s); return p[3] == 0 && p[s - 1] == 0 && p[^1] == 0; }
    static bool LooksOpaque(BitmapSource b) { var p = Alpha(b, out int s); int y = b.PixelHeight / 2; return p[y * s + 3] > 200; }

    /// <summary>Old programs carry only a 32-48 px icon and Windows centres it on an empty 256 px sheet: cut the sheet away.</summary>
    static ImageSource TrimSmall(BitmapSource b)
    {
        var p = Alpha(b, out int stride);
        int w = b.PixelWidth, h = b.PixelHeight, l = w, t = h, r = -1, bt = -1, m = w / 8, rim = 0;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                if (p[y * stride + x * 4 + 3] > 8) { if (x < m || y < m || x >= w - m || y >= h - m) { if (p[y * stride + x * 4 + 3] > 200) rim++; continue; } if (x < l) l = x; if (x > r) r = x; if (y < t) t = y; if (y > bt) bt = y; }
        if (r < 0 || rim > w * h * 0.005) return b;   // solid pixels near the edge: a full-size icon (the frame Windows adds is only translucent)
        int side = Math.Max(r - l, bt - t) + 1;
        if (side > w * 0.45) return b;
        int cx = (l + r) / 2, cy = (t + bt) / 2; side = Math.Min(w, side + 4);
        int x0 = Math.Clamp(cx - side / 2, 0, w - side), y0 = Math.Clamp(cy - side / 2, 0, h - side);
        var cb = new CroppedBitmap(b, new Int32Rect(x0, y0, side, side));
        cb.Freeze();
        return cb;
    }
}

/// <summary>The real Windows context menu of files (with entries of installed programs).</summary>
static class NativeMenu
{
    [ComImport, Guid("000214E6-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellFolder
    {
        [PreserveSig] int ParseDisplayName(IntPtr h, IntPtr bc, [MarshalAs(UnmanagedType.LPWStr)] string n, out uint e, out IntPtr pidl, ref uint a);
        [PreserveSig] int EnumObjects(IntPtr h, int f, out IntPtr e);
        [PreserveSig] int BindToObject(IntPtr p, IntPtr bc, ref Guid r, out IntPtr o);
        [PreserveSig] int BindToStorage(IntPtr p, IntPtr bc, ref Guid r, out IntPtr o);
        [PreserveSig] int CompareIDs(IntPtr l, IntPtr a, IntPtr b);
        [PreserveSig] int CreateViewObject(IntPtr h, ref Guid r, [MarshalAs(UnmanagedType.Interface)] out object o);
        [PreserveSig] int GetAttributesOf(uint n, IntPtr[] a, ref uint f);
        [PreserveSig] int GetUIObjectOf(IntPtr h, uint n, [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] IntPtr[] a, ref Guid r, IntPtr res, [MarshalAs(UnmanagedType.Interface)] out object o);
    }
    [ComImport, Guid("000214e4-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IContextMenu
    {
        [PreserveSig] int QueryContextMenu(IntPtr m, uint i, uint first, uint last, uint flags);
        [PreserveSig] int InvokeCommand(ref CMINVOKE c);
        [PreserveSig] int GetCommandString(UIntPtr id, uint t, IntPtr r, IntPtr buf, uint n);
    }
    [ComImport, Guid("000214f4-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IContextMenu2
    {
        [PreserveSig] int QueryContextMenu(IntPtr m, uint i, uint first, uint last, uint flags);
        [PreserveSig] int InvokeCommand(ref CMINVOKE c);
        [PreserveSig] int GetCommandString(UIntPtr id, uint t, IntPtr r, IntPtr buf, uint n);
        [PreserveSig] int HandleMenuMsg(uint m, IntPtr w, IntPtr l);
    }
    [StructLayout(LayoutKind.Sequential)]
    struct CMINVOKE { public int cbSize, fMask; public IntPtr hwnd, lpVerb, lpParameters, lpDirectory; public int nShow, dwHotKey; public IntPtr hIcon, lpTitle, lpVerbW, lpParametersW, lpDirectoryW, lpTitleW; public SN.POINT pt; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHParseDisplayName(string n, IntPtr bc, out IntPtr pidl, uint ain, out uint aout);
    [DllImport("shell32.dll")] static extern int SHBindToParent(IntPtr pidl, ref Guid r, [MarshalAs(UnmanagedType.Interface)] out object o, out IntPtr child);
    [DllImport("user32.dll")] static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll")] static extern int GetMenuItemCount(IntPtr m);
    [DllImport("user32.dll")] static extern bool DestroyMenu(IntPtr m);
    [DllImport("user32.dll")] static extern int TrackPopupMenuEx(IntPtr m, uint f, int x, int y, IntPtr h, IntPtr p);
    [DllImport("uxtheme.dll", EntryPoint = "#135")] static extern int SetPreferredAppMode(int mode);
    [DllImport("uxtheme.dll", EntryPoint = "#136")] static extern void FlushMenuThemes();
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SHELLEXECUTEINFO { public int cbSize; public uint fMask; public IntPtr hwnd; public string lpVerb, lpFile, lpParameters, lpDirectory; public int nShow; public IntPtr hInstApp, lpIDList; public string lpClass; public IntPtr hkeyClass; public uint dwHotKey; public IntPtr hIcon, hProcess; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern bool ShellExecuteEx(ref SHELLEXECUTEINFO i);

    public static void Properties(string path, IntPtr owner)
    {
        var i = new SHELLEXECUTEINFO { fMask = 0xC, hwnd = owner, lpVerb = "properties", lpFile = path, nShow = 5 };
        i.cbSize = Marshal.SizeOf(i);
        ShellExecuteEx(ref i);
    }

    public static void Show(HwndSource src, string[] paths, int x, int y, Action rename, Action<int> probe = null)
    {
        var pidls = new List<IntPtr>(); IntPtr menu = IntPtr.Zero;
        HwndSourceHook hook = null; object folderObj = null, cmObj = null;
        try
        {
            try { SetPreferredAppMode(SN.SystemDark() ? 2 : 3); FlushMenuThemes(); } catch { }
            var children = new List<IntPtr>();
            string parent = Path.GetDirectoryName(paths[0]);
            foreach (var p in paths.Where(p => p == paths[0] || !p.StartsWith("::") && Path.GetDirectoryName(p) == parent)) // one menu = one folder
            {
                if (SHParseDisplayName(p, IntPtr.Zero, out var pidl, 0, out _) != 0) continue;
                pidls.Add(pidl);
                var iid = typeof(IShellFolder).GUID;
                if (SHBindToParent(pidl, ref iid, out var f, out var child) != 0) continue;
                folderObj ??= f; children.Add(child);
            }
            if (folderObj == null) return;
            var icm = typeof(IContextMenu).GUID;
            if (((IShellFolder)folderObj).GetUIObjectOf(src.Handle, (uint)children.Count, children.ToArray(), ref icm, IntPtr.Zero, out cmObj) != 0) return;
            var cm = (IContextMenu)cmObj; var cm2 = cmObj as IContextMenu2;
            menu = CreatePopupMenu();
            cm.QueryContextMenu(menu, 0, 1, 0x7FFF, 0x10 | 0x4); // CANRENAME | EXPLORE
            if (probe != null) { probe(GetMenuItemCount(menu)); return; } // test: build it, do not show it
            hook = (IntPtr h, int m, IntPtr w, IntPtr l, ref bool handled) =>
            {
                if (cm2 != null && m is 0x117 or 0x2B or 0x2C or 0x120) // submenus, owner-drawn entries
                    if (cm2?.HandleMenuMsg((uint)m, w, l) == 0) { handled = true; return m == 0x117 ? IntPtr.Zero : (IntPtr)1; }
                return IntPtr.Zero;
            };
            src.AddHook(hook);
            SN.SetForegroundWindow(src.Handle);
            int cmd = TrackPopupMenuEx(menu, 0x100 | 0x2, x, y, src.Handle, IntPtr.Zero); // RETURNCMD | RIGHTBUTTON
            if (cmd <= 0) return;
            var buf = Marshal.AllocHGlobal(520);
            try
            {
                Marshal.WriteInt16(buf, 0);
                if (cm.GetCommandString((UIntPtr)(uint)(cmd - 1), 4, IntPtr.Zero, buf, 260) == 0 && Marshal.PtrToStringUni(buf) == "rename" && rename != null) { rename(); return; }
            }
            catch { }
            finally { Marshal.FreeHGlobal(buf); }
            var ci = new CMINVOKE { fMask = 0x20000000 | 0x4000, hwnd = src.Handle, lpVerb = (IntPtr)(cmd - 1), lpVerbW = (IntPtr)(cmd - 1), nShow = 1, pt = new SN.POINT { X = x, Y = y } };
            ci.cbSize = Marshal.SizeOf(ci);
            cm.InvokeCommand(ref ci);
        }
        finally
        {
            if (hook != null) src.RemoveHook(hook);
            if (menu != IntPtr.Zero) DestroyMenu(menu);
            foreach (var p in pidls) Marshal.FreeCoTaskMem(p);
            if (cmObj != null) Marshal.ReleaseComObject(cmObj);
            if (folderObj != null) Marshal.ReleaseComObject(folderObj);
        }
    }
}
