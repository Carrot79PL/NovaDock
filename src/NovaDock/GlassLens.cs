using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using SharpGen.Runtime;
using Vortice;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DirectComposition;
using Vortice.DXGI;
using Vortice.Mathematics;
using Rect = System.Windows.Rect;

namespace NovaDock;

/// <summary>
/// Liquid Glass: a window right under the dock bar that shows the screen behind it, bent at the edges as real glass does.
/// The picture of the monitor comes from Desktop Duplication and never leaves the graphics card. The dock and this window
/// are kept out of that picture (see Hide_), or the glass would see itself. Whenever something here does not work,
/// Working is false and the dock shows the plain blur of GlassBackdrop instead.
/// </summary>
sealed class GlassLens : IDisposable
{
    const int Margin = 2; // room for the dark line around the glass
    readonly object gate = new(); readonly Thread thread; readonly AutoResetEvent wake = new(false); readonly Action<string> log;
    IntPtr hwnd; volatile bool stop, active, working, broken; int fails; bool ever;

    // guarded by gate
    Rect bar = Rect.Empty; double radius, scale = 1; RawRect strip; bool stripMoved; float[] tint = { 0.34f, 0.34f, 0.34f, 0.22f }; float rim = 0.24f;
    ID3D11Device device; ID3D11DeviceContext context; IDXGIOutputDuplication copy; RawRect monitor;
    ID3D11Texture2D picture; ID3D11ShaderResourceView view; bool filled, unsure; // unsure: the next new picture counts, whatever it says it changed
    IDXGISwapChain1 chain; ID3D11RenderTargetView target; int chainW, chainH;
    IDCompositionDevice composition; IDCompositionTarget root; IDCompositionVisual visual;
    ID3D11VertexShader corner; ID3D11PixelShader glass; ID3D11Buffer values; ID3D11SamplerState sampler;

    /// <summary>The glass is on the screen now.</summary>
    public bool Working => working;
    /// <summary>Working has changed, or the lens has given up for good (GaveUp). Comes from another thread.</summary>
    public event Action Changed;
    public bool GaveUp { get; private set; }

    public GlassLens(Action<string> log)
    {
        this.log = log; hwnd = MakeWindow();
        if (!Hide_(hwnd, true)) { GaveUp = true; return; }
        thread = new Thread(Run) { IsBackground = true, Name = "liquid glass" }; thread.Start();
    }

    /// <summary>Keeps a window out of screenshots, recordings and our own picture of the screen (Windows 10 2004 or newer), or lets it back in.</summary>
    public static bool Hide_(IntPtr h, bool on) => SetWindowDisplayAffinity(h, on ? 0x11 : 0);

    // ---------- called by the dock, on its thread ----------
    /// <summary>The part of the screen the bar can ever cover, in screen pixels.</summary>
    public void Strip(Rect px)
    {
        var s = new RawRect((int)Math.Floor(px.Left), (int)Math.Floor(px.Top), (int)Math.Ceiling(px.Right), (int)Math.Ceiling(px.Bottom));
        lock (gate) { if (s.Equals(strip)) return; strip = s; stripMoved = true; } wake.Set();
    }

    /// <summary>tint: the colour laid over the glass with its strength; light: the line of light along the edges (0–1).</summary>
    public void Look(System.Windows.Media.Color c, double light)
    {
        lock (gate) { tint = new[] { c.R / 255f, c.G / 255f, c.B / 255f, c.A / 255f }; rim = (float)light; Try(Draw); }
    }

    public void Place(Rect px, double radiusPx, double pxPerPt, IntPtr below)
    {
        if (px.IsEmpty || px.Width < 2) return;
        var r = new Rect(Math.Round(px.X), Math.Round(px.Y), Math.Round(px.Width), Math.Round(px.Height));
        lock (gate)
        {
            bool same = r == bar && Math.Abs(radiusPx - radius) < 0.1; bar = r; radius = radiusPx; scale = pxPerPt;
            if (same && active) return;
            if (working) Try(Draw);
        }
        SetWindowPos(hwnd, below, (int)r.X - Margin, (int)r.Y - Margin, (int)r.Width + 2 * Margin, (int)r.Height + 2 * Margin, 0x0010 | 0x0200 | (working ? 0x0040 : 0) | (below == IntPtr.Zero ? 0x0004 : 0));
        if (!active) { active = true; wake.Set(); }
    }

    /// <summary>The dock is out of sight (hidden, or a game runs): stop watching the screen.</summary>
    public void Rest() { if (!active) return; active = false; ShowWindow(hwnd, 0); }

    public void Dispose()
    {
        stop = true; working = false; wake.Set();
        if (thread == null || thread.Join(1500)) lock (gate) Free(); // never under the feet of the other thread: rather leave it to the end of the process
        if (hwnd != IntPtr.Zero) { DestroyWindow(hwnd); hwnd = IntPtr.Zero; }
    }

    /// <summary>Only the watching thread may take things apart, it could be waiting inside one of them.</summary>
    void Try(Action a) { if (broken) return; try { a(); } catch (Exception e) { log("glass: " + e.Message); broken = true; wake.Set(); } }

    // ---------- the thread that watches the screen ----------
    void Run()
    {
        while (!stop)
        {
            if (!active) { lock (gate) { copy?.Dispose(); copy = null; } wake.WaitOne(); continue; }
            try
            {
                IDXGIOutputDuplication c; if (broken) { lock (gate) Free(); broken = false; }
                lock (gate) { if (stripMoved) { stripMoved = false; FreePicture(); copy?.Dispose(); copy = null; } if (copy == null) Open(); c = copy; }
                var res = c.AcquireNextFrame(200, out var info, out var frame);
                if (res.Code == unchecked((int)0x887A0027)) continue; // nothing new
                res.CheckError();
                try { lock (gate) if (copy == c && (!filled || info.LastPresentTime != 0 && (unsure || Touched(c, info)))) { Take(frame); unsure = info.LastPresentTime == 0; Draw(); } }
                finally { frame?.Dispose(); c.ReleaseFrame(); }
                fails = 0; if (filled) Tell(true);
            }
            catch (Exception e) // another resolution, the lock screen, a full-screen game, a lost graphics card
            {
                lock (gate) Free();
                if (++fails == 2) { log("glass: " + e.Message); Tell(false); }
                if (!ever && fails >= 6) { GaveUp = true; log("glass: given up, plain blur stays"); Changed?.Invoke(); return; }
                wake.WaitOne(Math.Min(2000, 150 * fails));
            }
        }
    }

    void Tell(bool on)
    {
        if (working == on) return; working = on; if (on) { ever = true; if (active) ShowWindowAsync(hwnd, 8); } else ShowWindowAsync(hwnd, 0);
        Changed?.Invoke();
    }

    /// <summary>Everything from the start, on the card that drives the dock's monitor.</summary>
    void Open()
    {
        if (strip.Right <= strip.Left) throw new InvalidOperationException("no place yet");
        int cx = (strip.Left + strip.Right) / 2, cy = (strip.Top + strip.Bottom) / 2;
        using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory2>();
        for (uint a = 0; factory.EnumAdapters1(a, out var adapter).Success; a++)
            using (adapter)
                for (uint o = 0; adapter.EnumOutputs(o, out var output).Success; o++)
                    using (output)
                    {
                        var d = output.Description; var m = d.DesktopCoordinates;
                        if (!d.AttachedToDesktop || cx < m.Left || cx >= m.Right || cy < m.Top || cy >= m.Bottom) continue;
                        if (d.Rotation is not (ModeRotation.Identity or ModeRotation.Unspecified)) throw new NotSupportedException("turned monitor");
                        var mi = new MONITORINFO { size = Marshal.SizeOf<MONITORINFO>() }; // Windows scales our coordinates on a monitor with another zoom: then the picture would not fit
                        if (GetMonitorInfo(d.Monitor, ref mi) && (mi.l != m.Left || mi.t != m.Top || mi.r != m.Right || mi.b != m.Bottom)) throw new NotSupportedException("monitor with another scale");
                        if (device == null)
                        {
                            D3D11.D3D11CreateDevice(adapter, DriverType.Unknown, DeviceCreationFlags.BgraSupport, new[] { FeatureLevel.Level_11_1, FeatureLevel.Level_11_0 }, out device, out context).CheckError();
                            using var mt = device.QueryInterface<ID3D11Multithread>(); mt.SetMultithreadProtected(true);
                            Shaders();
                        }
                        using var o1 = output.QueryInterface<IDXGIOutput1>();
                        copy = o1.DuplicateOutput(device); monitor = m; unsure = true; return;
                    }
        throw new InvalidOperationException("monitor not found");
    }

    static string source;
    void Shaders()
    {
        if (source == null) { using var s = typeof(GlassLens).Assembly.GetManifestResourceStream("LiquidGlass.hlsl"); using var r = new StreamReader(s); source = r.ReadToEnd(); }
        corner = device.CreateVertexShader(Compiler.Compile(source, "corner", "LiquidGlass.hlsl", "vs_5_0").Span);
        glass = device.CreatePixelShader(Compiler.Compile(source, "main", "LiquidGlass.hlsl", "ps_5_0").Span);
        values = device.CreateBuffer(new BufferDescription((uint)Marshal.SizeOf<Values>(), BindFlags.ConstantBuffer));
        sampler = device.CreateSamplerState(new SamplerDescription(Filter.MinMagMipLinear, TextureAddressMode.Clamp, TextureAddressMode.Clamp, TextureAddressMode.Clamp));
    }

    /// <summary>Did anything change where the glass looks?</summary>
    bool Touched(IDXGIOutputDuplication c, OutduplFrameInfo info)
    {
        if (info.TotalMetadataBufferSize == 0) return true;
        bool Hits(RawRect r) => r.Right + monitor.Left > strip.Left && r.Left + monitor.Left < strip.Right && r.Bottom + monitor.Top > strip.Top && r.Top + monitor.Top < strip.Bottom;
        var moves = new OutduplMoveRect[info.TotalMetadataBufferSize / Marshal.SizeOf<OutduplMoveRect>() + 1];
        if (c.GetFrameMoveRects((uint)(moves.Length * Marshal.SizeOf<OutduplMoveRect>()), moves, out var used).Failure) return true;
        for (int i = 0; i < used / Marshal.SizeOf<OutduplMoveRect>(); i++) if (Hits(moves[i].DestinationRect)) return true;
        var dirty = new RawRect[info.TotalMetadataBufferSize / Marshal.SizeOf<RawRect>() + 1];
        if (c.GetFrameDirtyRects((uint)(dirty.Length * Marshal.SizeOf<RawRect>()), dirty, out used).Failure) return true;
        for (int i = 0; i < used / Marshal.SizeOf<RawRect>(); i++) if (Hits(dirty[i])) return true;
        return false;
    }

    void Take(IDXGIResource frame)
    {
        using var all = frame.QueryInterface<ID3D11Texture2D>(); var d = all.Description;
        int w = strip.Right - strip.Left, h = strip.Bottom - strip.Top;
        if (picture == null)
        {
            picture = device.CreateTexture2D(new Texture2DDescription(d.Format, (uint)w, (uint)h, 1, 1, BindFlags.ShaderResource)); view = device.CreateShaderResourceView(picture);
        }
        int l = Math.Max(strip.Left, monitor.Left), t = Math.Max(strip.Top, monitor.Top), r = Math.Min(strip.Right, monitor.Right), b = Math.Min(strip.Bottom, monitor.Bottom);
        if (r <= l || b <= t) throw new InvalidOperationException("the dock is on another monitor");
        context.CopySubresourceRegion(picture, 0, (uint)(l - strip.Left), (uint)(t - strip.Top), 0, all, 0, new Box(l - monitor.Left, t - monitor.Top, 0, r - monitor.Left, b - monitor.Top, 1));
        filled = true;
    }

    void Draw()
    {
        if (device == null || !filled || bar.IsEmpty) return;
        int w = (int)bar.Width + 2 * Margin, h = (int)bar.Height + 2 * Margin;
        if (chain == null || w > chainW || h > chainH) Chain(Math.Max(w, strip.Right - strip.Left + 2 * Margin), Math.Max(h, chainH));
        float x = (float)bar.X - strip.Left, y = (float)bar.Y - strip.Top, k = (float)scale;
        var v = new Values
        {
            L = x, T = y, R = x + (float)bar.Width, B = y + (float)bar.Height, W = strip.Right - strip.Left, H = strip.Bottom - strip.Top, Radius = Math.Max(1, (float)radius),
            BendWidth = 13 * k, BendDepth = 27 * k, Blur = 0.5f * k, Scale = k, Rim = rim, Tr = tint[0], Tg = tint[1], Tb = tint[2], Ta = tint[3], Ox = x - Margin, Oy = y - Margin,
        };
        context.UpdateSubresource(in v, values);
        context.OMSetRenderTargets(target); context.ClearRenderTargetView(target, new Color4(0, 0, 0, 0)); context.RSSetViewport(0, 0, w, h);
        context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList); context.VSSetShader(corner); context.PSSetShader(glass);
        context.PSSetConstantBuffer(0, values); context.PSSetShaderResource(0, view); context.PSSetSampler(0, sampler);
        context.Draw(3, 0);
        chain.Present(0, PresentFlags.None).CheckError();
    }

    void Chain(int w, int h)
    {
        target?.Dispose(); target = null;
        if (chain != null) chain.ResizeBuffers(2, (uint)w, (uint)h, Format.B8G8R8A8_UNorm, SwapChainFlags.None).CheckError();
        else
        {
            using var dxgi = device.QueryInterface<IDXGIDevice>(); using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory2>();
            chain = factory.CreateSwapChainForComposition(device, new SwapChainDescription1((uint)w, (uint)h, Format.B8G8R8A8_UNorm) { BufferCount = 2, BufferUsage = Usage.RenderTargetOutput, SampleDescription = new SampleDescription(1, 0), Scaling = Scaling.Stretch, SwapEffect = SwapEffect.FlipSequential, AlphaMode = AlphaMode.Premultiplied });
            composition = DComp.DCompositionCreateDevice<IDCompositionDevice>(dxgi);
            composition.CreateTargetForHwnd(hwnd, true, out root).CheckError(); composition.CreateVisual(out visual).CheckError();
            visual.SetContent(chain).CheckError(); root.SetRoot(visual).CheckError(); composition.Commit().CheckError();
        }
        using var back = chain.GetBuffer<ID3D11Texture2D>(0); target = device.CreateRenderTargetView(back); chainW = w; chainH = h;
    }

    void FreePicture() { view?.Dispose(); picture?.Dispose(); view = null; picture = null; filled = false; }
    void Free()
    {
        copy?.Dispose(); copy = null; FreePicture();
        target?.Dispose(); visual?.Dispose(); root?.Dispose(); composition?.Dispose(); chain?.Dispose(); target = null; visual = null; root = null; composition = null; chain = null; chainW = chainH = 0;
        sampler?.Dispose(); values?.Dispose(); glass?.Dispose(); corner?.Dispose(); sampler = null; values = null; glass = null; corner = null;
        context?.Dispose(); device?.Dispose(); context = null; device = null;
    }

    /// <summary>As the cbuffer in LiquidGlass.hlsl.</summary>
    [StructLayout(LayoutKind.Sequential)] struct Values { public float L, T, R, B, W, H, Radius, BendWidth, BendDepth, Blur, Scale, Rim, Tr, Tg, Tb, Ta, Ox, Oy, U1, U2; }

    // ---------- the window ----------
    delegate IntPtr Proc(IntPtr h, uint m, IntPtr w, IntPtr l);
    static readonly Proc proc = (h, m, w, l) => m == 0x84 ? -1 : m == 0x21 ? 3 : DefWindowProc(h, m, w, l); // the mouse passes through; a click does not activate
    static ushort cls;
    static IntPtr MakeWindow()
    {
        if (cls == 0) { var c = new WNDCLASS { proc = Marshal.GetFunctionPointerForDelegate(proc), name = "NovaDock.Glass", inst = GetModuleHandle(null) }; cls = RegisterClass(ref c); }
        return CreateWindowEx(0x00200000 | 0x08000000 | 0x80 | 0x20 | 0x8, "NovaDock.Glass", "", 0x80000000, -30000, -30000, 10, 10, IntPtr.Zero, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero); // no own surface, no activate, tool, transparent, topmost
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct WNDCLASS { public uint style; public IntPtr proc; public int a, b; public IntPtr inst, icon, cursor, back; public string menu, name; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "RegisterClassW")] static extern ushort RegisterClass(ref WNDCLASS c);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "CreateWindowExW")] static extern IntPtr CreateWindowEx(uint ex, string cls, string name, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
    [DllImport("user32.dll", EntryPoint = "DefWindowProcW")] static extern IntPtr DefWindowProc(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetModuleHandleW")] static extern IntPtr GetModuleHandle(string n);
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr h, int cmd);
    [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int size, l, t, r, b, wl, wt, wr, wb, flags; }
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] static extern bool GetMonitorInfo(IntPtr m, ref MONITORINFO i);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, int f);
    [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr h, int a);
}
