using System.Diagnostics;
using EdgeWidgets.Core.Config;
using EdgeWidgets.Core.Diagnostics;
using EdgeWidgets.Core.Launching;
using EdgeWidgets.Core.Widgets;
using EdgeWidgets.Core.Windows;
using Microsoft.Win32;
using static EdgeWidgets.Core.Native.NativeMethods;

namespace EdgeWidgets.App;

/// <summary>
/// The widget manager: tray icon, settings window, edit mode, the supervisor tick and live reload
/// of config.json. Widgets are locked except in edit mode.
/// </summary>
internal sealed class TrayApp : ApplicationContext
{
    private readonly ConfigStore _store;
    private readonly FileLog _log;
    private readonly LogLevel? _cliLogLevel;
    private readonly string _logDir;
    private readonly WidgetSupervisor _supervisor;
    private readonly CompanionBridge _bridge;
    private readonly NotifyIcon _tray;
    private readonly ContextMenuStrip _menu = new();
    private readonly System.Windows.Forms.Timer _tick;
    private readonly System.Windows.Forms.Timer _clipTick;
    private readonly System.Windows.Forms.Timer _scheduleTick;
    private readonly System.Windows.Forms.Timer _reloadDebounce;
    private readonly System.Windows.Forms.Timer _displayDebounce;
    private readonly EventHandler _onDisplayChanged;
    private readonly PowerModeChangedEventHandler _onPowerModeChanged;
    private readonly System.Windows.Forms.Timer _resumeDelay;
    private readonly ShellMessageWindow _shellWindow;
    private readonly FileSystemWatcher _watcher;
    private readonly List<EditOverlay> _overlays = new();
    private MainWindow? _manager;
    private DateTime _ignoreFileChangesUntil;

    public EdgeWidgetsConfig Config { get; private set; }

    public TrayApp(string configPath, bool showManager, FileLog? log = null, LogLevel? cliLogLevel = null)
    {
        _store = new ConfigStore(configPath);
        _logDir = Path.Combine(Path.GetDirectoryName(configPath)!, "logs");
        _log = log ?? new FileLog(Path.Combine(_logDir, "edgewidgets.log"), cliLogLevel ?? LogLevel.Info);
        _cliLogLevel = cliLogLevel;

        Config = LoadConfig(createIfEmpty: true) ?? new EdgeWidgetsConfig();
        ApplyConfiguredLogLevel(Config);

        IBrowserLauncher launcher = new EdgeLauncher();
        if (launcher.ExecutablePath is null)
        {
            _log.Error("Microsoft Edge executable was not found.");
            MessageBox.Show("Microsoft Edge was not found.", "EdgeWidgets", MessageBoxButtons.OK, MessageBoxIcon.Error);
            throw new InvalidOperationException("Edge not found");
        }

        var monitors = MonitorLayout.QueryAll();
        LogStartupHeader(configPath, launcher, monitors);

        _supervisor = new WidgetSupervisor(launcher, _store.Scope, (lvl, m) => _log.Write(lvl, m));
        _bridge = new CompanionBridge(_store.Scope, _supervisor, () => Config, _log);
        _bridge.AddWidgetRequested += AddFromExtension;
        StartExtensionVersionCheck();

        _menu.Opening += (_, _) => BuildMenu();
        BuildMenu();
        _tray = new NotifyIcon { Icon = AppIcon.Create(), Text = "EdgeWidgets", ContextMenuStrip = _menu, Visible = true };
        _tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowManager(); };

        _reloadDebounce = new System.Windows.Forms.Timer { Interval = 600 };
        _reloadDebounce.Tick += (_, _) =>
        {
            _reloadDebounce.Stop();
            try { Reload(); }
            catch (Exception ex) { _log.Error("Config reload error", ex); }
        };
        _watcher = new FileSystemWatcher(Path.GetDirectoryName(configPath)!, Path.GetFileName(configPath))
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
            EnableRaisingEvents = true,
        };
        var ui = SynchronizationContext.Current!;
        void Changed() => ui.Post(_ =>
        {
            try
            {
                if (DateTime.UtcNow < _ignoreFileChangesUntil) return; // our own save
                _reloadDebounce.Stop();
                _reloadDebounce.Start();
            }
            catch (Exception ex) { _log.Error("FileSystemWatcher callback error", ex); }
        }, null);
        _watcher.Changed += (_, _) => Changed();
        _watcher.Created += (_, _) => Changed();
        _watcher.Renamed += (_, _) => Changed();

        foreach (var w in Config.Widgets) MonitorLayout.StampBaselineIfMissing(w, monitors);

        _supervisor.Apply(Config);
        ApplyStacks();
        _tick = new System.Windows.Forms.Timer { Interval = 1000 };
        _tick.Tick += (_, _) =>
        {
            try { _supervisor.Tick(); CheckSignedIn(); ApplyPendingZoom(); }
            catch (Exception ex) { _log.Error("Supervisor tick error", ex); }
        };
        _tick.Start();
        // Chromium drops our window region when it resizes; catch that within a frame or two.
        _clipTick = new System.Windows.Forms.Timer { Interval = 100 };
        _clipTick.Tick += (_, _) =>
        {
            try { _supervisor.EnsureClips(); }
            catch (Exception ex) { _log.Error("EnsureClips error", ex); }
        };
        _clipTick.Start();
        // Quiet hours and automatic layouts (W5, W6): checked twice a minute.
        _scheduleTick = new System.Windows.Forms.Timer { Interval = 30_000 };
        _scheduleTick.Tick += (_, _) =>
        {
            try { CheckSchedules(); }
            catch (Exception ex) { _log.Error("schedule check error", ex); }
        };
        _scheduleTick.Start();
        try { CheckSchedules(); }
        catch (Exception ex) { _log.Error("schedule check error", ex); }
        _displayDebounce = new System.Windows.Forms.Timer { Interval = 300 };
        _displayDebounce.Tick += (_, _) =>
        {
            _displayDebounce.Stop();
            try { HandleDisplayChanged(); }
            catch (Exception ex) { _log.Error("Display change handler error", ex); }
        };
        _onDisplayChanged = (_, _) => ui.Post(_ =>
        {
            try
            {
                _displayDebounce.Stop();
                _displayDebounce.Start();
            }
            catch (Exception ex) { _log.Error("DisplaySettingsChanged post error", ex); }
        }, null);
        SystemEvents.DisplaySettingsChanged += _onDisplayChanged;
        _resumeDelay = new System.Windows.Forms.Timer { Interval = 15_000 };
        _resumeDelay.Tick += (_, _) =>
        {
            _resumeDelay.Stop();
            try
            {
                int n = _bridge.ReloadAll();
                _log.Info(n > 0 ? $"woke from sleep: refreshed {n} widget(s) in the background"
                                : "woke from sleep: no widgets linked to the extension, nothing refreshed");
            }
            catch (Exception ex) { _log.Error("resume refresh error", ex); }
        };
        _onPowerModeChanged = (_, e) =>
        {
            if (e.Mode != PowerModes.Resume) return;
            ui.Post(_ =>
            {
                // Give Wi-Fi a moment to reconnect before reloading.
                _resumeDelay.Stop();
                _resumeDelay.Start();
            }, null);
        };
        SystemEvents.PowerModeChanged += _onPowerModeChanged;
        _shellWindow = new ShellMessageWindow(_store.Scope, OnExplorerRestarted, () => Quit(closeWidgetsOverride: true));
        ListenForShowSignal();
        _hoverButton = new HoverButton(this, () => _supervisor.Hosts, () => Config.HoverButton);
        _homeTick = new System.Windows.Forms.Timer { Interval = 15_000 };
        _homeTick.Tick += (_, _) => { try { CheckHome(); } catch (Exception ex) { _log.Error("home check failed", ex); } };
        _homeTick.Start();
        _shellWindow.HotkeyPressed = () =>
        {
            try { _supervisor.Peek(); }
            catch (Exception ex) { _log.Error("Peek error", ex); }
        };
        ApplyHotkey();
        StartUpdateChecks();
        _tray.BalloonTipClicked += (_, _) =>
        {
            if (_balloonIsExtension) ShowExtensionSetup();
            else OfferUpdate();
        };
        _supervisor.Tick();

        if (_firstRun)
        {
            var once = new System.Windows.Forms.Timer { Interval = 800 };
            once.Tick += (_, _) => { once.Dispose(); ShowWelcome(); };
            once.Start();
        }
        else if (showManager || Config.Widgets.Count == 0) ShowManager();
    }

    private bool _firstRun;

    /// <summary>The first-run guide: profile, widgets placed for you, then the extension guide.</summary>
    private void ShowWelcome()
    {
        using var dlg = new WelcomeDialog(EdgeProfiles.Read());
        if (dlg.ShowDialog() != DialogResult.OK || dlg.Picks.Count == 0)
        {
            _log.Info("welcome guide skipped");
            ShowManager();
            return;
        }
        var mon = MonitorLayout.Primary(MonitorLayout.QueryAll());
        var wa = mon.WorkingArea;
        var placed = FirstRun.Place(dlg.Picks, Rectangle.FromLTRB(wa.Left, wa.Top, wa.Right, wa.Bottom), mon.Scale, mon.DeviceName, mon.Dpi, dlg.Profile.Directory);
        Config.Widgets.AddRange(placed);
        _log.Info($"welcome guide: added {placed.Count} widget(s) for profile {dlg.Profile.Directory}");
        if (dlg.StartWithWindows) SetAutostart(true);
        Commit();
        foreach (var w in placed)
            if (w.Enabled && Math.Abs(w.Zoom - 1.0) > 0.001) _pendingZoom.Add(w.Id);
        if (dlg.SetUpExtension) ShowExtensionSetup();
        int hidden = placed.Count(w => !w.Enabled);
        string note = hidden == 0 ? "" : $" {hidden} didn't fit on the screen and {(hidden == 1 ? "is" : "are")} hidden; you can show {(hidden == 1 ? "it" : "them")} in the manager.";
        _tray.ShowBalloonTip(6000, "EdgeWidgets", "Your widgets are opening." + note + " Right-click this icon for Settings, Edit layout and more.", ToolTipIcon.Info);
    }

    private void Log(string m) => _log.Info(m);

    private string? _registeredHotkey;

    // ---------- update check ----------

    private static readonly Version CurrentVersion =
        typeof(TrayApp).Assembly.GetName().Version ?? new Version(0, 0, 0);
    private readonly EdgeWidgets.Core.Updates.UpdateChecker _updates = new();
    private System.Windows.Forms.Timer? _updateTimer;
    private EdgeWidgets.Core.Updates.AvailableUpdate? _available;
    private string? _notifiedTag;

    /// <summary>First check a minute after start, then once a day.</summary>
    private System.Windows.Forms.Timer? _extensionCheck;
    private string? _extensionWarned;
    private bool _balloonIsExtension;

    /// <summary>Tells the user once when Edge still runs an older copy of the extension.</summary>
    private void StartExtensionVersionCheck()
    {
        _extensionCheck = new System.Windows.Forms.Timer { Interval = 15_000 };
        _extensionCheck.Tick += (_, _) =>
        {
            var old = _bridge.OutdatedVersion;
            if (old is null || old == _extensionWarned) return;
            _extensionWarned = old;
            _log.Warn($"Edge is running companion extension {old}; {_bridge.ExpectedVersion} is installed");
            _balloonIsExtension = true;
            _tray.ShowBalloonTip(8000, "Reload the EdgeWidgets extension",
                "EdgeWidgets was updated, but Edge still runs the old extension. In edge://extensions, click Reload on EdgeWidgets companion.",
                ToolTipIcon.Info);
        };
        _extensionCheck.Start();
    }

    private void StartUpdateChecks()
    {
        _updateTimer = new System.Windows.Forms.Timer { Interval = 60_000 };
        _updateTimer.Tick += async (_, _) =>
        {
            _updateTimer.Interval = 24 * 60 * 60 * 1000;
            if (Config.CheckForUpdates) await CheckForUpdatesAsync(userAsked: false);
        };
        _updateTimer.Start();
    }

    private async Task CheckForUpdatesAsync(bool userAsked)
    {
        try
        {
            _available = await _updates.CheckAsync(CurrentVersion);
            if (_available is null)
            {
                _log.Info($"update check: {EdgeWidgets.Core.Updates.UpdateChecker.Normalize(CurrentVersion)} is the latest");
                if (userAsked)
                    MessageBox.Show($"You have the latest version ({EdgeWidgets.Core.Updates.UpdateChecker.Normalize(CurrentVersion)}).",
                        "EdgeWidgets", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            _log.Info($"update check: {_available.Tag} is available");
            if (userAsked) OfferUpdate();
            else if (_notifiedTag != _available.Tag)
            {
                _notifiedTag = _available.Tag;
                _balloonIsExtension = false;
            _tray.ShowBalloonTip(8000, "EdgeWidgets update",
                    $"Version {_available.Version} is available. Open the tray menu to download it.", ToolTipIcon.Info);
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"update check failed: {ex.Message}");
            if (userAsked)
                MessageBox.Show("Couldn't check for updates: " + ex.Message, "EdgeWidgets",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void OfferUpdate()
    {
        if (_available is not { } u) return;
        bool selfContained = File.Exists(Path.Combine(AppContext.BaseDirectory, "coreclr.dll"));
        var installer = u.InstallerFor(selfContained);
        using var dlg = new UpdateDialog(u, EdgeWidgets.Core.Updates.UpdateChecker.Normalize(CurrentVersion), installer);
        if (dlg.ShowDialog() != DialogResult.OK || dlg.DownloadedInstaller is not { } setup)
        {
            if (dlg.OpenReleasePage) Open(u.PageUrl);
            return;
        }
        _log.Info($"installing update {u.Version} from {setup}");
        try
        {
            // /restart=1 makes the installer start the new version when it's done (see EdgeWidgets.iss).
            Process.Start(new ProcessStartInfo(setup, "/SILENT /SUPPRESSMSGBOXES /NORESTART /restart=1") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _log.Error("couldn't start the installer", ex);
            MessageBox.Show("Couldn't start the installer: " + ex.Message, "EdgeWidgets update", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        Quit(closeWidgetsOverride: false); // widgets stay open; the new version adopts them
    }

    /// <summary>
    /// Registers the peek shortcut from the config (again only if it changed). Returns a message
    /// for the person when the shortcut can't be used, else null.
    /// </summary>
    private string? ApplyHotkey()
    {
        string wanted = Config.PeekHotkey ?? "";
        if (wanted == _registeredHotkey) return null;
        _registeredHotkey = wanted;
        if (!Hotkey.TryParse(wanted, out var hk, out string? error))
        {
            _shellWindow.SetHotkey(null);
            if (error is not null) { _log.Warn($"peekHotkey: {error}; no shortcut registered"); return $"The shortcut isn't valid: {error}."; }
            _log.Info("peek shortcut is off");
            return null;
        }
        if (_shellWindow.SetHotkey(hk)) { _log.Info($"peek shortcut: {hk}"); return null; }
        _log.Warn($"peek shortcut {hk} is already used by another app; set another one in peekHotkey");
        return $"{hk} is already used by another app. Pick another shortcut.";
    }

    /// <summary>Turns the peek shortcut off while the settings window records a new one.</summary>
    public void SuspendHotkey(bool suspend)
    {
        if (suspend) { _shellWindow.SetHotkey(null); _registeredHotkey = null; }
        else ApplyHotkey();
    }

    public string ConfigPath => _store.Path;
    public string LogFolder => _logDir;
    public bool LogLevelFromCommandLine => _cliLogLevel is not null;

    /// <summary>Sets the peek shortcut ("" for none). Returns a warning for the person, or null when it works.</summary>
    public string? SetPeekHotkey(string hotkey)
    {
        Config.PeekHotkey = hotkey.Length == 0 ? "none" : hotkey;
        Save(Config);
        _registeredHotkey = null; // register again now, so a clash is reported right away
        return ApplyHotkey();
    }

    public void SetCloseWidgetsOnExit(bool on) { Config.CloseWidgetsOnExit = on; Save(Config); }

    public void SetHoverButton(bool on) { Config.HoverButton = on; Save(Config); }

    public void SetCheckForUpdates(bool on)
    {
        bool turnedOn = on && !Config.CheckForUpdates;
        Config.CheckForUpdates = on;
        Save(Config);
        if (turnedOn) _ = CheckForUpdatesAsync(userAsked: false);
    }

    public void SetLogLevel(string level)
    {
        Config.LogLevel = level;
        Save(Config);
        ApplyConfiguredLogLevel(Config);
    }

    /// <summary>Saves the look and reopens the manager so it's drawn in it.</summary>
    public void SetTheme(string theme)
    {
        Config.Theme = theme;
        Save(Config);
        Theme.Apply(theme);
        _log.Info($"theme: {theme}");
    }

    /// <summary>The widget's window and the frame around its page, while it's running.</summary>
    public (IntPtr Hwnd, EdgeWidgets.Core.Windows.Insets Insets)? RunningWindow(string id)
    {
        var h = _supervisor.Get(id);
        return h is { State: WidgetState.Running } && IsWindow(h.Hwnd) ? (h.Hwnd, h.ContentInsets) : null;
    }

    /// <summary>"ok", "warn" or "off", for the status light on a widget card.</summary>
    public string HealthOf(string id)
    {
        var def = Config.Widgets.FirstOrDefault(w => w.Id == id);
        if (def is null || !def.Enabled) return "off";
        if (_bridge.HasFailed(id)) return "warn";
        return _supervisor.Get(id)?.State == WidgetState.Running ? "ok" : "warn";
    }

    public bool ExtensionConnected => _bridge.IsConnected;
    public string? ExtensionOutdated => _bridge.OutdatedVersion;
    public IReadOnlyList<(string Profile, bool Connected)> ExtensionProfiles => _bridge.ProfileStatus();

    public Task CheckForUpdatesNow() => CheckForUpdatesAsync(userAsked: true);
    public void OpenConfigFile() => Open(_store.Path);
    public void OpenLogFolder() => Open(_logDir);
    public void BackUpToFile() => BackUp();
    public void RestoreFromFile() => Restore();

    /// <summary>The peek shortcut as text for the menu, or null if none is active.</summary>
    private string? ActiveHotkeyText => _shellWindow?.ActiveHotkey?.ToString();

    private void ApplyConfiguredLogLevel(EdgeWidgetsConfig cfg)
    {
        if (_cliLogLevel is not null) return;
        if (LogLevelParser.TryParse(cfg.LogLevel, out var level))
            _log.MinimumLevel = level;
    }

    private void LogStartupHeader(string configPath, IBrowserLauncher launcher, IReadOnlyList<MonitorSnapshot> monitors)
    {
        var ver = typeof(TrayApp).Assembly.GetName().Version?.ToString() ?? "0.0.0";
        string arch = Environment.Is64BitOperatingSystem ? "x64" : "x86";
        _log.Info($"--- EdgeWidgets {ver} starting | OS {Environment.OSVersion.VersionString} ({arch}) | .NET {Environment.Version}");
        _log.Info($"Browser: {launcher.Name} {launcher.Version ?? "unknown"} ({launcher.ExecutablePath})");
        _log.Info($"Config: {configPath} (scope {_store.Scope}) | LogLevel: {_log.MinimumLevel}");
        for (int i = 0; i < monitors.Count; i++)
        {
            var m = monitors[i];
            _log.Info($"Monitor {i + 1}: {m.DeviceName} bounds={m.Bounds} work={m.WorkingArea} dpi={m.Dpi} ({(int)Math.Round(m.Scale * 100)}%) primary={m.IsPrimary}");
        }
    }

    // ---------- config ----------

    private EdgeWidgetsConfig? LoadConfig(bool createIfEmpty)
    {
        EdgeWidgetsConfig cfg;
        try
        {
            cfg = _store.Load(out var warning);
            if (warning is not null) _log.Warn(warning);
        }
        catch (Exception ex)
        {
            _log.Error($"config error: {ex.Message}");
            _tray?.ShowBalloonTip(5000, "EdgeWidgets", $"config.json has an error and was not applied:\n{ex.Message}", ToolTipIcon.Error);
            return null;
        }
        if (createIfEmpty && !File.Exists(_store.Path) && cfg.Widgets.Count == 0)
        {
            _firstRun = true; // the welcome guide picks the widgets
            Save(cfg);
            Log($"created {_store.Path}; first run");
        }
        return cfg;
    }

    private void Save(EdgeWidgetsConfig cfg)
    {
        _ignoreFileChangesUntil = DateTime.UtcNow.AddSeconds(2);
        _store.Save(cfg);
    }

    /// <summary>Saves the current config and brings the widgets in line with it.</summary>
    private void Commit()
    {
        Save(Config);
        _supervisor.Apply(Config);
        ApplyStacks();
        _bridge.Rematch();
        _manager?.Fill();
    }

    // ---------- layouts ----------

    private ToolStripMenuItem BuildLayoutsMenu()
    {
        var menu = new ToolStripMenuItem(Config.ActiveLayout.Length > 0 ? $"Layout: {Config.ActiveLayout}" : "Layouts");
        foreach (var l in Config.Layouts)
        {
            var layout = l;
            menu.DropDownItems.Add(new ToolStripMenuItem(layout.Name, null, (_, _) => SwitchLayout(layout))
            {
                Checked = string.Equals(layout.Name, Config.ActiveLayout, StringComparison.OrdinalIgnoreCase),
            });
        }
        if (Config.Layouts.Count > 0) menu.DropDownItems.Add(new ToolStripSeparator());
        menu.DropDownItems.Add("Save current layout as...", null, (_, _) => SaveLayoutAs());
        if (Config.Layouts.Count > 0)
        {
            var del = new ToolStripMenuItem("Delete layout");
            foreach (var l in Config.Layouts)
            {
                var layout = l;
                del.DropDownItems.Add(layout.Name, null, (_, _) => DeleteLayout(layout));
            }
            menu.DropDownItems.Add(del);
        }
        return menu;
    }

    public void SwitchLayout(SavedLayout layout)
    {
        if (_overlays.Count > 0) SetEditMode(false);
        int n = layout.ApplyTo(Config);
        _log.Info($"switched to layout \"{layout.Name}\" ({n} widget(s) changed)");
        Commit();
    }

    /// <summary>Saves where the widgets are now into an existing layout.</summary>
    public void UpdateLayout(SavedLayout layout)
    {
        SavedLayout.SaveCurrent(Config, layout.Name);
        Save(Config);
        _log.Info($"updated layout \"{layout.Name}\"");
        _manager?.Fill();
    }

    public bool RenameLayout(SavedLayout layout, string newName)
    {
        newName = newName.Trim();
        if (newName.Length == 0 || Config.Layouts.Any(l => l != layout && string.Equals(l.Name, newName, StringComparison.OrdinalIgnoreCase)))
            return false;
        if (string.Equals(Config.ActiveLayout, layout.Name, StringComparison.OrdinalIgnoreCase)) Config.ActiveLayout = newName;
        _log.Info($"renamed layout \"{layout.Name}\" to \"{newName}\"");
        layout.Name = newName;
        Save(Config);
        _manager?.Fill();
        return true;
    }

    public void DeleteLayout(SavedLayout layout)
    {
        Config.Layouts.Remove(layout);
        if (string.Equals(Config.ActiveLayout, layout.Name, StringComparison.OrdinalIgnoreCase)) Config.ActiveLayout = "";
        Save(Config);
        _log.Info($"deleted layout \"{layout.Name}\"");
        _manager?.Fill();
    }

    public void SaveLayoutAs()
    {
        string suggested = Config.ActiveLayout.Length > 0 ? Config.ActiveLayout : $"Layout {Config.Layouts.Count + 1}";
        string? name = TextPrompt.Ask("Save layout", "Name for the current layout (which widgets are shown, and where):", suggested);
        if (string.IsNullOrWhiteSpace(name)) return;
        bool replacing = Config.Layouts.Any(l => string.Equals(l.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));
        SavedLayout.SaveCurrent(Config, name);
        Save(Config);
        _log.Info($"{(replacing ? "updated" : "saved")} layout \"{name.Trim()}\"");
        _manager?.Fill();
    }

    // ---------- backup ----------

    private void BackUp()
    {
        using var dlg = new SaveFileDialog
        {
            Title = "Back up EdgeWidgets",
            Filter = "EdgeWidgets backup (*.json)|*.json",
            FileName = $"EdgeWidgets backup {DateTime.Now:yyyy-MM-dd}.json",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dlg.ShowDialog() != DialogResult.OK) return;
        try
        {
            ConfigBackup.Write(Config, dlg.FileName);
            _log.Info($"backed up {Config.Widgets.Count} widget(s) to {dlg.FileName}");
            _tray.ShowBalloonTip(3000, "EdgeWidgets", $"Backed up {Config.Widgets.Count} widget(s) and {Config.Layouts.Count} layout(s).", ToolTipIcon.Info);
        }
        catch (Exception ex)
        {
            MessageBox.Show("Couldn't write the backup: " + ex.Message, "EdgeWidgets", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void Restore()
    {
        using var dlg = new OpenFileDialog
        {
            Title = "Restore EdgeWidgets from a backup",
            Filter = "EdgeWidgets backup (*.json)|*.json|All files (*.*)|*.*",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dlg.ShowDialog() != DialogResult.OK) return;
        var cfg = ConfigBackup.Read(dlg.FileName, out var error);
        if (cfg is null)
        {
            MessageBox.Show("Couldn't restore: " + error, "EdgeWidgets", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        var answer = MessageBox.Show(
            $"Replace your current {Config.Widgets.Count} widget(s) and settings with the {cfg.Widgets.Count} widget(s) " +
            $"and {cfg.Layouts.Count} layout(s) in this backup?\n\nYour current setup is kept as config.json.bak.",
            "Restore from backup", MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
        if (answer != DialogResult.OK) return;
        if (_overlays.Count > 0) SetEditMode(false);
        Config = cfg;
        _log.Info($"restored {cfg.Widgets.Count} widget(s) from {dlg.FileName}");
        ApplyConfiguredLogLevel(Config);
        ApplyHotkey();
        Commit();
    }

    private void Reload()
    {
        _log.Info("config file changed, reloading");
        if (LoadConfig(createIfEmpty: false) is not { } cfg) return;
        Config = cfg;
        ApplyConfiguredLogLevel(Config);
        ApplyHotkey();
        if (_overlays.Count > 0) SetEditMode(false);
        _supervisor.Apply(Config);
        ApplyStacks();
        CheckSchedules();
        _bridge.Rematch();
        _manager?.Fill();
    }

    // ---------- widget operations (used by the tray menu and the settings window) ----------

    public string StatusOf(string id)
    {
        var def = Config.Widgets.FirstOrDefault(w => w.Id == id);
        if (def is null) return "";
        if (!def.Enabled) return "off";
        string status = _supervisor.Get(id)?.Status ?? "starting";
        if (_bridge.HasFailed(id)) return "page failed to load; retrying when online";
        if (_quietNow && _supervisor.Get(id) is not null) return "hidden by quiet mode";
        if (_supervisor.Get(id)?.Parked == true) return $"in {def.Stack}, behind another widget";
        return _bridge.IsLinked(id) ? status + " (extension)" : status;
    }

    /// <summary>Opens the widget gallery, then the widget dialog for the pick.</summary>
    public void AddWidget(IWin32Window? owner)
    {
        using var gallery = new GalleryDialog();
        if (gallery.ShowDialog(owner) != DialogResult.OK) return;
        if (gallery.Choice is { } p) AddWidget(owner, p.Url, p.Name.Split(" (")[0], null, fromExtension: false);
        else AddWidget(owner, null, null, null, fromExtension: false);
    }

    /// <summary>Opens the add dialog filled in with a page sent by the extension's button.</summary>
    private void AddFromExtension(string url, string title, string? profile)
    {
        if (_addingFromExtension) return;
        _addingFromExtension = true;
        try { AddWidget(null, url, title, profile, fromExtension: true); }
        finally { _addingFromExtension = false; }
    }
    private bool _addingFromExtension;

    private void AddWidget(IWin32Window? owner, string? url, string? title, string? profile, bool fromExtension)
    {
        var monitors = MonitorLayout.QueryAll();
        var active = owner is not null && GetWindowRect(owner.Handle, out var ownerRect)
            ? MonitorLayout.FromRect(ownerRect, monitors)
            : MonitorLayout.FromPoint(new POINT(Cursor.Position.X, Cursor.Position.Y), monitors);
        double scale = active.Scale;
        var def = new WidgetDefinition
        {
            Name = "",
            Width = (int)Math.Round(420 * scale),
            Height = (int)Math.Round(560 * scale),
            Zoom = 1.0,
            Monitor = active.DeviceName,
            MonitorDpi = active.Dpi,
            // New widgets use the Edge profile most of the others use (the one you're signed in with);
            // the first widget uses the profile Edge used last.
            EdgeProfile = Config.Widgets.GroupBy(w => w.EdgeProfile).OrderByDescending(g => g.Count()).FirstOrDefault()?.Key ?? EdgeProfiles.Preferred(),
        };
        if (url is not null)
        {
            def.Url = url;
            def.Name = WidgetPreset.NameFromTitle(title, url);
            if (!string.IsNullOrEmpty(profile)) def.EdgeProfile = profile;
            var preset = WidgetPreset.ForUrl(url);
            if (preset is not null)
            {
                def.Zoom = preset.Zoom;
                def.Css = preset.Css;
                def.TitleMatch = preset.TitleMatch;
                def.Width = (int)Math.Round(preset.Width * scale);
                def.Height = (int)Math.Round(preset.Height * scale);
            }
        }
        using var dlg = new WidgetEditorDialog(def, isNew: true, monitors, active.DeviceName);
        if (fromExtension)
        {
            dlg.Text = "Add widget";
            dlg.TopMost = true; // Edge has the focus when the button is clicked
            dlg.Shown += (_, _) => dlg.Activate();
        }
        if (dlg.ShowDialog(owner) != DialogResult.OK) return;
        var w = dlg.Result;
        var mon = dlg.SelectedMonitor;
        var wa = mon.WorkingArea;
        int offset = (int)Math.Round(32 * mon.Scale) * Config.Widgets.Count;
        int margin = (int)Math.Round(24 * mon.Scale);
        w.X = Math.Max(wa.Left, wa.Right - w.Width - margin - offset);
        w.Y = Math.Min(Math.Max(wa.Top, wa.Bottom - w.Height), wa.Top + margin + offset);
        w.Monitor = mon.DeviceName;
        w.MonitorDpi = mon.Dpi;
        // A page sent by the extension is one the person is signed in to already.
        w.SignInFirst = !fromExtension && GoogleSignIn.AppliesTo(w.Url);
        Config.Widgets.Add(w);
        Log($"added widget {w.Id} {w.Url} on {mon.DeviceName} ({mon.Dpi} dpi)");
        Commit();
        if (Math.Abs(w.Zoom - 1.0) > 0.001) _pendingZoom.Add(w.Id);
    }

    // Zoom for a new or relaunched widget can only be set once its window exists.
    private readonly HashSet<string> _pendingZoom = new();

    private readonly HashSet<string> _zoomRetry = new();

    private static bool IsInFront()
    {
        GetWindowThreadProcessId(GetForegroundWindow(), out uint pid);
        return pid == (uint)Environment.ProcessId;
    }

    /// <summary>Notices when a new Google widget has got past the sign-in page, and sets its zoom then.</summary>
    private void CheckSignedIn()
    {
        foreach (var w in Config.Widgets.Where(w => w.SignInFirst).ToList())
        {
            if (_supervisor.Get(w.Id) is not { State: WidgetState.Running } host || _bridge.IsLoading(w.Id)) continue;
            if (!GoogleSignIn.HasArrived(w.Url, TitleOf(host.Hwnd), _bridge.CurrentUrl(w.Id))) continue;
            w.SignInFirst = false;
            Log($"widget {w.Id}: signed in, showing its own page");
            Save(Config);
            host.Update(w);
            if (Math.Abs(w.Zoom - 1.0) > 0.001) _pendingZoom.Add(w.Id);
        }
    }

    private void ApplyPendingZoom()
    {
        foreach (var id in _pendingZoom.ToList())
        {
            var host = _supervisor.Get(id);
            if (host is null) { _pendingZoom.Remove(id); continue; }
            if (host.State != WidgetState.Running || host.RunningFor < TimeSpan.FromSeconds(3)) continue;
            // Edge keeps zoom per site, so setting it on the sign-in page would miss the widget's own page.
            if (host.Definition.SignInFirst && !_bridge.IsLinked(id)) continue;
            if (_bridge.IsLinked(id)) { _bridge.Rematch(); _pendingZoom.Remove(id); continue; }
            // With the extension running, wait for it to report the new tab rather than using the
            // keyboard, which would also change the zoom of normal tabs of that site.
            if (_bridge.IsConnected && host.RunningFor < TimeSpan.FromSeconds(20)) continue;
            // The setup guide may be about to connect the extension, and the keyboard would take the focus from it.
            if (ExtensionSetupDialog.IsOpen) continue;
            // Windows only lets the app in front hand over the focus. After a failed try, wait until
            // EdgeWidgets is in front (e.g. the manager is opened) or the widget itself is (it was
            // clicked, or used to sign in) and try once more.
            bool again = _zoomRetry.Contains(id);
            if (again && !IsInFront() && GetForegroundWindow() != host.Hwnd) continue;
            if (!host.ApplyZoom() && !again) { _zoomRetry.Add(id); continue; }
            _zoomRetry.Remove(id);
            _pendingZoom.Remove(id);
        }
    }

    public void EditWidget(string id, IWin32Window? owner)
    {
        int i = Config.Widgets.FindIndex(w => w.Id == id);
        if (i < 0) return;
        var before = Config.Widgets[i];
        using var dlg = new WidgetEditorDialog(before, isNew: false);
        bool previewed = false;
        dlg.PreviewChanged += look =>
        {
            // Show the new look on the real widget. Zoom only through the extension: the keyboard
            // fallback would focus the widget and change normal tabs of the site too.
            var host = _supervisor.Get(id);
            if (host is null || host.State != WidgetState.Running) return;
            if (!_bridge.IsLinked(id)) look.Zoom = before.Zoom;
            host.Update(look);
            _bridge.ApplyNow(id);
            previewed = true;
        };
        if (dlg.ShowDialog(owner) != DialogResult.OK)
        {
            if (previewed)
            {
                _supervisor.Get(id)?.Update(before); // Cancel: put the widget back as it was
                _bridge.ApplyNow(id);
            }
            return;
        }
        Config.Widgets[i] = dlg.Result;
        Commit();
        if (Math.Abs(before.Zoom - dlg.Result.Zoom) > 0.001 || before.NeedsRelaunch(dlg.Result))
        {
            _pendingZoom.Add(id); // applied through the extension if linked, else by keyboard
        }
    }

    private (WidgetDefinition Def, int Index)? _lastRemoved;

    /// <summary>The name of the widget that Undo remove would bring back, or null.</summary>
    public string? LastRemovedName => _lastRemoved?.Def.Name;

    public void RemoveWidget(string id)
    {
        int i = Config.Widgets.FindIndex(w => w.Id == id);
        if (i < 0) return;
        _lastRemoved = (Config.Widgets[i], i);
        Config.Widgets.RemoveAt(i);
        Log($"removed widget {id}");
        Commit();
    }

    public void UndoRemove()
    {
        if (_lastRemoved is not { } r) return;
        _lastRemoved = null;
        if (Config.Widgets.Any(w => w.Id == r.Def.Id)) return;
        Config.Widgets.Insert(Math.Clamp(r.Index, 0, Config.Widgets.Count), r.Def);
        Log($"brought back widget {r.Def.Id}");
        Commit();
    }

    /// <summary>Copies a widget with its style, a little below and right of the original. Returns the new id.</summary>
    public string? DuplicateWidget(string id)
    {
        int i = Config.Widgets.FindIndex(w => w.Id == id);
        if (i < 0) return null;
        var copy = WidgetDefinition.CopyOf(Config.Widgets[i]);
        int step = (int)Math.Round(32 * Math.Max(1, copy.MonitorDpi) / 96.0);
        copy.X += step;
        copy.Y += step;
        copy.Name = Config.Widgets[i].Name + " (copy)";
        Config.Widgets.Insert(i + 1, copy);
        Log($"duplicated widget {id} as {copy.Id}");
        Commit();
        return copy.Id;
    }

    /// <summary>Moves a widget up (-1) or down (+1) in the list and the tray menu.</summary>
    public void MoveWidget(string id, int delta)
    {
        int i = Config.Widgets.FindIndex(w => w.Id == id);
        int j = i + delta;
        if (i < 0 || j < 0 || j >= Config.Widgets.Count) return;
        (Config.Widgets[i], Config.Widgets[j]) = (Config.Widgets[j], Config.Widgets[i]);
        Save(Config);
        _manager?.Fill();
    }

    public void SetEnabled(string id, bool enabled)
    {
        var w = Config.Widgets.FirstOrDefault(x => x.Id == id);
        if (w is null || w.Enabled == enabled) return;
        w.Enabled = enabled;
        Commit();
    }

    private HoverButton? _hoverButton;
    private System.Windows.Forms.Timer? _homeTick;
    private readonly HomeTracker _homes = new();

    /// <summary>Opens the widget's own page again: through the extension, else by restarting the widget.</summary>
    public void GoHome(string id)
    {
        var def = Config.Widgets.FirstOrDefault(w => w.Id == id);
        if (def is null) return;
        _homes.Reset(id);
        if (_bridge.TryNavigate(id, BuiltinWidgets.Resolve(def.Url, def.Id))) return;
        var host = _supervisor.Get(id);
        if (host is null || host.State != WidgetState.Running) return;
        Log($"widget {id}: back to its page by restarting it (extension not linked)");
        host.Close();
        host.RequestStart();
    }

    /// <summary>Every 15 s: widgets left on another page go back after their idle time (E8).</summary>
    private void CheckHome()
    {
        var now = DateTime.UtcNow;
        IntPtr fg = GetForegroundWindow();
        IntPtr fgRoot = fg == IntPtr.Zero ? IntPtr.Zero : GetAncestor(fg, GA_ROOT);
        foreach (var w in Config.Widgets)
        {
            if (!w.Enabled || w.HomeAfterMinutes <= 0 || BuiltinWidgets.IsBuiltin(w.Url)) continue;
            var host = _supervisor.Get(w.Id);
            if (host is null || host.State != WidgetState.Running) continue;
            if (host.Hwnd == fgRoot) { _homes.MarkUsed(w.Id, now); continue; } // in use right now
            if (_homes.ShouldGoHome(w.Id, _bridge.CurrentUrl(w.Id), w.Url, w.HomeAfterMinutes, now))
            {
                Log($"widget {w.Id} idle on another page for {w.HomeAfterMinutes} min, going back to its page");
                GoHome(w.Id);
            }
        }
    }

    // ---------- stacks (W2) ----------

    /// <summary>Parks every stacked widget except the one showing in its stack.</summary>
    private void ApplyStacks()
    {
        var parked = WidgetStacks.Parked(Config);
        // Quiet mode parks every widget off screen, like a stacked widget that isn't showing.
        foreach (var h in _supervisor.Hosts) h.Parked = _quietNow || parked.Contains(h.Definition.Id);
    }

    // ---------- quiet mode (W6) and automatic layouts (W5) ----------

    private bool _quietNow;
    private bool _quietShowAnyway; // turned off by hand during quiet hours: show until the hours end
    private string? _lastAutoLayout; // the layout the rules picked last time (null: not checked yet)

    /// <summary>True while every widget is hidden by quiet mode.</summary>
    public bool IsQuiet => _quietNow;

    /// <summary>Switches quiet mode on or off by hand.</summary>
    public void SetQuiet(bool on)
    {
        Config.Quiet = on;
        _quietShowAnyway = !on && QuietMode.InQuietHours(Config, DateTime.Now);
        Save(Config);
        CheckSchedules();
        _manager?.Fill();
    }

    public void SetQuietHours(string from, string to, string days)
    {
        (Config.QuietFrom, Config.QuietTo, Config.QuietDays) = (from, to, days);
        _quietShowAnyway = false;
        Log(from.Length > 0 || to.Length > 0 ? $"quiet hours set: {from}-{to} {days}".TrimEnd() : "quiet hours off");
        Save(Config);
        CheckSchedules();
        _manager?.Fill();
    }

    /// <summary>Sets when a layout is used automatically. Empty values and 0 monitors: never.</summary>
    public void SetLayoutRule(SavedLayout layout, string from, string to, string days, int monitors)
    {
        (layout.AutoFrom, layout.AutoTo, layout.AutoDays, layout.AutoMonitors) = (from, to, days, monitors);
        Log(LayoutRules.HasRule(layout) ? $"layout \"{layout.Name}\" used automatically: {LayoutRules.Describe(layout)}" : $"layout \"{layout.Name}\": no automatic rule");
        Save(Config);
        _lastAutoLayout = null; // re-check now, so a rule that fits takes effect right away
        CheckSchedules();
        _manager?.Fill();
    }

    /// <summary>
    /// Applies quiet hours and layout rules. A layout rule switches the layout only when what
    /// the rules pick changes (a new time window starts, a monitor is plugged in), so a layout
    /// chosen by hand stays until then.
    /// </summary>
    private void CheckSchedules()
    {
        var now = DateTime.Now;
        bool hours = QuietMode.InQuietHours(Config, now);
        if (!hours) _quietShowAnyway = false;
        bool quiet = Config.Quiet || (hours && !_quietShowAnyway);
        if (quiet != _quietNow)
        {
            _quietNow = quiet;
            Log(quiet ? (Config.Quiet ? "quiet mode on: widgets hidden" : "quiet hours: widgets hidden") : "quiet mode off: widgets shown");
            ApplyStacks();
            _manager?.Fill();
        }

        if (InEditMode) return;
        var pick = LayoutRules.Choose(Config, now, MonitorLayout.QueryAll().Count);
        string key = pick?.Name ?? "";
        if (key == _lastAutoLayout) return;
        _lastAutoLayout = key;
        if (pick is null || string.Equals(pick.Name, Config.ActiveLayout, StringComparison.OrdinalIgnoreCase)) return;
        Log($"layout \"{pick.Name}\" fits now ({LayoutRules.Describe(pick)}), switching to it");
        SwitchLayout(pick);
        _manager?.Fill();
    }

    /// <summary>Shows the next (or previous) widget of the stack this widget is in.</summary>
    public void FlipStack(string id, int step = 1)
    {
        var def = Config.Widgets.FirstOrDefault(w => w.Id == id);
        if (def is null || def.Stack.Length == 0) return;
        if (WidgetStacks.Next(Config, def.Stack, step) is not { } shown) return;
        Log($"stack \"{def.Stack}\": showing {shown}");
        Save(Config);
        ApplyStacks();
        _manager?.Fill();
    }

    /// <summary>The other widgets of this widget's stack, for menus.</summary>
    public IReadOnlyList<WidgetDefinition> StackMates(string id)
    {
        var def = Config.Widgets.FirstOrDefault(w => w.Id == id);
        if (def is null || def.Stack.Length == 0) return Array.Empty<WidgetDefinition>();
        return WidgetStacks.Groups(Config).TryGetValue(def.Stack, out var m) ? m.Where(w => w.Id != id).ToList() : Array.Empty<WidgetDefinition>();
    }

    public bool IsShownInStack(string id)
    {
        var def = Config.Widgets.FirstOrDefault(w => w.Id == id);
        return def is not null && !WidgetStacks.Parked(Config).Contains(id);
    }

    public void ShowInStack(string id)
    {
        var def = Config.Widgets.FirstOrDefault(w => w.Id == id);
        if (def is null || def.Stack.Length == 0) return;
        Config.StackShown[def.Stack] = id;
        Save(Config);
        ApplyStacks();
        _manager?.Fill();
    }

    /// <summary>Puts a widget on top of another one: they share its spot and you flip between them.</summary>
    public void StackWith(string id, string targetId)
    {
        var def = Config.Widgets.FirstOrDefault(w => w.Id == id);
        var target = Config.Widgets.FirstOrDefault(w => w.Id == targetId);
        if (def is null || target is null || def == target) return;
        if (_overlays.Count > 0) SetEditMode(false);
        string name = WidgetStacks.Join(Config, def, target);
        Log($"widget {id} stacked with {targetId} in \"{name}\"");
        Commit();
    }

    public void Unstack(string id)
    {
        var def = Config.Widgets.FirstOrDefault(w => w.Id == id);
        if (def is null || def.Stack.Length == 0) return;
        WidgetStacks.Leave(Config, def);
        // Out of the stack it would sit exactly on its old mates: move it aside a little.
        int offset = (int)Math.Round(32 * (def.MonitorDpi > 0 ? def.MonitorDpi / 96.0 : 1));
        def.X -= offset;
        def.Y += offset;
        Log($"widget {id} taken out of its stack");
        Commit();
    }

    // ---------- part of a page (W1) and light/dark (W4) ----------

    /// <summary>Lets the person click the part of the widget's page to keep; everything else is hidden.</summary>
    public void PickPart(string id)
    {
        var def = Config.Widgets.FirstOrDefault(w => w.Id == id);
        var host = _supervisor.Get(id);
        if (def is null || host is null || host.State != WidgetState.Running || host.Parked) return;
        if (!_bridge.IsLinked(id))
        {
            MessageBox.Show("Showing one part of a page needs the Edge extension. Set it up in the manager's Extension section.",
                "EdgeWidgets", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (def.FocusSelector.Length > 0)
        {
            // Pick on the whole page.
            def.FocusSelector = "";
            Commit();
        }
        if (_overlays.Count > 0) SetEditMode(false);
        _supervisor.Pin(host.Hwnd);
        SetForegroundWindow(host.Hwnd);
        var timeout = new System.Windows.Forms.Timer { Interval = 180_000 };
        timeout.Tick += (_, _) => { timeout.Dispose(); _supervisor.Unpin(); };
        timeout.Start();
        bool started = _bridge.StartPick(id, (selector, background) =>
        {
            timeout.Dispose();
            _supervisor.Unpin();
            if (selector is null) { Log($"widget {id}: picking cancelled"); return; }
            if (!WidgetFocus.IsSafeSelector(selector)) { _log.Warn($"widget {id}: picked selector refused: {selector}"); return; }
            def.FocusSelector = selector;
            def.FocusBackground = WidgetFocus.IsSafeColour(background) ? background! : "";
            Log($"widget {id} now shows only {selector}");
            Commit();
        });
        if (!started) { timeout.Dispose(); _supervisor.Unpin(); return; }
        _tray.ShowBalloonTip(6000, "Pick the part to keep",
            $"Click the part of \"{def.Name}\" to keep. Scroll to take a bigger part, Esc to cancel.", ToolTipIcon.Info);
    }

    public void ShowWholePage(string id)
    {
        var def = Config.Widgets.FirstOrDefault(w => w.Id == id);
        if (def is null || def.FocusSelector.Length == 0) return;
        def.FocusSelector = "";
        def.FocusBackground = "";
        Log($"widget {id} shows the whole page again");
        Commit();
    }

    /// <summary>"" (site's own), "auto" (follow Windows), "dark" or "light".</summary>
    public void SetLook(string id, string look)
    {
        var def = Config.Widgets.FirstOrDefault(w => w.Id == id);
        if (def is null || def.Look == look) return;
        def.Look = look;
        Log($"widget {id} look: {(look.Length == 0 ? "site's own" : look)}");
        Commit();
    }

    public bool IsLinked(string id) => _bridge.IsLinked(id);

    private static readonly (string Value, string Label)[] Looks =
        { ("", "Site's own"), ("auto", "Follow Windows"), ("dark", "Dark"), ("light", "Light") };

    /// <summary>The widget actions shared by the hover button and the widget card menus.</summary>
    public void AddWidgetActions(ToolStripItemCollection items, string id)
    {
        var def = Config.Widgets.FirstOrDefault(w => w.Id == id);
        if (def is null) return;
        bool running = _supervisor.Get(id) is { State: WidgetState.Running };
        items.Add(new ToolStripMenuItem("Go back to its page", null, (_, _) => GoHome(id)) { Enabled = running });
        if (def.FocusSelector.Length > 0)
            items.Add(new ToolStripMenuItem("Show the whole page", null, (_, _) => ShowWholePage(id)));
        else
            items.Add(new ToolStripMenuItem("Show only part of the page...", null, (_, _) => PickPart(id)) { Enabled = running && IsShownInStack(id) });

        var look = new ToolStripMenuItem("Light or dark");
        foreach (var (value, label) in Looks)
            look.DropDownItems.Add(new ToolStripMenuItem(label, null, (_, _) => SetLook(id, value)) { Checked = def.Look == value });
        look.DropDownItems.Add(new ToolStripSeparator());
        look.DropDownItems.Add(new ToolStripMenuItem("Needs the extension. Dark and Light turn the page's colours around when it isn't already that way.") { Enabled = false });
        items.Add(look);

        var mates = StackMates(id);
        var stack = new ToolStripMenuItem("Stack");
        if (mates.Count > 0)
        {
            stack.DropDownItems.Add(new ToolStripMenuItem("Next in stack", null, (_, _) => FlipStack(id)));
            foreach (var m in mates)
            {
                string mid = m.Id;
                stack.DropDownItems.Add(new ToolStripMenuItem("Show " + m.Name, null, (_, _) => ShowInStack(mid)));
            }
            stack.DropDownItems.Add(new ToolStripSeparator());
            stack.DropDownItems.Add(new ToolStripMenuItem("Take out of stack", null, (_, _) => Unstack(id)));
        }
        else
        {
            var others = Config.Widgets.Where(w => w.Id != id && w.Enabled).ToList();
            foreach (var o in others)
            {
                string oid = o.Id;
                stack.DropDownItems.Add(new ToolStripMenuItem("Stack on " + o.Name, null, (_, _) => StackWith(id, oid)));
            }
            if (others.Count == 0) stack.DropDownItems.Add(new ToolStripMenuItem("Add another widget to stack it") { Enabled = false });
        }
        items.Add(stack);
    }

    public void RefreshWidget(string id)
    {
        if (!_bridge.TryReload(id)) _supervisor.Get(id)?.Refresh();
    }

    public void ShowExtensionSetup() => ExtensionSetupDialog.ShowFor(_bridge);

    public string ExtensionStatus => _bridge.OutdatedVersion is { } old
        ? $"Edge extension: {old} is running, click Reload on it in edge://extensions"
        : _bridge.IsConnected
        ? $"Edge extension: connected, {_bridge.LinkedCount} widget(s) linked"
        : "Edge extension: not set up (optional)";

    public void SetAutostart(bool enabled)
    {
        if (Autostart.IsEnabled == enabled) return;
        try { Autostart.Set(enabled); Log($"start with Windows: {enabled}"); }
        catch (Exception ex) { MessageBox.Show(ex.Message, "EdgeWidgets"); }
    }

    // ---------- edit mode ----------

    public bool InEditMode => _overlays.Count > 0;

    public void SetEditMode(bool on)
    {
        if (on == InEditMode) return;
        if (on)
        {
            var running = Config.Widgets.Where(w => w.Enabled && _supervisor.Get(w.Id) is { State: WidgetState.Running, Parked: false }).ToList();
            if (running.Count == 0)
            {
                _tray.ShowBalloonTip(3000, "EdgeWidgets", "No widgets are showing yet.", ToolTipIcon.Info);
                return;
            }
            Log("edit mode on");
            _supervisor.EditMode = true;
            foreach (var def in running)
            {
                string id = def.Id;
                var target = _supervisor.Get(id)!.EffectiveTargetRect;
                var initial = new Rectangle(target.Left, target.Top, target.Width, target.Height);
                var overlay = new EditOverlay(def,
                    preview: r => Preview(id, r),
                    commit: r => CommitGeometry(id, r),
                    done: () => SetEditMode(false),
                    initialBounds: initial,
                    getSiblings: () => _overlays
                        .Where(o => o.WidgetId != id)
                        .Select(o => new RECT { Left = o.Left, Top = o.Top, Right = o.Right, Bottom = o.Bottom })
                        .ToList());
                overlay.ChangeStarting += () => { _history?.Push(CurrentRects()); UpdateToolbar(); };
                overlay.Dragging += r => ShowGuides(id, r);
                overlay.DragEnded += () => { HideGuides(); UpdateToolbar(); };
                overlay.UndoRedo += redo => { if (redo) RedoLayout(); else UndoLayout(); };
                overlay.Activated += (_, _) => _activeOverlay = id;
                _overlays.Add(overlay);
                overlay.Show();
            }
            _history = new LayoutHistory(CurrentRects());
            var primary = MonitorLayout.QueryAll().FirstOrDefault(m => m.IsPrimary) ?? MonitorLayout.QueryAll()[0];
            _toolbar = new EditToolbar(UndoLayout, RedoLayout, SameSizeLayout, TidyLayout, CancelLayout, () => SetEditMode(false));
            _toolbar.PlaceOn(Rectangle.FromLTRB(primary.WorkingArea.Left, primary.WorkingArea.Top, primary.WorkingArea.Right, primary.WorkingArea.Bottom));
            _toolbar.Show();
            _overlays[0].Activate();
        }
        else
        {
            Log("edit mode off");
            foreach (var o in _overlays.ToList()) o.Close();
            _overlays.Clear();
            _toolbar?.Close();
            _toolbar = null;
            HideGuides();
            foreach (var g in _guides) g.Dispose();
            _guides.Clear();
            _history = null;
            _supervisor.EditMode = false;
        }
        _manager?.Fill();
    }

    private LayoutHistory? _history;
    private EditToolbar? _toolbar;
    private string? _activeOverlay;
    private readonly List<GuideOverlay> _guides = new();

    private Dictionary<string, Rectangle> CurrentRects() => _overlays.ToDictionary(o => o.WidgetId, o => o.Bounds);

    private void UpdateToolbar() => _toolbar?.SetHistory(_history?.CanUndo == true, _history?.CanRedo == true);

    /// <summary>Moves the widgets to these places and saves them.</summary>
    private void ApplyRects(IReadOnlyDictionary<string, Rectangle> rects)
    {
        foreach (var o in _overlays)
        {
            if (!rects.TryGetValue(o.WidgetId, out var r) || o.Bounds == r) continue;
            o.Bounds = r;
            CommitGeometry(o.WidgetId, r);
        }
        UpdateToolbar();
    }

    private void UndoLayout()
    {
        if (_history?.Undo(CurrentRects()) is { } prev) { ApplyRects(prev); Log("edit layout: undo"); }
    }

    private void RedoLayout()
    {
        if (_history?.Redo(CurrentRects()) is { } next) { ApplyRects(next); Log("edit layout: redo"); }
    }

    private void CancelLayout()
    {
        if (_history is { } h) ApplyRects(h.Start);
        Log("edit layout: cancelled, widgets put back");
        SetEditMode(false);
    }

    private void SameSizeLayout()
    {
        var model = _overlays.FirstOrDefault(o => o.WidgetId == _activeOverlay) ?? _overlays.FirstOrDefault();
        if (model is null) return;
        _history?.Push(CurrentRects());
        ApplyRects(_overlays.ToDictionary(o => o.WidgetId, o => new Rectangle(o.Left, o.Top, model.Width, model.Height)));
        Log($"edit layout: every widget sized {model.Width}x{model.Height}");
    }

    private void TidyLayout()
    {
        _history?.Push(CurrentRects());
        var monitors = MonitorLayout.QueryAll();
        var result = new Dictionary<string, Rectangle>();
        foreach (var group in _overlays.GroupBy(o => MonitorLayout.FromRect(
                     new RECT { Left = o.Left, Top = o.Top, Right = o.Right, Bottom = o.Bottom }, monitors).DeviceName))
        {
            var mon = monitors.First(m => m.DeviceName == group.Key);
            var wa = Rectangle.FromLTRB(mon.WorkingArea.Left, mon.WorkingArea.Top, mon.WorkingArea.Right, mon.WorkingArea.Bottom);
            foreach (var (id, r) in LayoutTools.Tidy(group.ToDictionary(o => o.WidgetId, o => o.Bounds), wa, mon.Scale))
                result[id] = r;
        }
        ApplyRects(result);
        Log("edit layout: tidied up");
    }

    private void ShowGuides(string movingId, RECT r)
    {
        var monitors = MonitorLayout.QueryAll();
        var mon = MonitorLayout.FromRect(r, monitors);
        var others = _overlays.Where(o => o.WidgetId != movingId)
            .Select(o => new RECT { Left = o.Left, Top = o.Top, Right = o.Right, Bottom = o.Bottom }).ToList();
        var (xs, ys) = LayoutTools.Guides(r, others, mon.WorkingArea);
        var area = Rectangle.FromLTRB(mon.Bounds.Left, mon.Bounds.Top, mon.Bounds.Right, mon.Bounds.Bottom);
        var guide = _guides.FirstOrDefault(g => g.Area == area);
        if (guide is null)
        {
            guide = new GuideOverlay(area);
            _guides.Add(guide);
        }
        if (!guide.Visible) guide.Show();
        guide.SetLines(xs, ys);
    }

    private void HideGuides()
    {
        foreach (var g in _guides) if (g.Visible) g.Hide();
    }

    private void Preview(string id, Rectangle r)
    {
        var def = Config.Widgets.FirstOrDefault(w => w.Id == id)?.Clone();
        if (def is null) return;
        (def.X, def.Y, def.Width, def.Height) = (r.X, r.Y, r.Width, r.Height);
        _supervisor.Get(id)?.Update(def);
    }

    private void CommitGeometry(string id, Rectangle r)
    {
        var def = Config.Widgets.FirstOrDefault(w => w.Id == id);
        if (def is null) return;
        (def.X, def.Y, def.Width, def.Height) = (r.X, r.Y, r.Width, r.Height);
        var mon = MonitorLayout.FromRect(new RECT { Left = r.Left, Top = r.Top, Right = r.Right, Bottom = r.Bottom }, MonitorLayout.QueryAll());
        def.Monitor = mon.DeviceName;
        def.MonitorDpi = mon.Dpi;
        Log($"widget {id} moved to {r} on {mon.DeviceName} ({mon.Dpi} dpi)");
        WidgetStacks.SyncGeometry(Config, def); // the rest of its stack keeps the same spot
        Save(Config);
        _supervisor.Get(id)?.Update(def);
        if (def.Stack.Length > 0)
            foreach (var w in Config.Widgets.Where(w => w != def && string.Equals(w.Stack, def.Stack, StringComparison.OrdinalIgnoreCase)))
                _supervisor.Get(w.Id)?.Update(w);
    }

    private void HandleDisplayChanged()
    {
        if (InEditMode) SetEditMode(false);
        var monitors = MonitorLayout.QueryAll();
        Log($"display settings changed: {monitors.Count} monitor(s) connected");
        foreach (var w in Config.Widgets) MonitorLayout.StampBaselineIfMissing(w, monitors);
        _supervisor.OnDisplayChanged(monitors);
        CheckSchedules();
    }

    // ---------- tray menu ----------

    private void BuildMenu()
    {

        _menu.Items.Clear();
        _menu.Items.Add(new ToolStripMenuItem("EdgeWidgets") { Enabled = false, Font = new Font(_menu.Font, FontStyle.Bold) });
        if (_available is { } update)
            _menu.Items.Add(new ToolStripMenuItem($"Update available: {update.Version}...", null, (_, _) => OfferUpdate())
                { Font = new Font(_menu.Font, FontStyle.Bold) });
        foreach (var w in Config.Widgets)
        {
            string id = w.Id;
            var item = new ToolStripMenuItem(w.Name) { Checked = w.Enabled, ToolTipText = StatusOf(id) };
            item.DropDownItems.Add(new ToolStripMenuItem(StatusOf(id)) { Enabled = false });
            item.DropDownItems.Add(new ToolStripMenuItem("Show", null, (_, _) => SetEnabled(id, !w.Enabled)) { Checked = w.Enabled });
            bool canRefresh = w.Enabled && _supervisor.Get(id)?.State == WidgetState.Running;
            item.DropDownItems.Add(new ToolStripMenuItem("Refresh now", null, (_, _) => RefreshWidget(id)) { Enabled = canRefresh });
            item.DropDownItems.Add("Edit...", null, (_, _) => EditWidget(id, null));
            item.DropDownItems.Add("Remove", null, (_, _) =>
            {
                if (MessageBox.Show($"Remove the widget \"{w.Name}\"?", "EdgeWidgets", MessageBoxButtons.OKCancel) == DialogResult.OK)
                    RemoveWidget(id);
            });
            _menu.Items.Add(item);
        }
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add("Add widget...", null, (_, _) => AddWidget(null));
        _menu.Items.Add(new ToolStripMenuItem(InEditMode ? "Finish editing layout" : "Edit layout (move and resize)",
            null, (_, _) => SetEditMode(!InEditMode)));
        string peekText = ActiveHotkeyText is { } hkText ? $"Show widgets on top\t{hkText}" : "Show widgets on top";
        _menu.Items.Add(peekText, null, (_, _) => _supervisor.Peek());
        _menu.Items.Add(BuildLayoutsMenu());
        _menu.Items.Add(new ToolStripMenuItem("Quiet mode (hide all widgets)", null, (_, _) => SetQuiet(!_quietNow)) { Checked = _quietNow });
        _menu.Items.Add("Manage widgets...", null, (_, _) => ShowManager());
        _menu.Items.Add("Settings...", null, (_, _) => ShowSettings(null));
        if (LastRemovedName is { } removed)
            _menu.Items.Add($"Undo remove of \"{removed}\"", null, (_, _) => UndoRemove());
        if (_bridge.OutdatedVersion is { } old)
            _menu.Items.Add(new ToolStripMenuItem($"Edge extension needs a Reload ({old} running, {_bridge.ExpectedVersion} installed)...", null, (_, _) => ShowExtensionSetup())
            { Font = new Font(_menu.Font, FontStyle.Bold) });
        else
        {
            string ext = _bridge.IsConnected ? $"Edge extension: connected ({_bridge.LinkedCount} linked)" : "Set up Edge extension...";
            _menu.Items.Add(ext, null, (_, _) => ShowExtensionSetup());
        }
        _menu.Items.Add(new ToolStripMenuItem("Start with Windows", null, (_, _) => SetAutostart(!Autostart.IsEnabled))
            { Checked = Autostart.IsEnabled });
        _menu.Items.Add(new ToolStripSeparator());
        var advanced = new ToolStripMenuItem("Advanced");
        advanced.DropDownItems.Add("Open config file", null, (_, _) => Open(_store.Path));
        advanced.DropDownItems.Add("Open log folder", null, (_, _) => Open(_logDir));
        advanced.DropDownItems.Add("Reload config", null, (_, _) => Reload());
        advanced.DropDownItems.Add(new ToolStripSeparator());
        advanced.DropDownItems.Add("Back up widgets to a file...", null, (_, _) => BackUp());
        advanced.DropDownItems.Add("Restore from a backup...", null, (_, _) => Restore());
        advanced.DropDownItems.Add(new ToolStripSeparator());
        advanced.DropDownItems.Add("Check for updates now", null, async (_, _) => await CheckForUpdatesAsync(userAsked: true));
        _menu.Items.Add(advanced);
        _menu.Items.Add("Quit", null, (_, _) => Quit());
    }

    public void ShowSettings(IWin32Window? owner) => ShowManager("General");

    public static string ShowSignalName(string scope) => @"Local\EdgeWidgets.Show." + scope;

    private EventWaitHandle? _showSignal;
    private volatile bool _quitting;

    /// <summary>A second start of EdgeWidgets sets this event; the running one then opens its window.</summary>
    private void ListenForShowSignal()
    {
        _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowSignalName(_store.Scope));
        var ui = SynchronizationContext.Current;
        var signal = _showSignal;
        var t = new Thread(() =>
        {
            try
            {
                while (signal.WaitOne())
                {
                    if (_quitting) return;
                    ui?.Post(_ => { if (!_quitting) ShowManager(); }, null);
                }
            }
            catch (ObjectDisposedException) { }
        }) { IsBackground = true, Name = "show-signal" };
        t.Start();
    }

    private void ShowManager() => ShowManager(null);

    /// <summary>Opens the manager window (or brings it forward), optionally at a page such as "General".</summary>
    public void ShowManager(string? page)
    {
        if (_manager is null || _manager.IsDisposed)
        {
            _manager = new MainWindow(this, page ?? MainWindow.WidgetsPage);
            _manager.FormClosed += (_, _) => _manager = null;
            _manager.Show();
        }
        else if (page is not null) _manager.ShowPage(page);
        if (_manager.WindowState == FormWindowState.Minimized) _manager.WindowState = FormWindowState.Normal;
        _manager.Activate();
    }

    /// <summary>For --snapshot-manager: draws each section of the manager into a PNG.</summary>
    public void SnapshotManager(string dir)
    {
        using var w = new MainWindow(this, MainWindow.WidgetsPage) { StartPosition = FormStartPosition.Manual, Location = new Point(-6000, -6000) };
        w.Show();
        foreach (var page in MainWindow.AllPages)
        {
            w.ShowPage(page);
            for (int i = 0; i < 10; i++) { Application.DoEvents(); Thread.Sleep(20); }
            using var bmp = new Bitmap(w.Width, w.Height);
            w.DrawToBitmap(bmp, new Rectangle(Point.Empty, w.Size));
            bmp.Save(Path.Combine(dir, "manager-" + page.Replace(' ', '-').ToLowerInvariant() + ".png"));
        }
        w.Close();
        using var g = new GalleryDialog { StartPosition = FormStartPosition.Manual, Location = new Point(-6000, -6000) };
        g.Show();
        for (int i = 0; i < 10; i++) { Application.DoEvents(); Thread.Sleep(20); }
        using var gb = new Bitmap(g.Width, g.Height);
        g.DrawToBitmap(gb, new Rectangle(Point.Empty, g.Size));
        gb.Save(Path.Combine(dir, "gallery.png"));
        g.Close();
    }

    /// <summary>Closes and reopens the manager at the same page, e.g. after the theme changed.</summary>
    public void ReopenManager()
    {
        string? page = _manager?.CurrentPage;
        _manager?.Close();
        ShowManager(page);
    }

    private static void Open(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception ex) { MessageBox.Show(ex.Message, "EdgeWidgets"); }
    }

    private void OnExplorerRestarted()
    {
        try
        {
            _log.Info("Windows Explorer restarted (TaskbarCreated); refreshing tray icon and desktop layer");
            _tray.Visible = false;
            _tray.Visible = true;
            _supervisor.OnExplorerRestarted();
            _displayDebounce.Stop();
            _displayDebounce.Start();
        }
        catch (Exception ex) { _log.Error("Explorer restart handler error", ex); }
    }

    private void Quit(bool? closeWidgetsOverride = null)
    {
        _quitting = true;
        bool closeWidgets = closeWidgetsOverride ?? Config.CloseWidgetsOnExit;
        _log.Info($"quitting, closeWidgets={closeWidgets}");
        SetEditMode(false);
        _tick.Stop();
        _scheduleTick.Stop();
        _clipTick.Stop();
        _displayDebounce.Stop();
        _homeTick?.Stop();
        _hoverButton?.Close();
        SystemEvents.DisplaySettingsChanged -= _onDisplayChanged;
        SystemEvents.PowerModeChanged -= _onPowerModeChanged;
        _watcher.EnableRaisingEvents = false;
        _supervisor.Shutdown(closeWidgets);
        _manager?.Close();
        _tray.Visible = false;
        ExitThread();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            SystemEvents.DisplaySettingsChanged -= _onDisplayChanged;
        SystemEvents.PowerModeChanged -= _onPowerModeChanged;
            _shellWindow.Dispose();
            _tick.Dispose();
            _scheduleTick.Dispose();
            _homeTick?.Dispose();
            _hoverButton?.Dispose();
            _updateTimer?.Dispose();
            _bridge.Dispose();
            _resumeDelay.Dispose();
            _extensionCheck?.Dispose();
            _clipTick.Dispose();
            _reloadDebounce.Dispose();
            _displayDebounce.Dispose();
            _watcher.Dispose();
            _supervisor.Dispose();
            _tray.Dispose();
            _menu.Dispose();
            _log.Dispose();
        }
        base.Dispose(disposing);
    }

    /// <summary>
    /// Hidden top-level toolwindow so we receive HWND_BROADCAST messages (TaskbarCreated and
    /// EdgeWidgets.ShutdownClose.&lt;scope&gt;). Message-only windows do not receive broadcasts.
    /// </summary>
    private sealed class ShellMessageWindow : NativeWindow, IDisposable
    {
        private readonly uint _taskbarCreated;
        private readonly uint _shutdownClose;
        private readonly Action _onExplorerRestarted;
        private readonly Action _onShutdownClose;
        private const int HotkeyId = 1;

        public Action? HotkeyPressed { get; set; }
        public Hotkey? ActiveHotkey { get; private set; }

        /// <summary>Replaces the registered shortcut; null removes it. False if Windows refused it.</summary>
        public bool SetHotkey(Hotkey? hotkey)
        {
            if (ActiveHotkey is not null) UnregisterHotKey(Handle, HotkeyId);
            ActiveHotkey = null;
            if (hotkey is not { } hk) return true;
            if (!RegisterHotKey(Handle, HotkeyId, hk.Modifiers | Hotkey.MOD_NOREPEAT, hk.Key)) return false;
            ActiveHotkey = hk;
            return true;
        }

        public ShellMessageWindow(string scope, Action onExplorerRestarted, Action onShutdownClose)
        {
            _onExplorerRestarted = onExplorerRestarted;
            _onShutdownClose = onShutdownClose;
            _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
            _shutdownClose = RegisterWindowMessage("EdgeWidgets.ShutdownClose." + scope);
            CreateHandle(new CreateParams
            {
                Caption = "EdgeWidgets.ShellHook",
                Style = unchecked((int)WS_POPUP),
                ExStyle = (int)(WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE),
            });
        }

        protected override void WndProc(ref Message m)
        {
            if (_taskbarCreated != 0 && (uint)m.Msg == _taskbarCreated)
            {
                _onExplorerRestarted();
                return;
            }
            if (m.Msg == WM_HOTKEY && m.WParam.ToInt32() == HotkeyId)
            {
                HotkeyPressed?.Invoke();
                return;
            }
            if (_shutdownClose != 0 && (uint)m.Msg == _shutdownClose)
            {
                _onShutdownClose();
                return;
            }
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            if (Handle == IntPtr.Zero) return;
            if (ActiveHotkey is not null) UnregisterHotKey(Handle, HotkeyId);
            DestroyHandle();
        }
    }
}
