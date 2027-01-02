using System.Drawing;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
namespace PlexusTapeta;

public sealed unsafe class Renderer : IDisposable
{
    // Tlo wzorca zmierzone w siatce 16x10 (srednia z ciemniejszej czesci kazdego pola, czyli bez linii i punktow)
    const int PW = 16, PH = 10;
    static readonly uint[] Back = {
0x3D2638,0x3E2841,0x402C48,0x413156,0x453969,0x464278,0x484B86,0x464F8F,0x444F8F,0x3E4986,0x374077,0x303564,0x292C52,0x232643,0x202136,0x1C1E2E,
0x3D263A,0x3E2A43,0x422C4E,0x43355F,0x453F72,0x484A85,0x4A5595,0x4A5C9F,0x475B9F,0x415597,0x384784,0x303B6F,0x29305A,0x242849,0x1E223B,0x1B1F32,
0x3F273F,0x3F2B46,0x413156,0x433A67,0x45447C,0x495393,0x4D61A6,0x506DB1,0x4D6DB0,0x4360A6,0x395091,0x2F3F76,0x2A3664,0x242A4F,0x1E2541,0x1A2034,
0x3E2943,0x402C48,0x41345C,0x433D6E,0x454985,0x4A599A,0x4F6DB0,0x537CBD,0x517DBE,0x456BB0,0x3C599D,0x2F4480,0x2A396A,0x20284D,0x1D2441,0x192037,
0x3C2943,0x3D2B4A,0x3E335B,0x413F71,0x454D8B,0x485D9F,0x4E6EB1,0x517FBE,0x4C7CBC,0x426AAE,0x3A5A9D,0x2D4582,0x253768,0x1E2A50,0x1A223F,0x161D32,
0x3A2740,0x3A2B4B,0x3A3159,0x3C3D6F,0x414C87,0x435999,0x4463A7,0x4A73B2,0x436CAF,0x3A5FA4,0x315091,0x29417C,0x223362,0x1B294E,0x17203D,0x151C30,
0x38273F,0x352946,0x362E52,0x393A68,0x394178,0x3A4C89,0x3B5596,0x3F60A2,0x3A5DA0,0x335495,0x2B4684,0x263C73,0x1D2D58,0x182547,0x161E38,0x131B2E,
0x33253B,0x322640,0x322B4D,0x31325B,0x303666,0x303D73,0x304480,0x324C8B,0x2E4B8A,0x29417E,0x253B72,0x1F3260,0x19284C,0x182341,0x151D34,0x131B2C,
0x32263C,0x2F263F,0x2D2947,0x2D2D51,0x2B2F58,0x293360,0x29386A,0x283B71,0x283E77,0x23386D,0x203363,0x1B2A51,0x182343,0x161F3A,0x151D31,0x141B2C,
0x30263C,0x2D243A,0x2B2741,0x292A4B,0x27294B,0x262D54,0x222F59,0x22305C,0x233463,0x21315E,0x1D2D56,0x192445,0x17203B,0x161F37,0x131B2B,0x131B29,
    };
    [StructLayout(LayoutKind.Sequential)] struct Frame { public float W, H, Px, Time; }

    readonly ID3D11Device device; readonly ID3D11DeviceContext ctx;
    readonly ID3D11VertexShader fullVS, linkVS, nodeVS; readonly ID3D11PixelShader backPS, linkPS, nodePS, finalPS;
    readonly ID3D11Buffer frame, nodes, links; readonly ID3D11ShaderResourceView nodesView, linksView, paletteView; readonly ID3D11Texture2D palette;
    readonly ID3D11SamplerState sampler; readonly ID3D11BlendState screen; readonly ID3D11RasterizerState raster;
    readonly IDXGISwapChain1 chain; readonly ID3D11Texture2D target; readonly ID3D11RenderTargetView view; readonly ID3D11Texture2D wide; readonly ID3D11RenderTargetView wideTo; readonly ID3D11ShaderResourceView wideView;
    readonly Scene scene; readonly int w, h;
    public int Nodes => scene.NodeCount; public int Links => scene.LinkCount;

    /// <param name="hwnd">Okno docelowe albo zero: rysowanie do pamieci (zrzut).</param>
    public Renderer(IntPtr hwnd, int width, int height)
    {
        w = width; h = height; scene = new Scene((double)w / h);
        D3D11.D3D11CreateDevice(null, DriverType.Hardware, DeviceCreationFlags.BgraSupport, new[] { FeatureLevel.Level_11_0 }, out device, out ctx).CheckError();
        string src; using (var r = new StreamReader(typeof(Renderer).Assembly.GetManifestResourceStream("Plexus.hlsl"))) src = r.ReadToEnd();
        ReadOnlyMemory<byte> C(string e, string p) => Compiler.Compile(src, e, "Plexus.hlsl", p);
        fullVS = device.CreateVertexShader(C("FullVS", "vs_5_0").Span); linkVS = device.CreateVertexShader(C("LinkVS", "vs_5_0").Span); nodeVS = device.CreateVertexShader(C("NodeVS", "vs_5_0").Span);
        backPS = device.CreatePixelShader(C("BackPS", "ps_5_0").Span); linkPS = device.CreatePixelShader(C("LinkPS", "ps_5_0").Span); nodePS = device.CreatePixelShader(C("NodePS", "ps_5_0").Span); finalPS = device.CreatePixelShader(C("FinalPS", "ps_5_0").Span);

        frame = device.CreateBuffer(new BufferDescription((uint)sizeof(Frame), BindFlags.ConstantBuffer, ResourceUsage.Dynamic, CpuAccessFlags.Write));
        nodes = Structured(scene.Nodes.Length, sizeof(NodeGpu)); links = Structured(scene.Links.Length, sizeof(LinkGpu));
        nodesView = device.CreateShaderResourceView(nodes); linksView = device.CreateShaderResourceView(links);

        palette = device.CreateTexture2D(new Texture2DDescription(Format.R32G32B32A32_Float, PW, PH, 1, 1, BindFlags.ShaderResource));
        var px = new float[PW * PH * 4];
        for (int i = 0; i < Back.Length; i++) { px[i * 4] = (Back[i] >> 16) / 255f; px[i * 4 + 1] = (Back[i] >> 8 & 255) / 255f; px[i * 4 + 2] = (Back[i] & 255) / 255f; px[i * 4 + 3] = 1; }
        fixed (float* p = px) ctx.UpdateSubresource(palette, 0, null, (IntPtr)p, PW * 16, 0);
        paletteView = device.CreateShaderResourceView(palette);

        sampler = device.CreateSamplerState(new SamplerDescription(Filter.MinMagMipLinear, TextureAddressMode.Clamp, TextureAddressMode.Clamp, TextureAddressMode.Clamp));
        raster = device.CreateRasterizerState(new RasterizerDescription(CullMode.None, FillMode.Solid));
        // mieszanie "screen": swiatla sie dodaja, ale nigdy nie wypalaja sie do plaskiej bieli
        var b = new BlendDescription(); b.RenderTarget[0] = new RenderTargetBlendDescription { BlendEnable = true, SourceBlend = Blend.One, DestinationBlend = Blend.InverseSourceColor, BlendOperation = BlendOperation.Add, SourceBlendAlpha = Blend.One, DestinationBlendAlpha = Blend.One, BlendOperationAlpha = BlendOperation.Max, RenderTargetWriteMask = ColorWriteEnable.All };
        screen = device.CreateBlendState(b);

        if (hwnd != IntPtr.Zero)
        {
            using var dxgi = device.QueryInterface<IDXGIDevice1>(); dxgi.MaximumFrameLatency = 1; using var adapter = dxgi.GetAdapter(); using var factory = adapter.GetParent<IDXGIFactory2>();
            chain = factory.CreateSwapChainForHwnd(device, hwnd, new SwapChainDescription1((uint)w, (uint)h, Format.B8G8R8A8_UNorm) { BufferCount = 2, BufferUsage = Usage.RenderTargetOutput, SampleDescription = new SampleDescription(1, 0), SwapEffect = SwapEffect.FlipDiscard, Scaling = Scaling.Stretch, AlphaMode = AlphaMode.Ignore });
            factory.MakeWindowAssociation(hwnd, WindowAssociationFlags.IgnoreAll);
            target = chain.GetBuffer<ID3D11Texture2D>(0);
        }
        else target = device.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)w, (uint)h, 1, 1, BindFlags.RenderTarget));
        view = device.CreateRenderTargetView(target);
        wide = device.CreateTexture2D(new Texture2DDescription(Format.R16G16B16A16_Float, (uint)w, (uint)h, 1, 1, BindFlags.RenderTarget | BindFlags.ShaderResource)); wideTo = device.CreateRenderTargetView(wide); wideView = device.CreateShaderResourceView(wide);
    }
    ID3D11Buffer Structured(int count, int stride) => device.CreateBuffer(new BufferDescription((uint)(count * stride), BindFlags.ShaderResource, ResourceUsage.Dynamic, CpuAccessFlags.Write, ResourceOptionFlags.BufferStructured, (uint)stride));
    void Fill<T>(ID3D11Buffer to, T[] from, int count) where T : unmanaged { var m = ctx.Map(to, 0, MapMode.WriteDiscard); from.AsSpan(0, count).CopyTo(new Span<T>((void*)m.DataPointer, count)); ctx.Unmap(to, 0); }

    public void Draw(double t)
    {
        scene.Update(t, w, h);
        var m = ctx.Map(frame, 0, MapMode.WriteDiscard); *(Frame*)m.DataPointer = new Frame { W = w, H = h, Px = h / 1100f, Time = (float)(t % 20000) }; ctx.Unmap(frame, 0);
        Fill(nodes, scene.Nodes, scene.NodeCount); Fill(links, scene.Links, scene.LinkCount);
        ctx.PSSetShaderResource(3, null); ctx.OMSetRenderTargets(wideTo); ctx.RSSetViewport(0, 0, w, h); ctx.RSSetState(raster); ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        ctx.VSSetConstantBuffer(0, frame); ctx.PSSetConstantBuffer(0, frame); ctx.PSSetSampler(0, sampler);
        ctx.VSSetShaderResource(0, nodesView); ctx.VSSetShaderResource(1, linksView); ctx.PSSetShaderResource(0, nodesView); ctx.PSSetShaderResource(1, linksView); ctx.PSSetShaderResource(2, paletteView);
        ctx.OMSetBlendState(null); ctx.VSSetShader(fullVS); ctx.PSSetShader(backPS); ctx.Draw(3, 0);
        ctx.OMSetBlendState(screen);
        ctx.VSSetShader(linkVS); ctx.PSSetShader(linkPS); ctx.DrawInstanced(6, (uint)scene.LinkCount, 0, 0);
        ctx.VSSetShader(nodeVS); ctx.PSSetShader(nodePS); ctx.DrawInstanced(6, (uint)scene.NodeCount, 0, 0);
        ctx.OMSetBlendState(null); ctx.OMSetRenderTargets(view); ctx.PSSetShaderResource(3, wideView); ctx.VSSetShader(fullVS); ctx.PSSetShader(finalPS); ctx.Draw(3, 0);
    }
    public bool Present(uint interval) { var r = chain.Present(interval, PresentFlags.None); r.CheckError(); return r.Code == 0; }

    public void Save(string path)
    {
        var d = target.Description; d.BindFlags = 0; d.Usage = ResourceUsage.Staging; d.CPUAccessFlags = CpuAccessFlags.Read; d.MiscFlags = 0;
        using var s = device.CreateTexture2D(d); ctx.CopyResource(s, target); var m = ctx.Map(s, 0, MapMode.Read);
        using (var b = new Bitmap(w, h, (int)m.RowPitch, System.Drawing.Imaging.PixelFormat.Format32bppRgb, m.DataPointer)) b.Save(path);
        ctx.Unmap(s, 0);
    }
    public void Dispose()
    {
        ctx.ClearState(); ctx.Flush();
        foreach (IDisposable o in new IDisposable[] { wideView, wideTo, wide, finalPS, view, target, chain, raster, screen, sampler, paletteView, palette, linksView, nodesView, links, nodes, frame, nodePS, linkPS, backPS, nodeVS, linkVS, fullVS, ctx, device }) o?.Dispose();
    }
}
