using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace NovaDock;

public partial class DockWindow
{
    GlassBackdrop backdrop; GlassLens lens; bool lensOver;
    /// <summary>Real glass is under the bar: the view leaves the bar empty.</summary>
    public bool LensOn => lens is { Working: true };
    string LensMark => System.IO.Path.Combine(store.Dir, store.BaseName + ".glass");

    /// <summary>Starts or ends the real glass. A start that took the whole program down twice is not tried again, until the user switches "Pokazuj dok na zrzutach" on and off.</summary>
    void UpdateLens(IntPtr me, bool want)
    {
        if (Cfg.ShowInCaptures) { lensOver = false; try { System.IO.File.Delete(LensMark); } catch { } }
        want = want && !Cfg.ShowInCaptures && !lensOver && Layered && !args.Contains("--snapshot") && !args.Contains("--no-lens");
        if (want && lens == null)
        {
            int tries = 0; try { if (System.IO.File.Exists(LensMark)) int.TryParse(System.IO.File.ReadAllText(LensMark), out tries); } catch { }
            if (tries >= 2) { lensOver = true; Log("glass: two bad starts, plain blur stays"); return; }
            if (!GlassLens.Hide_(me, true)) { lensOver = true; Log("glass: the dock cannot be kept out of the picture"); return; }
            if (backdrop != null) GlassLens.Hide_(backdrop.Handle, true);
            try { System.IO.File.WriteAllText(LensMark, (tries + 1).ToString()); } catch { }
            GlassLens l = null;
            try { l = new GlassLens(Log); } catch (Exception e) { Log("glass: " + e.Message); }
            if (l == null || l.GaveUp) { l?.Dispose(); lensOver = true; EndLens(me); return; }
            lens = l; l.Changed += () => Dispatcher.BeginInvoke(() =>
            {
                if (lens != l) return; try { System.IO.File.Delete(LensMark); } catch { } // it works, or failed in good order
                if (l.GaveUp) { lensOver = true; EndLens(me); }
                else l.Restack(me);
                view.InvalidateVisual();
            });
        }
        else if (!want && lens != null) EndLens(me);
        if (lens == null) return;
        lens.Look(DockView.C(Cfg.BackgroundColor, System.Windows.Media.Colors.White), Cfg.BorderThickness > 0 ? DockView.C(Cfg.BorderColor, System.Windows.Media.Colors.White).A / 255.0 : 0); LensStrip();
    }

    /// <summary>First the picture of the screen ends, then the dock may be seen in it again.</summary>
    void EndLens(IntPtr me)
    {
        if (lens != null) try { System.IO.File.Delete(LensMark); } catch { }
        lens?.Dispose(); lens = null; GlassLens.Hide_(me, false); if (backdrop != null) GlassLens.Hide_(backdrop.Handle, false);
    }

    /// <summary>The bar never leaves the resting place of the window, except over the edge of the screen.</summary>
    void LensStrip()
    {
        if (lens == null || !baseSet) return; double s = GetDpiForSystem() / 96.0; lens.Strip(new Rect(baseX, baseY, Math.Max(1, Width * s), Math.Max(1, Height * s)));
    }

    void UpdateGlass()
    {
        var me = new WindowInteropHelper(this).Handle;
        if (me == IntPtr.Zero) return;
        bool want = Cfg.BackgroundStyle == "Glass" && Cfg.GlassBlur;
        if (want && backdrop == null)
        {
            backdrop = new GlassBackdrop();
            backdrop.Below = me;
            backdrop.Show();
            SetWindowLongPtr(me, -8, IntPtr.Zero);
        }
        else if (!want && backdrop != null)
        {
            backdrop.Dispose(); backdrop = null;
        }
        if (backdrop != null)
        {
            var c = DockView.C(Cfg.BackgroundColor, System.Windows.Media.Colors.White);
            backdrop.SetDark((c.R * 0.3 + c.G * 0.59 + c.B * 0.11) < 128);
            backdrop.SetKind(false); // frosted acrylic ignores the rounded shape on Windows 11, clear blur does not
        }
        UpdateLens(me, want);
        view.InvalidateVisual();
    }

    /// <summary>Called by the view after every frame with the bar's screen rectangle.</summary>
    public void OnBarChanged(Rect px, double radiusPx, bool visible)
    {
        if (backdrop == null) return;
        if (!visible || !IsVisible) { lens?.Rest(); if (backdrop.IsVisible) backdrop.Hide(); return; }
        if (lens != null) { lens.Place(px, radiusPx, GetDpiForSystem() / 96.0, new WindowInteropHelper(this).Handle); if (lens.Working) { if (backdrop.IsVisible) backdrop.Hide(); return; } }
        if (!backdrop.IsVisible) { backdrop.Show(); backdrop.Reset(); }
        backdrop.Place(px, radiusPx);
    }

    void CloseGlass() { if (lens != null) EndLens(new WindowInteropHelper(this).Handle); backdrop?.Dispose(); backdrop = null; }

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr(IntPtr h, int i, IntPtr v);
}
