using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EdgeWidgets.Core.Bridge;

/// <summary>
/// The companion extension (folder "extension" in the repo) and the app talk through Edge
/// native messaging. Edge starts "EdgeWidgets.exe --native-host" and exchanges JSON messages
/// with it over stdin/stdout; that host relays them to every running manager over a named
/// pipe (one JSON message per line).
/// </summary>
public static class BridgeNames
{
    /// <summary>Native messaging host name, as registered under HKCU\Software\Microsoft\Edge\NativeMessagingHosts.</summary>
    public const string HostName = "com.edgewidgets.bridge";

    /// <summary>Fixed by the "key" in extension/manifest.json, so the unpacked extension always gets this id.</summary>
    public const string ExtensionId = "fjhajepgokmmcbbcapcofjdjfelfbfeb";

    public const string PipePrefix = "EdgeWidgets.Bridge.";

    /// <summary>The pipe a manager listens on, per config scope.</summary>
    public static string PipeName(string scope) => PipePrefix + scope;
}

/// <summary>Native messaging framing: a 32-bit little-endian length, then UTF-8 JSON.</summary>
public static class NativeMessageFraming
{
    /// <summary>Edge refuses messages from the host above 1 MB.</summary>
    public const int MaxHostMessage = 1024 * 1024;

    /// <summary>Reads one message, or null at end of stream.</summary>
    public static string? Read(Stream s)
    {
        Span<byte> len = stackalloc byte[4];
        if (!ReadExactly(s, len)) return null;
        int n = BinaryPrimitives.ReadInt32LittleEndian(len);
        if (n < 0 || n > 64 * 1024 * 1024) throw new InvalidDataException($"bad native message length {n}");
        var buf = new byte[n];
        if (!ReadExactly(s, buf)) return null;
        return Encoding.UTF8.GetString(buf);
    }

    public static void Write(Stream s, string json)
    {
        byte[] body = Encoding.UTF8.GetBytes(json);
        if (body.Length > MaxHostMessage) throw new InvalidDataException("native message too large");
        Span<byte> len = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(len, body.Length);
        s.Write(len);
        s.Write(body);
        s.Flush();
    }

    private static bool ReadExactly(Stream s, Span<byte> buf)
    {
        int got = 0;
        while (got < buf.Length)
        {
            int r = s.Read(buf[got..]);
            if (r == 0) return false;
            got += r;
        }
        return true;
    }
}

public static class BridgeVersions
{
    /// <summary>The first extension version that understands the "selfReload" message.</summary>
    public static readonly Version SelfReloadSince = new(0, 12, 0);

    /// <summary>True when the running extension is older than the installed one and can reload itself.</summary>
    public static bool ShouldSelfReload(string? running, string? installed) =>
        Version.TryParse(running, out var r) && Version.TryParse(installed, out var i) && r < i && r >= SelfReloadSince;
}

/// <summary>A tab of a single-tab app window, as the extension reports it.
/// Left/Top/Width/Height are the window's bounds in Edge's screen DIPs (extension 0.12 and later).</summary>
public sealed record BridgeTab(int TabId, int WindowId, string Title, string Url, string Status,
    int? Left = null, int? Top = null, int? Width = null, int? Height = null);

/// <summary>A running widget window as the manager sees it: physical-pixel bounds and its DPI scale.
/// ComparePosition is false when its position can't be converted to Edge's units reliably
/// (monitors with different scaling, or a window parked off screen).</summary>
public readonly record struct WidgetWindow(string WidgetId, string Title, int X, int Y, int Width, int Height, double Scale,
    bool ComparePosition = true);

/// <summary>Messages between the extension and the manager (camelCase JSON, field "type").</summary>
public sealed class BridgeMessage
{
    public string Type { get; set; } = "";
    public List<BridgeTab>? Tabs { get; set; }
    public int? TabId { get; set; }
    public double? Zoom { get; set; }
    public string? Css { get; set; }
    public string? RequestId { get; set; }
    public bool? Ok { get; set; }
    public string? Error { get; set; }
    /// <summary>"addWidget": the page the user asked to turn into a widget.</summary>
    public string? Url { get; set; }
    public string? Title { get; set; }
    /// <summary>"hello": the extension's version.</summary>
    public string? Version { get; set; }
    /// <summary>"apply": "", "auto", "dark" or "light".</summary>
    public string? Look { get; set; }
    /// <summary>"picked": the CSS selector of the part the person clicked (null if cancelled) and its background.</summary>
    public string? Selector { get; set; }
    public string? Background { get; set; }

    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public string Serialize() => JsonSerializer.Serialize(this, Json);

    public static BridgeMessage? Parse(string json)
    {
        try { return JsonSerializer.Deserialize<BridgeMessage>(json, Json); }
        catch (JsonException) { return null; }
    }

    public static BridgeMessage Apply(int tabId, double zoom, string? css, string? look = null) =>
        new() { Type = "apply", TabId = tabId, Zoom = zoom, Css = css ?? "", Look = look ?? "", RequestId = "apply" };

    public static BridgeMessage Pick(int tabId, string requestId) => new() { Type = "pick", TabId = tabId, RequestId = requestId };

    public static BridgeMessage Reload(int tabId) => new() { Type = "reload", TabId = tabId };
    public static BridgeMessage Navigate(int tabId, string url) => new() { Type = "navigate", TabId = tabId, Url = url };
}

/// <summary>
/// Pairs widgets with extension tabs. A widget window's title is its tab's title (app windows
/// have one tab), so tabs are matched to widgets by exact title; each tab is used once.
/// </summary>
public static class BridgeMatcher
{
    /// <summary>Pairs widgets with tabs by exact title only (older extensions report no bounds).</summary>
    public static Dictionary<string, BridgeTab> Match(IEnumerable<(string WidgetId, string WindowTitle)> widgets,
        IEnumerable<BridgeTab> tabs) =>
        Match(widgets.Select(w => new WidgetWindow(w.WidgetId, w.WindowTitle, 0, 0, 0, 0, 1)), tabs);

    /// <summary>
    /// Pairs widgets with tabs by exact title. When several tabs share a title, the one whose window
    /// bounds are closest to the widget's (converted to DIPs) wins, so two widgets of the same page
    /// never swap zoom and style. Tabs without bounds fall back to the first free one.
    /// A tab whose window is clearly elsewhere is not matched at all: it is another app window with
    /// the same title, such as the same page in an Edge profile that does have the extension.
    /// <paramref name="isLinked"/> tells which pairs were matched before; they stay together, since
    /// Edge reports a moved window's new bounds a little later.
    /// </summary>
    public static Dictionary<string, BridgeTab> Match(IEnumerable<WidgetWindow> widgets, IEnumerable<BridgeTab> tabs,
        Func<string, BridgeTab, bool>? isLinked = null)
    {
        var free = tabs.Where(t => !string.IsNullOrEmpty(t.Title)).ToList();
        var list = widgets.Where(w => !string.IsNullOrEmpty(w.Title)).ToList();
        var result = new Dictionary<string, BridgeTab>();

        // Every (widget, tab) pair with the same title, best fit first; greedy pick is enough here.
        var pairs = new List<(double Cost, int W, BridgeTab Tab)>();
        for (int i = 0; i < list.Count; i++)
            foreach (var t in free)
            {
                if (t.Title != list[i].Title) continue;
                if (isLinked?.Invoke(list[i].WidgetId, t) == true) pairs.Add((-1, i, t));
                else if (!HasBounds(t)) pairs.Add((double.MaxValue, i, t));
                else if (SamePlace(list[i], t)) pairs.Add((Distance(list[i], t), i, t));
            }
        var usedTabs = new HashSet<int>();
        foreach (var (_, i, tab) in pairs.OrderBy(p => p.Cost).ThenBy(p => p.W))
        {
            if (result.ContainsKey(list[i].WidgetId) || !usedTabs.Add(tab.TabId)) continue;
            result[list[i].WidgetId] = tab;
        }
        return result;
    }

    /// <summary>How far a tab's window may be from the widget's, in DIPs, to count as the same window (position and size each).</summary>
    public const double Tolerance = 100;

    private static bool HasBounds(BridgeTab t) => t is { Left: not null, Top: not null, Width: not null, Height: not null };

    /// <summary>True if the tab's window can be the widget's: about the same size and, where comparable, position.</summary>
    public static bool SamePlace(WidgetWindow w, BridgeTab t)
    {
        if (!HasBounds(t)) return true;
        double s = w.Scale > 0 ? w.Scale : 1;
        if (Math.Abs(w.Width / s - t.Width!.Value) + Math.Abs(w.Height / s - t.Height!.Value) > Tolerance) return false;
        return !w.ComparePosition || Math.Abs(w.X / s - t.Left!.Value) + Math.Abs(w.Y / s - t.Top!.Value) <= Tolerance;
    }

    /// <summary>How far apart a widget and a tab's window are, in DIPs; 0 when the tab has no bounds.</summary>
    public static double Distance(WidgetWindow w, BridgeTab t)
    {
        if (t.Left is not { } l || t.Top is not { } top || t.Width is not { } tw || t.Height is not { } th) return 0;
        double s = w.Scale > 0 ? w.Scale : 1;
        return Math.Abs(w.X / s - l) + Math.Abs(w.Y / s - top) + Math.Abs(w.Width / s - tw) + Math.Abs(w.Height / s - th);
    }
}
