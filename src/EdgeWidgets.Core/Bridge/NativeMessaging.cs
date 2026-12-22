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

/// <summary>A tab of a single-tab app window, as the extension reports it.</summary>
public sealed record BridgeTab(int TabId, int WindowId, string Title, string Url, string Status);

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

    public static BridgeMessage Apply(int tabId, double zoom, string? css) =>
        new() { Type = "apply", TabId = tabId, Zoom = zoom, Css = css ?? "" };

    public static BridgeMessage Reload(int tabId) => new() { Type = "reload", TabId = tabId };
}

/// <summary>
/// Pairs widgets with extension tabs. A widget window's title is its tab's title (app windows
/// have one tab), so tabs are matched to widgets by exact title; each tab is used once.
/// </summary>
public static class BridgeMatcher
{
    public static Dictionary<string, BridgeTab> Match(IEnumerable<(string WidgetId, string WindowTitle)> widgets,
        IEnumerable<BridgeTab> tabs)
    {
        var free = tabs.Where(t => !string.IsNullOrEmpty(t.Title)).ToList();
        var result = new Dictionary<string, BridgeTab>();
        foreach (var (id, title) in widgets)
        {
            if (string.IsNullOrEmpty(title)) continue;
            int i = free.FindIndex(t => t.Title == title);
            if (i < 0) continue;
            result[id] = free[i];
            free.RemoveAt(i);
        }
        return result;
    }
}
