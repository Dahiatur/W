using System.Text.Json;
using System.Text.Json.Serialization;
using EdgeWidgets.Core.Diagnostics;

namespace EdgeWidgets.Core.Config;

/// <summary>
/// Loads and saves config.json. Writes go to a temp file that then replaces the real one, with the
/// previous version kept as config.json.bak, so a crash mid-write never leaves a broken config.
/// </summary>
public sealed class ConfigStore
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    public string Path { get; }
    public string BackupPath => Path + ".bak";

    /// <summary>Short id that is the same for the same config file in every process (unlike string.GetHashCode).</summary>
    public string Scope => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
        System.Text.Encoding.UTF8.GetBytes(System.IO.Path.GetFullPath(Path).ToLowerInvariant())))[..12];

    public ConfigStore(string path) { Path = path; }

    public static string DefaultPath => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "EdgeWidgets", "config.json");

    /// <summary>Loads the config. Falls back to the backup if the main file is unreadable.</summary>
    public EdgeWidgetsConfig Load(out string? warning)
    {
        warning = null;
        if (!File.Exists(Path))
        {
            if (File.Exists(BackupPath) && TryRead(BackupPath, out var fromBak, out _))
            {
                warning = "config.json was missing; restored from config.json.bak";
                return fromBak!;
            }
            return new EdgeWidgetsConfig();
        }
        if (TryRead(Path, out var cfg, out var error)) return cfg!;
        if (File.Exists(BackupPath) && TryRead(BackupPath, out var bak, out _))
        {
            warning = $"config.json is invalid ({error}); using config.json.bak";
            return bak!;
        }
        throw new InvalidDataException($"config.json is invalid: {error}");
    }

    public static bool TryRead(string path, out EdgeWidgetsConfig? cfg, out string? error)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            cfg = JsonSerializer.Deserialize<EdgeWidgetsConfig>(fs, JsonOptions) ?? new EdgeWidgetsConfig();
            Normalize(cfg);
            error = null;
            return true;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            cfg = null;
            error = ex.Message;
            return false;
        }
    }

    public void Save(EdgeWidgetsConfig cfg)
    {
        Normalize(cfg);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        string tmp = Path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(fs, cfg, JsonOptions);
            fs.Flush(flushToDisk: true);
        }
        if (File.Exists(Path)) File.Replace(tmp, Path, BackupPath, ignoreMetadataErrors: true);
        else File.Move(tmp, Path);
    }

    /// <summary>Fixes values a hand-edited file may get wrong.</summary>
    public static void Normalize(EdgeWidgetsConfig cfg)
    {
        cfg.LogLevel = LogLevelParser.TryParse(cfg.LogLevel, out var parsedLevel)
            ? LogLevelParser.ToConfigString(parsedLevel)
            : "info";
        cfg.Widgets ??= new();
        cfg.Layouts ??= new();
        cfg.Layouts.RemoveAll(l => l is null || string.IsNullOrWhiteSpace(l.Name));
        foreach (var l in cfg.Layouts)
        {
            l.Items ??= new();
            l.AutoFrom ??= ""; l.AutoTo ??= ""; l.AutoDays ??= "";
            l.AutoMonitors = Math.Max(0, l.AutoMonitors);
        }
        cfg.QuietFrom ??= ""; cfg.QuietTo ??= ""; cfg.QuietDays ??= "";
        cfg.ActiveLayout ??= "";
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var w in cfg.Widgets)
        {
            if (string.IsNullOrWhiteSpace(w.Id) || !seen.Add(w.Id))
            {
                w.Id = Guid.NewGuid().ToString("N")[..8];
                seen.Add(w.Id);
            }
            w.Name ??= "Widget";
            w.Url ??= "";
            w.TitleMatch ??= "";
            w.Css = WidgetPreset.UpgradeCss(w.Css);
            w.Monitor ??= "";
            w.MonitorDpi = Math.Max(0, w.MonitorDpi);
            if (string.IsNullOrWhiteSpace(w.EdgeProfile)) w.EdgeProfile = "Default";
            w.Width = Math.Max(120, w.Width);
            w.Height = Math.Max(120, w.Height);
            w.Opacity = Math.Clamp(w.Opacity <= 0 ? 1.0 : w.Opacity, 0.2, 1.0);
            w.Zoom = Math.Clamp(w.Zoom <= 0 ? 1.0 : w.Zoom, 0.25, 5.0);
            w.CornerRadius = Math.Clamp(w.CornerRadius, 0, 64);
            w.RefreshMinutes = Math.Max(0, w.RefreshMinutes);
        }
    }
}
