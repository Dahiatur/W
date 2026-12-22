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
        Assert.Equal(16, WidgetPreset.All.Count);
        foreach (var p in WidgetPreset.All)
        {
            Assert.False(string.IsNullOrWhiteSpace(p.Name));
            Assert.False(string.IsNullOrWhiteSpace(p.TitleMatch));
            Assert.True(BuiltinWidgets.IsBuiltin(p.Url) || (Uri.TryCreate(p.Url, UriKind.Absolute, out var uri) && uri.Scheme == "https"), p.Name);
            Assert.True(p.Width >= 120 && p.Height >= 120, p.Name);
            Assert.Contains(p.Zoom, ZoomController.Steps);
            var def = p.ToDefinition(0, 0, 1.0);
            Assert.DoesNotContain(" (", def.Name);
        }
    }
}

public sealed class LayoutSnapperTests
{
    private static MonitorSnapshot Mon(string name, int l, int t, int r, int b, int dpi, bool primary = false) =>
        new(name,
            new NativeMethods.RECT { Left = l, Top = t, Right = r, Bottom = b },
            new NativeMethods.RECT { Left = l, Top = t, Right = r, Bottom = b - 48 },
            dpi,
            primary);

    private static NativeMethods.RECT Rect(int x, int y, int w, int h) =>
        new() { Left = x, Top = y, Right = x + w, Bottom = y + h };

    [Fact]
    public void Move_snaps_to_screen_margin_and_edge_within_threshold_only()
    {
        var mons = new[] { Mon(@"\\.\DISPLAY1", 0, 0, 1920, 1200, 120, primary: true) }; // scale 1.25 -> margin 30, threshold 15
        var siblings = Array.Empty<NativeMethods.RECT>();

        // Near margin (30, 30): raw (38, 22) snaps to (30, 30)
        var snappedMargin = LayoutSnapper.SnapMove(Rect(38, 22, 400, 500), mons, siblings);
        Assert.Equal((30, 30, 400, 500), (snappedMargin.Left, snappedMargin.Top, snappedMargin.Width, snappedMargin.Height));

        // Near screen edge (0, 0): raw (6, 5) snaps to (0, 0)
        var snappedEdge = LayoutSnapper.SnapMove(Rect(6, 5, 400, 500), mons, siblings);
        Assert.Equal((0, 0, 400, 500), (snappedEdge.Left, snappedEdge.Top, snappedEdge.Width, snappedEdge.Height));

        // Beyond threshold (15 px): raw (60, 60) does not snap
        var unsnapped = LayoutSnapper.SnapMove(Rect(60, 60, 400, 500), mons, siblings);
        Assert.Equal((60, 60, 400, 500), (unsnapped.Left, unsnapped.Top, unsnapped.Width, unsnapped.Height));
    }

    [Fact]
    public void Move_snaps_to_sibling_alignment_and_gap_on_same_monitor()
    {
        var mon1 = Mon(@"\\.\DISPLAY1", 0, 0, 1920, 1200, 120, primary: true); // gap = 15, threshold = 15
        var mon2 = Mon(@"\\.\DISPLAY2", 1920, 0, 3840, 1080, 96);
        var mons = new[] { mon1, mon2 };

        var siblingOnMon1 = Rect(100, 100, 400, 500); // Right = 500, gap -> 515
        var siblingOnMon2 = Rect(2000, 200, 300, 300); // different monitor, must be ignored

        var snapped = LayoutSnapper.SnapMove(Rect(520, 106, 350, 400), mons, new[] { siblingOnMon1, siblingOnMon2 });
        Assert.Equal((515, 100, 350, 400), (snapped.Left, snapped.Top, snapped.Width, snapped.Height));

        // Moving near mon2's sibling coordinates on mon1 should not snap to mon2's sibling
        var noPhantom = LayoutSnapper.SnapMove(Rect(600, 205, 350, 400), mons, new[] { siblingOnMon2 });
        Assert.Equal((600, 205), (noPhantom.Left, noPhantom.Top));
    }

    [Fact]
    public void Resize_snaps_edges_and_respects_minimum_size()
    {
        var mons = new[] { Mon(@"\\.\DISPLAY1", 0, 0, 1920, 1200, 96, primary: true) }; // margin 24, gap 12, threshold 12
        var sibling = Rect(600, 100, 400, 500); // sibling.Left = 600, gap left = 588, sibling.Bottom = 600

        var resized = LayoutSnapper.SnapResize(
            Rect(100, 100, 482, 494), // Right=582 (6 px from 588), Bottom=594 (6 px from 600)
            LayoutSnapper.ResizeEdges.Right | LayoutSnapper.ResizeEdges.Bottom,
            mons,
            new[] { sibling });
        Assert.Equal((100, 100, 588, 600), (resized.Left, resized.Top, resized.Right, resized.Bottom));

        // Shrinking right edge near left edge still enforces MinSizePx = 120
        var tiny = LayoutSnapper.SnapResize(
            Rect(100, 100, 130, 200),
            LayoutSnapper.ResizeEdges.Right,
            mons,
            new[] { Rect(120, 100, 50, 50) });
        Assert.True(tiny.Width >= LayoutSnapper.MinSizePx);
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

        // Small intentional edge overhang (-7 px) is preserved; Expand still places Edge frame off-screen (-15, -36).
        var smallOverhang = new WidgetDefinition { X = -7, Y = 0, Width = 501, Height = 625, Monitor = @"\\.\DISPLAY1", MonitorDpi = 120 };
        var resSmall = MonitorLayout.Resolve(smallOverhang, new[] { primary });
        Assert.Equal((-7, 0, 501, 625), (resSmall.Rect.Left, resSmall.Rect.Top, resSmall.Rect.Width, resSmall.Rect.Height));
        var winSmall = WindowStyler.Expand(resSmall.Rect, new Insets(8, 36, 8, 7));
        Assert.Equal((-15, -36, 517, 668), (winSmall.Left, winSmall.Top, winSmall.Width, winSmall.Height));

        // Large off-screen offset (-80 px) clamps the visible page target to (0, 0); Expand puts window at (-8, -36).
        var largeOverhang = new WidgetDefinition { X = -80, Y = 0, Width = 501, Height = 625, Monitor = @"\\.\DISPLAY1", MonitorDpi = 120 };
        var resLarge = MonitorLayout.Resolve(largeOverhang, new[] { primary });
        Assert.Equal((0, 0, 501, 625), (resLarge.Rect.Left, resLarge.Rect.Top, resLarge.Rect.Width, resLarge.Rect.Height));
        var winLarge = WindowStyler.Expand(resLarge.Rect, new Insets(8, 36, 8, 7));
        Assert.Equal((-8, -36, 517, 668), (winLarge.Left, winLarge.Top, winLarge.Width, winLarge.Height));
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

public sealed class HotkeyTests
{
    [Theory]
    [InlineData("Win+Shift+W", 0x8 | 0x4, 'W', "Shift+Win+W")]
    [InlineData("ctrl + alt + f9", 0x2 | 0x1, 0x78, "Ctrl+Alt+F9")]
    [InlineData("Alt+Space", 0x1, 0x20, "Alt+Space")]
    [InlineData("Ctrl+1", 0x2, '1', "Ctrl+1")]
    public void Parses_shortcuts(string text, int mods, int key, string shown)
    {
        Assert.True(EdgeWidgets.Core.Config.Hotkey.TryParse(text, out var hk, out var err));
        Assert.Null(err);
        Assert.Equal(((uint)mods, (uint)key), (hk.Modifiers, hk.Key));
        Assert.Equal(shown, hk.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("none")]
    [InlineData(null)]
    public void Empty_means_off(string? text)
    {
        Assert.False(EdgeWidgets.Core.Config.Hotkey.TryParse(text, out _, out var err));
        Assert.Null(err);
    }

    [Theory]
    [InlineData("W")]          // no modifier
    [InlineData("Ctrl+Alt")]   // no key
    [InlineData("Ctrl+W+Q")]   // two keys
    [InlineData("Ctrl+Hyper")] // unknown
    [InlineData("Ctrl+F25")]
    public void Rejects_bad_shortcuts(string text)
    {
        Assert.False(EdgeWidgets.Core.Config.Hotkey.TryParse(text, out _, out var err));
        Assert.NotNull(err);
    }
}

public sealed class UpdateCheckerTests
{
    private static EdgeWidgets.Core.Updates.AvailableUpdate? Run(string json, string current) =>
        EdgeWidgets.Core.Updates.UpdateChecker.Parse(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json)), Version.Parse(current));

    private const string Release = """
        {"tag_name":"v0.7.0","draft":false,"prerelease":false,"html_url":"https://github.com/Dahiatur/W/releases/tag/v0.7.0",
         "assets":[{"name":"EdgeWidgets-Setup-0.7.0-self-contained.exe","browser_download_url":"https://x/sc.exe"},
                   {"name":"EdgeWidgets-Setup-0.7.0.exe","browser_download_url":"https://x/fd.exe"}]}
        """;

    [Fact]
    public void Newer_release_is_offered_with_the_small_installer()
    {
        var u = Run(Release, "0.6.0.0");
        Assert.NotNull(u);
        Assert.Equal(new Version(0, 7, 0), u!.Version);
        Assert.Equal("https://x/fd.exe", u.InstallerUrl);
        Assert.EndsWith("/v0.7.0", u.PageUrl);
    }

    [Theory]
    [InlineData("0.7.0.0")]
    [InlineData("0.8.0")]
    public void Same_or_older_release_is_ignored(string current) => Assert.Null(Run(Release, current));

    [Fact]
    public void Prereleases_and_bad_tags_are_ignored()
    {
        Assert.Null(Run(Release.Replace("\"prerelease\":false", "\"prerelease\":true"), "0.1.0"));
        Assert.Null(Run(Release.Replace("v0.7.0\",\"draft", "nightly\",\"draft"), "0.1.0"));
    }

    [Theory]
    [InlineData("v1.2.3", 1, 2, 3)]
    [InlineData("1.2", 1, 2, 0)]
    [InlineData(" V0.10.1 ", 0, 10, 1)]
    public void Tags_parse(string tag, int a, int b, int c)
    {
        Assert.True(EdgeWidgets.Core.Updates.UpdateChecker.TryParseTag(tag, out var v));
        Assert.Equal(new Version(a, b, c), v);
    }
}

public sealed class BridgeTests
{
    [Fact]
    public void Native_message_framing_round_trips()
    {
        var ms = new MemoryStream();
        EdgeWidgets.Core.Bridge.NativeMessageFraming.Write(ms, "{\"type\":\"report\",\"x\":\"é\"}");
        Assert.Equal(4 + System.Text.Encoding.UTF8.GetByteCount("{\"type\":\"report\",\"x\":\"é\"}"), ms.Length);
        ms.Position = 0;
        Assert.Equal("{\"type\":\"report\",\"x\":\"é\"}", EdgeWidgets.Core.Bridge.NativeMessageFraming.Read(ms));
        Assert.Null(EdgeWidgets.Core.Bridge.NativeMessageFraming.Read(ms)); // end of stream
    }

    [Fact]
    public void Messages_use_camel_case_and_skip_nulls()
    {
        string json = EdgeWidgets.Core.Bridge.BridgeMessage.Apply(7, 0.8, "a{}").Serialize();
        Assert.Equal("{\"type\":\"apply\",\"tabId\":7,\"zoom\":0.8,\"css\":\"a{}\",\"requestId\":\"apply\",\"look\":\"\"}", json);
        var m = EdgeWidgets.Core.Bridge.BridgeMessage.Parse("{\"type\":\"tabs\",\"tabs\":[{\"tabId\":3,\"windowId\":9,\"title\":\"T\",\"url\":\"https://x\",\"status\":\"complete\"}]}");
        Assert.Equal(3, Assert.Single(m!.Tabs!).TabId);
        Assert.Null(EdgeWidgets.Core.Bridge.BridgeMessage.Parse("not json"));
    }

    [Fact]
    public void Tabs_match_widgets_by_exact_title_once_each()
    {
        var tabs = new[]
        {
            new EdgeWidgets.Core.Bridge.BridgeTab(1, 10, "Google Calendar - Monday", "https://calendar.google.com", "complete"),
            new EdgeWidgets.Core.Bridge.BridgeTab(2, 11, "Google Calendar - Monday", "https://calendar.google.com", "complete"),
            new EdgeWidgets.Core.Bridge.BridgeTab(3, 12, "Tasks", "https://tasks.google.com", "complete"),
        };
        var map = EdgeWidgets.Core.Bridge.BridgeMatcher.Match(
            new[] { ("cal1", "Google Calendar - Monday"), ("cal2", "Google Calendar - Monday"), ("keep", "Keep"), ("blank", "") }, tabs);
        Assert.Equal(1, map["cal1"].TabId);
        Assert.Equal(2, map["cal2"].TabId);
        Assert.False(map.ContainsKey("keep"));
        Assert.False(map.ContainsKey("blank"));
    }

    [Fact]
    public void Host_manifest_only_allows_our_extension()
    {
        using var doc = System.Text.Json.JsonDocument.Parse(EdgeWidgets.Core.Bridge.BridgeRegistration.BuildManifest(@"C:\x\EdgeWidgets.exe"));
        var r = doc.RootElement;
        Assert.Equal("com.edgewidgets.bridge", r.GetProperty("name").GetString());
        Assert.Equal("stdio", r.GetProperty("type").GetString());
        Assert.Equal(@"C:\x\EdgeWidgets.exe", r.GetProperty("path").GetString());
        Assert.Equal("chrome-extension://fjhajepgokmmcbbcapcofjdjfelfbfeb/", Assert.Single(r.GetProperty("allowed_origins").EnumerateArray()).GetString());
        Assert.True(EdgeWidgets.Core.Bridge.BridgeRegistration.IsNativeHostLaunch(new[] { "chrome-extension://fjhajepgokmmcbbcapcofjdjfelfbfeb/", "--parent-window=0" }));
        Assert.False(EdgeWidgets.Core.Bridge.BridgeRegistration.IsNativeHostLaunch(new[] { "--settings" }));
    }

    [Fact]
    public void Extension_id_matches_the_manifest_key()
    {
        string dir = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dir, "EdgeWidgets.slnx"))) dir = Path.GetDirectoryName(dir)!;
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "extension", "manifest.json")));
        byte[] key = Convert.FromBase64String(doc.RootElement.GetProperty("key").GetString()!);
        byte[] hash = System.Security.Cryptography.SHA256.HashData(key);
        string id = string.Concat(hash.Take(16).Select(b => $"{(char)('a' + (b >> 4))}{(char)('a' + (b & 15))}"));
        Assert.Equal(EdgeWidgets.Core.Bridge.BridgeNames.ExtensionId, id);
    }

    [Fact]
    public async Task Relay_carries_messages_between_extension_and_manager()
    {
        string scope = "test" + Guid.NewGuid().ToString("N")[..8];
        using var server = new EdgeWidgets.Core.Bridge.BridgeServer(scope);
        var received = new TaskCompletionSource<EdgeWidgets.Core.Bridge.BridgeMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var connected = new TaskCompletionSource<EdgeWidgets.Core.Bridge.BridgeConnection>(TaskCreationOptions.RunContinuationsAsynchronously);
        // A real Edge with the extension may also connect to this test pipe; only our tab counts.
        server.MessageReceived += (c, m) =>
        {
            if (m.Type != "tabs" || m.Tabs is not { Count: > 0 } || m.Tabs[0].TabId != 5) return;
            connected.TrySetResult(c);
            received.TrySetResult(m);
        };
        server.Start();

        // Edge's side: we write to the relay's stdin and read its stdout.
        var toRelay = new System.IO.Pipes.AnonymousPipeServerStream(System.IO.Pipes.PipeDirection.Out);
        var relayIn = new System.IO.Pipes.AnonymousPipeClientStream(System.IO.Pipes.PipeDirection.In, toRelay.ClientSafePipeHandle);
        var fromRelay = new System.IO.Pipes.AnonymousPipeServerStream(System.IO.Pipes.PipeDirection.In);
        var relayOut = new System.IO.Pipes.AnonymousPipeClientStream(System.IO.Pipes.PipeDirection.Out, fromRelay.ClientSafePipeHandle);
        var relay = new EdgeWidgets.Core.Bridge.NativeHostRelay(relayIn, relayOut);
        var relayTask = Task.Run(relay.Run);

        // The relay asks the extension to report once it reaches a manager.
        var deadline = DateTime.UtcNow.AddSeconds(15);
        string? first;
        do { first = await Task.Run(() => EdgeWidgets.Core.Bridge.NativeMessageFraming.Read(fromRelay)); }
        while (first is not null && !first.Contains("report") && DateTime.UtcNow < deadline);
        Assert.Contains("\"report\"", first);

        // Give the relay time to connect to our test pipe as well (it may have found another manager first).
        await Task.Delay(3500);
        EdgeWidgets.Core.Bridge.NativeMessageFraming.Write(toRelay,
            "{\"type\":\"tabs\",\"tabs\":[{\"tabId\":5,\"windowId\":1,\"title\":\"no-such-widget-" + scope + "\",\"url\":\"https://x\",\"status\":\"complete\"}]}");
        var msg = await received.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(5, msg.Tabs![0].TabId);

        var conn = await connected.Task;
        Assert.True(conn.Send(EdgeWidgets.Core.Bridge.BridgeMessage.Reload(5)));
        string? back;
        do { back = await Task.Run(() => EdgeWidgets.Core.Bridge.NativeMessageFraming.Read(fromRelay)); }
        while (back is not null && !back.Contains("reload"));
        Assert.Equal("{\"type\":\"reload\",\"tabId\":5}", back);

        toRelay.Dispose(); // Edge closing stdin ends the relay
        await relayTask.WaitAsync(TimeSpan.FromSeconds(5));
    }
}

public sealed class LayoutAndBackupTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ew-layout-" + Guid.NewGuid().ToString("N"));
    public LayoutAndBackupTests() => Directory.CreateDirectory(_dir);
    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static EdgeWidgetsConfig Two() => new()
    {
        Widgets =
        {
            new WidgetDefinition { Id = "a", Name = "A", X = 10, Y = 10, Width = 300, Height = 300, Enabled = true },
            new WidgetDefinition { Id = "b", Name = "B", X = 500, Y = 10, Width = 300, Height = 300, Enabled = true },
        },
    };

    [Fact]
    public void Switching_layouts_restores_visibility_and_positions()
    {
        var cfg = Two();
        SavedLayout.SaveCurrent(cfg, "Both");
        cfg.Widgets[1].Enabled = false;
        cfg.Widgets[0].X = 900;
        SavedLayout.SaveCurrent(cfg, "Work");
        Assert.Equal("Work", cfg.ActiveLayout);

        int changed = cfg.Layouts.Single(l => l.Name == "Both").ApplyTo(cfg);
        Assert.Equal(2, changed);
        Assert.True(cfg.Widgets.All(w => w.Enabled));
        Assert.Equal(10, cfg.Widgets[0].X);
        Assert.Equal("Both", cfg.ActiveLayout);

        cfg.Layouts.Single(l => l.Name == "Work").ApplyTo(cfg);
        Assert.False(cfg.Widgets[1].Enabled);
        Assert.Equal(900, cfg.Widgets[0].X);
    }

    [Fact]
    public void Saving_with_an_existing_name_replaces_it_and_new_widgets_are_hidden()
    {
        var cfg = Two();
        SavedLayout.SaveCurrent(cfg, "Work");
        SavedLayout.SaveCurrent(cfg, "work ");
        Assert.Single(cfg.Layouts);

        cfg.Widgets.Add(new WidgetDefinition { Id = "c", Name = "C", Enabled = true });
        cfg.Layouts[0].ApplyTo(cfg);
        Assert.False(cfg.Widgets[2].Enabled);
    }

    [Fact]
    public void Backup_round_trips_and_rejects_other_json()
    {
        var cfg = Two();
        SavedLayout.SaveCurrent(cfg, "Work");
        string path = Path.Combine(_dir, "backup.json");
        ConfigBackup.Write(cfg, path);

        var back = ConfigBackup.Read(path, out var error);
        Assert.Null(error);
        Assert.NotNull(back);
        Assert.Equal(2, back!.Widgets.Count);
        Assert.Equal("Work", back.Layouts.Single().Name);

        string other = Path.Combine(_dir, "other.json");
        File.WriteAllText(other, "{ \"name\": \"something else\" }");
        Assert.Null(ConfigBackup.Read(other, out error));
        Assert.NotNull(error);
    }

    [Fact]
    public void Old_configs_without_layouts_load()
    {
        string path = Path.Combine(_dir, "config.json");
        File.WriteAllText(path, "{ \"widgets\": [ { \"id\": \"x\", \"url\": \"https://example.com\" } ] }");
        Assert.True(ConfigStore.TryRead(path, out var cfg, out _));
        Assert.Empty(cfg!.Layouts);
        Assert.Equal("", cfg.ActiveLayout);
    }
}

public sealed class PresetLookupTests
{
    [Fact]
    public void Shipped_extension_version_is_readable_and_matches_the_app()
    {
        string? folder = EdgeWidgets.Core.Bridge.BridgeRegistration.FindExtensionFolder(AppContext.BaseDirectory);
        string? version = EdgeWidgets.Core.Bridge.BridgeRegistration.ReadExtensionVersion(folder);
        Assert.NotNull(version);
        Assert.Null(EdgeWidgets.Core.Bridge.BridgeRegistration.ReadExtensionVersion(Path.GetTempPath()));
        Assert.Matches(@"^\d+\.\d+\.\d+$", version!);
    }

    [Theory]
    [InlineData("https://calendar.google.com/calendar/u/0/r/week", "Google Calendar (week)")]
    [InlineData("https://calendar.google.com/calendar/u/0/r", "Google Calendar (day)")]
    [InlineData("https://mail.google.com/mail/u/0/#inbox", "Gmail")]
    [InlineData("https://keep.google.com/u/0/", "Google Keep")]
    public void Pages_find_their_preset(string url, string expected) =>
        Assert.Equal(expected, WidgetPreset.ForUrl(url)?.Name);

    [Fact]
    public void Google_presets_carry_compact_styles_on_landmarks()
    {
        foreach (var url in new[] { "https://calendar.google.com/calendar/r/day", "https://tasks.google.com/tasks/", "https://keep.google.com/", "https://mail.google.com/mail/#inbox" })
            Assert.Contains("header[role=\"banner\"]", WidgetPreset.ForUrl(url)!.Css);
        Assert.Equal(WidgetPresets_Css("Gmail"), WidgetPreset.ForUrl("https://mail.google.com/")!.ToDefinition(0, 0, 1).Css);
    }

    private static string WidgetPresets_Css(string name) => WidgetPreset.All.Single(p => p.Name == name).Css;

    [Fact]
    public void Unknown_sites_have_no_preset() => Assert.Null(WidgetPreset.ForUrl("https://example.com/"));

    [Theory]
    [InlineData("Inbox (3) - someone@example.com - Gmail", "https://mail.google.com/", "Gmail")]
    [InlineData("", "https://example.com/page", "example.com")]
    [InlineData("Weather", "https://example.com/", "Weather")]
    public void Names_come_from_the_last_part_of_the_title(string title, string url, string expected) =>
        Assert.Equal(expected, WidgetPreset.NameFromTitle(title, url));
}

public sealed class ZeroTwelveTests
{
    [Theory]
    [InlineData("calendar.google.com", "https://calendar.google.com/")]
    [InlineData("  www.example.com/path?q=1 ", "https://www.example.com/path?q=1")]
    [InlineData("http://example.com", "http://example.com/")]
    [InlineData("localhost:3000", "http://localhost:3000/")]
    public void Addresses_without_a_scheme_are_accepted(string typed, string expected)
    {
        Assert.True(WidgetAddress.TryNormalize(typed, out var u));
        Assert.Equal(expected, u.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("google calendar")]
    [InlineData("ftp://example.com")]
    [InlineData("javascript:alert(1)")]
    [InlineData("calendar")]
    public void Non_addresses_are_refused(string typed) => Assert.False(WidgetAddress.TryNormalize(typed, out _));

    [Fact]
    public void Suggested_names_use_presets_then_the_host()
    {
        WidgetAddress.TryNormalize("calendar.google.com", out var cal);
        Assert.StartsWith("Google Calendar", WidgetAddress.SuggestName(cal));
        WidgetAddress.TryNormalize("www.example.org/x", out var ex);
        Assert.Equal("example.org", WidgetAddress.SuggestName(ex));
    }

    [Fact]
    public void Same_title_tabs_go_to_the_widget_at_the_same_place()
    {
        // Two widgets of the same page at 125% scaling; Edge reports bounds in DIPs.
        var widgets = new[]
        {
            new EdgeWidgets.Core.Bridge.WidgetWindow("left", "Inbox", 0, 0, 500, 600, 1.25),
            new EdgeWidgets.Core.Bridge.WidgetWindow("right", "Inbox", 1000, 100, 500, 600, 1.25),
        };
        var tabs = new[]
        {
            new EdgeWidgets.Core.Bridge.BridgeTab(1, 11, "Inbox", "u", "complete", 800, 80, 400, 480),
            new EdgeWidgets.Core.Bridge.BridgeTab(2, 12, "Inbox", "u", "complete", 0, 0, 400, 480),
        };
        var map = EdgeWidgets.Core.Bridge.BridgeMatcher.Match(widgets, tabs);
        Assert.Equal(2, map["left"].TabId);
        Assert.Equal(1, map["right"].TabId);
    }

    [Fact]
    public void Tabs_without_bounds_still_match_by_title_in_order()
    {
        var map = EdgeWidgets.Core.Bridge.BridgeMatcher.Match(
            new[] { ("a", "T"), ("b", "T"), ("c", "Other") },
            new[] { new EdgeWidgets.Core.Bridge.BridgeTab(1, 1, "T", "", ""), new EdgeWidgets.Core.Bridge.BridgeTab(2, 2, "T", "", "") });
        Assert.Equal(1, map["a"].TabId);
        Assert.Equal(2, map["b"].TabId);
        Assert.False(map.ContainsKey("c"));
    }

    [Fact]
    public void Tab_bounds_are_read_from_the_extension_message()
    {
        var msg = System.Text.Json.JsonSerializer.Deserialize<EdgeWidgets.Core.Bridge.BridgeMessage>(
            "{\"type\":\"tabs\",\"tabs\":[{\"tabId\":5,\"windowId\":9,\"title\":\"T\",\"url\":\"u\",\"status\":\"complete\",\"left\":10,\"top\":20,\"width\":300,\"height\":400}]}",
            new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        Assert.Equal(300, msg.Tabs![0].Width);
    }

    [Fact]
    public void A_copy_gets_a_new_id_and_keeps_the_style()
    {
        var w = new WidgetDefinition { Name = "Gmail", Css = "x{}", Zoom = 0.8 };
        var c = WidgetDefinition.CopyOf(w);
        Assert.NotEqual(w.Id, c.Id);
        Assert.Equal("x{}", c.Css);
        Assert.Equal(0.8, c.Zoom);
    }

    [Fact]
    public void The_extension_and_app_versions_match()
    {
        string dir = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dir, "EdgeWidgets.slnx"))) dir = Path.GetDirectoryName(dir)!;
        var app = File.ReadAllText(Path.Combine(dir, "src", "EdgeWidgets.App", "EdgeWidgets.App.csproj"));
        string? ext = EdgeWidgets.Core.Bridge.BridgeRegistration.ReadExtensionVersion(Path.Combine(dir, "extension"));
        Assert.Contains($"<Version>{ext}</Version>", app);
    }
}

public sealed class ZeroThirteenTests
{
    [Fact]
    public void First_run_widgets_are_placed_from_the_right_without_overlapping()
    {
        var wa = System.Drawing.Rectangle.FromLTRB(0, 0, 1920, 1140);
        var picks = new[] { WidgetPreset.All[0], WidgetPreset.All[4], WidgetPreset.All[6] };
        var placed = FirstRun.Place(picks, wa, 1.25, @"\\.\DISPLAY1", 120, "Profile 1");
        Assert.Equal(3, placed.Count);
        Assert.All(placed, w =>
        {
            Assert.True(wa.Contains(new System.Drawing.Rectangle(w.X, w.Y, w.Width, w.Height)));
            Assert.Equal("Profile 1", w.EdgeProfile);
            Assert.Equal(120, w.MonitorDpi);
        });
        Assert.Equal(1920 - 20, placed[0].X + placed[0].Width); // 16 px gap at 125%
        for (int i = 0; i < placed.Count; i++)
            for (int j = i + 1; j < placed.Count; j++)
                Assert.False(new System.Drawing.Rectangle(placed[i].X, placed[i].Y, placed[i].Width, placed[i].Height)
                    .IntersectsWith(new System.Drawing.Rectangle(placed[j].X, placed[j].Y, placed[j].Width, placed[j].Height)));
        Assert.Equal(WidgetPreset.All[6].Css, placed[2].Css);
    }

    [Fact]
    public void First_run_wraps_to_a_new_row_on_a_small_screen()
    {
        var wa = new System.Drawing.Rectangle(0, 0, 1000, 1400);
        var placed = FirstRun.Place(new[] { WidgetPreset.All[0], WidgetPreset.All[0], WidgetPreset.All[0] }, wa, 1, "D", 96, "Default");
        Assert.True(placed[2].Y > placed[0].Y);
        Assert.True(placed[2].X + placed[2].Width <= 1000);
    }

    [Theory]
    [InlineData(1920, 1032, 1.0)]
    [InlineData(1920, 1020, 1.25)]
    [InlineData(1920, 1008, 1.5)]
    [InlineData(1366, 720, 1.0)]
    public void First_run_never_shows_overlapping_widgets(int width, int height, double scale)
    {
        var wa = new System.Drawing.Rectangle(0, 0, width, height);
        for (int count = 1; count <= WidgetPreset.All.Count; count++)
        {
            var placed = FirstRun.Place(WidgetPreset.All.Take(count), wa, scale, "D", 96, "Default");
            Assert.Equal(count, placed.Count);
            Assert.True(placed[0].Enabled);
            var shown = placed.Where(w => w.Enabled).Select(w => new System.Drawing.Rectangle(w.X, w.Y, w.Width, w.Height)).ToList();
            Assert.All(shown, r => Assert.True(wa.Contains(r)));
            for (int i = 0; i < shown.Count; i++)
                for (int j = i + 1; j < shown.Count; j++)
                    Assert.False(shown[i].IntersectsWith(shown[j]));
        }
    }

    [Fact]
    public void First_run_shrinks_widgets_before_hiding_any()
    {
        // Calendar, Tasks and Gmail on a 1080p screen at 150%.
        var picks = new[] { WidgetPreset.All[0], WidgetPreset.All[4], WidgetPreset.All[6] };
        var placed = FirstRun.Place(picks, new System.Drawing.Rectangle(0, 0, 1920, 1008), 1.5, "D", 144, "Default");
        Assert.All(placed, w => Assert.True(w.Enabled));
        Assert.True(placed[0].Width < 630);
    }

    [Theory]
    [InlineData("Profile 2", "Profile 2")]
    [InlineData("Profile 9", "Profile 1")] // deleted since
    public void The_first_widget_uses_the_profile_edge_used_last(string lastUsed, string expected)
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, """{"profile":{"last_used":"LAST","info_cache":{"Profile 1":{"name":"A"},"Profile 2":{"name":"B"}}}}""".Replace("LAST", lastUsed));
            Assert.Equal(expected, EdgeWidgets.Core.Launching.EdgeProfiles.Preferred(path));
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData("https://calendar.google.com/calendar/r/day", true)]
    [InlineData("https://mail.google.com/mail/#inbox", true)]
    [InlineData("https://calendar.google.com/calendar/u/1/r/day", false)] // names an account
    [InlineData("https://outlook.live.com/mail/", false)]
    [InlineData("builtin:clock", false)]
    public void New_google_widgets_open_through_the_sign_in_page(string url, bool expected)
    {
        Assert.Equal(expected, GoogleSignIn.AppliesTo(url));
        var w = new WidgetDefinition { Url = url, SignInFirst = true };
        Assert.Equal(expected, w.LaunchUrl.StartsWith("https://accounts.google.com/"));
        if (expected) Assert.EndsWith("continue=" + Uri.EscapeDataString(url), w.LaunchUrl);
        w.SignInFirst = false; // widgets from before, and ones already signed in
        Assert.Equal(BuiltinWidgets.Resolve(url, w.Id), w.LaunchUrl);
    }

    [Theory]
    [InlineData("Sign in - Google Accounts", null, false)]
    [InlineData("accounts.google.com/ServiceLogin?continue=https%3A%2F%2Fcalendar.google.com%2F", null, false)]
    [InlineData("Google Calendar - Tuesday, December 22, 2026", null, true)]
    [InlineData("Google Kalender - Dienstag, 22. Dezember 2026", null, true)]
    [InlineData("Google Calendar", "https://accounts.google.com/v3/signin", false)] // the address wins
    [InlineData("anything", "https://calendar.google.com/calendar/u/0/r/day", true)]
    public void The_app_is_told_apart_from_the_sign_in_page(string title, string? pageUrl, bool expected) =>
        Assert.Equal(expected, GoogleSignIn.HasArrived("https://calendar.google.com/calendar/r/day", title, pageUrl));

    [Fact]
    public void A_widget_never_links_to_another_window_with_the_same_title()
    {
        // The widget is in a profile without the extension; the tab is the same page in another profile.
        var widget = new EdgeWidgets.Core.Bridge.WidgetWindow("w", "Google Calendar", 1000, 50, 525, 700, 1.25);
        EdgeWidgets.Core.Bridge.BridgeTab Tab(int id, int left, int top, int width, int height) =>
            new(id, id, "Google Calendar", "https://calendar.google.com/", "complete", left, top, width, height);
        var own = Tab(1, 800, 40, 420, 560);
        var elsewhere = Tab(2, 200, 40, 420, 560);
        var otherSize = Tab(3, 800, 40, 700, 560);
        Dictionary<string, EdgeWidgets.Core.Bridge.BridgeTab> Match(EdgeWidgets.Core.Bridge.WidgetWindow w, params EdgeWidgets.Core.Bridge.BridgeTab[] tabs) =>
            EdgeWidgets.Core.Bridge.BridgeMatcher.Match(new[] { w }, tabs);

        Assert.Empty(Match(widget, elsewhere, otherSize));
        Assert.Equal(1, Match(widget, elsewhere, otherSize, own)["w"].TabId);
        // Monitors with different scaling: only the size counts.
        Assert.Equal(2, Match(widget with { ComparePosition = false }, elsewhere, otherSize)["w"].TabId);
        // A widget that was just moved keeps its tab until Edge reports the new place.
        Assert.Equal(2, EdgeWidgets.Core.Bridge.BridgeMatcher.Match(new[] { widget }, new[] { elsewhere }, (_, t) => t.TabId == 2)["w"].TabId);
        // Extensions from before 0.12 report no bounds.
        Assert.Equal(4, Match(widget, own with { TabId = 4, Left = null, Top = null, Width = null, Height = null })["w"].TabId);
    }

    [Fact]
    public void A_preset_style_stays_off_other_sites()
    {
        var w = WidgetPreset.All[0].ToDefinition(0, 0, 1);
        Assert.Equal("", w.CssFor("https://accounts.google.com/v3/signin/identifier"));
        Assert.Equal(w.EffectiveCss, w.CssFor("https://calendar.google.com/calendar/u/1/r/week"));
        Assert.Equal(w.EffectiveCss, w.CssFor(null)); // not reported
        // The person's own site may redirect to another address: its CSS stays.
        var own = new WidgetDefinition { Url = "https://example.com/", Css = "nav { display: none; }" };
        Assert.Equal(own.EffectiveCss, own.CssFor("https://www.example.com/home"));
    }

    private const string Release = """
        { "tag_name": "v9.9.0", "html_url": "https://github.com/Dahiatur/W/releases/tag/v9.9.0",
          "assets": [
            { "name": "EdgeWidgets-Setup-9.9.0-self-contained.exe", "browser_download_url": "https://github.com/Dahiatur/W/releases/download/v9.9.0/EdgeWidgets-Setup-9.9.0-self-contained.exe", "digest": "sha256:AAAA" },
            { "name": "EdgeWidgets-Setup-9.9.0.exe", "browser_download_url": "https://github.com/Dahiatur/W/releases/download/v9.9.0/EdgeWidgets-Setup-9.9.0.exe", "digest": "sha256:bbbb" } ] }
        """;

    [Fact]
    public void Both_installers_and_their_checksums_are_read()
    {
        var u = EdgeWidgets.Core.Updates.UpdateChecker.Parse(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(Release)), new Version(0, 13, 0))!;
        Assert.Equal("bbbb", u.InstallerFor(selfContained: false)!.Sha256);
        Assert.Equal("aaaa", u.InstallerFor(selfContained: true)!.Sha256);
        Assert.EndsWith("9.9.0.exe", u.InstallerUrl);
    }

    [Theory]
    [InlineData("https://github.com/Dahiatur/W/releases/download/v1.0.0/EdgeWidgets-Setup-1.0.0.exe", true)]
    [InlineData("http://github.com/Dahiatur/W/releases/download/v1.0.0/x.exe", false)]
    [InlineData("https://github.com/someone/else/releases/download/v1.0.0/x.exe", false)]
    [InlineData("https://evil.example/Dahiatur/W/releases/download/v1.0.0/x.exe", false)]
    public void Only_this_repository_s_release_downloads_are_trusted(string url, bool ok) =>
        Assert.Equal(ok, EdgeWidgets.Core.Updates.UpdateDownloader.IsTrustedUrl(url));

    [Fact]
    public async Task A_download_with_the_wrong_checksum_is_refused_and_deleted()
    {
        var handler = new FixedHandler("hello");
        var dl = new EdgeWidgets.Core.Updates.UpdateDownloader(new HttpClient(handler));
        string dir = Path.Combine(Path.GetTempPath(), "ew-dl-" + Guid.NewGuid().ToString("N"));
        var bad = new EdgeWidgets.Core.Updates.ReleaseInstaller("x.exe", "https://github.com/Dahiatur/W/releases/download/v1/x.exe", "00");
        await Assert.ThrowsAsync<InvalidOperationException>(() => dl.DownloadAsync(bad, dir));
        Assert.False(File.Exists(Path.Combine(dir, "x.exe")));

        string good = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData("hello"u8.ToArray())).ToLowerInvariant();
        string path = await dl.DownloadAsync(bad with { Sha256 = good }, dir);
        Assert.Equal("hello", File.ReadAllText(path));
        Directory.Delete(dir, true);
    }

    [Theory]
    [InlineData("0.12.0", "0.13.0", true)]
    [InlineData("0.11.0", "0.13.0", false)] // 0.11 can't reload itself
    [InlineData("0.13.0", "0.13.0", false)]
    [InlineData(null, "0.13.0", false)]
    public void Only_extensions_that_know_how_are_asked_to_reload(string? running, string installed, bool expected) =>
        Assert.Equal(expected, EdgeWidgets.Core.Bridge.BridgeVersions.ShouldSelfReload(running, installed));

    private sealed class FixedHandler(string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(body) });
    }
}

public sealed class ZeroFourteenTests
{
    [Fact]
    public void Every_preset_has_a_gallery_category_and_site()
    {
        var known = new[] { "Calendar", "Tasks and notes", "Mail", "Music", "Built in" };
        Assert.All(WidgetPreset.All, p =>
        {
            Assert.Contains(p.Category, known);
            Assert.False(string.IsNullOrEmpty(p.Site));
            Assert.DoesNotContain("/", p.Site);
        });
        Assert.Equal("Mail", WidgetPreset.All.First(p => p.Name == "Gmail").Category);
        Assert.Equal("Calendar", WidgetPreset.All.First(p => p.Name == "Outlook Calendar").Category);
        Assert.Equal("Mail", WidgetPreset.All.First(p => p.Name == "Outlook Mail").Category);
        Assert.Equal("Music", WidgetPreset.All.First(p => p.Name == "YouTube Music").Category);
    }

    [Fact]
    public void Theme_defaults_to_system_and_survives_a_save()
    {
        string dir = Path.Combine(Path.GetTempPath(), "ew-theme-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var store = new ConfigStore(Path.Combine(dir, "config.json"));
            var cfg = new EdgeWidgetsConfig();
            Assert.Equal("system", cfg.Theme);
            cfg.Theme = "dark";
            store.Save(cfg);
            Assert.Equal("dark", store.Load(out _).Theme);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void An_old_config_without_a_theme_follows_windows()
    {
        string dir = Path.Combine(Path.GetTempPath(), "ew-theme-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "config.json"), "{ \"version\": 1, \"widgets\": [] }");
            Assert.Equal("system", new ConfigStore(Path.Combine(dir, "config.json")).Load(out _).Theme);
        }
        finally { Directory.Delete(dir, true); }
    }
}

public sealed class ZeroFifteenTests
{
    private static readonly DateTime T0 = new(2026, 12, 22, 9, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Home_is_the_first_page_seen_on_the_widgets_site_after_redirects()
    {
        var t = new EdgeWidgets.Core.Widgets.HomeTracker();
        const string cfg = "https://calendar.google.com/calendar/r/day";
        Assert.False(t.Observe("a", "https://accounts.google.com/signin", cfg)); // sign-in on another site isn't home
        Assert.False(t.Observe("a", "https://calendar.google.com/calendar/u/0/r/day", cfg));
        Assert.False(t.Observe("a", "https://calendar.google.com/calendar/u/0/r/day/", cfg));
        Assert.True(t.Observe("a", "https://calendar.google.com/calendar/u/0/r/eventedit/xyz", cfg));
    }

    [Fact]
    public void A_widget_goes_home_only_after_the_idle_time_and_using_it_restarts_the_clock()
    {
        var t = new EdgeWidgets.Core.Widgets.HomeTracker();
        const string cfg = "https://mail.google.com/mail/#inbox";
        const string away = "https://mail.google.com/mail/#inbox/FMfcgz";
        t.Observe("g", cfg, cfg);
        Assert.False(t.ShouldGoHome("g", away, cfg, 5, T0));                 // first seen away: clock starts
        Assert.False(t.ShouldGoHome("g", away, cfg, 5, T0.AddMinutes(4)));
        t.MarkUsed("g", T0.AddMinutes(4));
        Assert.False(t.ShouldGoHome("g", away, cfg, 5, T0.AddMinutes(8)));
        Assert.True(t.ShouldGoHome("g", away, cfg, 5, T0.AddMinutes(9)));
        Assert.False(t.ShouldGoHome("g", cfg, cfg, 5, T0.AddMinutes(30)));   // at home: nothing to do
        Assert.False(t.ShouldGoHome("g", away, cfg, 0, T0.AddMinutes(60)));  // 0 = off
    }

    [Fact]
    public void Undo_and_redo_walk_the_layout_history()
    {
        var a = new Dictionary<string, System.Drawing.Rectangle> { ["w"] = new(0, 0, 100, 100) };
        var b = new Dictionary<string, System.Drawing.Rectangle> { ["w"] = new(50, 0, 100, 100) };
        var c = new Dictionary<string, System.Drawing.Rectangle> { ["w"] = new(50, 70, 100, 100) };
        var h = new LayoutHistory(a);
        Assert.False(h.CanUndo);
        h.Push(a); // before moving to b
        h.Push(b); // before moving to c
        Assert.Equal(b["w"], h.Undo(c)!["w"]);
        Assert.Equal(a["w"], h.Undo(b)!["w"]);
        Assert.Null(h.Undo(a));
        Assert.Equal(b["w"], h.Redo(a)!["w"]);
        h.Push(b); // a new move drops the redo steps
        Assert.False(h.CanRedo);
        Assert.Equal(a["w"], h.Start["w"]);
    }

    [Fact]
    public void Tidy_up_stacks_widgets_in_columns_from_the_right_without_overlap()
    {
        var wa = new System.Drawing.Rectangle(0, 0, 1920, 1140);
        var rects = new Dictionary<string, System.Drawing.Rectangle>
        {
            ["a"] = new(1300, 300, 500, 600),
            ["b"] = new(900, 50, 400, 400),
            ["c"] = new(200, 700, 400, 500),
        };
        var t = LayoutTools.Tidy(rects, wa, 1.25);
        Assert.Equal(1920 - 30, t["a"].Right);   // 24 px margin at 125%
        Assert.Equal(30, t["a"].Top);
        Assert.All(t, kv => Assert.Equal(rects[kv.Key].Size, kv.Value.Size));
        Assert.All(t, kv => Assert.True(wa.Contains(kv.Value)));
        var list = t.Values.ToList();
        for (int i = 0; i < list.Count; i++)
            for (int j = i + 1; j < list.Count; j++)
                Assert.False(list[i].IntersectsWith(list[j]));
    }

    [Fact]
    public void Guides_show_edges_that_line_up()
    {
        static EdgeWidgets.Core.Native.NativeMethods.RECT R(int l, int t, int r, int b) => new() { Left = l, Top = t, Right = r, Bottom = b };
        var (xs, ys) = LayoutTools.Guides(R(100, 200, 300, 400), new[] { R(100, 500, 250, 700), R(400, 200, 500, 300) }, R(0, 0, 1920, 1140));
        Assert.Contains(100, xs);
        Assert.Contains(200, ys);
        Assert.DoesNotContain(250, xs);
        Assert.DoesNotContain(0, xs);
    }

    [Fact]
    public void Navigate_message_and_home_setting_serialize()
    {
        var json = EdgeWidgets.Core.Bridge.BridgeMessage.Navigate(7, "https://tasks.google.com/").Serialize();
        Assert.Contains("\"type\":\"navigate\"", json);
        Assert.Contains("\"tabId\":7", json);
        Assert.Contains("\"url\":\"https://tasks.google.com/\"", json);
        var cfg = new EdgeWidgetsConfig();
        Assert.True(cfg.HoverButton);
        Assert.Equal(0, new WidgetDefinition().HomeAfterMinutes);
    }
}

public sealed class ZeroSixteenTests
{
    private static EdgeWidgetsConfig Three()
    {
        var cfg = new EdgeWidgetsConfig();
        cfg.Widgets.Add(new WidgetDefinition { Id = "a", Name = "A", Url = "https://a.example/", X = 10, Y = 10, Width = 400, Height = 500 });
        cfg.Widgets.Add(new WidgetDefinition { Id = "b", Name = "B", Url = "https://b.example/", X = 600, Y = 10, Width = 300, Height = 300 });
        cfg.Widgets.Add(new WidgetDefinition { Id = "c", Name = "C", Url = "https://c.example/", X = 900, Y = 10, Width = 300, Height = 300 });
        return cfg;
    }

    [Fact]
    public void Stacking_shares_the_spot_and_shows_one_widget_at_a_time()
    {
        var cfg = Three();
        string name = WidgetStacks.Join(cfg, cfg.Widgets[1], cfg.Widgets[0]);
        Assert.Equal("Stack 1", name);
        Assert.Equal((10, 10, 400, 500), (cfg.Widgets[1].X, cfg.Widgets[1].Y, cfg.Widgets[1].Width, cfg.Widgets[1].Height));
        Assert.Equal(new[] { "a" }, WidgetStacks.Parked(cfg));          // b, just stacked, is showing
        WidgetStacks.Join(cfg, cfg.Widgets[2], cfg.Widgets[0]);
        Assert.Equal("Stack 1", cfg.Widgets[2].Stack);
        Assert.Equal(new[] { "a", "b" }, WidgetStacks.Parked(cfg).OrderBy(x => x));
        Assert.Equal("a", WidgetStacks.Next(cfg, "Stack 1"));             // c -> wraps to a
        Assert.Equal("b", WidgetStacks.Next(cfg, "Stack 1"));
        Assert.Equal("a", WidgetStacks.Next(cfg, "Stack 1", -1));
    }

    [Fact]
    public void A_hidden_member_does_not_count_and_a_stack_of_one_dissolves()
    {
        var cfg = Three();
        WidgetStacks.Join(cfg, cfg.Widgets[1], cfg.Widgets[0]);
        cfg.Widgets[1].Enabled = false;
        Assert.Empty(WidgetStacks.Parked(cfg));                            // only one shown member left
        cfg.Widgets[1].Enabled = true;
        WidgetStacks.Leave(cfg, cfg.Widgets[1]);
        Assert.Equal("", cfg.Widgets[0].Stack);
        Assert.Empty(cfg.StackShown);
    }

    [Fact]
    public void Moving_one_stacked_widget_moves_the_rest()
    {
        var cfg = Three();
        WidgetStacks.Join(cfg, cfg.Widgets[1], cfg.Widgets[0]);
        (cfg.Widgets[1].X, cfg.Widgets[1].Y) = (700, 300);
        WidgetStacks.SyncGeometry(cfg, cfg.Widgets[1]);
        Assert.Equal((700, 300), (cfg.Widgets[0].X, cfg.Widgets[0].Y));
        Assert.Equal((900, 10), (cfg.Widgets[2].X, cfg.Widgets[2].Y));     // not in the stack
    }

    [Fact]
    public void Part_of_page_css_keeps_only_the_picked_element()
    {
        var css = WidgetFocus.Css("#chart > div:nth-of-type(2)", "rgb(32, 33, 36)");
        Assert.Contains("html:has(#chart > div:nth-of-type(2)) body * { visibility: hidden !important; }", css);
        Assert.Contains("html:has(#chart > div:nth-of-type(2)) #chart > div:nth-of-type(2) * { visibility: visible !important; }", css);
        Assert.Contains("background-color: rgb(32, 33, 36) !important", css);
        Assert.Equal("", WidgetFocus.Css("", ""));
        Assert.Equal("", WidgetFocus.Css("div } body { display:none", ""));  // can't break out of the rule
        Assert.Contains("background-color: Canvas", WidgetFocus.Css("main", "red; } x {"));
        var def = new WidgetDefinition { Css = "header { display: none !important; }", FocusSelector = "main" };
        Assert.StartsWith("header { display: none !important; }", def.EffectiveCss);
        Assert.Contains("html:has(main) main *", def.EffectiveCss);
    }

    [Fact]
    public void Apply_and_pick_messages_carry_look_and_selector()
    {
        var apply = EdgeWidgets.Core.Bridge.BridgeMessage.Apply(3, 0.8, "x{}", "dark").Serialize();
        Assert.Contains("\"look\":\"dark\"", apply);
        var pick = EdgeWidgets.Core.Bridge.BridgeMessage.Pick(3, "pick-1").Serialize();
        Assert.Contains("\"type\":\"pick\"", pick);
        var back = EdgeWidgets.Core.Bridge.BridgeMessage.Parse("{\"type\":\"picked\",\"requestId\":\"pick-1\",\"selector\":\"#main\",\"background\":\"rgb(1, 2, 3)\"}")!;
        Assert.Equal("#main", back.Selector);
        Assert.Equal("rgb(1, 2, 3)", back.Background);
    }
}

public sealed class CalendarFillTests
{
    private const string OldCalendarCss =
        "header[role=\"banner\"] { display: none !important; }\n" +
        "[aria-label=\"Create\"], [aria-label=\"Show side panel\"], [aria-label=\"Hide side panel\"] { display: none !important; }\n";

    [Fact]
    public void Old_calendar_style_is_upgraded_on_load()
    {
        var cfg = new EdgeWidgetsConfig();
        cfg.Widgets.Add(new WidgetDefinition { Id = "c", Url = "https://calendar.google.com/calendar/r/day", Css = OldCalendarCss.Replace("\n", "\r\n  ") });
        ConfigStore.Normalize(cfg);
        Assert.Equal(WidgetPreset.CalendarCss, cfg.Widgets[0].Css);
        Assert.Contains("[role=\"main\"]", cfg.Widgets[0].Css);
    }

    [Fact]
    public void Edited_or_other_styles_are_left_alone()
    {
        string edited = OldCalendarCss + "body { font-size: 12px; }\n";
        Assert.Equal(edited, WidgetPreset.UpgradeCss(edited));
        Assert.Equal(WidgetPreset.GmailCss, WidgetPreset.UpgradeCss(WidgetPreset.GmailCss));
        string oldGmail = WidgetPreset.GmailCss.Replace(
            "div[role=\"main\"] { position: fixed !important; inset: 0 !important; width: auto !important; max-width: none !important; height: auto !important; margin: 0 !important; border-radius: 0 !important; }",
            "div[role=\"main\"] { width: 100vw !important; max-width: 100vw !important; height: 100vh !important; }");
        Assert.NotEqual(oldGmail, WidgetPreset.GmailCss);
        Assert.Equal(WidgetPreset.GmailCss, WidgetPreset.UpgradeCss(oldGmail));
        Assert.Equal("", WidgetPreset.UpgradeCss(null));
        Assert.Equal(WidgetPreset.CalendarCss, WidgetPreset.UpgradeCss(WidgetPreset.CalendarCss));
    }
}

public sealed class ZeroSeventeenTests
{
    private static DateTime At(DayOfWeek day, int h, int m = 0)
    {
        var d = new DateTime(2026, 12, 20); // a Sunday
        return d.AddDays(((int)day - (int)d.DayOfWeek + 7) % 7).AddHours(h).AddMinutes(m);
    }

    [Fact]
    public void Time_window_daytime_and_past_midnight()
    {
        Assert.True(TimeWindow.Contains("09:00", "17:00", "", At(DayOfWeek.Monday, 9)));
        Assert.False(TimeWindow.Contains("09:00", "17:00", "", At(DayOfWeek.Monday, 17)));
        Assert.False(TimeWindow.Contains("9:00", "17:00", "Mon,Tue", At(DayOfWeek.Saturday, 10)));
        // 22:00-07:00 on Friday: Friday night and early Saturday, not early Friday.
        Assert.True(TimeWindow.Contains("22:00", "07:00", "Fri", At(DayOfWeek.Friday, 23)));
        Assert.True(TimeWindow.Contains("22:00", "07:00", "Fri", At(DayOfWeek.Saturday, 6, 59)));
        Assert.False(TimeWindow.Contains("22:00", "07:00", "Fri", At(DayOfWeek.Friday, 6)));
        Assert.True(TimeWindow.Contains("00:00", "00:00", "Sun", At(DayOfWeek.Sunday, 15)));
        Assert.False(TimeWindow.Contains("", "", "", At(DayOfWeek.Sunday, 15)));
        Assert.Null(TimeWindow.ParseTime("25:00"));
        Assert.Equal("Mon,Wed,Sun", TimeWindow.FormatDays(TimeWindow.ParseDays("sun, Monday;wed, nonsense")));
    }

    [Fact]
    public void Layout_rules_pick_the_most_specific_fit()
    {
        var cfg = new EdgeWidgetsConfig();
        cfg.Layouts.Add(new SavedLayout { Name = "Home" });
        cfg.Layouts.Add(new SavedLayout { Name = "Work", AutoFrom = "09:00", AutoTo = "17:00", AutoDays = "Mon,Tue,Wed,Thu,Fri" });
        cfg.Layouts.Add(new SavedLayout { Name = "Docked work", AutoFrom = "09:00", AutoTo = "17:00", AutoDays = "Mon,Tue,Wed,Thu,Fri", AutoMonitors = 2 });
        cfg.Layouts.Add(new SavedLayout { Name = "Laptop", AutoMonitors = 1 });

        Assert.Equal("Work", LayoutRules.Choose(cfg, At(DayOfWeek.Tuesday, 10), 3)?.Name);
        Assert.Equal("Docked work", LayoutRules.Choose(cfg, At(DayOfWeek.Tuesday, 10), 2)?.Name);
        Assert.Equal("Laptop", LayoutRules.Choose(cfg, At(DayOfWeek.Saturday, 10), 1)?.Name);
        Assert.Null(LayoutRules.Choose(cfg, At(DayOfWeek.Saturday, 10), 2));
        Assert.Equal("Mon,Tue,Wed,Thu,Fri 09:00-17:00, 2 monitors", LayoutRules.Describe(cfg.Layouts[2]));
        Assert.Equal("", LayoutRules.Describe(cfg.Layouts[0]));
    }

    [Fact]
    public void Updating_a_layout_keeps_its_rule_and_place()
    {
        var cfg = new EdgeWidgetsConfig();
        cfg.Widgets.Add(new WidgetDefinition { Id = "a", Url = "https://a.example/" });
        cfg.Layouts.Add(new SavedLayout { Name = "Work", AutoMonitors = 2, AutoFrom = "08:00" });
        cfg.Layouts.Add(new SavedLayout { Name = "Home" });
        SavedLayout.SaveCurrent(cfg, "work");
        Assert.Equal("work", cfg.Layouts[0].Name);
        Assert.Equal(2, cfg.Layouts[0].AutoMonitors);
        Assert.Equal("08:00", cfg.Layouts[0].AutoFrom);
        Assert.Single(cfg.Layouts[0].Items);
    }

    [Fact]
    public void Quiet_mode_by_hand_or_by_hours()
    {
        var cfg = new EdgeWidgetsConfig { QuietFrom = "22:00", QuietTo = "07:00" };
        Assert.True(QuietMode.IsQuiet(cfg, At(DayOfWeek.Monday, 23)));
        Assert.False(QuietMode.IsQuiet(cfg, At(DayOfWeek.Monday, 12)));
        cfg.Quiet = true;
        Assert.True(QuietMode.IsQuiet(cfg, At(DayOfWeek.Monday, 12)));
        Assert.False(QuietMode.InQuietHours(new EdgeWidgetsConfig { QuietDays = "Mon" }, At(DayOfWeek.Monday, 12)));
    }

    [Fact]
    public void Builtin_addresses_resolve_to_the_page_with_the_widget_id()
    {
        BuiltinWidgets.Folder = @"C:\Program Files\EdgeWidgets\builtin";
        Assert.True(BuiltinWidgets.IsBuiltin("builtin:Clock"));
        Assert.False(BuiltinWidgets.IsBuiltin("builtin:weather"));
        Assert.Equal("file:///C:/Program%20Files/EdgeWidgets/builtin/notes.html?id=ab%2012", BuiltinWidgets.Resolve("builtin:notes", "ab 12"));
        Assert.EndsWith("clock.html?id=x&hour24=1", BuiltinWidgets.Resolve("builtin:clock?hour24=1", "x"));
        Assert.Equal("https://a.example/", BuiltinWidgets.Resolve("https://a.example/", "x"));

        Assert.True(WidgetAddress.TryNormalize("builtin:countdown", out var u));
        Assert.Equal("Countdown", WidgetAddress.SuggestName(u));
        Assert.Equal("Photo", WidgetPreset.ForUrl("builtin:photo")?.Name);
        Assert.Equal("Built in", WidgetPreset.ForUrl("builtin:clock")?.Category);
        Assert.Equal("Google Calendar (day)", WidgetPreset.ForUrl("https://calendar.google.com/calendar/u/0/r/day")?.Name);
    }
}
