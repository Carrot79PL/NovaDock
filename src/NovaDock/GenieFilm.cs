using System.Drawing;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using WF = System.Windows.Forms;
using global::Windows.Graphics.DirectX;
using global::Windows.UI.Composition;
using global::Windows.UI.Composition.Desktop;

namespace NovaDock;

/// <summary>
/// The genie drawn by the compositor of Windows itself: one photograph of the window in the memory of the graphics card, cut into strips whose places are formulas of the time.
/// We only start it; every frame is worked out where the screen is put together, so it runs as fast as the monitor. (Live thumbnails, one for every strip, managed a third of that.)
/// Lives on the thread of Genie only.
/// </summary>
sealed class GenieFilm
{
    static object queue; static Compositor comp; static CompositionGraphicsDevice graphics; static IntPtr device, context;
    public sealed class Picture : IDisposable { public CompositionDrawingSurface Surface; public int W, H; public Rectangle At; public void Fill(Bitmap b) => Upload(Surface, b); public void Dispose() { try { Surface?.Dispose(); } catch { } Surface = null; } }

    public static void Ready()
    {
        if (graphics != null) return; if (queue == null) { CreateDispatcherQueueController(new QueueOptions { size = 12, thread = 2, apartment = 0 }, out var q); queue = q; } comp ??= new Compositor();
        Marshal.ThrowExceptionForHR(D3D11CreateDevice(IntPtr.Zero, 1, IntPtr.Zero, 0x20, IntPtr.Zero, 0, 7, out device, out _, out context));
        var raw = WinRT.MarshalInspectable<Compositor>.FromManaged(comp); try { var i = (ICompositorInterop)Marshal.GetObjectForIUnknown(raw); Marshal.ThrowExceptionForHR(i.CreateGraphicsDevice(device, out var g)); graphics = CompositionGraphicsDevice.FromAbi(g); Marshal.Release(g); } finally { Marshal.Release(raw); }
    }
    /// <summary>The graphics card was reset: everything anew at the next movement.</summary>
    public static void Lost() { try { graphics?.Dispose(); } catch { } graphics = null; if (context != IntPtr.Zero) Marshal.Release(context); if (device != IntPtr.Zero) Marshal.Release(device); context = device = IntPtr.Zero; }

    /// <summary>What is seen at this place of the screen, with the round corners of a window cut out.</summary>
    public static Picture Take(Rectangle r, int corner) { var p = Blank(r); p.Fill(Shoot(r, corner)); return p; }
    public static Picture Blank(Rectangle r) => new() { Surface = graphics.CreateDrawingSurface(new global::Windows.Foundation.Size(r.Width, r.Height), DirectXPixelFormat.B8G8R8A8UIntNormalized, DirectXAlphaMode.Premultiplied), W = r.Width, H = r.Height, At = r };
    public static Bitmap Shoot(Rectangle r, int corner)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew(); var b = new Bitmap(r.Width, r.Height, System.Drawing.Imaging.PixelFormat.Format32bppRgb); using (var g = Graphics.FromImage(b)) g.CopyFromScreen(r.Location, Point.Empty, r.Size); double c0 = clock.Elapsed.TotalMilliseconds;
        var d = b.LockBits(new Rectangle(0, 0, r.Width, r.Height), System.Drawing.Imaging.ImageLockMode.ReadWrite, b.PixelFormat);
        try
        {
            unsafe { var p0 = (byte*)d.Scan0; Parallel.For(0, (r.Height + 63) / 64, k => { for (int y = k * 64; y < Math.Min(r.Height, k * 64 + 64); y++) { var row = new Span<int>(p0 + (long)y * d.Stride, r.Width); var v = MemoryMarshal.Cast<int, Vector<int>>(row); var full = new Vector<int>(unchecked((int)0xFF000000)); for (int i = 0; i < v.Length; i++) v[i] |= full; for (int i = v.Length * Vector<int>.Count; i < row.Length; i++) row[i] |= unchecked((int)0xFF000000); int e = Math.Min(y, r.Height - 1 - y); if (e < corner) { int cut = corner - (int)Math.Sqrt(corner * corner - (corner - e) * (corner - e)); for (int i = 0; i < cut; i++) row[i] = row[^(i + 1)] = 0; } } }); } double c1 = clock.Elapsed.TotalMilliseconds;
            Times = $"copied {c0:0}, corners {c1 - c0:0}"; return b;
        }
        finally { b.UnlockBits(d); }
    }
    static void Upload(CompositionDrawingSurface s, Bitmap b)
    {
        using var mine = b; var r = new Rectangle(0, 0, b.Width, b.Height); var d = b.LockBits(r, System.Drawing.Imaging.ImageLockMode.ReadOnly, b.PixelFormat); var raw = WinRT.MarshalInspectable<CompositionDrawingSurface>.FromManaged(s);
        try
        {
            var i = (ISurfaceInterop)Marshal.GetObjectForIUnknown(raw); var iid = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c"); Marshal.ThrowExceptionForHR(i.BeginDraw(IntPtr.Zero, ref iid, out var tex, out var o));
            try { var box = new BOX { left = o.X, top = o.Y, right = o.X + r.Width, bottom = o.Y + r.Height, back = 1 }; Marshal.GetDelegateForFunctionPointer<Update>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(context), 48 * IntPtr.Size))(context, tex, 0, ref box, d.Scan0, d.Stride, 0); } finally { Marshal.Release(tex); i.EndDraw(); }
        }
        finally { Marshal.Release(raw); b.UnlockBits(d); }
    }
    internal static string Times = "";

    // ---------- one showing ----------
    sealed class Screen : WF.NativeWindow { public Screen(Rectangle r) => CreateHandle(new WF.CreateParams { Caption = "NovaDock – ruch okna", Style = unchecked((int)0x80000000), ExStyle = SN.WS_EX_TOOLWINDOW | SN.WS_EX_NOACTIVATE | 0x8 | 0x20 | 0x80000 | 0x200000, X = r.X, Y = r.Y, Width = r.Width, Height = r.Height }); protected override void WndProc(ref WF.Message m) { if (m.Msg == 0x84) { m.Result = (IntPtr)(-1); return; } base.WndProc(ref m); } }
    readonly Screen screen; readonly DesktopWindowTarget target; readonly CompositionPropertySet time; readonly CompositionPropertySet lines; readonly ContainerVisual root; readonly double from, to; public IntPtr Handle => screen.Handle;
    static string N(double d) => d.ToString("0.0#####", CultureInfo.InvariantCulture);

    /// <summary>Builds the strips; at first they stand still at the beginning of the movement.</summary>
    public GenieFilm(Picture pic, Rectangle f, Rectangle icon, IntPtr under, string edge, bool back, bool show = true)
    {
        (from, to) = back ? (1, 0) : (0, 1); var all = Rectangle.Union(f, icon); all.Inflate(2, 2); screen = new Screen(all); int one = 1; Win.DwmSetWindowAttribute(Handle, 3, ref one, 4);
        var raw = WinRT.MarshalInspectable<Compositor>.FromManaged(comp); try { ((ICompositorDesktopInterop)Marshal.GetObjectForIUnknown(raw)).CreateDesktopWindowTarget(Handle, false, out var t); target = DesktopWindowTarget.FromAbi(t); Marshal.Release(t); } finally { Marshal.Release(raw); }
        time = comp.CreatePropertySet(); time.InsertScalar("t", (float)from); time.InsertScalar("bend", 0); time.InsertScalar("slide", 0); root = comp.CreateContainerVisual(); root.RelativeSizeAdjustment = Vector2.One; root.BorderMode = CompositionBorderMode.Hard;
        string S(string x) => $"(Clamp({x},0.0,1.0)*Clamp({x},0.0,1.0)*(3.0-2.0*Clamp({x},0.0,1.0)))"; ExpressionAnimation E(string s) { var e = comp.CreateExpressionAnimation(s); e.SetReferenceParameter("P", time); if (lines != null) e.SetReferenceParameter("L", lines); return e; }
        string bend = S("(P.t/0.48)"), slide = S("((P.t-0.2)/0.8)"); bool side = edge is "Left" or "Right", rev = edge is "Top" or "Left"; double start, size, goal, a0, b0, a1, b1;
        if (side) { size = f.Width; start = rev ? -f.Right : f.Left; goal = rev ? -icon.Right : icon.Left; (a0, b0, a1, b1) = (f.Top, f.Bottom, icon.Top, icon.Bottom); } else { size = f.Height; start = rev ? -f.Bottom : f.Top; goal = rev ? -icon.Bottom : icon.Top; (a0, b0, a1, b1) = (f.Left, f.Right, icon.Left, icon.Right); }
        goal = Math.Max(goal, start + size); int len = side ? pic.W : pic.H, wide = side ? pic.H : pic.W, n = Math.Clamp(len / 18, 24, 72); double ox = all.X, oy = all.Y;
        // every line between two strips: how far it is (p), and where its middle (c) and width (w) are; the strips then only join two lines
        var cuts = Enumerable.Range(0, n + 1).Select(i => (int)((long)len * i / n)).ToArray(); lines = comp.CreatePropertySet(); string sg = rev ? "-1.0*" : "";
        for (int i = 0; i <= n; i++)
        {
            double v = cuts[i] / (double)len; if (rev) v = 1 - v; foreach (var k in "pqs") lines.InsertScalar($"{k}{i}", 0);
            lines.StartAnimation($"p{i}", E($"Min({N(start + v * size)}+P.slide*{N(goal - start)},{N(goal)})"));
            lines.StartAnimation($"q{i}", E($"Clamp((L.p{i}-({N(start)}))/{N(Math.Max(1, goal - start))},0.0,1.0)")); lines.StartAnimation($"s{i}", E($"L.q{i}*L.q{i}*(3.0-2.0*L.q{i})*P.bend"));
        }
        for (int i = 0; i < n; i++)
        {
            int s0 = cuts[i], L = cuts[i + 1] - s0; if (L < 1) continue;
            // a strip is narrower at one end than at the other: the fourth column of the matrix (perspective) makes that, so the sides are smooth
            string A(int j) => $"({N(a0)}+({N(a1 - a0)})*L.s{j})"; string B(int j) => $"({N(b0 - a0)}+({N(b1 - a1 - b0 + a0)})*L.s{j})"; string ps = $"({sg}L.p{i})", pe = $"({sg}L.p{i + 1})", k = $"({B(i)}/{B(i + 1)})", sw = $"({B(i)}/{N(wide)})", g = $"(({k}-1.0)/{N(L)})", flow = side ? N(ox) : N(oy), cross = side ? N(oy) : N(ox);
            string p0 = $"({ps}-({flow}))", c0 = $"({A(i)}-({cross}))", dp = $"((({pe}-({flow}))*{k}-{p0})/{N(L)})", dc = $"((({A(i + 1)}-({cross}))*{k}-{c0})/{N(L)})";
            var br = comp.CreateSurfaceBrush(pic.Surface); br.Stretch = CompositionStretch.None; br.HorizontalAlignmentRatio = 0; br.VerticalAlignmentRatio = 0; br.Offset = side ? new Vector2(-s0, 0) : new Vector2(0, -s0); br.BitmapInterpolationMode = CompositionBitmapInterpolationMode.Linear;
            var v = comp.CreateSpriteVisual(); v.Size = side ? new Vector2(L, wide) : new Vector2(wide, L); v.Brush = br;
            v.StartAnimation("TransformMatrix", E(side ? $"Matrix4x4({dp},{dc},0.0,{g},0.0,{sw},0.0,0.0,0.0,0.0,1.0,0.0,{p0},{c0},0.0,1.0)" : $"Matrix4x4({sw},0.0,0.0,0.0,{dc},{dp},0.0,{g},0.0,0.0,1.0,0.0,{c0},{p0},0.0,1.0)")); root.Children.InsertAtTop(v);
        }
        time.StartAnimation("bend", E(bend)); time.StartAnimation("slide", E(slide)); root.StartAnimation("Opacity", E("Clamp((1.0-P.t)/0.12,0.0,1.0)")); target.Root = root;
        place = all; if (show) Show(under);
    }
    // ---------- to the whole screen and back ----------
    ContainerVisual card, top; SpriteVisual old, strip; CompositionRoundedRectangleGeometry round; Rectangle bar0; bool above; int lightsW, nameW; SpriteVisual lights, name;
    /// <summary>The photograph of how the window was: it gives way to the live picture, and our title bar on it stays whole to the end, never stretched.</summary>
    public GenieFilm(Bitmap shot, Picture pic, Rectangle all, Rectangle from, Rectangle bar, bool above, bool content, int lightsW, float corner)
    {
        screen = new Screen(all); int one = 1; Win.DwmSetWindowAttribute(Handle, 3, ref one, 4); place = all; this.above = above; bar0 = bar; this.lightsW = lightsW; nameW = Math.Max(0, Math.Min(bar.Width - 2 * lightsW, lightsW * 5));
        var raw = WinRT.MarshalInspectable<Compositor>.FromManaged(comp); try { ((ICompositorDesktopInterop)Marshal.GetObjectForIUnknown(raw)).CreateDesktopWindowTarget(Handle, false, out var t); target = DesktopWindowTarget.FromAbi(t); Marshal.Release(t); } finally { Marshal.Release(raw); }
        time = comp.CreatePropertySet(); lines = comp.CreatePropertySet(); root = comp.CreateContainerVisual(); root.RelativeSizeAdjustment = Vector2.One;
        SpriteVisual Piece(Rectangle r) { var br = comp.CreateSurfaceBrush(pic.Surface); br.Stretch = CompositionStretch.None; br.HorizontalAlignmentRatio = br.VerticalAlignmentRatio = 0; br.Offset = new Vector2(pic.At.X - r.X, pic.At.Y - r.Y); var v = comp.CreateSpriteVisual(); v.Size = new Vector2(r.Width, r.Height); v.Brush = br; return v; }
        if (content) root.Children.InsertAtTop(old = Piece(above || bar.IsEmpty ? from : Rectangle.FromLTRB(from.Left, bar.Bottom, from.Right, from.Bottom))); if (!bar.IsEmpty)
        {
            card = comp.CreateContainerVisual(); round = comp.CreateRoundedRectangleGeometry(); round.CornerRadius = new Vector2(corner); card.Clip = comp.CreateGeometricClip(round); var c = shot.GetPixel(Math.Clamp(bar.Right - lightsW / 2 - pic.At.X, 0, pic.W - 1), Math.Clamp(bar.Top + bar.Height / 2 - pic.At.Y, 0, pic.H - 1)); // plain there on every bar of ours
            strip = comp.CreateSpriteVisual(); strip.Brush = comp.CreateColorBrush(global::Windows.UI.Color.FromArgb(255, c.R, c.G, c.B)); card.Children.InsertAtTop(strip); if (nameW > 0) card.Children.InsertAtTop(name = Piece(new Rectangle(bar.X + (bar.Width - nameW) / 2, bar.Y, nameW, bar.Height))); card.Children.InsertAtTop(lights = Piece(new Rectangle(bar.X, bar.Y, lightsW, bar.Height))); root.Children.InsertAtTop(card);
        }
        target.Root = root;
    }
    public void Lay(Rectangle r, double barH, double t)
    {
        if (old != null) { float y = above || card == null ? 0 : (float)barH; old.Offset = new Vector3(r.X - place.X, r.Y - place.Y + y, 0); old.Scale = new Vector3(r.Width / old.Size.X, (r.Height - y) / old.Size.Y, 1); old.Opacity = (float)Math.Clamp(1 - t / 0.6, 0, 1); } if (card == null) return;
        float h = (float)barH, dy = (h - bar0.Height) / 2; card.Offset = new Vector3(r.X - place.X, r.Y - place.Y - (above ? h : 0), 0); card.Size = new Vector2(r.Width, h); round.Size = new Vector2(r.Width, h + round.CornerRadius.Y * 2); strip.Size = card.Size; lights.Offset = new Vector3(0, dy, 0); if (name != null) { name.Offset = new Vector3((r.Width - nameW) / 2f, dy, 0); name.IsVisible = r.Width > nameW + 2 * lightsW; }
    }
    public static void Tick() { WF.Application.DoEvents(); }
    Rectangle place; public void Show(IntPtr under) { SN.SetWindowPos(Handle, under != IntPtr.Zero ? under : (IntPtr)(-1), place.X, place.Y, place.Width, place.Height, 0x0050); Pump(0); }
    public void Play(double ms) { var k = comp.CreateScalarKeyFrameAnimation(); k.InsertKeyFrame(0, (float)from); k.InsertKeyFrame(1, (float)to, comp.CreateLinearEasingFunction()); k.Duration = TimeSpan.FromMilliseconds(ms); time.StartAnimation("t", k); Pump(0); }
    public static void Pump(int ms) { var w = System.Diagnostics.Stopwatch.StartNew(); do { WF.Application.DoEvents(); DwmFlush(); Genie.Composed(); } while (w.ElapsedMilliseconds < ms); }
    public void End() { try { target.Root = null; foreach (var v in root.Children.ToList()) v.Dispose(); root.Dispose(); time.Dispose(); lines.Dispose(); target.Dispose(); } catch { } screen.DestroyHandle(); WF.Application.DoEvents(); }

    struct POINT { public int X, Y; } struct BOX { public int left, top, front, right, bottom, back; } [StructLayout(LayoutKind.Sequential)] struct QueueOptions { public int size, thread, apartment; }
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void Update(IntPtr me, IntPtr res, int sub, ref BOX box, IntPtr data, int row, int depth);
    [DllImport("dwmapi.dll")] static extern int DwmFlush(); [DllImport("d3d11.dll")] static extern int D3D11CreateDevice(IntPtr adapter, int type, IntPtr sw, int flags, IntPtr levels, int n, int sdk, out IntPtr dev, out int level, out IntPtr ctx);
    [DllImport("CoreMessaging.dll", PreserveSig = false)] static extern void CreateDispatcherQueueController(QueueOptions o, [MarshalAs(UnmanagedType.IUnknown)] out object c);
    [ComImport, Guid("29E691FA-4567-4DCA-B319-D0F207EB6807"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface ICompositorDesktopInterop { void CreateDesktopWindowTarget(IntPtr h, bool top, out IntPtr t); }
    [ComImport, Guid("25297D5C-3AD4-4C9C-B5CF-E36A38512330"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface ICompositorInterop { [PreserveSig] int CreateCompositionSurfaceForHandle(IntPtr h, out IntPtr s); [PreserveSig] int CreateCompositionSurfaceForSwapChain(IntPtr c, out IntPtr s); [PreserveSig] int CreateGraphicsDevice(IntPtr dev, out IntPtr g); }
    [ComImport, Guid("FD04E6E3-FE0C-4C3C-AB19-A07601A576EE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface ISurfaceInterop { [PreserveSig] int BeginDraw(IntPtr rect, ref Guid iid, out IntPtr obj, out POINT offset); [PreserveSig] int EndDraw(); }
}
