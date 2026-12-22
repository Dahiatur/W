using System.Text.Json;
using Microsoft.Win32;

namespace EdgeWidgets.Core.Bridge;

/// <summary>
/// Registers EdgeWidgets.exe as Edge's native messaging host for the companion extension
/// (per user: a manifest file plus one HKCU registry value). Edge then starts it as
/// "EdgeWidgets.exe chrome-extension://&lt;id&gt;/ ..." when the extension connects.
/// </summary>
public static class BridgeRegistration
{
    public const string RegistryKey = @"Software\Microsoft\Edge\NativeMessagingHosts\" + BridgeNames.HostName;

    public static string ManifestPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "EdgeWidgets", "bridge", BridgeNames.HostName + ".json");

    /// <summary>True when Edge started this process as the native messaging host.</summary>
    public static bool IsNativeHostLaunch(string[] args) =>
        args.Any(a => a.StartsWith("chrome-extension://", StringComparison.OrdinalIgnoreCase));

    /// <summary>The manifest Edge reads; only our extension id may start the host.</summary>
    public static string BuildManifest(string exePath) => JsonSerializer.Serialize(new
    {
        name = BridgeNames.HostName,
        description = "EdgeWidgets companion bridge",
        path = exePath,
        type = "stdio",
        allowed_origins = new[] { $"chrome-extension://{BridgeNames.ExtensionId}/" },
    }, new JsonSerializerOptions { WriteIndented = true });

    /// <summary>Points Edge at <paramref name="exePath"/>. Returns true if anything changed.</summary>
    public static bool Register(string exePath)
    {
        string manifest = BuildManifest(exePath);
        bool changed = false;
        Directory.CreateDirectory(Path.GetDirectoryName(ManifestPath)!);
        if (!File.Exists(ManifestPath) || File.ReadAllText(ManifestPath) != manifest)
        {
            File.WriteAllText(ManifestPath, manifest);
            changed = true;
        }
        using var key = Registry.CurrentUser.CreateSubKey(RegistryKey);
        if (key.GetValue(null) as string != ManifestPath)
        {
            key.SetValue(null, ManifestPath);
            changed = true;
        }
        return changed;
    }

    /// <summary>The folder holding the unpacked extension next to the exe, or in the repo for dev builds.</summary>
    /// <summary>The version in the extension folder's manifest.json, or null.</summary>
    public static string? ReadExtensionVersion(string? folder)
    {
        if (folder is null) return null;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "manifest.json")));
            return doc.RootElement.TryGetProperty("version", out var v) ? v.GetString() : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { return null; }
    }

    public static string? FindExtensionFolder(string exeDir)
    {
        string installed = Path.Combine(exeDir, "extension");
        if (File.Exists(Path.Combine(installed, "manifest.json"))) return installed;
        for (var d = new DirectoryInfo(exeDir); d is not null; d = d.Parent)
        {
            string repo = Path.Combine(d.FullName, "extension");
            if (File.Exists(Path.Combine(repo, "manifest.json")) && File.Exists(Path.Combine(d.FullName, "EdgeWidgets.slnx")))
                return repo;
        }
        return null;
    }
}
