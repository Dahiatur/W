using System.Drawing;

namespace EdgeWidgets.Core.Config;

/// <summary>Places the widgets picked in the first-run guide on the screen, so nothing needs arranging by hand.</summary>
public static class FirstRun
{
    /// <summary>
    /// Lays the picked presets out in a row from the right edge of the work area (the side
    /// desktop icons don't use), starting a new row below when a row is full. Sizes are scaled
    /// by the monitor's DPI; a widget too big for the screen is shrunk to fit.
    /// </summary>
    public static List<WidgetDefinition> Place(IEnumerable<WidgetPreset> picks, Rectangle workArea, double scale,
        string monitorDevice, int monitorDpi, string profile)
    {
        int gap = (int)Math.Round(16 * scale);
        int right = workArea.Right - gap, top = workArea.Top + gap, rowHeight = 0;
        var result = new List<WidgetDefinition>();
        foreach (var p in picks)
        {
            var w = p.ToDefinition(0, 0, scale);
            w.Css = p.Css;
            w.EdgeProfile = profile;
            w.Monitor = monitorDevice;
            w.MonitorDpi = monitorDpi;
            w.Width = Math.Min(w.Width, workArea.Width - 2 * gap);
            w.Height = Math.Min(w.Height, workArea.Height - 2 * gap);

            if (right - w.Width < workArea.Left + gap && result.Count > 0)
            {
                // Row is full: next row, back at the right edge.
                right = workArea.Right - gap;
                top += rowHeight + gap;
                rowHeight = 0;
            }
            if (top + w.Height > workArea.Bottom - gap) top = Math.Max(workArea.Top + gap, workArea.Bottom - gap - w.Height);
            w.X = right - w.Width;
            w.Y = top;
            right = w.X - gap;
            rowHeight = Math.Max(rowHeight, w.Height);
            result.Add(w);
        }
        return result;
    }
}
