using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using global::Windows.Media.Control;
using global::Windows.Storage.Streams;

namespace NovaDock;

using Session = GlobalSystemMediaTransportControlsSession;
using Manager = GlobalSystemMediaTransportControlsSessionManager;
using Status = GlobalSystemMediaTransportControlsSessionPlaybackStatus;

public sealed record Track(string Title, string Artist, string App, ImageSource Art, Color Accent, bool Playing, TimeSpan Position, DateTimeOffset At, TimeSpan Duration)
{
    public TimeSpan Now
    {
        get
        {
            var p = Playing && At != default ? Position + (DateTimeOffset.Now - At) : Position;
            return p < TimeSpan.Zero ? TimeSpan.Zero : Duration > TimeSpan.Zero && p > Duration ? Duration : p;
        }
    }
}

/// <summary>
/// "Now playing" of any app that reports to Windows media controls, and its control.
/// The session-following logic is adapted from Atoll (github.com/Fuwni/dynamic-island-windows, MIT, (c) 2026 Fuwni); see THIRD-PARTY.md.
/// </summary>
public sealed class MediaHub
{
    readonly object gate = new();
    Manager manager; Session session;
    string title = "", artist = "", app = ""; ImageSource art; Color accent = Colors.White;
    bool playing; TimeSpan position, duration; DateTimeOffset at;
    public event Action Changed;

    public Track Current
    {
        get { lock (gate) return session == null || title.Length == 0 ? null : new Track(title, artist, app, art, accent, playing, position, at, duration); }
    }

    public async Task Init()
    {
        manager = await Manager.RequestAsync();
        manager.CurrentSessionChanged += (m, _) =>
        {
            try
            {
                var cur = m.GetCurrentSession();
                // never jump from something that plays to something paused
                if (playing && session != null && cur != null && cur.SourceAppUserModelId != session.SourceAppUserModelId && cur.GetPlaybackInfo().PlaybackStatus != Status.Playing) return;
                Attach(cur);
            }
            catch { }
        };
        Attach(manager.GetCurrentSession());
    }

    /// <summary>Once a second: Windows' "current" session may be a paused tab while another app plays.</summary>
    public void Poll()
    {
        if (manager == null || playing) return;
        try
        {
            var p = manager.GetSessions().FirstOrDefault(s => s.GetPlaybackInfo().PlaybackStatus == Status.Playing);
            if (p != null && p.SourceAppUserModelId != session?.SourceAppUserModelId) Attach(p);
        }
        catch { }
    }

    void Attach(Session s)
    {
        lock (gate)
        {
            if (session != null) { session.MediaPropertiesChanged -= OnProps; session.PlaybackInfoChanged -= OnPlayback; session.TimelinePropertiesChanged -= OnTimeline; }
            session = s; title = artist = app = ""; art = null; playing = false; position = duration = default; at = default;
            if (s != null)
            {
                s.MediaPropertiesChanged += OnProps; s.PlaybackInfoChanged += OnPlayback; s.TimelinePropertiesChanged += OnTimeline;
                app = Pretty(s.SourceAppUserModelId ?? "");
                ReadPlayback(s); ReadTimeline(s);
            }
        }
        Changed?.Invoke();
        if (s != null) _ = ReadProps(s);
    }

    void OnProps(Session s, MediaPropertiesChangedEventArgs e) => _ = ReadProps(s);
    void OnPlayback(Session s, PlaybackInfoChangedEventArgs e) { lock (gate) if (s == session) ReadPlayback(s); Changed?.Invoke(); }
    void OnTimeline(Session s, TimelinePropertiesChangedEventArgs e) { lock (gate) if (s == session) ReadTimeline(s); Changed?.Invoke(); }

    void ReadPlayback(Session s)
    {
        try
        {
            bool was = playing;
            playing = s.GetPlaybackInfo().PlaybackStatus == Status.Playing;
            if (was && !playing && at != default) { position += DateTimeOffset.Now - at; at = DateTimeOffset.Now; } // freeze where it stopped
            else if (!was && playing) at = DateTimeOffset.Now;
        }
        catch { }
    }
    void ReadTimeline(Session s)
    {
        try { var t = s.GetTimelineProperties(); position = t.Position; duration = t.EndTime - t.StartTime; at = t.LastUpdatedTime; } catch { }
    }
    async Task ReadProps(Session s)
    {
        try
        {
            var p = await s.TryGetMediaPropertiesAsync();
            if (p == null) return;
            var a = p.Thumbnail != null ? await LoadArt(p.Thumbnail) : null;
            lock (gate)
            {
                if (s != session) return;
                title = p.Title ?? ""; artist = p.Artist ?? ""; art = a; accent = a is BitmapSource b ? Accent(b) : Colors.White;
            }
            Changed?.Invoke();
        }
        catch { } // the player closed meanwhile
    }

    static async Task<ImageSource> LoadArt(IRandomAccessStreamReference r)
    {
        try
        {
            using var ras = await r.OpenReadAsync();
            using var st = ras.AsStreamForRead();
            var ms = new MemoryStream(); await st.CopyToAsync(ms); ms.Position = 0;
            var b = new BitmapImage();
            b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.DecodePixelWidth = 260; b.StreamSource = ms; b.EndInit(); b.Freeze();
            return b;
        }
        catch { return null; }
    }

    /// <summary>The cover's most vivid colour, lifted until it reads well on black.</summary>
    public static Color Accent(BitmapSource src)
    {
        try
        {
            var s = new FormatConvertedBitmap(new TransformedBitmap(src, new ScaleTransform(24.0 / src.PixelWidth, 24.0 / src.PixelHeight)), PixelFormats.Bgra32, null, 0);
            int st = s.PixelWidth * 4; var px = new byte[st * s.PixelHeight]; s.CopyPixels(px, st, 0);
            double r = 0, g = 0, b = 0, w = 0;
            for (int i = 0; i < px.Length; i += 4)
            {
                double mx = Math.Max(px[i], Math.Max(px[i + 1], px[i + 2])), mn = Math.Min(px[i], Math.Min(px[i + 1], px[i + 2]));
                double sat = mx == 0 ? 0 : (mx - mn) / mx, k = sat * sat * mx / 255 + 0.001;
                b += px[i] * k; g += px[i + 1] * k; r += px[i + 2] * k; w += k;
            }
            r /= w; g /= w; b /= w;
            double lum = (0.3 * r + 0.59 * g + 0.11 * b) / 255, up = lum < 0.55 ? (0.55 - lum) / (1 - lum) : 0;
            return Color.FromRgb((byte)(r + (255 - r) * up), (byte)(g + (255 - g) * up), (byte)(b + (255 - b) * up));
        }
        catch { return Colors.White; }
    }

    public async void PlayPause() { try { if (session != null) await session.TryTogglePlayPauseAsync(); } catch { } }
    public async void Next() { try { if (session != null) await session.TrySkipNextAsync(); } catch { } }
    public async void Previous() { try { if (session != null) await session.TrySkipPreviousAsync(); } catch { } }
    public async void Seek(TimeSpan t) { try { if (session != null && await session.TryChangePlaybackPositionAsync(t.Ticks)) { lock (gate) { position = t; at = DateTimeOffset.Now; } Changed?.Invoke(); } } catch { } }

    static string Pretty(string id)
    {
        int crx = id.IndexOf("._crx_", StringComparison.OrdinalIgnoreCase);
        if (crx > 0) return id[..crx];
        int bang = id.LastIndexOf('!'); if (bang >= 0) id = id[(bang + 1)..];
        if (id.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) id = id[..^4];
        return id.Length == 0 ? "" : char.ToUpper(id[0]) + id[1..];
    }
}

/// <summary>Master volume, mute and the current loudness of the default output. Plain Core Audio, no extra library.</summary>
public sealed class Speaker
{
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class EnumeratorClass { }
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IEnumerator { [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out IntPtr c); [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IDevice d); }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDevice { [PreserveSig] int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o); [PreserveSig] int OpenPropertyStore(int a, out IntPtr s); [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id); }
    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IVolume
    {
        [PreserveSig] int Register(IntPtr n); [PreserveSig] int Unregister(IntPtr n); [PreserveSig] int ChannelCount(out int n);
        [PreserveSig] int SetDb(float v, ref Guid c); [PreserveSig] int SetScalar(float v, ref Guid c); [PreserveSig] int GetDb(out float v); [PreserveSig] int GetScalar(out float v);
        [PreserveSig] int SetChDb(int ch, float v, ref Guid c); [PreserveSig] int SetChScalar(int ch, float v, ref Guid c); [PreserveSig] int GetChDb(int ch, out float v); [PreserveSig] int GetChScalar(int ch, out float v);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool m, ref Guid c); [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool m);
    }
    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMeter { [PreserveSig] int GetPeakValue(out float p); }

    IVolume vol; IMeter meter; string id; long checkedAt;

    bool Ensure()
    {
        if (vol != null && Environment.TickCount64 - checkedAt < 3000) return true;
        checkedAt = Environment.TickCount64;
        IEnumerator en = null; IDevice d = null;
        try
        {
            en = (IEnumerator)new EnumeratorClass();
            if (en.GetDefaultAudioEndpoint(0, 1, out d) != 0) { vol = null; meter = null; id = null; return false; }
            d.GetId(out var now);
            if (now == id && vol != null) return true;   // headphones not swapped
            var iv = typeof(IVolume).GUID; var im = typeof(IMeter).GUID;
            d.Activate(ref iv, 23, IntPtr.Zero, out var o1); d.Activate(ref im, 23, IntPtr.Zero, out var o2);
            vol = o1 as IVolume; meter = o2 as IMeter; id = now;
            return vol != null;
        }
        catch { vol = null; return false; }
        finally { if (d != null) Marshal.ReleaseComObject(d); if (en != null) Marshal.ReleaseComObject(en); }
    }

    public (double level, bool mute, string device)? Read()
    {
        if (!Ensure() || vol.GetScalar(out var v) != 0) { vol = null; return null; }
        vol.GetMute(out var m);
        return (v, m, id);
    }
    public double Peak() => Ensure() && meter != null && meter.GetPeakValue(out var p) == 0 ? p : 0;
    public void Mute(bool on) { var g = Guid.Empty; if (Ensure()) vol.SetMute(on, ref g); }
    public void Set(double v) { var g = Guid.Empty; if (Ensure()) { vol.SetScalar((float)Math.Clamp(v, 0, 1), ref g); if (v > 0) vol.SetMute(false, ref g); } }
}
