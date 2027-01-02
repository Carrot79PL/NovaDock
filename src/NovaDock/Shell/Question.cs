using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shell;
using System.Windows.Threading;

namespace NovaDock;

/// <summary>A question or a message in the style of macOS, in place of the old box of Windows: the picture, one bold line, the rest below, buttons as pills with the deciding one on the right.</summary>
class Question : Window
{
    /// <summary>Asks for one line of text; null when it was given up.</summary>
    public static string Text(string head, string value)
    {
        var box = new TextBox { Text = value ?? "", Padding = new Thickness(6, 5, 6, 5), Margin = new Thickness(0, 12, 0, 0), FontSize = 13.5 }; int a = Wait(IntPtr.Zero, head.TrimEnd(':'), null, null, new Key[] { new("Anuluj"), new("OK") }, 1, 0, box); return a == 1 ? box.Text : null;
    }
    public record Key(string Text, bool Danger = false);
    static readonly List<Question> open = new(); internal static Question Shown => open.LastOrDefault();
    readonly string head; readonly IntPtr owner; readonly List<Button> keys = new(); IntPtr hwnd; public int Answer { get; private set; }

    /// <summary>Shows it and comes back at once; the answer is the number of the button, or <paramref name="cancel"/> after Esc or closing. The same question twice: the first one comes to the front.</summary>
    public static Task<int> Ask(IntPtr owner, string head, string body, string art, Key[] keys, int enter, int cancel, TextBox line = null)
    {
        if (open.FirstOrDefault(x => x.head == head) is { } same) { same.Activate(); return Task.FromResult(cancel); }
        var done = new TaskCompletionSource<int>(); var q = new Question(owner, head, body, art, keys, enter, cancel, line); open.Add(q); q.Closed += (_, _) => { open.Remove(q); done.TrySetResult(q.Answer); };
        try { q.Show(); if (!ShellTest.On && SN.GetForegroundWindow() != q.hwnd) SN.Front(q.hwnd); } catch { open.Remove(q); if (owner != IntPtr.Zero) EnableWindow(owner, true); throw; } return done.Task;
    }
    /// <summary>The same for code that has to wait: everything else of the program goes on meanwhile.</summary>
    public static int Wait(IntPtr owner, string head, string body, string art, Key[] keys, int enter, int cancel, TextBox line = null)
    {
        var t = Ask(owner, head, body, art, keys, enter, cancel, line); if (t.IsCompleted) return t.Result;
        var f = new DispatcherFrame(); open[^1].Closed += (_, _) => f.Continue = false; Dispatcher.PushFrame(f); return t.IsCompleted ? t.Result : cancel;
    }

    Question(IntPtr by, string h, string body, string art, Key[] k, int enter, int cancel, TextBox line)
    {
        head = h; Answer = cancel; owner = by; bool dark = SN.SystemDark();
        Title = h; Width = k.Length > 3 ? 560 : 430; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize; Background = Brushes.Transparent; FontFamily = AppleFont.Ui; FontSize = 13; UseLayoutRounding = true; Topmost = true; ShowInTaskbar = false; ShowActivated = !ShellTest.On; Foreground = B(dark ? 0xFFF5F5F7 : 0xFF1D1D1F);
        WindowStartupLocation = by != IntPtr.Zero ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen; if (by != IntPtr.Zero) new WindowInteropHelper(this).Owner = by;
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 30, GlassFrameThickness = new Thickness(-1), ResizeBorderThickness = new Thickness(0), UseAeroCaptionButtons = false, CornerRadius = new CornerRadius(0) });
        SourceInitialized += (_, _) =>
        {
            hwnd = new WindowInteropHelper(this).Handle; SN.SetWindowLong(hwnd, SN.GWL_STYLE, SN.GetWindowLong(hwnd, SN.GWL_STYLE) & ~0x00080000); var s = HwndSource.FromHwnd(hwnd); s.AddHook(Hook); s.CompositionTarget.BackgroundColor = Colors.Transparent; SN.Attr(hwnd, 20, dark ? 1 : 0); SN.Attr(hwnd, 33, 2); SN.Attr(hwnd, 38, 3);
            if (owner != IntPtr.Zero) EnableWindow(owner, false);
        };
        Closing += (_, _) => { if (owner != IntPtr.Zero) EnableWindow(owner, true); }; // before it goes away, or Windows would bring another program to the front

        FrameworkElement pic = art != null ? new LiveImage { Kind = art } : new System.Windows.Controls.Image { Source = IconLoader.Shell(Environment.ProcessPath, 128, 0x1 | 0x4) }; pic.Width = pic.Height = 60; pic.VerticalAlignment = VerticalAlignment.Top; pic.Margin = new Thickness(0, 0, 18, 0); RenderOptions.SetBitmapScalingMode(pic, BitmapScalingMode.HighQuality);
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { new TextBlock { Text = h, FontWeight = FontWeights.SemiBold, FontSize = 14.5, TextWrapping = TextWrapping.Wrap } } }; if (!string.IsNullOrWhiteSpace(body)) words.Children.Add(new TextBlock { Text = body, TextWrapping = TextWrapping.Wrap, Opacity = 0.72, Margin = new Thickness(0, 6, 0, 0), MaxHeight = 360 });
        if (line != null) { line.Foreground = Foreground; line.CaretBrush = Foreground; line.Background = B(dark ? 0x33000000u : 0xB3FFFFFFu); line.BorderBrush = B(0xFF0A84FF); words.Children.Add(line); }
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        for (int i = 0; i < k.Length; i++) { int n = i; var b = Pill(k[i], i == enter, dark); b.IsDefault = i == enter; b.Click += (_, _) => { Answer = n; Close(); }; keys.Add(b); row.Children.Add(b); }
        var top = new DockPanel(); DockPanel.SetDock(pic, Dock.Left); top.Children.Add(pic); top.Children.Add(words); var all = new StackPanel { Margin = new Thickness(24, 24, 20, 18), Children = { top, row } };
        Content = new Grid { Children = { new Border { Background = B(dark ? 0xA61E1E22u : 0xA6F4F5F8u) }, all } };
        PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) { e.Handled = true; Close(); } }; Loaded += (_, _) => { if (ShowActivated) if (line != null) { line.Focus(); line.SelectAll(); } else keys[enter].Focus(); };
    }

    static Button Pill(Key k, bool main, bool dark)
    {
        uint back = main ? k.Danger ? 0xFFE5392F : 0xFF0A84FF : dark ? 0x2EFFFFFFu : 0x1A000000u, near = main ? k.Danger ? 0xFFF25248 : 0xFF3A9BFF : dark ? 0x45FFFFFFu : 0x2B000000u;
        var b = new Button { Content = k.Text, MinWidth = 104, Height = 32, Margin = new Thickness(10, 0, 0, 0), FontWeight = FontWeights.Medium, FontSize = 13, FocusVisualStyle = null, Foreground = main ? Brushes.White : k.Danger ? B(dark ? 0xFFFF6961 : 0xFFD0271D) : B(dark ? 0xFFF5F5F7 : 0xFF1D1D1F) };
        var box = new FrameworkElementFactory(typeof(Border), "box"); box.SetValue(Border.CornerRadiusProperty, new CornerRadius(16)); box.SetValue(Border.BackgroundProperty, B(back)); box.SetValue(Border.BorderThicknessProperty, new Thickness(2)); box.SetValue(Border.BorderBrushProperty, Brushes.Transparent);
        var text = new FrameworkElementFactory(typeof(ContentPresenter)); text.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center); text.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center); text.SetValue(MarginProperty, new Thickness(16, 0, 16, 1)); box.AppendChild(text);
        var t = new ControlTemplate(typeof(Button)) { VisualTree = box }; void On(DependencyProperty p, DependencyProperty set, object v) => t.Triggers.Add(new Trigger { Property = p, Value = true, Setters = { new Setter(set, v, "box") } });
        On(IsMouseOverProperty, Border.BackgroundProperty, B(near)); On(IsKeyboardFocusedProperty, Border.BorderBrushProperty, B(main ? 0x80FFFFFF : 0xFF0A84FF)); On(System.Windows.Controls.Primitives.ButtonBase.IsPressedProperty, OpacityProperty, 0.75); b.Template = t; return b;
    }
    static SolidColorBrush B(uint c) { var b = new SolidColorBrush(Color.FromArgb((byte)(c >> 24), (byte)(c >> 16), (byte)(c >> 8), (byte)c)); b.Freeze(); return b; }
    IntPtr Hook(IntPtr h, int m, IntPtr w, IntPtr l, ref bool done) { if (m == 0x86 && w == IntPtr.Zero) { done = true; return SN.DefWindowProc(h, m, (IntPtr)1, l); } return IntPtr.Zero; }
    [DllImport("user32.dll")] static extern bool EnableWindow(IntPtr h, bool on);
    internal void Press(int n) => keys[n].RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); internal string[] Says => keys.Select(x => (string)x.Content).ToArray();
}

/// <summary>Stands in for System.Windows.MessageBox in all of the program, so that every message looks like the rest. The first line becomes the bold one.</summary>
static class MessageBox
{
    public static MessageBoxResult Show(string text, string title = "NovaDock", MessageBoxButton keys = MessageBoxButton.OK, MessageBoxImage image = MessageBoxImage.None, MessageBoxResult enter = MessageBoxResult.None) => Show(null, text, title, keys, image, enter);
    public static MessageBoxResult Show(Window owner, string text, string title, MessageBoxButton keys = MessageBoxButton.OK, MessageBoxImage image = MessageBoxImage.None, MessageBoxResult enter = MessageBoxResult.None)
    {
        var d = Application.Current?.Dispatcher; if (d == null || d.HasShutdownStarted) return System.Windows.MessageBox.Show(text, title, keys, image, enter); if (!d.CheckAccess()) return d.Invoke(() => Show(owner, text, title, keys, image, enter));
        var parts = (text ?? "").Split('\n', 2); var all = keys switch { MessageBoxButton.YesNo => new[] { MessageBoxResult.No, MessageBoxResult.Yes }, MessageBoxButton.OKCancel => new[] { MessageBoxResult.Cancel, MessageBoxResult.OK }, _ => new[] { MessageBoxResult.OK } };
        int main = Math.Max(Array.IndexOf(all, enter), enter == MessageBoxResult.None ? all.Length - 1 : 0);
        return all[Question.Wait(owner is { IsVisible: true } ? new WindowInteropHelper(owner).Handle : IntPtr.Zero, parts[0].Trim(), parts.Length > 1 ? parts[1].Trim() : "", null, all.Select(r => new Question.Key(r switch { MessageBoxResult.Yes => "Tak", MessageBoxResult.No => "Nie", MessageBoxResult.Cancel => "Anuluj", _ => "OK" })).ToArray(), main, 0)];
    }
}
