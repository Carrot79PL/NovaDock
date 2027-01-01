using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace NovaDock;

/// <summary>Grid of equal tiles that creates only the visible ones, with eased scrolling. Columns = 0 means "as many as fit"; 1 makes a list.</summary>
public class TilePanel : VirtualizingPanel, IScrollInfo
{
    public static readonly DependencyProperty TileWProperty = DependencyProperty.Register("TileW", typeof(double), typeof(TilePanel), new FrameworkPropertyMetadata(120.0, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty TileHProperty = DependencyProperty.Register("TileH", typeof(double), typeof(TilePanel), new FrameworkPropertyMetadata(130.0, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty OneColumnProperty = DependencyProperty.Register("OneColumn", typeof(bool), typeof(TilePanel), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public double TileW { get => (double)GetValue(TileWProperty); set => SetValue(TileWProperty, value); }
    public double TileH { get => (double)GetValue(TileHProperty); set => SetValue(TileHProperty, value); }
    public bool OneColumn { get => (bool)GetValue(OneColumnProperty); set => SetValue(OneColumnProperty, value); }

    Size view; double extent, offset, goal; bool gliding; long last;
    int Count => ItemsControl.GetItemsOwner(this)?.Items.Count ?? 0;
    int Cols => OneColumn ? 1 : Math.Max(1, (int)(view.Width / TileW));
    double ColW => view.Width / Cols;
    public int PerRow => Cols; public int PerPage => Math.Max(1, (int)(view.Height / TileH)) * Cols;
    public Rect TileRect(int i) => new(i % Cols * ColW, i / Cols * TileH - offset, ColW, TileH);

    protected override Size MeasureOverride(Size a)
    {
        view = new Size(double.IsInfinity(a.Width) ? 800 : a.Width, double.IsInfinity(a.Height) ? 600 : a.Height);
        int n = Count; extent = Math.Ceiling(n / (double)Cols) * TileH; if (hold >= 0) { goal = offset = hold / Cols * TileH + TileH / 2 - holdAt; hold = -1; } offset = Math.Clamp(offset, 0, Math.Max(0, extent - view.Height)); if (!gliding) goal = offset;
        int first = Math.Max(0, (int)(offset / TileH) - 1) * Cols, lastI = Math.Min(n - 1, ((int)((offset + view.Height) / TileH) + 2) * Cols - 1);
        var kids = InternalChildren; var gen = ItemContainerGenerator;   // InternalChildren must be touched before the generator
        for (int i = kids.Count - 1; i >= 0; i--)
        {
            var gp = new GeneratorPosition(i, 0); int idx = gen.IndexFromGeneratorPosition(gp);
            if (idx < first || idx > lastI) { gen.Remove(gp, 1); RemoveInternalChildRange(i, 1); }
        }
        if (n > 0 && lastI >= first)
        {
            var start = gen.GeneratorPositionFromIndex(first); int at = start.Offset == 0 ? start.Index : start.Index + 1;
            using (gen.StartAt(start, GeneratorDirection.Forward, true))
                for (int i = first; i <= lastI; i++, at++)
                {
                    var c = (UIElement)gen.GenerateNext(out bool fresh);
                    if (fresh) { if (at >= kids.Count) AddInternalChild(c); else InsertInternalChild(at, c); gen.PrepareItemContainer(c); }
                    c.Measure(new Size(ColW, TileH));
                }
        }
        ScrollOwner?.InvalidateScrollInfo();
        return view;
    }

    protected override Size ArrangeOverride(Size s)
    {
        for (int i = 0; i < InternalChildren.Count; i++) { int idx = ((ItemContainerGenerator)ItemContainerGenerator).IndexFromContainer(InternalChildren[i]); if (idx >= 0) InternalChildren[i].Arrange(TileRect(idx)); }
        return s;
    }
    protected override void OnItemsChanged(object sender, ItemsChangedEventArgs e)
    {
        if (e.Action is System.Collections.Specialized.NotifyCollectionChangedAction.Remove or System.Collections.Specialized.NotifyCollectionChangedAction.Replace or System.Collections.Specialized.NotifyCollectionChangedAction.Move)
            RemoveInternalChildRange(e.Position.Index, e.ItemUICount);
        InvalidateMeasure();
    }
    protected override void BringIndexIntoView(int i) { double t = i / Cols * TileH; Glide(t < offset ? t : t + TileH > offset + view.Height ? t + TileH - view.Height : goal); }

    void Glide(double to) { goal = Math.Clamp(to, 0, Math.Max(0, extent - view.Height)); if (gliding || Math.Abs(goal - offset) < 0.5) return; gliding = true; last = Environment.TickCount64; CompositionTarget.Rendering += Step; }
    void Step(object s, EventArgs e)
    {
        long n = Environment.TickCount64; double dt = Math.Min(50, n - last); last = n;
        offset += (goal - offset) * (1 - Math.Exp(-dt / 62)); if (Math.Abs(goal - offset) < 0.5) { offset = goal; gliding = false; CompositionTarget.Rendering -= Step; }
        InvalidateMeasure();
    }
    int hold = -1; double holdAt;
    /// <summary>The next change of size keeps this tile (or the one in the middle) where it is.</summary>
    public void Hold(int i) { int n = Count; if (n == 0) return; double y = i >= 0 && i < n ? i / Cols * TileH - offset + TileH / 2 : -1; if (y < 0 || y > view.Height) { y = view.Height / 2; i = Math.Clamp((int)((offset + y) / TileH) * Cols, 0, n - 1); y = i / Cols * TileH - offset + TileH / 2; } hold = i; holdAt = y; }
    public void Top() { goal = offset = 0; InvalidateMeasure(); }

    public bool CanHorizontallyScroll { get; set; } public bool CanVerticallyScroll { get; set; }
    public double ExtentWidth => view.Width; public double ExtentHeight => extent; public double ViewportWidth => view.Width; public double ViewportHeight => view.Height;
    public double HorizontalOffset => 0; public double VerticalOffset => offset; public ScrollViewer ScrollOwner { get; set; }
    public void LineUp() => Glide(goal - TileH / 2); public void LineDown() => Glide(goal + TileH / 2); public void LineLeft() { } public void LineRight() { }
    public void PageUp() => Glide(goal - view.Height * 0.9); public void PageDown() => Glide(goal + view.Height * 0.9); public void PageLeft() { } public void PageRight() { }
    public void MouseWheelUp() => Glide(goal - Math.Max(TileH * 0.8, 110)); public void MouseWheelDown() => Glide(goal + Math.Max(TileH * 0.8, 110)); public void MouseWheelLeft() { } public void MouseWheelRight() { }
    public void SetHorizontalOffset(double o) { } public void SetVerticalOffset(double o) { offset = goal = Math.Clamp(o, 0, Math.Max(0, extent - view.Height)); InvalidateMeasure(); }
    public Rect MakeVisible(Visual v, Rect r)
    {
        var c = v; while (c != null && !InternalChildren.Contains(c as UIElement)) c = VisualTreeHelper.GetParent(c) as Visual;
        if (c != null) { int i = ((ItemContainerGenerator)ItemContainerGenerator).IndexFromContainer(c); if (i >= 0) BringIndexIntoView(i); }
        return r;
    }
}
