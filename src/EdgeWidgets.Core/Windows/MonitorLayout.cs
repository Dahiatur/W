using System.Runtime.InteropServices;
using EdgeWidgets.Core.Config;
using static EdgeWidgets.Core.Native.NativeMethods;

namespace EdgeWidgets.Core.Windows;

/// <summary>Immutable snapshot of one active display monitor in physical pixel coordinates.</summary>
public sealed record MonitorSnapshot(
    string DeviceName,
    RECT Bounds,
    RECT WorkingArea,
    int Dpi,
    bool IsPrimary)
{
    public double Scale => Dpi > 0 ? Dpi / 96.0 : 1.0;

    public string DisplayLabel(int index)
    {
        int pct = (int)Math.Round(Scale * 100);
        string primary = IsPrimary ? ", Primary" : "";
        return $"Display {index + 1} ({Bounds.Width}x{Bounds.Height}, {pct}%{primary})";
    }

    public override string ToString() => DisplayLabel(0);
}

/// <summary>Resolved physical-pixel placement for a widget given the currently connected monitors.</summary>
public sealed record ResolvedPlacement(RECT Rect, string Monitor, int Dpi, bool IsRescued);

/// <summary>
/// Queries active monitors and resolves widget placements across multi-monitor, mixed-DPI,
/// DPI-change, and disconnected-monitor scenarios without mutating the saved config.
/// </summary>
public static class MonitorLayout
{
    public const int MaxOverhangLogicalPx = 32;

    /// <summary>Enumerates all active display monitors, ordered primary first then left-to-right, top-to-bottom.</summary>
    public static IReadOnlyList<MonitorSnapshot> QueryAll()
    {
        var list = new List<MonitorSnapshot>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMon, IntPtr _, ref RECT _, IntPtr _) =>
        {
            var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
            if (!GetMonitorInfo(hMon, ref mi)) return true;

            int dpi = 96;
            if (GetDpiForMonitor(hMon, MDT_EFFECTIVE_DPI, out uint dx, out _) == 0 && dx > 0)
                dpi = (int)dx;

            bool primary = (mi.dwFlags & MONITORINFOF_PRIMARY) != 0;
            string name = string.IsNullOrWhiteSpace(mi.szDevice) ? $"MONITOR{list.Count + 1}" : mi.szDevice;
            list.Add(new MonitorSnapshot(name, mi.rcMonitor, mi.rcWork, dpi, primary));
            return true;
        }, IntPtr.Zero);

        if (list.Count == 0)
        {
            var fallback = new RECT { Left = 0, Top = 0, Right = 1920, Bottom = 1080 };
            list.Add(new MonitorSnapshot(@"\\.\DISPLAY1", fallback, fallback, 96, IsPrimary: true));
        }

        return list
            .OrderByDescending(m => m.IsPrimary)
            .ThenBy(m => m.Bounds.Left)
            .ThenBy(m => m.Bounds.Top)
            .ToList();
    }

    public static MonitorSnapshot Primary(IReadOnlyList<MonitorSnapshot> monitors) =>
        monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0];

    /// <summary>Finds the monitor containing <paramref name="pt"/>, or the nearest monitor if outside all bounds.</summary>
    public static MonitorSnapshot FromPoint(POINT pt, IReadOnlyList<MonitorSnapshot> monitors)
    {
        foreach (var m in monitors)
        {
            if (pt.X >= m.Bounds.Left && pt.X < m.Bounds.Right && pt.Y >= m.Bounds.Top && pt.Y < m.Bounds.Bottom)
                return m;
        }
        return monitors.OrderBy(m => DistanceSquaredToBounds(pt, m.Bounds)).FirstOrDefault() ?? Primary(monitors);
    }

    /// <summary>Finds the monitor with the largest intersection with <paramref name="r"/>, or nearest to its center.</summary>
    public static MonitorSnapshot FromRect(RECT r, IReadOnlyList<MonitorSnapshot> monitors)
    {
        MonitorSnapshot? best = null;
        long bestArea = 0;
        foreach (var m in monitors)
        {
            long area = IntersectionArea(r, m.Bounds);
            if (area > bestArea)
            {
                bestArea = area;
                best = m;
            }
        }
        if (best is not null) return best;
        var center = new POINT(r.Left + r.Width / 2, r.Top + r.Height / 2);
        return FromPoint(center, monitors);
    }

    /// <summary>True if a meaningful portion of <paramref name="r"/> is inside at least one monitor's working area.</summary>
    public static bool IsVisibleOnAny(RECT r, IReadOnlyList<MonitorSnapshot> monitors)
    {
        int minW = Math.Min(80, Math.Max(1, r.Width));
        int minH = Math.Min(80, Math.Max(1, r.Height));
        foreach (var m in monitors)
        {
            var inter = Intersect(r, m.WorkingArea);
            if (inter.Width >= minW && inter.Height >= minH) return true;
        }
        return false;
    }

    /// <summary>
    /// Computes the effective on-screen rectangle for <paramref name="def"/> given <paramref name="monitors"/>.
    /// Scales size when the monitor's DPI changed, keeps top-left in place unless clamping is needed,
    /// and rescues off-screen/disconnected-monitor widgets onto the primary working area.
    /// </summary>
    public static ResolvedPlacement Resolve(WidgetDefinition def, IReadOnlyList<MonitorSnapshot> monitors)
    {
        var defRect = new RECT
        {
            Left = def.X,
            Top = def.Y,
            Right = def.X + Math.Max(120, def.Width),
            Bottom = def.Y + Math.Max(120, def.Height),
        };

        MonitorSnapshot? target = null;
        bool rescued = false;

        if (!string.IsNullOrWhiteSpace(def.Monitor))
        {
            target = monitors.FirstOrDefault(m => m.DeviceName.Equals(def.Monitor, StringComparison.OrdinalIgnoreCase));
            if (target is null)
            {
                if (IsVisibleOnAny(defRect, monitors))
                    target = FromRect(defRect, monitors);
                else
                {
                    rescued = true;
                    target = Primary(monitors);
                }
            }
        }
        else
        {
            if (IsVisibleOnAny(defRect, monitors))
                target = FromRect(defRect, monitors);
            else
            {
                rescued = true;
                target = Primary(monitors);
            }
        }

        int baseDpi = def.MonitorDpi > 0 ? def.MonitorDpi : target.Dpi;
        double ratio = baseDpi > 0 && baseDpi != target.Dpi ? (double)target.Dpi / baseDpi : 1.0;

        var wa = target.WorkingArea;
        int maxW = Math.Max(120, wa.Width);
        int maxH = Math.Max(120, wa.Height);
        int w = Math.Clamp((int)Math.Round(def.Width * ratio), 120, maxW);
        int h = Math.Clamp((int)Math.Round(def.Height * ratio), 120, maxH);

        int x, y;
        if (!rescued)
        {
            int maxOverhang = Math.Min((int)Math.Round(MaxOverhangLogicalPx * target.Scale), Math.Min(w, h) / 4);
            bool sameDpi = Math.Abs(ratio - 1.0) < 0.001;
            x = sameDpi && def.X >= wa.Left - maxOverhang && def.X + w <= wa.Right + maxOverhang
                ? def.X
                : Math.Clamp(def.X, wa.Left, Math.Max(wa.Left, wa.Right - w));
            y = sameDpi && def.Y >= wa.Top - maxOverhang && def.Y + h <= wa.Bottom + maxOverhang
                ? def.Y
                : Math.Clamp(def.Y, wa.Top, Math.Max(wa.Top, wa.Bottom - h));
        }
        else
        {
            int margin = (int)Math.Round(24 * target.Scale);
            int minX = wa.Left + margin;
            int maxX = wa.Right - w - margin;
            int minY = wa.Top + margin;
            int maxY = wa.Bottom - h - margin;
            x = minX <= maxX
                ? Math.Clamp(def.X, minX, maxX)
                : Math.Clamp(def.X, wa.Left, Math.Max(wa.Left, wa.Right - w));
            y = minY <= maxY
                ? Math.Clamp(def.Y, minY, maxY)
                : Math.Clamp(def.Y, wa.Top, Math.Max(wa.Top, wa.Bottom - h));
        }

        var rect = new RECT { Left = x, Top = y, Right = x + w, Bottom = y + h };
        return new ResolvedPlacement(rect, target.DeviceName, target.Dpi, rescued);
    }

    /// <summary>
    /// Stamps <see cref="WidgetDefinition.Monitor"/> and <see cref="WidgetDefinition.MonitorDpi"/> in memory
    /// for legacy configs that lack them, if the widget is currently visible on a connected monitor.
    /// </summary>
    public static void StampBaselineIfMissing(WidgetDefinition def, IReadOnlyList<MonitorSnapshot> monitors)
    {
        if (!string.IsNullOrWhiteSpace(def.Monitor) && def.MonitorDpi > 0) return;

        var r = new RECT
        {
            Left = def.X,
            Top = def.Y,
            Right = def.X + Math.Max(120, def.Width),
            Bottom = def.Y + Math.Max(120, def.Height),
        };
        if (!IsVisibleOnAny(r, monitors)) return;

        var mon = !string.IsNullOrWhiteSpace(def.Monitor)
            ? monitors.FirstOrDefault(m => m.DeviceName.Equals(def.Monitor, StringComparison.OrdinalIgnoreCase)) ?? FromRect(r, monitors)
            : FromRect(r, monitors);

        if (string.IsNullOrWhiteSpace(def.Monitor)) def.Monitor = mon.DeviceName;
        if (def.MonitorDpi <= 0) def.MonitorDpi = mon.Dpi;
    }

    private static RECT Intersect(RECT a, RECT b)
    {
        int l = Math.Max(a.Left, b.Left);
        int t = Math.Max(a.Top, b.Top);
        int r = Math.Min(a.Right, b.Right);
        int bt = Math.Min(a.Bottom, b.Bottom);
        return r > l && bt > t ? new RECT { Left = l, Top = t, Right = r, Bottom = bt } : default;
    }

    private static long IntersectionArea(RECT a, RECT b)
    {
        var i = Intersect(a, b);
        return (long)i.Width * i.Height;
    }

    private static long DistanceSquaredToBounds(POINT p, RECT b)
    {
        long dx = p.X < b.Left ? b.Left - p.X : p.X > b.Right ? p.X - b.Right : 0;
        long dy = p.Y < b.Top ? b.Top - p.Y : p.Y > b.Bottom ? p.Y - b.Bottom : 0;
        return dx * dx + dy * dy;
    }
}
