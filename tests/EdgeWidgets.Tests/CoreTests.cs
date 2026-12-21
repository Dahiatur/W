using EdgeWidgets.Core.Config;
using EdgeWidgets.Core.Diagnostics;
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

    [Fact]
    public void All_presets_have_valid_urls_sizes_and_zoom_steps()
    {
        Assert.Equal(12, WidgetPreset.All.Count);
        foreach (var p in WidgetPreset.All)
        {
            Assert.False(string.IsNullOrWhiteSpace(p.Name));
            Assert.False(string.IsNullOrWhiteSpace(p.TitleMatch));
            Assert.True(Uri.TryCreate(p.Url, UriKind.Absolute, out var uri) && uri.Scheme == "https", p.Name);
            Assert.True(p.Width >= 120 && p.Height >= 120, p.Name);
            Assert.Contains(p.Zoom, ZoomController.Steps);
            var def = p.ToDefinition(0, 0, 1.0);
            Assert.DoesNotContain(" (", def.Name);
        }
    }
}

public sealed class MonitorLayoutTests
{
    private static MonitorSnapshot Mon(string name, int l, int t, int r, int b, int dpi, bool primary = false, int taskbarBottom = 48) =>
        new(name,
            new NativeMethods.RECT { Left = l, Top = t, Right = r, Bottom = b },
            new NativeMethods.RECT { Left = l, Top = t, Right = r, Bottom = b - taskbarBottom },
            dpi,
            primary);

    [Fact]
    public void Secondary_monitor_with_positive_and_negative_coords_stays_put()
    {
        var primary = Mon(@"\\.\DISPLAY1", 0, 0, 1920, 1200, 120, primary: true);
        var right = Mon(@"\\.\DISPLAY2", 1920, 0, 3840, 1080, 96);
        var left = Mon(@"\\.\DISPLAY3", -1920, -120, 0, 960, 144);
        var monitors = new[] { primary, right, left };

        var onRight = new WidgetDefinition { X = 2200, Y = 40, Width = 400, Height = 500, Monitor = @"\\.\DISPLAY2", MonitorDpi = 96 };
        var resRight = MonitorLayout.Resolve(onRight, monitors);
        Assert.False(resRight.IsRescued);
        Assert.Equal((2200, 40, 400, 500), (resRight.Rect.Left, resRight.Rect.Top, resRight.Rect.Width, resRight.Rect.Height));

        var onLeft = new WidgetDefinition { X = -1500, Y = -100, Width = 500, Height = 600, Monitor = @"\\.\DISPLAY3", MonitorDpi = 144 };
        var resLeft = MonitorLayout.Resolve(onLeft, monitors);
        Assert.False(resLeft.IsRescued);
        Assert.Equal((-1500, -100, 500, 600), (resLeft.Rect.Left, resLeft.Rect.Top, resLeft.Rect.Width, resLeft.Rect.Height));
    }

    [Fact]
    public void Disconnected_monitor_rescues_to_primary_and_replug_restores_original_coords()
    {
        var primary = Mon(@"\\.\DISPLAY1", 0, 0, 1920, 1200, 120, primary: true);
        var secondary = Mon(@"\\.\DISPLAY2", 1920, 0, 3840, 1080, 96);

        var def = new WidgetDefinition { X = 2400, Y = 50, Width = 400, Height = 500, Monitor = @"\\.\DISPLAY2", MonitorDpi = 96 };

        // Unplug secondary: rescues to primary, scales 96 -> 120 DPI (x1.25 -> 500x625)
        var rescued = MonitorLayout.Resolve(def, new[] { primary });
        Assert.True(rescued.IsRescued);
        Assert.Equal(@"\\.\DISPLAY1", rescued.Monitor);
        Assert.Equal(500, rescued.Rect.Width);
        Assert.Equal(625, rescued.Rect.Height);
        Assert.True(MonitorLayout.IsVisibleOnAny(rescued.Rect, new[] { primary }));

        // Original definition was not mutated, so re-plugging secondary restores exact placement
        var restored = MonitorLayout.Resolve(def, new[] { primary, secondary });
        Assert.False(restored.IsRescued);
        Assert.Equal(@"\\.\DISPLAY2", restored.Monitor);
        Assert.Equal((2400, 50, 400, 500), (restored.Rect.Left, restored.Rect.Top, restored.Rect.Width, restored.Rect.Height));
    }

    [Fact]
    public void Dpi_change_scales_size_and_keeps_top_left_unless_clamping_needed()
    {
        var mon144 = Mon(@"\\.\DISPLAY1", 0, 0, 1920, 1200, 144, primary: true);
        var def = new WidgetDefinition { X = 100, Y = 50, Width = 400, Height = 500, Monitor = @"\\.\DISPLAY1", MonitorDpi = 120 };

        // 120 -> 144 DPI = 1.2x -> 480x600, top-left (100, 50) still fits
        var up = MonitorLayout.Resolve(def, new[] { mon144 });
        Assert.False(up.IsRescued);
        Assert.Equal((100, 50, 480, 600), (up.Rect.Left, up.Rect.Top, up.Rect.Width, up.Rect.Height));

        // 120 -> 96 DPI = 0.8x -> 320x400, top-left (100, 50) stays put
        var mon96 = Mon(@"\\.\DISPLAY1", 0, 0, 1920, 1200, 96, primary: true);
        var down = MonitorLayout.Resolve(def, new[] { mon96 });
        Assert.Equal((100, 50, 320, 400), (down.Rect.Left, down.Rect.Top, down.Rect.Width, down.Rect.Height));

        // Near right edge: scaling up overflows right edge, so top-left clamps only enough to stay on screen
        var nearEdge = new WidgetDefinition { X = 1500, Y = 50, Width = 400, Height = 500, Monitor = @"\\.\DISPLAY1", MonitorDpi = 120 };
        var clamped = MonitorLayout.Resolve(nearEdge, new[] { mon144 });
        Assert.Equal(1920 - 480, clamped.Rect.Left);
        Assert.Equal(50, clamped.Rect.Top);
    }

    [Fact]
    public void Resolution_shrink_clamps_widget_back_into_working_area()
    {
        var smaller = Mon(@"\\.\DISPLAY1", 0, 0, 1280, 720, 120, primary: true);
        var def = new WidgetDefinition { X = 1100, Y = 500, Width = 400, Height = 500, Monitor = @"\\.\DISPLAY1", MonitorDpi = 120 };
        var res = MonitorLayout.Resolve(def, new[] { smaller });
        Assert.False(res.IsRescued);
        Assert.Equal(1280 - 400, res.Rect.Left);
        Assert.Equal((720 - 48) - 500, res.Rect.Top);
    }

    [Fact]
    public void Clamp_moves_visible_target_while_Expand_places_window_frame_off_screen()
    {
        var primary = Mon(@"\\.\DISPLAY1", 0, 0, 1920, 1200, 120, primary: true, taskbarBottom: 60);
        var def = new WidgetDefinition { X = -7, Y = 0, Width = 501, Height = 625, Monitor = @"\\.\DISPLAY1", MonitorDpi = 120 };

        var resolved = MonitorLayout.Resolve(def, new[] { primary });
        Assert.Equal((0, 0, 501, 625), (resolved.Rect.Left, resolved.Rect.Top, resolved.Rect.Width, resolved.Rect.Height));

        var windowRect = WindowStyler.Expand(resolved.Rect, new Insets(8, 36, 8, 7));
        Assert.Equal((-8, -36, 517, 668), (windowRect.Left, windowRect.Top, windowRect.Width, windowRect.Height));
        Assert.Equal((509, 632), (windowRect.Right, windowRect.Bottom));
    }

    [Theory]
    [InlineData(6, 29, 6, 6, 1.0, true)]
    [InlineData(8, 36, 8, 7, 1.25, true)]
    [InlineData(9, 44, 9, 9, 1.5, true)]
    [InlineData(12, 58, 12, 12, 2.0, true)]
    [InlineData(0, 0, 0, 0, 1.25, false)]
    [InlineData(8, 0, 8, 8, 1.25, false)]
    [InlineData(8, 36, 95, 88, 1.25, false)]
    public void IsPlausibleInsets_accepts_real_scaled_insets_and_rejects_zero_or_transient_rects(
        int l, int t, int r, int b, double scale, bool expected)
    {
        Assert.Equal(expected, WindowStyler.IsPlausibleInsets(new Insets(l, t, r, b), scale));
    }
}

public sealed class FileLogTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ew-log-tests-" + Guid.NewGuid().ToString("N"));
    private string LogPath => Path.Combine(_dir, "edgewidgets.log");

    public FileLogTests() => Directory.CreateDirectory(_dir);
    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Level_filtering_and_formatting_work()
    {
        using (var log = new FileLog(LogPath, LogLevel.Warn))
        {
            log.Debug("hidden debug");
            log.Info("hidden info");
            log.Warn("visible warn");
            log.Error("visible error", new InvalidOperationException("boom"));
        }

        string text = File.ReadAllText(LogPath);
        Assert.DoesNotContain("hidden debug", text);
        Assert.DoesNotContain("hidden info", text);
        Assert.Contains("[WARN ] visible warn", text);
        Assert.Contains("[ERROR] visible error: System.InvalidOperationException: boom", text);
    }

    [Fact]
    public void Config_normalizes_log_level()
    {
        var cfg = new EdgeWidgetsConfig { LogLevel = "WARNING" };
        ConfigStore.Normalize(cfg);
        Assert.Equal("warn", cfg.LogLevel);

        cfg.LogLevel = "bogus";
        ConfigStore.Normalize(cfg);
        Assert.Equal("info", cfg.LogLevel);
    }

    [Fact]
    public void Log_rolls_over_at_1mb()
    {
        string big = new('x', 8192);
        using (var log = new FileLog(LogPath, LogLevel.Info))
        {
            for (int i = 0; i < 140; i++) log.Info(big);
        }
        Assert.True(File.Exists(LogPath + ".1"));
        Assert.True(File.Exists(LogPath));
    }

    [Fact]
    public void Edge_launcher_version_does_not_throw()
    {
        IBrowserLauncher launcher = new EdgeLauncher();
        _ = launcher.Version;
    }
}
