using EdgeWidgets.Core.Config;
using EdgeWidgets.Core.Launching;
using EdgeWidgets.Core.Native;
using EdgeWidgets.Core.Windows;

namespace EdgeWidgets.Tests;

public sealed class ConfigStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ew-tests-" + Guid.NewGuid().ToString("N"));
    private string ConfigPath => Path.Combine(_dir, "config.json");

    public ConfigStoreTests() => Directory.CreateDirectory(_dir);
    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Missing_file_gives_empty_config()
    {
        var cfg = new ConfigStore(ConfigPath).Load(out var warning);
        Assert.Empty(cfg.Widgets);
        Assert.Null(warning);
    }

    [Fact]
    public void Save_then_load_round_trips()
    {
        var store = new ConfigStore(ConfigPath);
        var cfg = new EdgeWidgetsConfig();
        cfg.Widgets.Add(new WidgetDefinition { Id = "cal", Name = "Calendar", Url = "https://calendar.google.com", X = 10, Y = 20, Width = 300, Height = 400, Opacity = 0.8 });
        store.Save(cfg);

        var back = store.Load(out _);
        var w = Assert.Single(back.Widgets);
        Assert.Equal(("cal", "Calendar", 10, 20, 300, 400, 0.8), (w.Id, w.Name, w.X, w.Y, w.Width, w.Height, w.Opacity));
        Assert.Contains("\"widgets\"", File.ReadAllText(ConfigPath)); // camelCase on disk
    }

    [Fact]
    public void Second_save_keeps_a_backup_and_leaves_no_temp_file()
    {
        var store = new ConfigStore(ConfigPath);
        store.Save(new EdgeWidgetsConfig());
        store.Save(new EdgeWidgetsConfig { CloseWidgetsOnExit = false });
        Assert.True(File.Exists(store.BackupPath));
        Assert.False(File.Exists(ConfigPath + ".tmp"));
        Assert.False(store.Load(out _).CloseWidgetsOnExit);
    }

    [Fact]
    public void Corrupt_file_falls_back_to_backup()
    {
        var store = new ConfigStore(ConfigPath);
        var cfg = new EdgeWidgetsConfig();
        cfg.Widgets.Add(new WidgetDefinition { Id = "a", Url = "https://x" });
        store.Save(cfg);
        store.Save(cfg); // creates .bak
        File.WriteAllText(ConfigPath, "{ this is not json");

        var back = store.Load(out var warning);
        Assert.Single(back.Widgets);
        Assert.NotNull(warning);
    }

    [Fact]
    public void Corrupt_file_without_backup_throws()
    {
        File.WriteAllText(ConfigPath, "{ nope");
        Assert.Throws<InvalidDataException>(() => new ConfigStore(ConfigPath).Load(out _));
    }

    [Fact]
    public void Hand_edited_file_with_comments_and_trailing_commas_loads()
    {
        File.WriteAllText(ConfigPath, """
            {
              // my widgets
              "widgets": [ { "id": "x", "url": "https://a", "Width": 300, }, ],
            }
            """);
        var w = Assert.Single(new ConfigStore(ConfigPath).Load(out _).Widgets);
        Assert.Equal(300, w.Width);
    }

    [Fact]
    public void Normalize_fixes_duplicate_ids_and_out_of_range_values()
    {
        var cfg = new EdgeWidgetsConfig();
        cfg.Widgets.Add(new WidgetDefinition { Id = "dup", Width = 5, Height = -1, Opacity = 0, CornerRadius = 999, EdgeProfile = "" });
        cfg.Widgets.Add(new WidgetDefinition { Id = "dup", Opacity = 0.05, Zoom = 0 });
        ConfigStore.Normalize(cfg);

        Assert.NotEqual(cfg.Widgets[0].Id, cfg.Widgets[1].Id);
        Assert.Equal(120, cfg.Widgets[0].Width);
        Assert.Equal(120, cfg.Widgets[0].Height);
        Assert.Equal(1.0, cfg.Widgets[0].Opacity);
        Assert.Equal(64, cfg.Widgets[0].CornerRadius);
        Assert.Equal("Default", cfg.Widgets[0].EdgeProfile);
        Assert.Equal(0.2, cfg.Widgets[1].Opacity);
        Assert.Equal(1.0, cfg.Widgets[1].Zoom);
    }
}

public sealed class WidgetDefinitionTests
{
    [Fact]
    public void Url_or_profile_change_needs_relaunch_but_geometry_does_not()
    {
        var a = new WidgetDefinition { Url = "https://a", EdgeProfile = "Default" };
        var moved = a.Clone(); moved.X += 50;
        var otherUrl = a.Clone(); otherUrl.Url = "https://b";
        var otherProfile = a.Clone(); otherProfile.EdgeProfile = "Profile 1";

        Assert.False(a.NeedsRelaunch(moved));
        Assert.False(a.SameGeometry(moved));
        Assert.True(a.NeedsRelaunch(otherUrl));
        Assert.True(a.NeedsRelaunch(otherProfile));
        Assert.False(a.NeedsRelaunch(new WidgetDefinition { Url = "https://a", EdgeProfile = "default" }));
    }
}

public sealed class GeometryTests
{
    [Fact]
    public void Expand_puts_the_page_area_on_the_target()
    {
        var target = new NativeMethods.RECT { Left = 100, Top = 50, Right = 600, Bottom = 750 };
        var w = WindowStyler.Expand(target, new Insets(8, 36, 7, 8));
        Assert.Equal((92, 14, 607, 758), (w.Left, w.Top, w.Right, w.Bottom));
    }

    [Theory]
    [InlineData("Inbox - Personal - Microsoft\u200B Edge", true)]
    [InlineData("New tab - Microsoft Edge", true)]
    [InlineData("Google Calendar - Week of December 20, 2026", false)]
    [InlineData("Microsoft Edge Add-ons", false)]
    public void Tabbed_browser_windows_are_told_apart_from_app_windows(string title, bool tabbed) =>
        Assert.Equal(tabbed, WindowFinder.IsTabbedBrowserWindow(title));
}

public sealed class EdgeLauncherTests
{
    [Fact]
    public void Arguments_use_app_mode_and_profile()
    {
        var args = new EdgeLauncher().BuildArguments(new AppWindowRequest("id", "https://calendar.google.com", "Profile 1", 10, 20, 300, 400));
        Assert.Contains("--app=\"https://calendar.google.com\"", args);
        Assert.Contains("--profile-directory=\"Profile 1\"", args);
        Assert.Contains("--window-size=300,400", args);
        Assert.Contains("--window-position=10,20", args);
    }
}

public sealed class M3Tests
{
    [Fact]
    public void Profiles_are_read_from_local_state_default_first()
    {
        var json = """{"profile":{"info_cache":{"Profile 2":{"name":"Work"},"Default":{"name":"Personal"},"Profile 10":{"name":"X"},"Profile 1":{}}}}""";
        var list = EdgeWidgets.Core.Launching.EdgeProfiles.Parse(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json)));
        Assert.Equal(new[] { "Default", "Profile 1", "Profile 2", "Profile 10" }, list.Select(p => p.Directory));
        Assert.Equal("Personal", list[0].Name);
        Assert.Equal("Profile 1", list[1].Name); // no name: falls back to the folder
    }

    [Fact]
    public void Broken_local_state_still_offers_default()
    {
        var list = EdgeWidgets.Core.Launching.EdgeProfiles.Read(Path.Combine(Path.GetTempPath(), "no-such-local-state"));
        Assert.Equal("Default", Assert.Single(list).Directory);
    }

    [Theory]
    [InlineData(1.0, 0)]
    [InlineData(0.8, -2)]
    [InlineData(0.67, -4)]
    [InlineData(1.25, 2)]
    [InlineData(0.82, -2)]
    public void Zoom_maps_to_key_presses_from_100_percent(double zoom, int presses) =>
        Assert.Equal(presses, EdgeWidgets.Core.Windows.ZoomController.PressesFor(zoom));

    [Fact]
    public void Presets_scale_to_dpi()
    {
        var d = EdgeWidgets.Core.Config.WidgetPreset.All[0].ToDefinition(10, 20, 1.25);
        Assert.Equal((10, 20, 525, 700), (d.X, d.Y, d.Width, d.Height));
        Assert.StartsWith("https://", d.Url);
    }
}
