using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using WF = System.Windows.Forms;

namespace NovaDock;

/// <summary>
/// After logging on: a black screen with the logo and a thin bar, as on a starting Mac, over Explorer while it builds its taskbar and icons.
/// It goes away when our desktop, bar and dock are ready. Explorer itself has to start (Start menu, tray and system windows live in it), it is only not seen.
/// NovaStart.exe (folder Start) shows the same picture much sooner after logging on, because it is a small native program with a task of its own; then this class only tells it how far
/// things are. Its own sheet is for the case that the small program is missing.
/// Runs on its own thread, so nothing that happens at the start can leave it on the screen: a click, Esc or 25 seconds always end it.
/// </summary>
static class Curtain
{
    public const string ReadyEvent = "NovaDock.ShellReady", SheetName = "NovaDock – ekran startowy"; const int Longest = 25000;
    static volatile float goal; static volatile bool over; static Thread thread; internal static volatile string Ended; internal static readonly Stopwatch Clock = new();
    public static bool Wanted(string dir) { try { return !File.ReadAllText(ShellConfig.FileIn(dir)).Contains("\"Curtain\": false"); } catch { return true; } }

    public static void Start(double scale = 1)
    {
        if (thread != null || Native != IntPtr.Zero) return; Clock.Restart(); over = false; Ended = null; goal = 0.12f; var up = new ManualResetEventSlim();
        thread = new Thread(() => { try { Show(up); } catch (Exception e) { Debug.WriteLine(e); } finally { up.Set(); thread = null; } }) { IsBackground = true, Name = "curtain", Priority = ThreadPriority.AboveNormal }; thread.SetApartmentState(ApartmentState.STA); thread.Start(); up.Wait(3000);
    }
    static IntPtr Native => Find("NovaDockCurtain"); static EventWaitHandle up_; // held for as long as the dock runs: NovaStart.exe sees by it that there is nothing to wait for
    public static void Step(double part) { goal = Math.Max(goal, (float)part); if (Native is var h && h != IntPtr.Zero) Win.PostMessage(h, 0x8000, (IntPtr)(int)(part * 1000), IntPtr.Zero); }
    /// <summary>While Explorer is still coming up: everything both processes will need is read from the disk once (after a cold start that, and the virus scanner, is what takes seconds).</summary>
    public static void Warm() { new Thread(() => { try { foreach (var f in Directory.GetFiles(AppContext.BaseDirectory, "*.dll")) File.ReadAllBytes(f); foreach (var a in new[] { "PresentationCore", "PresentationFramework", "System.Xaml", "WindowsBase", "System.Windows.Forms" }) System.Reflection.Assembly.Load(a); } catch { } }) { IsBackground = true, Name = "warm" }.Start(); }
    public static void End() { goal = 1; over = true; }

    /// <summary>The dock used to wait five seconds after logging on. Now it waits for what it needs: the taskbar and the desktop of Explorer.</summary>
    public static void WaitForExplorer()
    {
        var w = Stopwatch.StartNew(); while (w.ElapsedMilliseconds < 15000 && (Find("Shell_TrayWnd") == IntPtr.Zero || Find("Progman") == IntPtr.Zero)) Thread.Sleep(60);
        Step(0.3); if (w.ElapsedMilliseconds > 200) Thread.Sleep(1200); Step(0.45); // it was only just starting: let it finish its bar
    }
    static IntPtr Find(string c) => SN.FindWindowEx(IntPtr.Zero, IntPtr.Zero, c, null);
    /// <summary>The dock is on the screen; what is left is the second process with the bar and the desktop.</summary>
    public static void Finish(bool shell)
    {
        Step(0.7);
        Task.Run(() => { if (shell) { using var e = new EventWaitHandle(false, EventResetMode.ManualReset, ReadyEvent); e.WaitOne(Longest); } Thread.Sleep(shell ? 500 : 900); End(); up_ = new EventWaitHandle(true, EventResetMode.ManualReset, "NovaDock.Up"); });
    }

    sealed class Sheet : WF.Form
    {
        readonly bool main; public float Part; readonly float k;
        public Sheet(WF.Screen s, bool main)
        {
            this.main = main; FormBorderStyle = WF.FormBorderStyle.None; StartPosition = WF.FormStartPosition.Manual; Bounds = s.Bounds; BackColor = Color.Black; ShowInTaskbar = false; TopMost = true; DoubleBuffered = true; Text = SheetName; k = Math.Max(1, s.Bounds.Height / 1080f); Cursor = WF.Cursors.AppStarting;
            Click += (_, _) => { Ended = "click"; over = true; };
        }
        protected override bool ShowWithoutActivation => true;
        protected override WF.CreateParams CreateParams { get { var p = base.CreateParams; p.ExStyle |= 0x08000000 | 0x80 | 0x80000; return p; } }
        public Rectangle BarAt => new((int)(Width / 2f - 110 * k), (int)(Height / 2f + 110 * k), (int)(220 * k), (int)(6 * k));
        protected override void OnPaint(WF.PaintEventArgs e)
        {
            if (!main) return; var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.InterpolationMode = InterpolationMode.HighQualityBicubic; using (var st = Sign(Width / 2f, Height / 2f - 30 * k, 120 * k)) using (var w = new SolidBrush(Color.FromArgb(245, 245, 247))) g.FillPath(w, st);
            var b = BarAt; using var back = new SolidBrush(Color.FromArgb(62, 62, 66)); using var front = new SolidBrush(Color.FromArgb(240, 240, 242)); using (var p = Pill(b)) g.FillPath(back, p); var f = new RectangleF(b.X, b.Y, Math.Max(b.Height, b.Width * Part), b.Height); using (var p = Pill(f)) g.FillPath(front, p);
        }
        /// <summary>The same sign as on our bar at the top, in points of a 24 x 24 square, ready made: no WPF has to be loaded for it. Shape from Simple Icons (CC0).</summary>
        static GraphicsPath Sign(float x, float y, float size)
        {
            var p = new GraphicsPath(); foreach (var f in Points) { var q = new PointF[f.Length / 2]; for (int i = 0; i < q.Length; i++) q[i] = new(x + (f[2 * i] - 12) * size / 24, y + (f[2 * i + 1] - 12) * size / 24); p.AddPolygon(q); } return p;
        }
        static readonly float[][] Points =
        {
            new[] { 12.15f, 6.9f, 12.06f, 6.89f, 11.97f, 6.88f, 11.87f, 6.87f, 11.77f, 6.85f, 11.67f, 6.83f, 11.57f, 6.8f, 11.35f, 6.73f, 11.12f, 6.65f, 10.89f, 6.56f, 10.65f, 6.46f, 10.4f, 6.36f, 10.14f, 6.26f, 9.87f, 6.17f, 9.6f, 6.08f, 9.33f, 6f, 9.05f, 5.94f, 8.91f, 5.91f, 8.77f, 5.89f, 8.62f, 5.87f, 8.48f, 5.86f, 8.34f, 5.86f, 8.19f, 5.86f, 8f, 5.86f, 7.81f, 5.87f, 7.62f, 5.89f, 7.44f, 5.92f, 7.25f, 5.95f, 7.07f, 5.99f, 6.88f, 6.03f, 6.7f, 6.08f, 6.53f, 6.14f, 6.35f, 6.2f, 6.17f, 6.27f, 6f, 6.34f, 5.83f, 6.42f, 5.67f, 6.5f, 5.5f, 6.59f, 5.34f, 6.69f, 5.18f, 6.79f, 5.03f, 6.89f, 4.87f, 7f, 4.72f, 7.12f, 4.58f, 7.24f, 4.44f, 7.37f, 4.3f, 7.5f, 4.16f, 7.63f, 4.03f, 7.77f, 3.9f, 7.91f, 3.66f, 8.22f, 3.55f, 8.37f, 3.44f, 8.53f, 3.33f, 8.7f, 3.23f, 8.87f, 3.13f, 9.04f, 3.04f, 9.22f, 2.96f, 9.4f, 2.88f, 9.58f, 2.8f, 9.76f, 2.73f, 9.95f, 2.66f, 10.13f, 2.6f, 10.32f, 2.55f, 10.51f, 2.5f, 10.71f, 2.45f, 10.9f, 2.41f, 11.09f, 2.37f, 11.29f, 2.34f, 11.49f, 2.28f, 11.89f, 2.25f, 12.29f, 2.23f, 12.7f, 2.23f, 13.11f, 2.24f, 13.52f, 2.26f, 13.94f, 2.3f, 14.35f, 2.36f, 14.76f, 2.42f, 15.17f, 2.5f, 15.58f, 2.59f, 15.99f, 2.69f, 16.39f, 2.8f, 16.79f, 2.93f, 17.18f, 3.06f, 17.57f, 3.2f, 17.95f, 3.34f, 18.33f, 3.5f, 18.69f, 3.66f, 19.05f, 3.83f, 19.4f, 4.01f, 19.73f, 4.18f, 20.06f, 4.37f, 20.37f, 4.56f, 20.67f, 4.75f, 20.96f, 4.94f, 21.23f, 5.14f, 21.51f, 5.34f, 21.78f, 5.55f, 22.06f, 5.76f, 22.32f, 5.98f, 22.57f, 6.2f, 22.82f, 6.43f, 23.04f, 6.55f, 23.15f, 6.67f, 23.25f, 6.79f, 23.35f, 6.91f, 23.44f, 7.04f, 23.53f, 7.16f, 23.61f, 7.29f, 23.68f, 7.42f, 23.75f, 7.56f, 23.81f, 7.69f, 23.86f, 7.83f, 23.91f, 7.97f, 23.94f, 8.11f, 23.97f, 8.25f, 23.99f, 8.39f, 24f, 8.54f, 24f, 8.68f, 23.99f, 8.82f, 23.98f, 8.95f, 23.96f, 9.07f, 23.94f, 9.31f, 23.88f, 9.54f, 23.82f, 9.76f, 23.74f, 9.97f, 23.66f, 10.39f, 23.48f, 10.6f, 23.39f, 10.82f, 23.31f, 11.05f, 23.23f, 11.3f, 23.16f, 11.43f, 23.13f, 11.56f, 23.1f, 11.7f, 23.07f, 11.84f, 23.05f, 11.99f, 23.03f, 12.15f, 23.02f, 12.31f, 23.01f, 12.48f, 23.01f, 12.64f, 23.01f, 12.81f, 23.02f, 12.96f, 23.04f, 13.11f, 23.05f, 13.25f, 23.08f, 13.38f, 23.1f, 13.52f, 23.13f, 13.64f, 23.17f, 13.88f, 23.24f, 14.11f, 23.32f, 14.33f, 23.41f, 14.54f, 23.5f, 14.75f, 23.59f, 14.96f, 23.68f, 15.17f, 23.76f, 15.4f, 23.83f, 15.63f, 23.89f, 15.75f, 23.91f, 15.88f, 23.93f, 16.01f, 23.95f, 16.15f, 23.96f, 16.29f, 23.96f, 16.44f, 23.96f, 16.59f, 23.95f, 16.74f, 23.94f, 16.88f, 23.92f, 17.02f, 23.89f, 17.16f, 23.85f, 17.3f, 23.8f, 17.43f, 23.75f, 17.56f, 23.69f, 17.69f, 23.63f, 17.81f, 23.56f, 17.94f, 23.48f, 18.06f, 23.4f, 18.17f, 23.32f, 18.29f, 23.22f, 18.4f, 23.13f, 18.51f, 23.03f, 18.73f, 22.81f, 18.94f, 22.58f, 19.15f, 22.34f, 19.35f, 22.09f, 19.54f, 21.83f, 19.74f, 21.56f, 20.11f, 21.01f, 20.32f, 20.7f, 20.52f, 20.38f, 20.69f, 20.08f, 20.86f, 19.78f, 21.01f, 19.49f, 21.14f, 19.21f, 21.26f, 18.95f, 21.32f, 18.83f, 21.37f, 18.71f, 21.42f, 18.59f, 21.46f, 18.48f, 21.5f, 18.37f, 21.54f, 18.27f, 21.58f, 18.18f, 21.61f, 18.09f, 21.64f, 18.01f, 21.67f, 17.93f, 21.69f, 17.86f, 21.71f, 17.8f, 21.73f, 17.75f, 21.74f, 17.7f, 21.76f, 17.66f, 21.76f, 17.63f, 21.77f, 17.61f, 21.77f, 17.6f, 21.77f, 17.6f, 21.76f, 17.59f, 21.73f, 17.58f, 21.69f, 17.56f, 21.63f, 17.53f, 21.55f, 17.5f, 21.47f, 17.46f, 21.37f, 17.4f, 21.26f, 17.34f, 21.14f, 17.28f, 21.02f, 17.2f, 20.89f, 17.11f, 20.75f, 17.01f, 20.61f, 16.91f, 20.46f, 16.79f, 20.31f, 16.66f, 20.16f, 16.53f, 20.02f, 16.38f, 19.87f, 16.22f, 19.72f, 16.05f, 19.58f, 15.87f, 19.44f, 15.68f, 19.31f, 15.48f, 19.19f, 15.26f, 19.07f, 15.03f, 18.96f, 14.79f, 18.86f, 14.54f, 18.78f, 14.27f, 18.7f, 13.99f, 18.64f, 13.7f, 18.6f, 13.39f, 18.57f, 13.07f, 18.56f, 12.91f, 18.56f, 12.74f, 18.56f, 12.46f, 18.58f, 12.19f, 18.61f, 11.93f, 18.65f, 11.67f, 18.71f, 11.43f, 18.77f, 11.2f, 18.85f, 10.97f, 18.93f, 10.75f, 19.02f, 10.55f, 19.12f, 10.35f, 19.23f, 10.16f, 19.33f, 9.98f, 19.45f, 9.81f, 19.56f, 9.64f, 19.68f, 9.49f, 19.8f, 9.34f, 19.92f, 9.21f, 20.04f, 9.08f, 20.16f, 8.96f, 20.27f, 8.85f, 20.38f, 8.75f, 20.49f, 8.65f, 20.6f, 8.57f, 20.69f, 8.49f, 20.78f, 8.43f, 20.87f, 8.37f, 20.94f, 8.31f, 21.01f, 8.27f, 21.06f, 8.24f, 21.1f, 8.21f, 21.13f, 8.19f, 21.15f, 8.18f, 21.02f, 7.99f, 20.88f, 7.81f, 20.73f, 7.64f, 20.58f, 7.48f, 20.43f, 7.33f, 20.28f, 7.19f, 20.13f, 7.06f, 19.97f, 6.94f, 19.81f, 6.82f, 19.66f, 6.71f, 19.5f, 6.62f, 19.34f, 6.52f, 19.18f, 6.44f, 19.02f, 6.36f, 18.86f, 6.29f, 18.71f, 6.23f, 18.56f, 6.17f, 18.4f, 6.12f, 18.26f, 6.07f, 18.11f, 6.03f, 17.97f, 5.99f, 17.83f, 5.96f, 17.7f, 5.93f, 17.57f, 5.9f, 17.45f, 5.88f, 17.33f, 5.86f, 17.22f, 5.85f, 17.11f, 5.84f, 17.01f, 5.83f, 16.92f, 5.82f, 16.84f, 5.81f, 16.76f, 5.8f, 16.58f, 5.79f, 16.39f, 5.79f, 16.21f, 5.8f, 16.03f, 5.81f, 15.85f, 5.82f, 15.67f, 5.85f, 15.5f, 5.88f, 15.33f, 5.91f, 14.99f, 5.99f, 14.67f, 6.08f, 14.36f, 6.18f, 14.06f, 6.29f, 13.77f, 6.4f, 13.49f, 6.51f, 13.23f, 6.61f, 12.99f, 6.7f, 12.75f, 6.78f, 12.64f, 6.81f, 12.54f, 6.84f, 12.43f, 6.86f, 12.34f, 6.88f, 12.24f, 6.89f, 12.15f, 6.89f, 12.15f, 6.9f },
            new[] { 15.53f, 3.83f, 15.68f, 3.64f, 15.83f, 3.43f, 15.97f, 3.22f, 16.1f, 3f, 16.22f, 2.78f, 16.34f, 2.54f, 16.44f, 2.31f, 16.53f, 2.06f, 16.61f, 1.81f, 16.67f, 1.56f, 16.72f, 1.31f, 16.76f, 1.05f, 16.79f, 0.79f, 16.8f, 0.53f, 16.8f, 0.26f, 16.77f, 0f, 16.55f, 0.02f, 16.31f, 0.05f, 16.08f, 0.1f, 15.84f, 0.16f, 15.6f, 0.24f, 15.36f, 0.33f, 15.12f, 0.43f, 14.88f, 0.55f, 14.65f, 0.67f, 14.42f, 0.81f, 14.2f, 0.96f, 13.99f, 1.11f, 13.79f, 1.28f, 13.6f, 1.45f, 13.41f, 1.63f, 13.24f, 1.82f, 13.1f, 1.99f, 12.96f, 2.18f, 12.82f, 2.38f, 12.69f, 2.58f, 12.57f, 2.8f, 12.45f, 3.02f, 12.34f, 3.26f, 12.25f, 3.5f, 12.16f, 3.74f, 12.09f, 3.99f, 12.03f, 4.24f, 11.98f, 4.5f, 11.95f, 4.76f, 11.94f, 5.01f, 11.94f, 5.14f, 11.95f, 5.27f, 11.96f, 5.4f, 11.97f, 5.53f, 12.1f, 5.54f, 12.22f, 5.54f, 12.35f, 5.54f, 12.47f, 5.53f, 12.6f, 5.52f, 12.72f, 5.5f, 12.85f, 5.48f, 12.97f, 5.45f, 13.22f, 5.39f, 13.46f, 5.31f, 13.7f, 5.21f, 13.93f, 5.1f, 14.16f, 4.98f, 14.38f, 4.84f, 14.6f, 4.7f, 14.81f, 4.54f, 15f, 4.37f, 15.19f, 4.2f, 15.36f, 4.02f, 15.53f, 3.83f },
        };
        static GraphicsPath Pill(RectangleF r) { var p = new GraphicsPath(); p.AddArc(r.X, r.Y, r.Height, r.Height, 90, 180); p.AddArc(r.Right - r.Height, r.Y, r.Height, r.Height, 270, 180); p.CloseFigure(); return p; }
    }

    static void Show(ManualResetEventSlim up)
    {
        var all = WF.Screen.AllScreens.Select(s => new Sheet(s, s.Primary)).ToList(); foreach (var s in all) { SN.MarkOurs(s.Handle); SN.SetLayeredWindowAttributes(s.Handle, 0, 255, 2); s.Show(); } WF.Application.DoEvents(); up.Set();
        float at = 0; int n = 0; var main = all.First(s => s.Bounds == WF.Screen.PrimaryScreen.Bounds); var w = Stopwatch.StartNew(); double last = 0;
        while (true)
        {
            Thread.Sleep(12); WF.Application.DoEvents(); double now = w.Elapsed.TotalSeconds, dt = now - last; last = now;
            if (!over && Clock.ElapsedMilliseconds > Longest) { Ended = "too long"; over = true; } if (!over && (GetAsyncKeyState(27) & 0x8000) != 0) { Ended = "Esc"; over = true; }
            float to = over ? 1 : Math.Min(0.97f, goal + 0.1f * (1 - MathF.Exp(-(float)now / 3))); float was = at; at += (to - at) * (float)Math.Min(1, dt * (over ? 14 : 3)); main.Part = at; if (Math.Abs(at - was) > 0.0005f) main.Invalidate(Rectangle.Inflate(main.BarAt, 4, 4));
            foreach (var s in all) if (GetWindow(s.Handle, 3) != IntPtr.Zero || n++ % 8 == 0) SN.SetWindowPos(s.Handle, (IntPtr)(-1), 0, 0, 0, 0, 0x0013); // above whatever has just come up
            if (over && at > 0.985f) break;
        }
        w.Restart(); while (w.ElapsedMilliseconds < 420) { double o = 1 - w.ElapsedMilliseconds / 420.0; foreach (var s in all) SN.SetLayeredWindowAttributes(s.Handle, 0, (byte)(255 * Math.Clamp(o * o * (3 - 2 * o), 0, 1)), 2); WF.Application.DoEvents(); Thread.Sleep(5); }
        foreach (var s in all) s.Dispose(); Ended ??= "ready"; Clock.Stop();
    }
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int k); [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, int c);
}
