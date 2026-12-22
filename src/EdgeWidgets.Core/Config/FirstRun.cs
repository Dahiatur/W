using System.Drawing;

namespace EdgeWidgets.Core.Config;

/// <summary>Places the widgets picked in the first-run guide on the screen, so nothing needs arranging by hand.</summary>
public static class FirstRun
{
    /// <summary>Widgets are made at most this much smaller to fit the screen; below it pages get too cramped.</summary>
    public const double MinShrink = 0.7;

    /// <summary>
    /// Lays the picked presets out in a row from the right edge of the work area (the side
    /// desktop icons don't use), starting a new row below when a row is full. Sizes are scaled
    /// by the monitor's DPI. If they don't all fit, all of them are made smaller, down to
    /// <see cref="MinShrink"/>. Any that still don't fit are added hidden (not enabled), so
    /// shown widgets never cover each other.
    /// </summary>
    public static List<WidgetDefinition> Place(IEnumerable<WidgetPreset> picks, Rectangle workArea, double scale,
        string monitorDevice, int monitorDpi, string profile)
    {
        var presets = picks.ToList();
        List<WidgetDefinition> result = new();
        for (int percent = 100; percent >= (int)Math.Round(MinShrink * 100); percent -= 5)
        {
            result = Pack(presets, workArea, scale, percent / 100.0);
            if (result.All(w => w.Enabled)) break;
        }
        foreach (var w in result)
        {
            w.EdgeProfile = profile;
            w.Monitor = monitorDevice;
            w.MonitorDpi = monitorDpi;
        }
        return result;
    }

    private static List<WidgetDefinition> Pack(IReadOnlyList<WidgetPreset> picks, Rectangle workArea, double scale, double shrink)
    {
        int gap = (int)Math.Round(16 * scale);
        int right = workArea.Right - gap, top = workArea.Top + gap, rowHeight = 0;
        var result = new List<WidgetDefinition>();
        foreach (var p in picks)
        {
            var w = p.ToDefinition(0, 0, scale * shrink);
            w.Width = Math.Min(w.Width, workArea.Width - 2 * gap);
            w.Height = Math.Min(w.Height, workArea.Height - 2 * gap);

            int x = right - w.Width, y = top;
            bool newRow = x < workArea.Left + gap;
            if (newRow)
            {
                // Row is full: next row, back at the right edge.
                x = workArea.Right - gap - w.Width;
                y = top + rowHeight + gap;
            }
            result.Add(w);
            if (y + w.Height > workArea.Bottom - gap)
            {
                // No room. Kept on screen, so it's in a sensible place if it's shown later.
                w.Enabled = false;
                w.X = x;
                w.Y = workArea.Bottom - gap - w.Height;
                continue;
            }
            w.X = x;
            w.Y = y;
            rowHeight = newRow ? w.Height : Math.Max(rowHeight, w.Height);
            top = y;
            right = x - gap;
        }
        return result;
    }
}
