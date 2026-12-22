namespace EdgeWidgets.Core.Config;

/// <summary>
/// Widgets that come with EdgeWidgets (W7): small pages in the app's "builtin" folder, opened in
/// an Edge app window like any other widget. A widget's address is "builtin:clock" (or notes,
/// countdown, photo); it becomes a file address with the widget's id when the widget starts, so
/// each widget keeps its own notes, countdown and photos (stored by the page in Edge).
/// </summary>
public static class BuiltinWidgets
{
    public const string Scheme = "builtin:";

    /// <summary>The kinds there are, with a name and a short description for the gallery.</summary>
    public static readonly IReadOnlyList<(string Kind, string Name, string About)> Kinds = new[]
    {
        ("clock", "Clock", "The time and date. Click the clock to switch between 12 and 24 hours."),
        ("notes", "Notes", "A sticky note. What you type is kept."),
        ("countdown", "Countdown", "Days and hours to a date you choose, such as an exam or a trip."),
        ("photo", "Photo", "One photo, or a slideshow of photos you choose."),
    };

    /// <summary>Where the pages are. Set by the app; defaults to "builtin" next to the program.</summary>
    public static string Folder { get; set; } = Path.Combine(AppContext.BaseDirectory, "builtin");

    public static bool IsBuiltin(string? url) =>
        (url ?? "").Trim().StartsWith(Scheme, StringComparison.OrdinalIgnoreCase) && Kind(url) is not null;

    /// <summary>"clock" for "builtin:clock" or "builtin:clock?x=1"; null if it isn't a known kind.</summary>
    public static string? Kind(string? url)
    {
        string s = (url ?? "").Trim();
        if (!s.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase)) return null;
        string k = s[Scheme.Length..].Split('?', '#', '/')[0].ToLowerInvariant();
        return Kinds.Any(x => x.Kind == k) ? k : null;
    }

    /// <summary>The address Edge opens: a built-in widget's page with its id, or any other address unchanged.</summary>
    public static string Resolve(string url, string widgetId)
    {
        if (Kind(url) is not string kind) return url;
        string s = url.Trim();
        int q = s.IndexOf('?');
        string extra = q >= 0 ? s[(q + 1)..] : "";
        string page = new Uri(Path.Combine(Folder, kind + ".html")).AbsoluteUri;
        return page + "?id=" + Uri.EscapeDataString(widgetId) + (extra.Length > 0 ? "&" + extra : "");
    }

    /// <summary>The canonical address for a kind, e.g. "builtin:notes".</summary>
    public static string Address(string kind) => Scheme + kind;

    /// <summary>Text the built-in pages put in their window title, used to find the new window.</summary>
    public const string TitleMark = "EdgeWidgets";
}
