using System.Diagnostics;
using EdgeWidgets.Core.Config;
using EdgeWidgets.Core.Diagnostics;
using EdgeWidgets.Core.Launching;
using EdgeWidgets.Core.Widgets;
using static EdgeWidgets.Core.Native.NativeMethods;

namespace EdgeWidgets.App;

/// <summary>
/// The widget manager: no main window, a tray icon, the supervisor tick, and live reload of
/// config.json. Widgets are always locked; moving and resizing come with edit mode in M3.
/// </summary>
internal sealed class TrayApp : ApplicationContext
{
    private readonly ConfigStore _store;
    private readonly FileLog _log;
    private readonly WidgetSupervisor _supervisor;
    private readonly NotifyIcon? _tray;
    private readonly System.Windows.Forms.Timer _tick;
    private readonly System.Windows.Forms.Timer _reloadDebounce;
    private readonly FileSystemWatcher _watcher;
    private readonly ToolStripMenuItem _statusHeader;
    private readonly string _logDir;
    private EdgeWidgetsConfig _config;

    public TrayApp(string configPath)
    {
        _store = new ConfigStore(configPath);
        _logDir = Path.Combine(Path.GetDirectoryName(configPath)!, "logs");
        _log = new FileLog(Path.Combine(_logDir, "edgewidgets.log"));
        Log($"--- EdgeWidgets manager starting, config {configPath}");

        _config = LoadConfig(createIfEmpty: true);

        IBrowserLauncher launcher = new EdgeLauncher();
        if (launcher.ExecutablePath is null)
        {
            MessageBox.Show("Microsoft Edge was not found.", "EdgeWidgets", MessageBoxButtons.OK, MessageBoxIcon.Error);
            throw new InvalidOperationException("Edge not found");
        }
        _supervisor = new WidgetSupervisor(launcher, Log);

        _statusHeader = new ToolStripMenuItem("Widgets") { Enabled = false };
        var menu = new ContextMenuStrip();
        menu.Items.Add(_statusHeader);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Reload config", null, (_, _) => Reload());
        menu.Items.Add("Open config file", null, (_, _) => Open(_store.Path));
        menu.Items.Add("Open log folder", null, (_, _) => Open(_logDir));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Quit", null, (_, _) => Quit());
        menu.Opening += (_, _) => RefreshStatusMenu(menu);

        _tray = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            Text = "EdgeWidgets",
            ContextMenuStrip = menu,
            Visible = true,
        };

        _reloadDebounce = new System.Windows.Forms.Timer { Interval = 600 };
        _reloadDebounce.Tick += (_, _) => { _reloadDebounce.Stop(); Reload(); };

        _watcher = new FileSystemWatcher(Path.GetDirectoryName(configPath)!, Path.GetFileName(configPath))
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
            EnableRaisingEvents = true,
        };
        // Events arrive on a worker thread; restart the debounce timer on the UI thread.
        var ui = SynchronizationContext.Current!;
        FileSystemEventHandler changed = (_, _) => ui.Post(_ => { _reloadDebounce.Stop(); _reloadDebounce.Start(); }, null);
        _watcher.Changed += changed;
        _watcher.Created += changed;
        _watcher.Renamed += (_, _) => ui.Post(_ => { _reloadDebounce.Stop(); _reloadDebounce.Start(); }, null);

        _supervisor.Apply(_config);

        _tick = new System.Windows.Forms.Timer { Interval = 1000 };
        _tick.Tick += (_, _) => _supervisor.Tick();
        _tick.Start();
        _supervisor.Tick();
    }

    private void Log(string m) => _log.Write(m);

    private EdgeWidgetsConfig LoadConfig(bool createIfEmpty)
    {
        EdgeWidgetsConfig cfg;
        try
        {
            cfg = _store.Load(out var warning);
            if (warning is not null) Log("warning: " + warning);
        }
        catch (Exception ex)
        {
            Log($"config error: {ex.Message}");
            _tray?.ShowBalloonTip(5000, "EdgeWidgets", $"config.json has an error and was not applied:\n{ex.Message}", ToolTipIcon.Error);
            return _config ?? new EdgeWidgetsConfig();
        }

        if (createIfEmpty && !File.Exists(_store.Path) && cfg.Widgets.Count == 0)
        {
            cfg.Widgets.Add(DefaultCalendarWidget());
            _store.Save(cfg);
            Log($"created {_store.Path} with a Google Calendar widget");
        }
        return cfg;
    }

    /// <summary>First run: Google Calendar day view at the top right of the primary screen.</summary>
    private static WidgetDefinition DefaultCalendarWidget()
    {
        var wa = Screen.PrimaryScreen!.WorkingArea; // physical pixels (per-monitor DPI aware)
        double scale = GetDpiForSystem() / 96.0;
        int w = (int)(420 * scale), h = (int)(560 * scale), m = (int)(24 * scale);
        return new WidgetDefinition
        {
            Name = "Google Calendar",
            Url = "https://calendar.google.com/calendar/r/day",
            TitleMatch = "Calendar",
            EdgeProfile = "Default",
            X = wa.Right - w - m,
            Y = wa.Top + m,
            Width = w,
            Height = h,
            Monitor = Screen.PrimaryScreen.DeviceName,
        };
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();

    private void Reload()
    {
        Log("reloading config");
        _config = LoadConfig(createIfEmpty: false);
        _supervisor.Apply(_config);
    }

    private void RefreshStatusMenu(ContextMenuStrip menu)
    {
        // Remove old per-widget lines (between the header and the first separator).
        while (menu.Items.Count > 1 && menu.Items[1] is not ToolStripSeparator) menu.Items.RemoveAt(1);
        var hosts = _supervisor.Hosts.ToList();
        _statusHeader.Text = hosts.Count == 0 ? "No widgets (edit config file)" : $"Widgets ({hosts.Count})";
        int i = 1;
        foreach (var h in hosts)
            menu.Items.Insert(i++, new ToolStripMenuItem($"  {h.Definition.Name}: {h.Status}") { Enabled = false });
    }

    private static void Open(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception ex) { MessageBox.Show(ex.Message, "EdgeWidgets"); }
    }

    private void Quit()
    {
        Log($"quitting, closeWidgets={_config.CloseWidgetsOnExit}");
        _tick.Stop();
        _watcher.EnableRaisingEvents = false;
        _supervisor.Shutdown(_config.CloseWidgetsOnExit);
        if (_tray is not null) _tray.Visible = false;
        ExitThread();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tick.Dispose();
            _reloadDebounce.Dispose();
            _watcher.Dispose();
            _supervisor.Dispose();
            _tray?.Dispose();
            _log.Dispose();
        }
        base.Dispose(disposing);
    }
}
