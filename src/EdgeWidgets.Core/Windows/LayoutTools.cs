using System.Drawing;
using static EdgeWidgets.Core.Native.NativeMethods;

namespace EdgeWidgets.Core.Windows;

/// <summary>Undo and redo for Edit layout: each step is where every widget was.</summary>
public sealed class LayoutHistory
{
    private readonly Stack<IReadOnlyDictionary<string, Rectangle>> _undo = new();
    private readonly Stack<IReadOnlyDictionary<string, Rectangle>> _redo = new();

    /// <summary>Where every widget was when Edit layout started (Cancel goes back here).</summary>
    public IReadOnlyDictionary<string, Rectangle> Start { get; }

    public LayoutHistory(IReadOnlyDictionary<string, Rectangle> start) => Start = Copy(start);

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    /// <summary>Call before a change, with the layout as it is now.</summary>
    public void Push(IReadOnlyDictionary<string, Rectangle> before)
    {
        if (_undo.Count > 0 && Same(_undo.Peek(), before)) return;
        _undo.Push(Copy(before));
        _redo.Clear();
    }

    public IReadOnlyDictionary<string, Rectangle>? Undo(IReadOnlyDictionary<string, Rectangle> now)
    {
        if (_undo.Count == 0) return null;
        _redo.Push(Copy(now));
        return _undo.Pop();
    }

    public IReadOnlyDictionary<string, Rectangle>? Redo(IReadOnlyDictionary<string, Rectangle> now)
    {
        if (_redo.Count == 0) return null;
        _undo.Push(Copy(now));
        return _redo.Pop();
    }

    private static Dictionary<string, Rectangle> Copy(IReadOnlyDictionary<string, Rectangle> d) => d.ToDictionary(kv => kv.Key, kv => kv.Value);

    private static bool Same(IReadOnlyDictionary<string, Rectangle> a, IReadOnlyDictionary<string, Rectangle> b) =>
        a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out var r) && r == kv.Value);
}

/// <summary>Tidy up and alignment guides for Edit layout.</summary>
public static class LayoutTools
{
    /// <summary>
    /// Arranges widgets in neat columns from the right edge of the work area, keeping their
    /// sizes: right-most widgets first, top to bottom, with an even gap. A widget that doesn't
    /// fit below the others starts a new column to the left.
    /// </summary>
    public static Dictionary<string, Rectangle> Tidy(IReadOnlyDictionary<string, Rectangle> widgets, Rectangle workArea, double scale)
    {
        int gap = (int)Math.Round(LayoutSnapper.WidgetGapLogicalPx * scale);
        int margin = (int)Math.Round(LayoutSnapper.ScreenMarginLogicalPx * scale);
        var order = widgets
            .OrderByDescending(kv => kv.Value.Left + kv.Value.Width / 2)
            .ThenBy(kv => kv.Value.Top)
            .ToList();

        var result = new Dictionary<string, Rectangle>();
        int right = workArea.Right - margin, top = workArea.Top + margin, colWidth = 0;
        int bottom = workArea.Bottom - margin;
        foreach (var (id, r) in order)
        {
            if (top > workArea.Top + margin && top + r.Height > bottom)
            {
                right -= colWidth + gap; // new column
                top = workArea.Top + margin;
                colWidth = 0;
            }
            int x = Math.Max(workArea.Left, right - r.Width);
            result[id] = new Rectangle(x, top, r.Width, r.Height);
            top += r.Height + gap;
            colWidth = Math.Max(colWidth, r.Width);
        }
        return result;
    }

    /// <summary>
    /// Lines to draw while a widget is moved: x positions of vertical lines and y positions of
    /// horizontal lines where its edges or centre line up with another widget or the screen edge.
    /// </summary>
    public static (List<int> Xs, List<int> Ys) Guides(RECT moving, IReadOnlyList<RECT> others, RECT workArea)
    {
        var xs = new SortedSet<int>();
        var ys = new SortedSet<int>();
        int cx = (moving.Left + moving.Right) / 2, cy = (moving.Top + moving.Bottom) / 2;
        void X(int v) { if (v == moving.Left || v == moving.Right || Math.Abs(v - cx) <= 1) xs.Add(v); }
        void Y(int v) { if (v == moving.Top || v == moving.Bottom || Math.Abs(v - cy) <= 1) ys.Add(v); }
        foreach (var o in others)
        {
            X(o.Left); X(o.Right); X((o.Left + o.Right) / 2);
            Y(o.Top); Y(o.Bottom); Y((o.Top + o.Bottom) / 2);
        }
        X(workArea.Left); X(workArea.Right);
        Y(workArea.Top); Y(workArea.Bottom);
        return (xs.ToList(), ys.ToList());
    }
}
