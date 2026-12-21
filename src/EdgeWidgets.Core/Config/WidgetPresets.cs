namespace EdgeWidgets.Core.Config;

/// <summary>A ready-made widget: name, URL in its most compact view, title text, starting size.</summary>
public sealed record WidgetPreset(string Name, string Url, string TitleMatch, int Width, int Height, double Zoom, string Css = "")
{
    public override string ToString() => Name;

    // Compact styles (need the companion extension). They use page landmarks (role attributes)
    // rather than Google's generated class names, which change often. Checked against the live
    // apps in December 2026.
    /// <summary>Calendar: hides the Google bar, the Create button and the side-panel toggle.</summary>
    public const string CalendarCss =
        "header[role=\"banner\"] { display: none !important; }\n" +
        "[aria-label=\"Create\"], [aria-label=\"Show side panel\"], [aria-label=\"Hide side panel\"] { display: none !important; }\n";

    /// <summary>Keep: hides the Google bar (search, settings, account).</summary>
    public const string KeepCss = "header[role=\"banner\"] { display: none !important; }\n";

    /// <summary>Gmail: hides the Google bar and the folder list so the message list fills the widget.</summary>
    public const string GmailCss = "header[role=\"banner\"], div[role=\"navigation\"] { display: none !important; }\n";

    /// <summary>Sizes are logical pixels (scaled by DPI when the widget is created).</summary>
    public static readonly IReadOnlyList<WidgetPreset> All = new[]
    {
        new WidgetPreset("Google Calendar (day)", "https://calendar.google.com/calendar/r/day", "Calendar", 420, 560, 0.8, CalendarCss),
        new WidgetPreset("Google Calendar (schedule)", "https://calendar.google.com/calendar/r/agenda", "Calendar", 400, 540, 0.8, CalendarCss),
        new WidgetPreset("Google Calendar (week)", "https://calendar.google.com/calendar/r/week", "Calendar", 680, 520, 0.75, CalendarCss),
        new WidgetPreset("Google Calendar (month)", "https://calendar.google.com/calendar/r/month", "Calendar", 560, 480, 0.75, CalendarCss),
        new WidgetPreset("Google Tasks", "https://tasks.google.com/", "Tasks", 380, 560, 1.0),
        new WidgetPreset("Google Keep", "https://keep.google.com/", "Keep", 420, 560, 0.8, KeepCss),
        new WidgetPreset("Gmail", "https://mail.google.com/mail/#inbox", "Gmail", 480, 600, 0.8, GmailCss),
        new WidgetPreset("Outlook Mail", "https://outlook.live.com/mail/", "Outlook", 480, 600, 0.8),
        new WidgetPreset("Outlook Calendar", "https://outlook.live.com/calendar/view/day", "Calendar", 440, 560, 0.8),
        new WidgetPreset("Microsoft To Do", "https://to-do.microsoft.com/tasks/myday", "To Do", 380, 540, 0.9),
        new WidgetPreset("Todoist", "https://app.todoist.com/app/today", "Todoist", 380, 540, 0.9),
        new WidgetPreset("YouTube Music", "https://music.youtube.com/", "YouTube Music", 420, 520, 0.8),
    };

    /// <summary>The preset for a page, matched by site and path (e.g. any Google Calendar
    /// address picks a Calendar preset), so a page added from Edge gets its compact style.</summary>
    public static WidgetPreset? ForUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return null;
        WidgetPreset? best = null;
        int bestLen = -1;
        foreach (var p in All)
        {
            var pu = new Uri(p.Url);
            if (!string.Equals(pu.Host, u.Host, StringComparison.OrdinalIgnoreCase)) continue;
            string path = StripAccount(pu.AbsolutePath).TrimEnd('/');
            int len = StripAccount(u.AbsolutePath).StartsWith(path, StringComparison.OrdinalIgnoreCase) ? path.Length : 0;
            if (len > bestLen) { best = p; bestLen = len; }
        }
        return best;
    }

    // Google addresses carry the signed-in account as /u/0/; presets are written without it.
    private static string StripAccount(string path) =>
        System.Text.RegularExpressions.Regex.Replace(path, "/u/[0-9]+(?=/|$)", "");

    /// <summary>A short widget name from a page title: "Inbox (3) - me@x.com - Gmail" becomes "Gmail".</summary>
    public static string NameFromTitle(string? title, string url)
    {
        var parts = (title ?? "").Split(new[] { " - ", " – ", " | " }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        string name = parts.Length > 0 ? parts[^1] : "";
        if (name.Length == 0 && Uri.TryCreate(url, UriKind.Absolute, out var u)) name = u.Host;
        return name.Length > 40 ? name[..40] : name;
    }

    public WidgetDefinition ToDefinition(int x, int y, double scale) => new()
    {
        Name = Name.Split(" (")[0],
        Url = Url,
        TitleMatch = TitleMatch,
        X = x,
        Y = y,
        Width = (int)(Width * scale),
        Height = (int)(Height * scale),
        Zoom = Zoom,
        Css = Css,
    };
}
