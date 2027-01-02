using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace NovaDock;

/// <summary>
/// The colour somebody gave a folder. It is kept with the folder itself, in a small named stream, so it survives renaming and moving. The read-only mark tells
/// us to look for it (the same way Windows marks folders with an icon of their own; it does not protect anything), so ordinary folders cost nothing.
/// </summary>
static class FolderColor
{
    const string Stream = ":NovaDock.Color";
    public static readonly (string key, string name, Color c)[] All =
    {
        (null, "Zwykły (błękitny)", Color.FromRgb(0x6F, 0xB9, 0xE6)), ("red", "Czerwony", Color.FromRgb(0xFE, 0x34, 0x2C)), ("orange", "Pomarańczowy", Color.FromRgb(0xFF, 0x8B, 0x1D)), ("yellow", "Żółty", Color.FromRgb(0xFF, 0xC6, 0x1D)),
        ("green", "Zielony", Color.FromRgb(0x27, 0xD8, 0x3D)), ("blue", "Niebieski", Color.FromRgb(0x00, 0x6E, 0xFD)), ("purple", "Fioletowy", Color.FromRgb(0xAA, 0x5A, 0xDC)), ("grey", "Grafitowy", Color.FromRgb(0x68, 0x68, 0x68)), ("nord", "Stalowy", Color.FromRgb(0x5A, 0x68, 0x85)),
    };
    public static Color Of(string key) { foreach (var x in All) if (x.key == key) return x.c; return All[0].c; }

    public static string Get(string path)
    {
        try
        {
            if (path == null || path.Length <= 3 || path.StartsWith("::") || (File.GetAttributes(path) & (FileAttributes.ReadOnly | FileAttributes.Directory)) != (FileAttributes.ReadOnly | FileAttributes.Directory) || !File.Exists(path.TrimEnd('\\') + Stream)) return null;
            var k = File.ReadAllText(path.TrimEnd('\\') + Stream).Trim(); return All.Any(x => x.key == k) ? k : null;
        }
        catch { return null; }
    }

    /// <returns>null, or why it did not work</returns>
    public static string Set(string path, string key)
    {
        path = path.TrimEnd('\\');
        try
        {
            var d = new DirectoryInfo(path); var at = d.LastWriteTimeUtc;
            bool had = File.Exists(path + Stream); if (key == null && !had) return null; var was = d.Attributes;
            if ((was & FileAttributes.ReadOnly) != 0) d.Attributes = was & ~FileAttributes.ReadOnly; // the mark also refuses changes of the stream, so the second colour would fail
            try { if (key != null) File.WriteAllText(path + Stream, key); else File.Delete(path + Stream); } catch { d.Attributes = was; throw; }
            if (key != null || File.Exists(Path.Combine(path, "desktop.ini"))) d.Attributes |= FileAttributes.ReadOnly;
            try { d.LastWriteTimeUtc = at; } catch { } // a colour is not a change of the content
            return null;
        }
        catch (UnauthorizedAccessException) { return "Windows nie pozwala zmienić tego folderu."; }
        catch (Exception e) { return "Ten dysk nie potrafi zapamiętać koloru folderu (" + e.Message + ")"; }
    }
}

/// <summary>
/// How a folder is looked at in Nova Files: "96" are icons of that size, "96 list" the list with details. Kept with the folder itself like its colour, so it survives renaming and moving.
/// It needs no read-only mark: it is looked for only when the folder is opened. What cannot carry it (drives, the bin, folders of Windows, other file systems) is remembered in the settings.
/// </summary>
static class FolderView
{
    const string Stream = ":NovaDock.View", Wide = ":NovaDock.Window"; // Wide: how large its window was left, "1180x760"
    static bool Own(string p) => p != null && p.Length > 3 && !p.EndsWith(':') && !p.StartsWith("::");
    public static (double size, bool list)? Get(string path, ShellConfig cfg)
    {
        string s = null; try { if (Own(path) && File.Exists(path.TrimEnd('\\') + Stream)) s = File.ReadAllText(path.TrimEnd('\\') + Stream); } catch { }
        if (s == null) lock (cfg.FilesViews) cfg.FilesViews.TryGetValue(Key(path), out s); if (s == null) return null;
        var w = s.Trim().Split(' '); return double.TryParse(w[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) && v is >= 0 and <= 1000 ? (v, w.Length > 1 && w[1] == "list") : null;
    }
    public static System.Windows.Size? Window(string path, ShellConfig cfg)
    {
        string s = null; try { if (Own(path) && File.Exists(path.TrimEnd('\\') + Wide)) s = File.ReadAllText(path.TrimEnd('\\') + Wide); } catch { } if (s == null) lock (cfg.FilesViews) cfg.FilesViews.TryGetValue(Key(path) + Wide, out s);
        var w = s?.Trim().Split('x'); return w?.Length == 2 && int.TryParse(w[0], out int a) && int.TryParse(w[1], out int b) && a is > 200 and < 20000 && b is > 200 and < 20000 ? new(a, b) : null;
    }
    /// <returns>as Set</returns>
    public static bool SetWindow(string path, double w, double h, ShellConfig cfg)
    {
        var s = $"{w:0}x{h:0}"; if (Own(path)) try { Write(path.TrimEnd('\\'), s, Wide); lock (cfg.FilesViews) return cfg.FilesViews.Remove(Key(path) + Wide); } catch { } lock (cfg.FilesViews) cfg.FilesViews[Key(path) + Wide] = s; return true;
    }
    /// <returns>true when it went into the settings, which then have to be saved</returns>
    public static bool Set(string path, double size, bool list, ShellConfig cfg)
    {
        var s = size.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + (list ? " list" : "");
        if (Own(path)) try { Write(path.TrimEnd('\\'), s); lock (cfg.FilesViews) return cfg.FilesViews.Remove(Key(path)); } catch { }
        lock (cfg.FilesViews) { if (cfg.FilesViews.Count > 300) cfg.FilesViews.Clear(); cfg.FilesViews[Key(path)] = s; } return true;
    }
    static string Key(string p) => (p.Length > 3 ? p.TrimEnd('\\') : p).ToLowerInvariant();
    static void Write(string path, string s, string stream = Stream)
    {
        var d = new DirectoryInfo(path); var at = d.LastWriteTimeUtc; var was = d.Attributes; bool mark = (was & FileAttributes.ReadOnly) != 0; if (mark) d.Attributes = was & ~FileAttributes.ReadOnly; // the mark of a coloured folder refuses changes of its streams
        try { File.WriteAllText(path + stream, s); } finally { if (mark) d.Attributes = was; try { d.LastWriteTimeUtc = at; } catch { } } // not a change of the content
    }
}

/// <summary>A row of coloured dots in a menu, like the tags of the Finder. A menu item, not a separator: separators are switched off and get no mouse at all.</summary>
sealed class SwatchRow : MenuItem
{
    readonly string now; readonly Action<string> pick; readonly Brush ink; int over = -1; const double Step = 25, Left0 = 20, H = 34;
    public SwatchRow(string now, Brush ink, Action<string> pick) { this.now = now; this.pick = pick; this.ink = ink; Style = null; Template = null; StaysOpenOnClick = true; System.Windows.Automation.AutomationProperties.SetName(this, "Kolor folderu"); Focusable = false; Cursor = Cursors.Hand; }
    protected override Size MeasureOverride(Size s) => new(Left0 * 2 + Step * (FolderColor.All.Length - 1), H);
    int At(Point p) { int i = (int)Math.Round((p.X - Left0) / Step); return i >= 0 && i < FolderColor.All.Length && p.X >= 4 ? i : -1; }
    protected override void OnMouseMove(MouseEventArgs e) { int i = At(e.GetPosition(this)); if (i == over) return; over = i; ToolTip = i < 0 ? null : FolderColor.All[i].name; InvalidateVisual(); }
    protected override void OnMouseEnter(MouseEventArgs e) { }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) => e.Handled = true;
    protected override void OnMouseLeave(MouseEventArgs e) { over = -1; InvalidateVisual(); }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { int i = At(e.GetPosition(this)); e.Handled = true; if (i < 0) return; for (DependencyObject o = this; o != null; o = LogicalTreeHelper.GetParent(o) ?? VisualTreeHelper.GetParent(o)) if (o is ContextMenu m) { m.IsOpen = false; break; } pick(FolderColor.All[i].key); }
    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        for (int i = 0; i < FolderColor.All.Length; i++)
        {
            var (k, _, c) = FolderColor.All[i]; var p = new Point(Left0 + i * Step, H / 2); double r = i == over ? 9 : 7.5; if (k == now) dc.DrawEllipse(null, new Pen(ink, 1.6), p, r + 2.6, r + 2.6);
            dc.DrawEllipse(new SolidColorBrush(c), new Pen(new SolidColorBrush(Color.FromArgb(60, 0, 0, 0)), 0.8), p, r, r);
        }
    }
}
