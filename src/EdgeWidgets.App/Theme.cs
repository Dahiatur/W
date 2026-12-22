namespace EdgeWidgets.App;

/// <summary>
/// Light and dark mode for the manager and dialogs. WinForms draws its own controls dark when
/// the color mode is dark; the few colours EdgeWidgets picks itself come from here so they read
/// well on both backgrounds.
/// </summary>
internal static class Theme
{
#pragma warning disable WFO5001 // SetColorMode is marked experimental in WinForms
    /// <summary>Applies "system", "light" or "dark". Windows opened afterwards use it.</summary>
    public static void Apply(string? setting)
    {
        var mode = (setting ?? "").Trim().ToLowerInvariant() switch
        {
            "dark" => SystemColorMode.Dark,
            "light" => SystemColorMode.Classic,
            _ => SystemColorMode.System,
        };
        try { Application.SetColorMode(mode); } catch (Exception) { /* older Windows: stay light */ }
    }

    public static bool IsDark => Application.IsDarkModeEnabled;
#pragma warning restore WFO5001

    public static Color Good => IsDark ? Color.FromArgb(108, 203, 95) : Color.FromArgb(16, 124, 16);
    public static Color Warn => IsDark ? Color.FromArgb(252, 185, 0) : Color.FromArgb(196, 98, 0);
    public static Color Bad => IsDark ? Color.FromArgb(255, 153, 164) : Color.FromArgb(196, 43, 28);
    public static Color Muted => IsDark ? Color.FromArgb(160, 160, 160) : Color.FromArgb(100, 100, 100);
    public static Color Accent => IsDark ? Color.FromArgb(96, 205, 255) : Color.FromArgb(0, 95, 184);

    /// <summary>The window background, a card on it, and the sidebar.</summary>
    public static Color Window => IsDark ? Color.FromArgb(32, 32, 32) : Color.FromArgb(243, 243, 243);
    public static Color Card => IsDark ? Color.FromArgb(43, 43, 43) : Color.White;
    public static Color CardBorder => IsDark ? Color.FromArgb(60, 60, 60) : Color.FromArgb(225, 225, 225);
    public static Color Sidebar => IsDark ? Color.FromArgb(28, 28, 28) : Color.FromArgb(235, 235, 235);
    public static Color Selected => IsDark ? Color.FromArgb(55, 55, 55) : Color.FromArgb(220, 220, 220);
    public static Color Text => IsDark ? Color.FromArgb(240, 240, 240) : Color.FromArgb(26, 26, 26);
}
