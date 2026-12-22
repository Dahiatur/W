using System.Text.Json;

namespace EdgeWidgets.Core.Config;

/// <summary>One widget's place in a saved layout.</summary>
public sealed class LayoutItem
{
    public string Id { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public string Monitor { get; set; } = "";
    public int MonitorDpi { get; set; }
}

/// <summary>A named set of widgets with their positions, such as "Work" or "Study".</summary>
public sealed class SavedLayout
{
    public string Name { get; set; } = "";
    public List<LayoutItem> Items { get; set; } = new();

    // "Use automatically" rule (all optional): a time window ("09:00" to "17:00"), days
    // ("Mon,Tue,Wed"), and a number of monitors. See LayoutRules.
    public string AutoFrom { get; set; } = "";
    public string AutoTo { get; set; } = "";
    public string AutoDays { get; set; } = "";
    public int AutoMonitors { get; set; }

    /// <summary>Records which widgets are shown and where.</summary>
    public static SavedLayout Capture(string name, EdgeWidgetsConfig cfg) => new()
    {
        Name = name.Trim(),
        Items = cfg.Widgets.Select(w => new LayoutItem
        {
            Id = w.Id, Enabled = w.Enabled, X = w.X, Y = w.Y, Width = w.Width, Height = w.Height,
            Monitor = w.Monitor, MonitorDpi = w.MonitorDpi,
        }).ToList(),
    };

    /// <summary>
    /// Shows the layout's widgets where it saved them. Widgets added after the layout was saved
    /// are hidden, since they weren't part of it. Returns how many widgets changed.
    /// </summary>
    public int ApplyTo(EdgeWidgetsConfig cfg)
    {
        int changed = 0;
        var byId = Items.ToDictionary(i => i.Id, StringComparer.OrdinalIgnoreCase);
        foreach (var w in cfg.Widgets)
        {
            bool before = w.Enabled;
            var old = (w.X, w.Y, w.Width, w.Height, w.Monitor, w.MonitorDpi);
            if (byId.TryGetValue(w.Id, out var i))
            {
                w.Enabled = i.Enabled;
                w.X = i.X; w.Y = i.Y; w.Width = i.Width; w.Height = i.Height;
                w.Monitor = i.Monitor; w.MonitorDpi = i.MonitorDpi;
            }
            else w.Enabled = false;
            if (before != w.Enabled || old != (w.X, w.Y, w.Width, w.Height, w.Monitor, w.MonitorDpi)) changed++;
        }
        cfg.ActiveLayout = Name;
        return changed;
    }

    /// <summary>Saves the current arrangement under a name, replacing a layout with the same name.</summary>
    public static SavedLayout SaveCurrent(EdgeWidgetsConfig cfg, string name)
    {
        var layout = Capture(name, cfg);
        int at = cfg.Layouts.FindIndex(l => string.Equals(l.Name, layout.Name, StringComparison.OrdinalIgnoreCase));
        if (at >= 0)
        {
            // Updating a layout keeps its place in the list and its "use automatically" rule.
            var old = cfg.Layouts[at];
            (layout.AutoFrom, layout.AutoTo, layout.AutoDays, layout.AutoMonitors) = (old.AutoFrom, old.AutoTo, old.AutoDays, old.AutoMonitors);
            cfg.Layouts.RemoveAll(l => string.Equals(l.Name, layout.Name, StringComparison.OrdinalIgnoreCase));
            cfg.Layouts.Insert(Math.Min(at, cfg.Layouts.Count), layout);
        }
        else cfg.Layouts.Add(layout);
        cfg.ActiveLayout = layout.Name;
        return layout;
    }
}

/// <summary>Backup files: the whole config (widgets, layouts, settings) as one JSON file.</summary>
public static class ConfigBackup
{
    public static void Write(EdgeWidgetsConfig cfg, string path)
    {
        ConfigStore.Normalize(cfg);
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(cfg, ConfigStore.JsonOptions));
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>Reads a backup. Null with an error message if it isn't an EdgeWidgets backup.</summary>
    public static EdgeWidgetsConfig? Read(string path, out string? error)
    {
        if (!ConfigStore.TryRead(path, out var cfg, out error)) return null;
        bool looksRight;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path), new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true,
            });
            looksRight = doc.RootElement.ValueKind == JsonValueKind.Object &&
                doc.RootElement.EnumerateObject().Any(p => string.Equals(p.Name, "widgets", StringComparison.OrdinalIgnoreCase));
        }
        catch (JsonException ex) { error = ex.Message; return null; }
        if (!looksRight) { error = "this file isn't an EdgeWidgets backup (it has no widgets list)"; return null; }
        return cfg;
    }
}
