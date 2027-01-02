using System.IO;
using PlexusTapeta;

namespace NovaDock;

static partial class ShellTest
{
    /// <summary>The animated net: it moves, is brighter in the middle than at the edge, and Nova Files with old settings does not switch it on or off.</summary>
    static async Task PlexusTest(string cfg)
    {
        await Task.Yield(); string a = Path.Combine(dir, "plexus-1.png"), b = Path.Combine(dir, "plexus-2.png");
        using (var r = new Renderer(IntPtr.Zero, 1920, 1080)) { r.Draw(40); r.Save(a); Want(r.Nodes > 200 && r.Links > 800, $"{r.Nodes} points, {r.Links} lines"); r.Draw(44); r.Save(b); }
        using (var p = new System.Drawing.Bitmap(a)) using (var q = new System.Drawing.Bitmap(b))
        {
            int moved = 0, n = 0; for (int y = 400; y < 1000; y += 7) for (int x = 0; x < 1920; x += 7) { n++; if (Math.Abs(p.GetPixel(x, y).G - q.GetPixel(x, y).G) > 12) moved++; }
            Want(moved > n / 50, $"moves: {100.0 * moved / n:0.0} % of the picture changed in 4 s");
            var mid = p.GetPixel(960, 250); var edge = p.GetPixel(1900, 60); Want(mid.B > 150 && edge.B < 60, $"colours: middle {mid.R},{mid.G},{mid.B}, corner {edge.R},{edge.G},{edge.B}");
        }
        // on the real desktop, for a few seconds
        IntPtr Net() => FindWindowEx(SN.FindWindow("Progman", null), IntPtr.Zero, null, "PlexusTapeta"); string err = null; Want(Net() == IntPtr.Zero, "no net on the desktop before");
        var k = new Keeper(1, m => err = m); await Task.Delay(2500); int f0 = Keeper.Drawn; await Task.Delay(1000); int fps = Keeper.Drawn - f0; var icons = FindWindowEx(SN.FindWindow("Progman", null), IntPtr.Zero, "SHELLDLL_DefView", null);
        bool under = false; for (var h = icons; h != IntPtr.Zero; h = GetWindow_(h, 2)) under |= h == Net(); Want(err == null && Net() != IntPtr.Zero && under, "the net lies under the icons of Windows " + err); Log($"{fps} frames in a second");
        var s = System.Windows.Forms.Screen.PrimaryScreen.Bounds; var cover = new System.Windows.Forms.NativeWindow(); cover.CreateHandle(new() { Caption = "cover", Style = unchecked((int)0x80000000), X = s.X, Y = s.Y, Width = s.Width, Height = s.Height }); SN.SetWindowPos(cover.Handle, (IntPtr)1, 0, 0, 0, 0, 0x53); // at the very bottom, under all windows of the user
        await Task.Delay(1200); int f1 = Keeper.Drawn; await Task.Delay(1000); int hidden = Keeper.Drawn - f1; cover.DestroyHandle(); await Task.Delay(1000); int f2 = Keeper.Drawn; await Task.Delay(1000); int again = Keeper.Drawn - f2;
        Want(hidden == 0 && again > 20, $"covered: {hidden} frames in a second, uncovered: {again}"); k.Dispose(); Want(Net() == IntPtr.Zero, "switched off: the window is gone");
        var d = Path.Combine(dir, "plexus-cfg"); new ShellConfig { Plexus = true, PlexusSpeed = 150 }.Save(d); var c = ShellConfig.Load(d);
        Want(c.Plexus && c.PlexusSpeed == 150 && c.NeedsShell, "settings are kept and start the shell process");
        new ShellConfig().SaveFiles(d); Want(ShellConfig.Load(d).Plexus, "Nova Files with old settings leaves it on"); new ShellConfig { PlexusOff = true }.SaveFiles(d); Want(!ShellConfig.Load(d).Plexus, "a picture chosen in Nova Files switches it off");
    }
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr p, IntPtr after, string c, string t);
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindow")] static extern IntPtr GetWindow_(IntPtr h, uint c);
}
