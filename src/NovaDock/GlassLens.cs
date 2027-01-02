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
    readonly object gate = new(), place = new(); readonly Thread thread, painter; readonly AutoResetEvent wake = new(false), paint = new(false); readonly Action<string> log;
    IntPtr hwnd; volatile bool stop, active, working, broken; int fails; bool ever;

    // guarded by place, held only for a moment: the thread of the dock must never wait for the graphics card
    Rect bar = Rect.Empty, win; bool stale; double radius, scale = 1; float[] tint = { 0.34f, 0.34f, 0.34f, 0.22f }; float rim = 0.24f;
    // guarded by gate
    RawRect strip; bool stripMoved; 
    ID3D11Device device; ID3D11DeviceContext context; IDXGIOutputDuplication copy; RawRect monitor;
    ID3D11Texture2D picture, spare, count; ID3D11ShaderResourceView view, spareView; ID3D11RenderTargetView countTo; ID3D11Query anyPixel; ID3D11PixelShader differs; bool filled, unsure; // unsure: the next new picture counts, whatever it says it changed
    string name; float white = 1; long whiteAt; // HDR: how bright Windows shows the white of ordinary programs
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
        this.log = log; GameRest.Changed += Rested; hwnd = MakeWindow();
        if (!Hide_(hwnd, true)) { GaveUp = true; return; }
        thread = new Thread(Run) { IsBackground = true, Name = "liquid glass" }; thread.Start();
        painter = new Thread(Paint) { IsBackground = true, Name = "liquid glass, drawing" }; painter.Start();
    }

    /// <summary>Keeps a window out of screenshots, recordings and our own picture of the screen (Windows 10 2004 or newer), or lets it back in.</summary>
    public static bool Hide_(IntPtr h, bool on) => SetWindowDisplayAffinity(h, on ? 0x11 : 0);

    // ---------- called by the dock, on its thread ----------
    /// <summary>The part of the screen the bar can ever cover, in screen pixels.</summary>
    public void Strip(Rect px)
    {
        var s = new RawRect((int)Math.Floor(px.Left), (int)Math.Floor(px.Top), (int)Math.Ceiling(px.Right), (int)Math.Ceiling(px.Bottom));
        lock (gate) { if (s.Equals(strip)) return; strip = s; stripMoved = true; } lock (place) stale = true; wake.Set();
    }

    /// <summary>tint: the colour laid over the glass with its strength; light: the line of light along the edges (0–1).</summary>
    public void Look(System.Windows.Media.Color c, double light)
    {
        lock (place) { tint = new[] { c.R / 255f, c.G / 255f, c.B / 255f, c.A / 255f }; rim = (float)light; } paint.Set();
    }

    public void Place(Rect px, double radiusPx, double pxPerPt, IntPtr below)
    {
        if (px.IsEmpty || px.Width < 2) return;
        var r = new Rect(Math.Round(px.X), Math.Round(px.Y), Math.Round(px.Width), Math.Round(px.Height));
        bool moved;
        lock (place)
        {
            if (r == bar && Math.Abs(radiusPx - radius) < 0.1 && active && !stale) return; stale = false;
            bar = r; radius = radiusPx; scale = pxPerPt;
            // the window is as long as the dock can ever get, only the bar drawn in it grows: moving the window and drawing are two steps, the ends would tremble
            var s = strip; var w = r.Width >= r.Height ? new Rect(Math.Min(s.Left, r.X - Margin), r.Y - Margin, 0, r.Height + 2 * Margin) : new Rect(r.X - Margin, Math.Min(s.Top, r.Y - Margin), r.Width + 2 * Margin, 0);
            if (r.Width >= r.Height) w.Width = Math.Max(s.Right, r.Right + Margin) - w.X; else w.Height = Math.Max(s.Bottom, r.Bottom + Margin) - w.Y;
            moved = w != win; win = w;
        }
        if (moved || !active) SetWindowPos(hwnd, below, (int)win.X, (int)win.Y, (int)win.Width, (int)win.Height, 0x0010 | 0x0200 | (working ? 0x0040 : 0) | (below == IntPtr.Zero ? 0x0004 : 0));
        if (!active) { active = true; wake.Set(); }
        paint.Set();
    }

    /// <summary>Right under the dock again: a window that has just been shown may stand above it and cover the icons.</summary>
    public void Restack(IntPtr below) => SetWindowPos(hwnd, below, 0, 0, 0, 0, 0x0010 | 0x0200 | 0x0001 | 0x0002);

    /// <summary>The dock is out of sight (hidden, or a game runs): stop watching the screen.</summary>
    public void Rest() { if (!active) return; active = false; ShowWindow(hwnd, 0); }

    public void Dispose()
    {
        GameRest.Changed -= Rested; stop = true; working = false; wake.Set(); paint.Set();
        if (thread == null || thread.Join(1500) && painter.Join(1500)) lock (gate) Free(); // never under the feet of the other thread: rather leave it to the end of the process
        if (hwnd != IntPtr.Zero) { DestroyWindow(hwnd); hwnd = IntPtr.Zero; }
    }

    /// <summary>A game runs: the picture, the shaders and the device go too, Open makes them again.</summary>
    void Rested() { if (GameRest.On && !active) wake.Set(); }

    /// <summary>Only the watching thread may take things apart, it could be waiting inside one of them.</summary>
    void Try(Action a) { if (broken) return; try { a(); } catch (Exception e) { log("glass: " + e.Message); broken = true; wake.Set(); } }

    // ---------- the thread that draws when the bar moves ----------
    void Paint()
    {
        while (true) { paint.WaitOne(); if (stop) return; if (working || filled) lock (gate) if (!stop) Try(Draw); }
    }

    // ---------- the thread that watches the screen ----------
    void Run()
    {
        while (!stop)
        {
            if (Frozen) { wake.WaitOne(200); continue; }
            if (!active) { lock (gate) { if (GameRest.On) Free(); else { copy?.Dispose(); copy = null; } } wake.WaitOne(); continue; }
            try
            {
                IDXGIOutputDuplication c; if (broken) { lock (gate) Free(); broken = false; }
                lock (gate) { if (stripMoved) { stripMoved = false; FreePicture(); copy?.Dispose(); copy = null; } if (copy == null) Open(); c = copy; }
                var res = c.AcquireNextFrame(200, out var info, out var frame);
                if (res.Code == unchecked((int)0x887A0027)) continue; // nothing new
                res.CheckError();
                try { lock (gate) if (copy == c && info.LastPresentTime != 0 && (!filled || unsure || Touched(c, info))) { bool first = !filled || unsure; Take(frame); unsure = false; if (first || Different()) Draw(); } } // no present time: an empty stand-in, black and in another format, that Windows gives first
                finally { frame?.Dispose(); c.ReleaseFrame(); }
                fails = 0; if (filled) Tell(true);
                if (!stop) wake.WaitOne(10); // what moves under the glass is taken about 60 times a second, enough for a film; the bar itself moves at the full rate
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
                        copy = Hdr(output) ?? o1.DuplicateOutput(device); monitor = m; unsure = true; name = d.DeviceName; white = SdrWhite.Of(name); whiteAt = Environment.TickCount64; return;
                    }
        throw new InvalidOperationException("monitor not found");
    }

    /// <summary>An HDR screen in its own numbers: the ordinary way would cut everything brighter than white. null: not HDR, or not allowed.</summary>
    IDXGIOutputDuplication Hdr(IDXGIOutput output)
    {
        try
        {
            using var o6 = output.QueryInterfaceOrNull<IDXGIOutput6>(); if (o6 == null || o6.Description1.ColorSpace != ColorSpaceType.RgbFullG2084NoneP2020) return null;
            var was = SetThreadDpiAwarenessContext(-4); try { return o6.DuplicateOutput1(device, 0, new[] { Format.R16G16B16A16_Float }); } finally { SetThreadDpiAwarenessContext(was); }
        }
        catch { return null; }
    }
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr c);

    static string source;
    void Shaders()
    {
        if (source == null) { using var s = typeof(GlassLens).Assembly.GetManifestResourceStream("LiquidGlass.hlsl"); using var r = new StreamReader(s); source = r.ReadToEnd(); }
        corner = device.CreateVertexShader(Compiler.Compile(source, "corner", "LiquidGlass.hlsl", "vs_5_0").Span);
        glass = device.CreatePixelShader(Compiler.Compile(source, "main", "LiquidGlass.hlsl", "ps_5_0").Span);
        differs = device.CreatePixelShader(Compiler.Compile(source, "differs", "LiquidGlass.hlsl", "ps_5_0").Span); anyPixel = device.CreateQuery(QueryType.OcclusionPredicate);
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
        if (Environment.TickCount64 - whiteAt > 3000) { whiteAt = Environment.TickCount64; white = SdrWhite.Of(name); } // the user may move the slider in the settings of Windows
        using var all = frame.QueryInterface<ID3D11Texture2D>(); var d = all.Description;
        int w = strip.Right - strip.Left, h = strip.Bottom - strip.Top;
        if (picture != null && picture.Description.Format != d.Format) FreePicture();
        if (picture == null)
        {
            var t2 = new Texture2DDescription(d.Format, (uint)w, (uint)h, 1, 1, BindFlags.ShaderResource);
            picture = device.CreateTexture2D(t2); view = device.CreateShaderResourceView(picture); spare = device.CreateTexture2D(t2); spareView = device.CreateShaderResourceView(spare);
            count = device.CreateTexture2D(new Texture2DDescription(Format.R8_UNorm, (uint)w, (uint)h, 1, 1, BindFlags.RenderTarget)); countTo = device.CreateRenderTargetView(count);
        }
        int l = Math.Max(strip.Left, monitor.Left), t = Math.Max(strip.Top, monitor.Top), r = Math.Min(strip.Right, monitor.Right), b = Math.Min(strip.Bottom, monitor.Bottom);
        if (r <= l || b <= t) throw new InvalidOperationException("the dock is on another monitor");
        (picture, spare) = (spare, picture); (view, spareView) = (spareView, view); // the spare one keeps the picture before this
        if (DumpAll != null) { Save(all, DumpAll); DumpAll = null; }
        context.CopySubresourceRegion(picture, 0, (uint)(l - strip.Left), (uint)(t - strip.Top), 0, all, 0, new Box(l - monitor.Left, t - monitor.Top, 0, r - monitor.Left, b - monitor.Top, 1));
        filled = true;
    }

    /// <summary>
    /// Windows counts our own drawing, and that of the dock, as a change of the screen, although neither is in the picture.
    /// Without this look at the pixels under the bar the glass would answer itself for ever, at the full rate of the screen.
    /// </summary>
    bool Different()
    {
        Rect bar; lock (place) bar = this.bar; if (bar.IsEmpty) return false;
        context.OMSetRenderTargets(countTo); context.RSSetViewport((float)Math.Max(0, bar.X - strip.Left - 1), (float)Math.Max(0, bar.Y - strip.Top - 1), (float)bar.Width + 2, (float)bar.Height + 2);
        context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList); context.VSSetShader(corner); context.PSSetShader(differs); context.PSSetShaderResource(0, view); context.PSSetShaderResource(1, spareView);
        context.Begin(anyPixel); context.Draw(3, 0); context.End(anyPixel); context.PSUnsetShaderResource(1); Compared++;
        int any = 1; var w = System.Diagnostics.Stopwatch.StartNew();
        unsafe { while (context.GetData(anyPixel, (IntPtr)(&any), 4, AsyncGetDataFlags.None).Code == 1) { if (w.ElapsedMilliseconds > 50) return true; Thread.Yield(); } }
        return any != 0;
    }

    void Draw()
    {
        Rect win; lock (place) { if (bar.IsEmpty) return; win = this.win; } if (device == null || !filled) return;
        int w = (int)win.Width, h = (int)win.Height; if (chain == null || w > chainW || h > chainH) Chain(Math.Max(w, chainW), Math.Max(h, chainH));
        Paint(target, w, h, win);
        chain.Present(0, PresentFlags.None).CheckError(); Drawn++;
    }

    void Paint(ID3D11RenderTargetView target, int w, int h, Rect win)
    {
        Rect bar; double radius, scale; float[] tint; float rim; lock (place) { bar = this.bar; radius = this.radius; scale = this.scale; tint = this.tint; rim = this.rim; }
        float x = (float)bar.X - strip.Left, y = (float)bar.Y - strip.Top, k = (float)scale;
        var v = new Values
        {
            L = x, T = y, R = x + (float)bar.Width, B = y + (float)bar.Height, W = strip.Right - strip.Left, H = strip.Bottom - strip.Top, Radius = Math.Max(1, (float)radius),
            BendWidth = 13 * k, BendDepth = 27 * k, Blur = 0.5f * k, Scale = k, Rim = rim, Tr = tint[0], Tg = tint[1], Tb = tint[2], Ta = tint[3], Ox = (float)win.X - strip.Left, Oy = (float)win.Y - strip.Top, White = picture.Description.Format == Format.R16G16B16A16_Float ? white : 0,
        };
        context.UpdateSubresource(in v, values);
        context.OMSetRenderTargets(target); context.ClearRenderTargetView(target, new Color4(0, 0, 0, 0)); context.RSSetViewport(0, 0, w, h);
        context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList); context.VSSetShader(corner); context.PSSetShader(glass);
        context.PSSetConstantBuffer(0, values); context.PSSetShaderResource(0, view); context.PSSetSampler(0, sampler);
        context.Draw(3, 0);
    }

    /// <summary>Test, only when Frozen.</summary>
    public void Uncover() => Hide_(hwnd, false);

    /// <summary>Times drawn, for tests.</summary>
    public int Drawn, Compared; public string DumpAll; public volatile bool Frozen;

    /// <summary>Test: what the glass sees and what it draws, as pictures. Screenshots cannot show either of them.</summary>
    public void Dump(string seen, string made)
    {
        lock (gate)
        {
            if (device == null || !filled) { log("glass: nothing to dump"); return; }
            Save(picture, seen); int w = (int)bar.Width + 2 * Margin, h = (int)bar.Height + 2 * Margin;
            using var t = device.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)w, (uint)h, 1, 1, BindFlags.RenderTarget)); using var rt = device.CreateRenderTargetView(t);
            Paint(rt, w, h, new Rect(bar.X - Margin, bar.Y - Margin, w, h)); Save(t, made); log($"glass: bar {bar} strip {strip.Left},{strip.Top},{strip.Right},{strip.Bottom} scale {scale} format {picture.Description.Format} drawn {Drawn} compared {Compared} white {white}");
        }
    }
    void Save(ID3D11Texture2D t, string file)
    {
        var d = t.Description; d.Usage = ResourceUsage.Staging; d.BindFlags = BindFlags.None; d.CPUAccessFlags = CpuAccessFlags.Read; d.MiscFlags = ResourceOptionFlags.None;
        using var s = device.CreateTexture2D(d); context.CopyResource(s, t); var m = context.Map(s, 0, MapMode.Read);
        int w = (int)d.Width, h = (int)d.Height; var px = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            var row = m.DataPointer + (int)(y * m.RowPitch); if (d.Format != Format.R16G16B16A16_Float) { Marshal.Copy(row, px, y * w * 4, w * 4); continue; }
            for (int x = 0; x < w; x++) for (int c = 0; c < 4; c++) { double v = c == 3 ? 1 : Math.Clamp((double)BitConverter.Int16BitsToHalf(Marshal.ReadInt16(row, x * 8 + c * 2)) / white, 0, 1); px[(y * w + x) * 4 + (c == 3 ? 3 : 2 - c)] = (byte)Math.Round(255 * (c == 3 ? 1 : v <= 0.0031308 ? v * 12.92 : 1.055 * Math.Pow(v, 1 / 2.4) - 0.055)); }
        }
        context.Unmap(s, 0); var b = System.Windows.Media.Imaging.BitmapSource.Create(w, h, 96, 96, System.Windows.Media.PixelFormats.Pbgra32, null, px, w * 4);
        var e = new System.Windows.Media.Imaging.PngBitmapEncoder(); e.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(b)); using var f = File.Create(file); e.Save(f);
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

    void FreePicture() { view?.Dispose(); picture?.Dispose(); spareView?.Dispose(); spare?.Dispose(); countTo?.Dispose(); count?.Dispose(); view = spareView = null; picture = spare = count = null; countTo = null; filled = false; }
    void Free()
    {
        copy?.Dispose(); copy = null; FreePicture();
        target?.Dispose(); visual?.Dispose(); root?.Dispose(); composition?.Dispose(); chain?.Dispose(); target = null; visual = null; root = null; composition = null; chain = null; chainW = chainH = 0;
        anyPixel?.Dispose(); differs?.Dispose(); anyPixel = null; differs = null; sampler?.Dispose(); values?.Dispose(); glass?.Dispose(); corner?.Dispose(); sampler = null; values = null; glass = null; corner = null;
        context?.Dispose(); device?.Dispose(); context = null; device = null;
    }

    /// <summary>As the cbuffer in LiquidGlass.hlsl.</summary>
    [StructLayout(LayoutKind.Sequential)] struct Values { public float L, T, R, B, W, H, Radius, BendWidth, BendDepth, Blur, Scale, Rim, Tr, Tg, Tb, Ta, Ox, Oy, White, U; }

    // ---------- the window ----------
    delegate IntPtr Proc(IntPtr h, uint m, IntPtr w, IntPtr l);
    static readonly Proc proc = (h, m, w, l) => m == 0x84 ? -1 : m == 0x21 ? 3 : DefWindowProc(h, m, w, l); // the mouse passes through; a click does not activate
    static ushort cls;
    static IntPtr MakeWindow()
    {
        if (cls == 0) { var c = new WNDCLASS { proc = Marshal.GetFunctionPointerForDelegate(proc), name = "NovaDock.Glass", inst = GetModuleHandle(null) }; cls = RegisterClass(ref c); }
        var h = CreateWindowEx(0x00200000 | 0x00080000 | 0x08000000 | 0x80 | 0x20 | 0x8, "NovaDock.Glass", "", 0x80000000, -30000, -30000, 10, 10, IntPtr.Zero, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero); SetLayeredWindowAttributes(h, 0, 255, 2); return h; // layered: with "transparent" clicks pass to other programs too; no own surface, no activate, tool, transparent, topmost
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct WNDCLASS { public uint style; public IntPtr proc; public int a, b; public IntPtr inst, icon, cursor, back; public string menu, name; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "RegisterClassW")] static extern ushort RegisterClass(ref WNDCLASS c);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "CreateWindowExW")] static extern IntPtr CreateWindowEx(uint ex, string cls, string name, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
    [DllImport("user32.dll", EntryPoint = "DefWindowProcW")] static extern IntPtr DefWindowProc(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetModuleHandleW")] static extern IntPtr GetModuleHandle(string n);
    [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h, int key, byte alpha, int flags);
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr h, int cmd);
    [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int size, l, t, r, b, wl, wt, wr, wb, flags; }
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] static extern bool GetMonitorInfo(IntPtr m, ref MONITORINFO i);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, int f);
    [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr h, int a);
}
