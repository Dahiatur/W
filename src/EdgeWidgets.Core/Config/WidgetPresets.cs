namespace EdgeWidgets.Core.Config;

/// <summary>A ready-made widget: name, URL in its most compact view, title text, starting size.</summary>
public sealed record WidgetPreset(string Name, string Url, string TitleMatch, int Width, int Height, double Zoom, string Css = "")
{
    public override string ToString() => Name;

    /// <summary>The gallery group: Calendar, Tasks and notes, Mail, or Music.</summary>
    public string Category => Name switch
    {
        var n when n.Contains("Calendar") => "Calendar",
        var n when n.Contains("Mail") || n == "Gmail" => "Mail",
        var n when n.Contains("Music") => "Music",
        _ when BuiltinWidgets.IsBuiltin(Url) => "Built in",
        _ => "Tasks and notes",
    };

    /// <summary>The site's address without https://, for the gallery.</summary>
    public string Site => BuiltinWidgets.IsBuiltin(Url) ? "comes with EdgeWidgets" : new Uri(Url).Host;

    // Compact styles (need the companion extension). They use page landmarks (role attributes)
    // rather than Google's generated class names, which change often. Checked against the live
    // apps in December 2026.
    /// <summary>Calendar: hides the Google bar, the Create button and the side-panel toggle, and lets
    /// the calendar fill the widget. Without the last rules Calendar keeps the hidden Google bar's
    /// height at the bottom, a 16 px strip on the right and its rounded card corners, all of which
    /// show as a dark border. Google wraps the page in its own elements, so the wrappers are matched
    /// by what they contain rather than by tag.</summary>
    public const string CalendarCss =
        "header[role=\"banner\"] { display: none !important; }\n" +
        "[aria-label=\"Create\"], [aria-label=\"Show side panel\"], [aria-label=\"Hide side panel\"] { display: none !important; }\n" +
        "*:has(> * > :is([role=\"main\"], main)), *:has(> :is([role=\"main\"], main)) { width: auto !important; max-width: none !important; height: 100% !important; margin: 0 !important; padding: 0 !important; border-radius: 0 !important; }\n" +
        ":is([role=\"main\"], main) { position: fixed !important; inset: 0 !important; width: auto !important; height: auto !important; max-width: none !important; max-height: none !important; margin: 0 !important; border-radius: 0 !important; }\n";

    /// <summary>Compact styles from earlier versions, and what replaces them. A widget still using an
    /// old style unchanged gets the new one when the config is loaded; edited styles are left alone.</summary>
    private static readonly (string Old, string New)[] Retired =
    {
        // Calendar before 0.17: no fill rules.
        ("header[role=\"banner\"] { display: none !important; }\n" +
         "[aria-label=\"Create\"], [aria-label=\"Show side panel\"], [aria-label=\"Hide side panel\"] { display: none !important; }\n",
         CalendarCss),
        // Gmail before 0.17: the message list was cut short at the bottom.
        ("header[role=\"banner\"], div[role=\"navigation\"] { display: none !important; }\n" +
         "div[role=\"main\"] { width: 100vw !important; max-width: 100vw !important; height: 100vh !important; }\n" +
         "div[role=\"main\"] table { width: 100% !important; min-width: 0 !important; table-layout: fixed !important; }\n" +
         "div[role=\"main\"] table colgroup { display: none !important; }\n" +
         "tr.zA { display: grid !important; width: 100% !important; box-sizing: border-box !important; grid-template-columns: minmax(0, 1fr) auto; grid-template-areas: \"from date\" \"subj subj\"; height: auto !important; padding: 6px 12px !important; }\n" +
         "tr.zA > td { display: none !important; }\n" +
         "tr.zA > td.yX { display: block !important; grid-area: from; width: auto !important; max-width: none !important; padding: 0 !important; overflow: hidden !important; }\n" +
         "tr.zA > td.a4W { display: block !important; grid-area: subj; width: auto !important; padding: 0 !important; overflow: hidden !important; white-space: nowrap !important; text-overflow: ellipsis !important; }\n" +
         "tr.zA > td.xW { display: block !important; grid-area: date; width: auto !important; padding: 0 0 0 8px !important; }\n",
         GmailCss),
    };

    /// <summary>The current version of a built-in compact style, or the CSS unchanged.</summary>
    public static string UpgradeCss(string? css)
    {
        css ??= "";
        string key = Squash(css);
        foreach (var (o, n) in Retired)
            if (key == Squash(o)) return n;
        return css;
    }

    private static string Squash(string css) =>
        System.Text.RegularExpressions.Regex.Replace(css, "\\s+", "");

    /// <summary>Tasks: hides the Google bar and the sidebar of lists, so your lists fill the widget.</summary>
    public const string TasksCss =
        "header[role=\"banner\"] { display: none !important; }\n" +
        "div[role=\"navigation\"][aria-label=\"Sidebar\"], div:has(> div > div[role=\"navigation\"][aria-label=\"Sidebar\"]) { display: none !important; }\n";

    /// <summary>Keep: hides the Google bar (search, settings, account).</summary>
    public const string KeepCss = "header[role=\"banner\"] { display: none !important; }\n";

    /// <summary>Gmail: hides the Google bar and the folder list, stretches the message list to the widget,
    /// and shows each message as a two-line card (sender and date, then subject). Gmail's row classes
    /// (zA, yX, a4W, xW) have been stable for years; the rest uses landmarks.</summary>
    public const string GmailCss =
        "header[role=\"banner\"], div[role=\"navigation\"] { display: none !important; }\n" +
        "div[role=\"main\"] { position: fixed !important; inset: 0 !important; width: auto !important; max-width: none !important; height: auto !important; margin: 0 !important; border-radius: 0 !important; }\n" +
        "div[role=\"main\"] table { width: 100% !important; min-width: 0 !important; table-layout: fixed !important; }\n" +
        "div[role=\"main\"] table colgroup { display: none !important; }\n" +
        "tr.zA { display: grid !important; width: 100% !important; box-sizing: border-box !important; grid-template-columns: minmax(0, 1fr) auto; grid-template-areas: \"from date\" \"subj subj\"; height: auto !important; padding: 6px 12px !important; }\n" +
        "tr.zA > td { display: none !important; }\n" +
        "tr.zA > td.yX { display: block !important; grid-area: from; width: auto !important; max-width: none !important; padding: 0 !important; overflow: hidden !important; }\n" +
        "tr.zA > td.a4W { display: block !important; grid-area: subj; width: auto !important; padding: 0 !important; overflow: hidden !important; white-space: nowrap !important; text-overflow: ellipsis !important; }\n" +
        "tr.zA > td.xW { display: block !important; grid-area: date; width: auto !important; padding: 0 0 0 8px !important; }\n";

    /// <summary>Sizes are logical pixels (scaled by DPI when the widget is created).</summary>
    public static readonly IReadOnlyList<WidgetPreset> All = new[]
    {
        new WidgetPreset("Google Calendar (day)", "https://calendar.google.com/calendar/r/day", "Calendar", 420, 560, 0.8, CalendarCss),
        new WidgetPreset("Google Calendar (schedule)", "https://calendar.google.com/calendar/r/agenda", "Calendar", 400, 540, 0.8, CalendarCss),
        new WidgetPreset("Google Calendar (week)", "https://calendar.google.com/calendar/r/week", "Calendar", 680, 520, 0.75, CalendarCss),
        new WidgetPreset("Google Calendar (month)", "https://calendar.google.com/calendar/r/month", "Calendar", 560, 480, 0.75, CalendarCss),
        new WidgetPreset("Google Tasks", "https://tasks.google.com/", "Tasks", 380, 560, 1.0, TasksCss),
        new WidgetPreset("Google Keep", "https://keep.google.com/", "Keep", 420, 560, 0.8, KeepCss),
        new WidgetPreset("Gmail", "https://mail.google.com/mail/#inbox", "Gmail", 480, 600, 0.8, GmailCss),
        new WidgetPreset("Outlook Mail", "https://outlook.live.com/mail/", "Outlook", 480, 600, 0.8),
        new WidgetPreset("Outlook Calendar", "https://outlook.live.com/calendar/view/day", "Calendar", 440, 560, 0.8),
        new WidgetPreset("Microsoft To Do", "https://to-do.microsoft.com/tasks/myday", "To Do", 380, 540, 0.9),
        new WidgetPreset("Todoist", "https://app.todoist.com/app/today", "Todoist", 380, 540, 0.9),
        new WidgetPreset("YouTube Music", "https://music.youtube.com/", "YouTube Music", 420, 520, 0.8),
        new WidgetPreset("Clock", "builtin:clock", BuiltinWidgets.TitleMark, 300, 160, 1.0),
        new WidgetPreset("Notes", "builtin:notes", BuiltinWidgets.TitleMark, 320, 320, 1.0),
        new WidgetPreset("Countdown", "builtin:countdown", BuiltinWidgets.TitleMark, 300, 180, 1.0),
        new WidgetPreset("Photo", "builtin:photo", BuiltinWidgets.TitleMark, 360, 270, 1.0),
    };

    /// <summary>The preset for a page, matched by site and path (e.g. any Google Calendar
    /// address picks a Calendar preset), so a page added from Edge gets its compact style.</summary>
    public static WidgetPreset? ForUrl(string url)
    {
        if (BuiltinWidgets.Kind(url) is string kind)
            return All.FirstOrDefault(p => BuiltinWidgets.Kind(p.Url) == kind);
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return null;
        WidgetPreset? best = null;
        int bestLen = -1;
        foreach (var p in All)
        {
            if (BuiltinWidgets.IsBuiltin(p.Url)) continue;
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
        SignInFirst = GoogleSignIn.AppliesTo(Url),
    };
}
