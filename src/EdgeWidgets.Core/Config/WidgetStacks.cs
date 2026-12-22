namespace EdgeWidgets.Core.Config;

/// <summary>
/// Stacks: widgets with the same <see cref="WidgetDefinition.Stack"/> share one spot and one of
/// them shows at a time.
/// </summary>
public static class WidgetStacks
{
    /// <summary>The shown widgets' members: stack name to its enabled widgets, in list order.</summary>
    public static Dictionary<string, List<WidgetDefinition>> Groups(EdgeWidgetsConfig cfg) =>
        cfg.Widgets.Where(w => w.Enabled && !string.IsNullOrWhiteSpace(w.Stack))
            .GroupBy(w => w.Stack.Trim(), StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

    /// <summary>The id of the widget showing in this stack: the remembered one if still in it, else the first.</summary>
    public static string ShownIn(EdgeWidgetsConfig cfg, string stack, IReadOnlyList<WidgetDefinition> members) =>
        cfg.StackShown.TryGetValue(stack, out var id) && members.Any(m => m.Id == id) ? id : members[0].Id;

    /// <summary>Ids of the widgets that must stay hidden because another widget of their stack is showing.</summary>
    public static HashSet<string> Parked(EdgeWidgetsConfig cfg)
    {
        var parked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, members) in Groups(cfg))
        {
            string shown = ShownIn(cfg, name, members);
            foreach (var m in members) if (m.Id != shown) parked.Add(m.Id);
        }
        return parked;
    }

    /// <summary>Shows the next widget of the stack (wrapping around). Returns its id, or null.</summary>
    public static string? Next(EdgeWidgetsConfig cfg, string stack, int step = 1)
    {
        if (!Groups(cfg).TryGetValue(stack, out var members)) return null;
        int i = members.FindIndex(m => m.Id == ShownIn(cfg, stack, members));
        var next = members[((i + step) % members.Count + members.Count) % members.Count];
        cfg.StackShown[stack] = next.Id;
        return next.Id;
    }

    /// <summary>
    /// Puts <paramref name="widget"/> in the same stack as <paramref name="target"/> (making a new
    /// stack if the target has none), takes the target's place and size, and shows it.
    /// </summary>
    public static string Join(EdgeWidgetsConfig cfg, WidgetDefinition widget, WidgetDefinition target)
    {
        string name = target.Stack.Trim();
        if (name.Length == 0)
        {
            int n = 1;
            var used = cfg.Widgets.Select(w => w.Stack).ToHashSet(StringComparer.OrdinalIgnoreCase);
            while (used.Contains($"Stack {n}")) n++;
            name = $"Stack {n}";
            target.Stack = name;
        }
        widget.Stack = name;
        (widget.X, widget.Y, widget.Width, widget.Height) = (target.X, target.Y, target.Width, target.Height);
        (widget.Monitor, widget.MonitorDpi) = (target.Monitor, target.MonitorDpi);
        cfg.StackShown[name] = widget.Id;
        return name;
    }

    /// <summary>Takes a widget out of its stack; a stack left with one widget is dissolved.</summary>
    public static void Leave(EdgeWidgetsConfig cfg, WidgetDefinition widget)
    {
        string name = widget.Stack.Trim();
        widget.Stack = "";
        if (name.Length == 0) return;
        var rest = cfg.Widgets.Where(w => string.Equals(w.Stack.Trim(), name, StringComparison.OrdinalIgnoreCase)).ToList();
        if (rest.Count <= 1)
        {
            foreach (var w in rest) w.Stack = "";
            cfg.StackShown.Remove(name);
        }
        else if (cfg.StackShown.TryGetValue(name, out var shown) && shown == widget.Id) cfg.StackShown[name] = rest[0].Id;
    }

    /// <summary>Gives every widget of a stack the same place and size (after one was moved).</summary>
    public static void SyncGeometry(EdgeWidgetsConfig cfg, WidgetDefinition moved)
    {
        if (string.IsNullOrWhiteSpace(moved.Stack)) return;
        foreach (var w in cfg.Widgets)
        {
            if (w == moved || !string.Equals(w.Stack.Trim(), moved.Stack.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
            (w.X, w.Y, w.Width, w.Height) = (moved.X, moved.Y, moved.Width, moved.Height);
            (w.Monitor, w.MonitorDpi) = (moved.Monitor, moved.MonitorDpi);
        }
    }
}
