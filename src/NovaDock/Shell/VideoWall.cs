using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using WF = System.Windows.Forms;
using global::Windows.Media.Core;
using global::Windows.Media.Playback;
using global::Windows.UI.Composition;
using global::Windows.UI.Composition.Desktop;

namespace NovaDock;

/// <summary>A picture or a film as the wallpaper.</summary>
static class Wallpaper
{
    public static bool Film(string p) => FileOps.Kind(p, false) == "Filmy";
    public static bool Fits(string p) => FileOps.Kind(p, false) == "Obrazy" && Path.GetExtension(p).ToLowerInvariant() is not (".svg" or ".psd");

    /// <summary>A picture goes to Windows itself. Returns what went wrong, or null.</summary>
    public static string Picture(string path)
    {
        string err = null; var t = new Thread(() => { try { var w = (IDesktopWallpaper)new DesktopWallpaperClass(); w.SetWallpaper(null, path); Marshal.ReleaseComObject(w); } catch (Exception e) { err = "Windows nie przyjął tego obrazka: " + e.Message; } }); t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join(8000); return err;
    }
    [ComImport, Guid("C2CF3110-460E-4fc1-B9D0-8A1C0C9CC4BD")] class DesktopWallpaperClass { }
    [ComImport, Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IDesktopWallpaper { void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitor, [MarshalAs(UnmanagedType.LPWStr)] string path); }
}

/// <summary>
/// The film behind the desktop icons: muted, in a loop, decoded by the graphics card and handed straight to the compositor of Windows, so our own drawing has no part in it.
/// The window belongs to the wallpaper window of Explorer, the desktop window belongs to this one: that keeps the order. Closed while a game runs.
/// </summary>
sealed class VideoWall : WF.NativeWindow, IDisposable
{
    static object queue; static Compositor comp; MediaPlayer player; MediaPlayerSurface surface; DesktopWindowTarget target; public readonly string Path_; public event Action<string> Failed; public bool Playing;
    public VideoWall(string path, System.Drawing.Rectangle at)
    {
        Path_ = path; CreateHandle(new WF.CreateParams { Caption = "NovaDock – tapeta wideo", Style = unchecked((int)0x80000000), ExStyle = SN.WS_EX_TOOLWINDOW | SN.WS_EX_NOACTIVATE | 0x20 | 0x200000 | (Top ? 8 : 0), X = at.X, Y = at.Y, Width = at.Width, Height = at.Height }); SN.MarkOurs(Handle); if (!Top) SN.SetWindowLongPtr(Handle, -8, SN.FindWindow("Progman", null));
        if (queue == null) { CreateDispatcherQueueController(new QueueOptions { size = 12, thread = 2, apartment = 0 }, out var q); queue = q; } comp ??= new Compositor();
        var raw = WinRT.MarshalInspectable<Compositor>.FromManaged(comp); var inter = (ICompositorDesktopInterop)Marshal.GetObjectForIUnknown(raw); inter.CreateDesktopWindowTarget(Handle, false, out var t); target = DesktopWindowTarget.FromAbi(t); Marshal.Release(t); Marshal.Release(raw);
        player = new MediaPlayer { IsMuted = true, IsLoopingEnabled = true, AutoPlay = true }; player.CommandManager.IsEnabled = false; var ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        player.MediaFailed += (_, e) => { var m = $"{e.Error} {e.ErrorMessage}"; ui.BeginInvoke(() => Failed?.Invoke(m)); }; player.MediaOpened += (_, _) => { Playing = true; ui.BeginInvoke(() => Sharp(size)); }; Sharp(at.Size); player.Source = MediaSource.CreateFromUri(new Uri(path));
        surface = player.GetSurface(comp); var b = comp.CreateSurfaceBrush(surface.CompositionSurface); b.Stretch = CompositionStretch.UniformToFill; var v = comp.CreateSpriteVisual(); v.RelativeSizeAdjustment = System.Numerics.Vector2.One; v.Brush = b; target.Root = v;
        SN.SetWindowPos(Handle, (IntPtr)1, at.X, at.Y, at.Width, at.Height, 0x0050);
    }
    /// <summary>The player draws into a picture of a small size of its own unless told how large the film is seen; stretched over the screen that was all squares.</summary>
    void Sharp(System.Drawing.Size s)
    {
        size = s; if (player == null || s.Width < 1 || s.Height < 1) return; double w = s.Width, h = s.Height; var p = player.PlaybackSession; if (p.NaturalVideoWidth > 0 && p.NaturalVideoHeight > 0) { double k = Math.Max(w / p.NaturalVideoWidth, h / p.NaturalVideoHeight); w = p.NaturalVideoWidth * k; h = p.NaturalVideoHeight * k; }
        if (!NoSize) player.SetSurfaceSize(new global::Windows.Foundation.Size(Math.Round(w), Math.Round(h))); Drawn = $"film {p.NaturalVideoWidth}x{p.NaturalVideoHeight}, drawn at {w:0}x{h:0}";
    }
    System.Drawing.Size size; internal string Drawn = ""; internal static bool NoSize, Top; // for the tests
    public void Place(System.Drawing.Rectangle at) { if (at.Size != size) Sharp(at.Size); Put(at); }
    void Put(System.Drawing.Rectangle at) => SN.SetWindowPos(Handle, (IntPtr)1, at.X, at.Y, at.Width, at.Height, 0x0010);
    protected override void WndProc(ref WF.Message m)
    {
        if (m.Msg == 0x46 && !Top) { var p = Marshal.PtrToStructure<SN.WINDOWPOS>(m.LParam); p.after = (IntPtr)1; p.flags &= ~0x0004; Marshal.StructureToPtr(p, m.LParam, false); } else if (m.Msg == 0x21) { m.Result = (IntPtr)3; return; } base.WndProc(ref m);
    }
    internal void Seek(double s) => player.PlaybackSession.Position = TimeSpan.FromSeconds(s);
    public void Dispose()
    {
        try { if (target != null) target.Root = null; surface?.Dispose(); if (player != null) { player.Source = null; player.Dispose(); } target?.Dispose(); } catch { } player = null; surface = null; target = null; if (Handle != IntPtr.Zero) DestroyHandle();
    }
    [StructLayout(LayoutKind.Sequential)] struct QueueOptions { public int size, thread, apartment; }
    [DllImport("CoreMessaging.dll", PreserveSig = false)] static extern void CreateDispatcherQueueController(QueueOptions o, [MarshalAs(UnmanagedType.IUnknown)] out object c);
    [ComImport, Guid("29E691FA-4567-4DCA-B319-D0F207EB6807"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface ICompositorDesktopInterop { void CreateDesktopWindowTarget(IntPtr h, bool top, out IntPtr t); }
}
