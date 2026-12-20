namespace EdgeWidgets.Core.Config;

/// <summary>A ready-made widget: name, URL in its most compact view, title text, starting size.</summary>
public sealed record WidgetPreset(string Name, string Url, string TitleMatch, int Width, int Height, double Zoom)
{
    public override string ToString() => Name;

    /// <summary>Sizes are logical pixels (scaled by DPI when the widget is created).</summary>
    public static readonly IReadOnlyList<WidgetPreset> All = new[]
    {
        new WidgetPreset("Google Calendar (day)", "https://calendar.google.com/calendar/r/day", "Calendar", 420, 560, 0.8),
        new WidgetPreset("Google Calendar (schedule)", "https://calendar.google.com/calendar/r/agenda", "Calendar", 420, 560, 0.8),
        new WidgetPreset("Google Tasks", "https://tasks.google.com/", "Tasks", 380, 560, 1.0),
        new WidgetPreset("Google Keep", "https://keep.google.com/", "Keep", 420, 560, 0.8),
        new WidgetPreset("Gmail", "https://mail.google.com/mail/u/0/#inbox", "Gmail", 460, 600, 0.8),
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
