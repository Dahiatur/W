using System.Net.Http.Headers;
using System.Text.Json;

namespace EdgeWidgets.Core.Updates;

/// <summary>An installer attached to a release, with the SHA-256 GitHub reports for it (hex, or null if none).</summary>
public sealed record ReleaseInstaller(string Name, string Url, string? Sha256);

/// <summary>A published release newer than the running version.</summary>
public sealed record AvailableUpdate(Version Version, string Tag, string PageUrl, string? InstallerUrl,
    ReleaseInstaller? Installer = null, ReleaseInstaller? SelfContainedInstaller = null)
{
    /// <summary>The installer that matches how this copy was installed.</summary>
    public ReleaseInstaller? InstallerFor(bool selfContained) => selfContained ? SelfContainedInstaller : Installer;
}

/// <summary>
/// Asks GitHub for the latest release of the EdgeWidgets repository and compares its tag
/// (such as "v0.7.0") with the running version. Sends nothing but a generic User-Agent.
/// Downloading and installing happen only when the person clicks Update (see UpdateDownloader).
/// </summary>
public sealed class UpdateChecker
{
    public const string Repository = "Dahiatur/W";
    public static string ReleasesPage => $"https://github.com/{Repository}/releases/latest";
    private static readonly Uri LatestApi = new($"https://api.github.com/repos/{Repository}/releases/latest");

    private readonly HttpClient _http;

    public UpdateChecker(HttpClient? http = null)
    {
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
    }

    /// <summary>
    /// The newer release, or null if the running version is current or no release exists yet.
    /// Throws on network or parse errors so the caller can log them.
    /// </summary>
    public async Task<AvailableUpdate?> CheckAsync(Version current, CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, LatestApi);
        req.Headers.UserAgent.Add(new ProductInfoHeaderValue("EdgeWidgets", "1"));
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
        if (resp.StatusCode == System.Net.HttpStatusCode.NotFound) return null; // no releases yet
        resp.EnsureSuccessStatusCode();
        await using var s = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        return Parse(s, current);
    }

    /// <summary>Reads a GitHub "latest release" JSON document. Drafts and pre-releases are ignored.</summary>
    public static AvailableUpdate? Parse(Stream json, Version current)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (Bool(root, "draft") || Bool(root, "prerelease")) return null;
        string? tag = Str(root, "tag_name");
        if (tag is null || !TryParseTag(tag, out var version)) return null;
        if (version <= Normalize(current)) return null;

        string page = Str(root, "html_url") ?? ReleasesPage;
        ReleaseInstaller? small = null, full = null;
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var a in assets.EnumerateArray())
            {
                string? name = Str(a, "name");
                string? url = Str(a, "browser_download_url");
                if (name is null || url is null || !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                string? digest = Str(a, "digest");
                string? sha = digest is not null && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? digest[7..].ToLowerInvariant() : null;
                var inst = new ReleaseInstaller(name, url, sha);
                if (name.Contains("self-contained", StringComparison.OrdinalIgnoreCase)) full ??= inst;
                else small ??= inst;
            }
        }
        return new AvailableUpdate(version, tag, page, small?.Url, small, full);
    }

    /// <summary>Accepts "v1.2.3", "1.2.3" or "1.2"; rejects anything else.</summary>
    public static bool TryParseTag(string tag, out Version version)
    {
        string t = tag.Trim();
        if (t.StartsWith('v') || t.StartsWith('V')) t = t[1..];
        if (Version.TryParse(t, out var v) && v.Major >= 0)
        {
            version = Normalize(v);
            return true;
        }
        version = new Version(0, 0, 0);
        return false;
    }

    /// <summary>Compares on major.minor.build only (assembly versions carry a 4th part).</summary>
    public static Version Normalize(Version v) => new(v.Major, Math.Max(v.Minor, 0), Math.Max(v.Build, 0));

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

    private static bool Bool(JsonElement e, string name) =>
        e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.True;
}
