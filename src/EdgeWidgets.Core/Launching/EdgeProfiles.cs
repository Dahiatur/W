using System.Text.Json;

namespace EdgeWidgets.Core.Launching;

/// <summary>An Edge profile: its folder name (for --profile-directory) and display name.</summary>
public sealed record BrowserProfile(string Directory, string Name)
{
    public override string ToString() => Name;
}

/// <summary>Reads the profiles listed in Edge's "Local State" file.</summary>
public static class EdgeProfiles
{
    public static string DefaultLocalStatePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Microsoft", "Edge", "User Data", "Local State");

    public static IReadOnlyList<BrowserProfile> Read(string? localStatePath = null)
    {
        string path = localStatePath ?? DefaultLocalStatePath;
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return Parse(fs);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new[] { new BrowserProfile("Default", "Default") };
        }
    }

    public static IReadOnlyList<BrowserProfile> Parse(Stream localStateJson)
    {
        using var doc = JsonDocument.Parse(localStateJson);
        var list = new List<BrowserProfile>();
        if (doc.RootElement.TryGetProperty("profile", out var profile) &&
            profile.TryGetProperty("info_cache", out var cache) && cache.ValueKind == JsonValueKind.Object)
        {
            foreach (var p in cache.EnumerateObject())
            {
                string name = p.Value.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String
                    ? n.GetString()! : p.Name;
                list.Add(new BrowserProfile(p.Name, name));
            }
        }
        if (list.Count == 0) list.Add(new BrowserProfile("Default", "Default"));
        // "Default" first, then "Profile 1", "Profile 2", ... in numeric order.
        return list.OrderBy(p => p.Directory == "Default" ? -1 : ProfileNumber(p.Directory)).ThenBy(p => p.Directory).ToList();
    }

    /// <summary>The profile folder Edge used last ("profile.last_used" in Local State), or null.</summary>
    public static string? LastUsed(string? localStatePath = null)
    {
        try
        {
            using var fs = new FileStream(localStatePath ?? DefaultLocalStatePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var doc = JsonDocument.Parse(fs);
            return doc.RootElement.TryGetProperty("profile", out var p) && p.TryGetProperty("last_used", out var l) &&
                   l.ValueKind == JsonValueKind.String ? l.GetString() : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    /// <summary>The profile folder for a first widget: the one Edge used last, if it still exists, else the first one.</summary>
    public static string Preferred(string? localStatePath = null)
    {
        var profiles = Read(localStatePath);
        string? last = LastUsed(localStatePath);
        return (profiles.FirstOrDefault(p => p.Directory.Equals(last, StringComparison.OrdinalIgnoreCase)) ?? profiles[0]).Directory;
    }

    private static int ProfileNumber(string dir) =>
        dir.StartsWith("Profile ", StringComparison.OrdinalIgnoreCase) && int.TryParse(dir[8..], out int n) ? n : int.MaxValue;
}
