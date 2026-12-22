namespace EdgeWidgets.Core.Config;

/// <summary>Turns what people type in the address box into a web address a widget can open.</summary>
public static class WidgetAddress
{
    /// <summary>
    /// Accepts "calendar.google.com", "www.example.com/path", "localhost:3000" or a full http(s)
    /// address. Adds https:// when no scheme is given (http:// for localhost). False for anything
    /// that isn't a plausible web address, such as words with spaces or other schemes.
    /// </summary>
    public static bool TryNormalize(string? text, out Uri uri)
    {
        uri = null!;
        string s = (text ?? "").Trim();
        if (s.Length == 0 || s.Any(char.IsWhiteSpace)) return false;
        if (BuiltinWidgets.IsBuiltin(s))
        {
            uri = new Uri(BuiltinWidgets.Scheme + s[BuiltinWidgets.Scheme.Length..]);
            return true;
        }

        if (!s.Contains("://"))
        {
            bool local = s.StartsWith("localhost", StringComparison.OrdinalIgnoreCase) || s.StartsWith("127.0.0.1");
            s = (local ? "http://" : "https://") + s;
        }
        if (!Uri.TryCreate(s, UriKind.Absolute, out var u)) return false;
        if (u.Scheme != Uri.UriSchemeHttps && u.Scheme != Uri.UriSchemeHttp) return false;
        bool hostOk = u.Host.Contains('.') || u.IsLoopback;
        if (!hostOk) return false;
        uri = u;
        return true;
    }

    /// <summary>A short widget name for an address: the matching preset's name, else the host without "www.".</summary>
    public static string SuggestName(Uri uri)
    {
        if (WidgetPreset.ForUrl(uri.ToString()) is { } p) return p.Name.Split(" (")[0];
        if (BuiltinWidgets.Kind(uri.ToString()) is string k) return BuiltinWidgets.Kinds.First(x => x.Kind == k).Name;
        string host = uri.Host;
        if (host.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) host = host[4..];
        return host;
    }
}
