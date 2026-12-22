using System.Globalization;

namespace EdgeWidgets.Core.Config;

/// <summary>
/// A time window such as "09:00" to "17:00" on some days. A window that ends before it starts
/// runs past midnight ("22:00" to "07:00"); its days are the days it starts on.
/// </summary>
public static class TimeWindow
{
    public static readonly string[] DayNames = { "Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat" };

    /// <summary>Reads "9:00", "09:00" or "21:30". Null when empty or not a time.</summary>
    public static TimeSpan? ParseTime(string? text)
    {
        string s = (text ?? "").Trim();
        if (s.Length == 0) return null;
        return TimeSpan.TryParseExact(s, new[] { @"h\:mm", @"hh\:mm" }, CultureInfo.InvariantCulture, out var t) && t < TimeSpan.FromDays(1)
            ? t : null;
    }

    /// <summary>"Mon,Tue,Fri" as a set of days. Empty or unreadable text means every day.</summary>
    public static HashSet<DayOfWeek> ParseDays(string? text)
    {
        var days = new HashSet<DayOfWeek>();
        foreach (var part in (text ?? "").Split(new[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries))
        {
            int i = Array.FindIndex(DayNames, d => part.StartsWith(d, StringComparison.OrdinalIgnoreCase));
            if (i >= 0) days.Add((DayOfWeek)i);
        }
        return days;
    }

    public static string FormatDays(IEnumerable<DayOfWeek> days) =>
        string.Join(",", days.Distinct().OrderBy(d => ((int)d + 6) % 7).Select(d => DayNames[(int)d]));

    /// <summary>
    /// True when <paramref name="now"/> is inside the window. With no times set, only the days
    /// count (all day). With no days set, every day counts. Both empty: false (no rule).
    /// </summary>
    public static bool Contains(string? from, string? to, string? days, DateTime now)
    {
        var f = ParseTime(from);
        var t = ParseTime(to);
        var d = ParseDays(days);
        if (f is null && t is null && d.Count == 0) return false;
        bool DayOk(DateTime when) => d.Count == 0 || d.Contains(when.DayOfWeek);

        var start = f ?? TimeSpan.Zero;
        var end = t ?? TimeSpan.FromDays(1);
        var time = now.TimeOfDay;
        if (start == end && f is not null && t is not null) return DayOk(now); // "9:00 to 9:00": all day
        if (start < end) return DayOk(now) && time >= start && time < end;
        // Past midnight: the evening part belongs to today, the morning part to yesterday.
        if (time >= start) return DayOk(now);
        if (time < end) return DayOk(now.AddDays(-1));
        return false;
    }
}

/// <summary>Picks the layout whose "use automatically" rule fits now (W5).</summary>
public static class LayoutRules
{
    public static bool HasRule(SavedLayout l) =>
        TimeWindow.ParseTime(l.AutoFrom) is not null || TimeWindow.ParseTime(l.AutoTo) is not null ||
        TimeWindow.ParseDays(l.AutoDays).Count > 0 || l.AutoMonitors > 0;

    public static bool Matches(SavedLayout l, DateTime now, int monitorCount)
    {
        if (!HasRule(l)) return false;
        if (l.AutoMonitors > 0 && l.AutoMonitors != monitorCount) return false;
        bool hasTime = TimeWindow.ParseTime(l.AutoFrom) is not null || TimeWindow.ParseTime(l.AutoTo) is not null ||
                       TimeWindow.ParseDays(l.AutoDays).Count > 0;
        return !hasTime || TimeWindow.Contains(l.AutoFrom, l.AutoTo, l.AutoDays, now);
    }

    /// <summary>
    /// The layout to use now, or null when no rule fits. When several fit, the one with more
    /// conditions wins (a "2 monitors on weekdays" rule beats a plain "weekdays" one), then the
    /// first in the list.
    /// </summary>
    public static SavedLayout? Choose(EdgeWidgetsConfig cfg, DateTime now, int monitorCount) =>
        cfg.Layouts
            .Select((l, i) => (l, i))
            .Where(x => Matches(x.l, now, monitorCount))
            .OrderByDescending(x => Conditions(x.l))
            .ThenBy(x => x.i)
            .Select(x => x.l)
            .FirstOrDefault();

    private static int Conditions(SavedLayout l) =>
        (l.AutoMonitors > 0 ? 1 : 0) +
        (TimeWindow.ParseDays(l.AutoDays).Count > 0 ? 1 : 0) +
        (TimeWindow.ParseTime(l.AutoFrom) is not null || TimeWindow.ParseTime(l.AutoTo) is not null ? 1 : 0);

    /// <summary>A short description of the rule, such as "Mon-Fri 09:00-17:00, 2 monitors".</summary>
    public static string Describe(SavedLayout l)
    {
        if (!HasRule(l)) return "";
        var parts = new List<string>();
        var days = TimeWindow.ParseDays(l.AutoDays);
        string when = days.Count is > 0 and < 7 ? TimeWindow.FormatDays(days) : "";
        var f = TimeWindow.ParseTime(l.AutoFrom);
        var t = TimeWindow.ParseTime(l.AutoTo);
        if (f is not null || t is not null)
            when = (when + " " + $"{(f ?? TimeSpan.Zero):hh\\:mm}-{(t ?? TimeSpan.Zero):hh\\:mm}").Trim();
        if (when.Length > 0) parts.Add(when);
        if (l.AutoMonitors > 0) parts.Add(l.AutoMonitors == 1 ? "1 monitor" : $"{l.AutoMonitors} monitors");
        return string.Join(", ", parts);
    }
}

/// <summary>Quiet mode (W6): all widgets are hidden, by hand or during set hours.</summary>
public static class QuietMode
{
    public static bool InQuietHours(EdgeWidgetsConfig cfg, DateTime now) =>
        (TimeWindow.ParseTime(cfg.QuietFrom) is not null || TimeWindow.ParseTime(cfg.QuietTo) is not null) &&
        TimeWindow.Contains(cfg.QuietFrom, cfg.QuietTo, cfg.QuietDays, now);

    public static bool IsQuiet(EdgeWidgetsConfig cfg, DateTime now) => cfg.Quiet || InQuietHours(cfg, now);
}
