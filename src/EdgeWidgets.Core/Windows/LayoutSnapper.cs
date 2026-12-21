using static EdgeWidgets.Core.Native.NativeMethods;

namespace EdgeWidgets.Core.Windows;

/// <summary>
/// Pure magnetic snapping for Edit layout mode: snaps dragged/resized widget rectangles
/// to the active monitor's working-area edges, a 24 logical-px screen margin, and other
/// widgets on the same monitor (aligned edges and a 12 logical-px gap).
/// </summary>
public static class LayoutSnapper
{
    public const int DefaultThresholdLogicalPx = 12;
    public const int ScreenMarginLogicalPx = 24;
    public const int WidgetGapLogicalPx = 12;
    public const int MinSizePx = 120;

    [Flags]
    public enum ResizeEdges
    {
        None = 0,
        Left = 1,
        Right = 2,
        Top = 4,
        Bottom = 8,
    }

    /// <summary>Maps Win32 WM_SIZING wParam (WMSZ_*) to <see cref="ResizeEdges"/>.</summary>
    public static ResizeEdges FromWmsz(int wmsz) => wmsz switch
    {
        1 => ResizeEdges.Left,
        2 => ResizeEdges.Right,
        3 => ResizeEdges.Top,
        4 => ResizeEdges.Top | ResizeEdges.Left,
        5 => ResizeEdges.Top | ResizeEdges.Right,
        6 => ResizeEdges.Bottom,
        7 => ResizeEdges.Bottom | ResizeEdges.Left,
        8 => ResizeEdges.Bottom | ResizeEdges.Right,
        _ => ResizeEdges.None,
    };

    public static RECT SnapMove(RECT raw, IReadOnlyList<MonitorSnapshot> monitors, IReadOnlyList<RECT> siblings)
    {
        var mon = MonitorLayout.FromRect(raw, monitors);
        var wa = mon.WorkingArea;
        int threshold = Math.Max(4, (int)Math.Round(DefaultThresholdLogicalPx * mon.Scale));
        int margin = (int)Math.Round(ScreenMarginLogicalPx * mon.Scale);
        int gap = (int)Math.Round(WidgetGapLogicalPx * mon.Scale);
        var onMon = SiblingsOnMonitor(siblings, mon.Bounds);

        int? dx = BestMoveDelta(
            raw.Left, LeftCandidates(wa, margin, gap, onMon),
            raw.Right, RightCandidates(wa, margin, gap, onMon),
            threshold);
        int? dy = BestMoveDelta(
            raw.Top, TopCandidates(wa, margin, gap, onMon),
            raw.Bottom, BottomCandidates(wa, margin, gap, onMon),
            threshold);

        int sx = dx ?? 0;
        int sy = dy ?? 0;
        return new RECT { Left = raw.Left + sx, Top = raw.Top + sy, Right = raw.Right + sx, Bottom = raw.Bottom + sy };
    }

    public static RECT SnapResize(RECT raw, ResizeEdges edges, IReadOnlyList<MonitorSnapshot> monitors, IReadOnlyList<RECT> siblings)
    {
        var mon = MonitorLayout.FromRect(raw, monitors);
        var wa = mon.WorkingArea;
        int threshold = Math.Max(4, (int)Math.Round(DefaultThresholdLogicalPx * mon.Scale));
        int margin = (int)Math.Round(ScreenMarginLogicalPx * mon.Scale);
        int gap = (int)Math.Round(WidgetGapLogicalPx * mon.Scale);
        var onMon = SiblingsOnMonitor(siblings, mon.Bounds);

        int l = raw.Left, t = raw.Top, r = raw.Right, b = raw.Bottom;

        if (edges.HasFlag(ResizeEdges.Left))
        {
            if (NearestSnap(l, LeftCandidates(wa, margin, gap, onMon), threshold) is int snapped)
                l = Math.Min(snapped, r - MinSizePx);
        }
        if (edges.HasFlag(ResizeEdges.Right))
        {
            if (NearestSnap(r, RightCandidates(wa, margin, gap, onMon), threshold) is int snapped)
                r = Math.Max(snapped, l + MinSizePx);
        }
        if (edges.HasFlag(ResizeEdges.Top))
        {
            if (NearestSnap(t, TopCandidates(wa, margin, gap, onMon), threshold) is int snapped)
                t = Math.Min(snapped, b - MinSizePx);
        }
        if (edges.HasFlag(ResizeEdges.Bottom))
        {
            if (NearestSnap(b, BottomCandidates(wa, margin, gap, onMon), threshold) is int snapped)
                b = Math.Max(snapped, t + MinSizePx);
        }

        return new RECT { Left = l, Top = t, Right = r, Bottom = b };
    }

    private static List<RECT> SiblingsOnMonitor(IReadOnlyList<RECT> siblings, RECT bounds)
    {
        var list = new List<RECT>(siblings.Count);
        foreach (var s in siblings)
        {
            if (s.Right > bounds.Left && s.Left < bounds.Right && s.Bottom > bounds.Top && s.Top < bounds.Bottom)
                list.Add(s);
        }
        return list;
    }

    private static List<int> LeftCandidates(RECT wa, int margin, int gap, List<RECT> siblings)
    {
        var c = new List<int>(2 + siblings.Count * 3) { wa.Left, wa.Left + margin };
        foreach (var s in siblings)
        {
            c.Add(s.Left);
            c.Add(s.Right);
            c.Add(s.Right + gap);
        }
        return c;
    }

    private static List<int> RightCandidates(RECT wa, int margin, int gap, List<RECT> siblings)
    {
        var c = new List<int>(2 + siblings.Count * 3) { wa.Right, wa.Right - margin };
        foreach (var s in siblings)
        {
            c.Add(s.Right);
            c.Add(s.Left);
            c.Add(s.Left - gap);
        }
        return c;
    }

    private static List<int> TopCandidates(RECT wa, int margin, int gap, List<RECT> siblings)
    {
        var c = new List<int>(2 + siblings.Count * 3) { wa.Top, wa.Top + margin };
        foreach (var s in siblings)
        {
            c.Add(s.Top);
            c.Add(s.Bottom);
            c.Add(s.Bottom + gap);
        }
        return c;
    }

    private static List<int> BottomCandidates(RECT wa, int margin, int gap, List<RECT> siblings)
    {
        var c = new List<int>(2 + siblings.Count * 3) { wa.Bottom, wa.Bottom - margin };
        foreach (var s in siblings)
        {
            c.Add(s.Bottom);
            c.Add(s.Top);
            c.Add(s.Top - gap);
        }
        return c;
    }

    private static int? BestMoveDelta(int startEdge, List<int> startCandidates, int endEdge, List<int> endCandidates, int threshold)
    {
        int? best = null;
        int bestDist = threshold + 1;
        foreach (int c in startCandidates)
        {
            int d = Math.Abs(c - startEdge);
            if (d < bestDist) { bestDist = d; best = c - startEdge; }
        }
        foreach (int c in endCandidates)
        {
            int d = Math.Abs(c - endEdge);
            if (d < bestDist) { bestDist = d; best = c - endEdge; }
        }
        return best;
    }

    private static int? NearestSnap(int edge, List<int> candidates, int threshold)
    {
        int? best = null;
        int bestDist = threshold + 1;
        foreach (int c in candidates)
        {
            int d = Math.Abs(c - edge);
            if (d < bestDist) { bestDist = d; best = c; }
        }
        return best;
    }
}
