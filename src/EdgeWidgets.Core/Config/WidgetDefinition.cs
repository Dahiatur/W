using System.Text.Json.Serialization;

namespace EdgeWidgets.Core.Config;

/// <summary>One widget as stored in config.json. Coordinates are physical screen pixels.</summary>
public sealed class WidgetDefinition
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "Widget";
    public string Url { get; set; } = "";

    /// <summary>Edge profile directory name, e.g. "Default" or "Profile 1".</summary>
    public string EdgeProfile { get; set; } = "Default";

    /// <summary>
    /// Optional text the window title must contain. Used to recognise the window after launch and
    /// to re-adopt it after the manager restarts. Empty: only "the new window that appeared".
    /// </summary>
    public string TitleMatch { get; set; } = "";

    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; } = 420;
    public int Height { get; set; } = 560;

    /// <summary>Page zoom (1.0 = 100%). Applied in M3; stored now so layouts keep it.</summary>
    public double Zoom { get; set; } = 1.0;

    /// <summary>0.2 to 1.0.</summary>
    public double Opacity { get; set; } = 1.0;

    /// <summary>Corner radius in logical pixels (scaled by DPI). 0 = square.</summary>
    public int CornerRadius { get; set; } = 12;

    /// <summary>Device name of the monitor the widget was placed on.</summary>
    public string Monitor { get; set; } = "";

    /// <summary>Effective DPI of <see cref="Monitor"/> when the widget's size was saved (0 = unknown/legacy).</summary>
    public int MonitorDpi { get; set; }

    public bool Enabled { get; set; } = true;

    /// <summary>Locked widgets cannot be moved or resized (edit mode comes in M3).</summary>
    public bool Locked { get; set; } = true;

    /// <summary>
    /// Reload the page every N minutes. 0 = never. Needs the companion extension, which reloads
    /// in the background; without it this is ignored (a keyboard reload would steal focus).
    /// </summary>
    public int RefreshMinutes { get; set; }

    /// <summary>
    /// Go back to <see cref="Url"/> when the widget has been on another page this many minutes
    /// without being used (e.g. an opened email). 0 = never. Needs the companion extension.
    /// </summary>
    public int HomeAfterMinutes { get; set; }

    /// <summary>"Show one part of the page": CSS selector of the part to keep ("" = the whole page).</summary>
    public string FocusSelector { get; set; } = "";

    /// <summary>Background colour behind the kept part, as the page had it (e.g. "rgb(255, 255, 255)").</summary>
    public string FocusBackground { get; set; } = "";

    /// <summary>Light or dark for this widget: "" (the site's own), "auto" (follow Windows), "dark" or "light".</summary>
    public string Look { get; set; } = "";

    /// <summary>Widgets with the same stack name share one spot; one shows at a time ("" = not stacked).</summary>
    public string Stack { get; set; } = "";

    /// <summary>The CSS the extension inserts: <see cref="Css"/> plus the rules for <see cref="FocusSelector"/>.</summary>
    [JsonIgnore]
    public string EffectiveCss => (Css + "\n" + WidgetFocus.Css(FocusSelector, FocusBackground)).Trim();

    /// <summary>
    /// The CSS to insert while the widget shows <paramref name="pageUrl"/>. The built-in compact
    /// styles are written for one site, so a widget of such a site gets no CSS while it is on
    /// another one, such as a sign-in page. Other widgets always get theirs: their site may redirect.
    /// </summary>
    public string CssFor(string? pageUrl)
    {
        if (WidgetPreset.ForUrl(Url) is not { Css.Length: > 0 }) return EffectiveCss;
        if (!Uri.TryCreate(pageUrl, UriKind.Absolute, out var page) || !Uri.TryCreate(Url, UriKind.Absolute, out var own)) return EffectiveCss;
        return string.Equals(page.Host, own.Host, StringComparison.OrdinalIgnoreCase) ? EffectiveCss : "";
    }

    /// <summary>
    /// Open the page through Google's sign-in page (see <see cref="GoogleSignIn"/>). Set on new
    /// Google widgets and cleared once the page itself has shown.
    /// </summary>
    public bool SignInFirst { get; set; }

    /// <summary>The address Edge opens for this widget.</summary>
    [JsonIgnore]
    public string LaunchUrl => SignInFirst && GoogleSignIn.AppliesTo(Url) ? GoogleSignIn.Address(Url) : BuiltinWidgets.Resolve(Url, Id);

    /// <summary>
    /// Extra CSS for the page, such as rules that hide a sidebar in a narrow widget. Needs the
    /// companion extension. Applies to the widget only, never to normal tabs.
    /// </summary>
    public string Css { get; set; } = "";

    [JsonIgnore]
    public bool HasGeometry => Width > 0 && Height > 0;

    public WidgetDefinition Clone() => (WidgetDefinition)MemberwiseClone();

    /// <summary>A copy with a new id, for Duplicate.</summary>
    public static WidgetDefinition CopyOf(WidgetDefinition source)
    {
        var c = source.Clone();
        c.Id = Guid.NewGuid().ToString("N")[..8];
        return c;
    }

    /// <summary>True if a change to the other definition needs the window to be relaunched.</summary>
    public bool NeedsRelaunch(WidgetDefinition other) =>
        !string.Equals(Url, other.Url, StringComparison.Ordinal) ||
        !string.Equals(EdgeProfile, other.EdgeProfile, StringComparison.OrdinalIgnoreCase);

    public bool SameGeometry(WidgetDefinition o) =>
        X == o.X && Y == o.Y && Width == o.Width && Height == o.Height &&
        CornerRadius == o.CornerRadius && Math.Abs(Opacity - o.Opacity) < 0.001;
}

/// <summary>The whole config file.</summary>
public sealed class EdgeWidgetsConfig
{
    public int Version { get; set; } = 1;

    /// <summary>Browser used for widgets. Only "edge" for now.</summary>
    public string Browser { get; set; } = "edge";

    /// <summary>Close widget windows when the manager quits (otherwise they stay on screen, unmanaged).</summary>
    public bool CloseWidgetsOnExit { get; set; } = true;

    /// <summary>Minimum log level: debug, info, warn, or error.</summary>
    public string LogLevel { get; set; } = "info";

    /// <summary>
    /// Shortcut that brings all widgets above other windows until you click elsewhere or press
    /// it again, such as "Win+Ctrl+W". Empty or "none" turns it off.
    /// </summary>
    public string PeekHotkey { get; set; } = "Win+Ctrl+W";

    /// <summary>Look for a newer EdgeWidgets release on GitHub once a day.</summary>
    public bool CheckForUpdates { get; set; } = true;

    /// <summary>The manager's look: "system" (follow Windows), "light" or "dark".</summary>
    public string Theme { get; set; } = "system";

    /// <summary>Show a small menu button in a widget's corner while the mouse is over it.</summary>
    public bool HoverButton { get; set; } = true;

    /// <summary>For each stack name, the id of the widget showing now.</summary>
    public Dictionary<string, string> StackShown { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public List<WidgetDefinition> Widgets { get; set; } = new();

    /// <summary>Saved arrangements of widgets you can switch between from the tray.</summary>
    public List<SavedLayout> Layouts { get; set; } = new();

    /// <summary>Quiet mode switched on by hand: every widget is hidden.</summary>
    public bool Quiet { get; set; }

    /// <summary>Quiet hours: widgets are hidden from QuietFrom to QuietTo ("22:00" to "07:00") on QuietDays (empty = every day).</summary>
    public string QuietFrom { get; set; } = "";
    public string QuietTo { get; set; } = "";
    public string QuietDays { get; set; } = "";

    /// <summary>Name of the layout last switched to or saved ("" if none).</summary>
    public string ActiveLayout { get; set; } = "";
}
