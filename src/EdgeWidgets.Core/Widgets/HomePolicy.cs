namespace EdgeWidgets.Core.Widgets;

/// <summary>
/// Decides when a widget that wandered off its page (an opened email, a clicked link) goes back
/// home. "Home" is the first address the widget's tab showed after it was started or sent home,
/// because sites often redirect the configured address (calendar.google.com/calendar/r/day
/// becomes .../calendar/u/0/r/day).
/// </summary>
public sealed class HomeTracker
{
    private readonly Dictionary<string, string> _home = new();
    private readonly Dictionary<string, DateTime> _lastUsed = new();

    /// <summary>
    /// Records what the widget's tab shows now. Returns true when it is away from home. The first
    /// address seen on the configured site becomes home (a sign-in page on another site doesn't).
    /// </summary>
    public bool Observe(string widgetId, string? currentUrl, string configuredUrl)
    {
        if (string.IsNullOrEmpty(currentUrl)) return false;
        if (!_home.TryGetValue(widgetId, out var home))
        {
            if (SameHost(currentUrl, configuredUrl)) _home[widgetId] = currentUrl;
            return false;
        }
        return !SamePage(home, currentUrl);
    }

    /// <summary>The widget was clicked or typed in now: the idle clock restarts.</summary>
    public void MarkUsed(string widgetId, DateTime now) => _lastUsed[widgetId] = now;

    /// <summary>Forget the home address, e.g. after the widget was relaunched or its address changed.</summary>
    public void Reset(string widgetId)
    {
        _home.Remove(widgetId);
        _lastUsed.Remove(widgetId);
    }

    /// <summary>True when the widget is away and hasn't been used for <paramref name="minutes"/>.</summary>
    public bool ShouldGoHome(string widgetId, string? currentUrl, string configuredUrl, int minutes, DateTime now)
    {
        if (minutes <= 0 || !Observe(widgetId, currentUrl, configuredUrl)) return false;
        if (!_lastUsed.TryGetValue(widgetId, out var used))
        {
            _lastUsed[widgetId] = now; // start counting from when it was first seen away
            return false;
        }
        return now - used >= TimeSpan.FromMinutes(minutes);
    }

    public static bool SameHost(string a, string b) =>
        Uri.TryCreate(a, UriKind.Absolute, out var x) && Uri.TryCreate(b, UriKind.Absolute, out var y) &&
        string.Equals(x.Host, y.Host, StringComparison.OrdinalIgnoreCase);

    /// <summary>Same page: equal apart from case of the host and a trailing slash.</summary>
    public static bool SamePage(string a, string b)
    {
        static string Norm(string u)
        {
            if (Uri.TryCreate(u, UriKind.Absolute, out var x))
                return x.Scheme + "://" + x.Host.ToLowerInvariant() + (x.IsDefaultPort ? "" : ":" + x.Port) + x.PathAndQuery.TrimEnd('/') + x.Fragment;
            return u.TrimEnd('/');
        }
        return string.Equals(Norm(a), Norm(b), StringComparison.Ordinal);
    }
}
