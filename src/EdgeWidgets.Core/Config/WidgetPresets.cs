namespace EdgeWidgets.Core.Config;

/// <summary>A ready-made widget: name, URL in its most compact view, title text, starting size.</summary>
public sealed record WidgetPreset(string Name, string Url, string TitleMatch, int Width, int Height, double Zoom)
{
    public override string ToString() => Name;

    /// <summary>Sizes are logical pixels (scaled by DPI when the widget is created).</summary>
    public static readonly IReadOnlyList<WidgetPreset> All = new[]
    {
        new WidgetPreset("Google Calendar (day)", "https://calendar.google.com/calendar/r/day", "Calendar", 420, 560, 0.8),
        new WidgetPreset("Google Calendar (schedule)", "https://calendar.google.com/calendar/r/agenda", "Calendar", 400, 540, 0.8),
        new WidgetPreset("Google Calendar (week)", "https://calendar.google.com/calendar/r/week", "Calendar", 680, 520, 0.75),
        new WidgetPreset("Google Calendar (month)", "https://calendar.google.com/calendar/r/month", "Calendar", 560, 480, 0.75),
        new WidgetPreset("Google Tasks", "https://tasks.google.com/", "Tasks", 380, 560, 1.0),
        new WidgetPreset("Google Keep", "https://keep.google.com/", "Keep", 420, 560, 0.8),
        new WidgetPreset("Gmail", "https://mail.google.com/mail/#inbox", "Gmail", 480, 600, 0.8),
        new WidgetPreset("Outlook Mail", "https://outlook.live.com/mail/", "Outlook", 480, 600, 0.8),
        new WidgetPreset("Outlook Calendar", "https://outlook.live.com/calendar/view/day", "Calendar", 440, 560, 0.8),
        new WidgetPreset("Microsoft To Do", "https://to-do.microsoft.com/tasks/myday", "To Do", 380, 540, 0.9),
        new WidgetPreset("Todoist", "https://app.todoist.com/app/today", "Todoist", 380, 540, 0.9),
        new WidgetPreset("YouTube Music", "https://music.youtube.com/", "YouTube Music", 420, 520, 0.8),
    };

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
    };
}
