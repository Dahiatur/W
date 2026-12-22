using EdgeWidgets.Core.Config;
using EdgeWidgets.Core.Diagnostics;
using EdgeWidgets.Core.Launching;
using EdgeWidgets.Core.Layering;
using EdgeWidgets.Core.Windows;

namespace EdgeWidgets.Core.Widgets;

/// <summary>
/// Runs all widgets from a config: re-adopts windows left by an earlier run, launches the rest
/// one at a time (Edge windows can only be told apart by "which one is new"), relaunches any
/// that close or crash, and applies config edits live. Call <see cref="Tick"/> about once a
/// second from the UI thread.
/// </summary>
public sealed class WidgetSupervisor : IDisposable
{
    private readonly IBrowserLauncher _launcher;
    private readonly WindowFinder _finder;
    private readonly DesktopLayer _layer;
    private readonly Action<LogLevel, string> _log;
    private readonly Dictionary<string, WidgetHost> _hosts = new(StringComparer.OrdinalIgnoreCase);

    private readonly string _scope;
    private IReadOnlyList<MonitorSnapshot> _monitors;

    /// <param name="scope">Identifies this manager's config (see <see cref="ConfigStore.Scope"/>).</param>
    public WidgetSupervisor(IBrowserLauncher launcher, string scope, Action<string> log)
        : this(launcher, scope, (_, m) => log(m)) { }

    public WidgetSupervisor(IBrowserLauncher launcher, string scope, Action<LogLevel, string> log)
    {
        _launcher = launcher;
        _scope = scope;
        _log = log;
        _finder = new WindowFinder(launcher.ProcessNames);
        _layer = new DesktopLayer { LogEx = log };
        _monitors = MonitorLayout.QueryAll();
    }

    public IReadOnlyCollection<WidgetHost> Hosts => _hosts.Values;

    public void OnDisplayChanged(IReadOnlyList<MonitorSnapshot> monitors)
    {
        _monitors = monitors;
        foreach (var h in _hosts.Values) h.OnDisplayChanged(monitors);
    }

    /// <summary>Re-applies desktop z-order layering after Windows Explorer restarts.</summary>
    public void OnExplorerRestarted() => _layer.ReapplyAll();

    /// <summary>See <see cref="DesktopLayer.Peek"/>.</summary>
    public void Peek() => _layer.Peek();

    public void Pin(IntPtr hwnd) => _layer.Pin(hwnd);
    public void Unpin() => _layer.Unpin();

    public WidgetHost? Get(string id) => _hosts.TryGetValue(id, out var h) ? h : null;

    /// <summary>See <see cref="DesktopLayer.EditMode"/>.</summary>
    public bool EditMode { get => _layer.EditMode; set => _layer.EditMode = value; }

    /// <summary>Brings the running widgets in line with <paramref name="config"/>.</summary>
    public void Apply(EdgeWidgetsConfig config)
    {
        var wanted = config.Widgets.Where(w => w.Enabled && !string.IsNullOrWhiteSpace(w.Url))
            .ToDictionary(w => w.Id, StringComparer.OrdinalIgnoreCase);

        foreach (var id in _hosts.Keys.ToList())
        {
            if (wanted.ContainsKey(id)) continue;
            _log(LogLevel.Info, $"widget {id} removed or disabled");
            _hosts[id].Close();
            _hosts.Remove(id);
        }

        // Windows tagged by an earlier run of the manager.
        var tagged = new Dictionary<string, IntPtr>(StringComparer.OrdinalIgnoreCase);
        foreach (var w in _finder.Enumerate())
            if (WidgetMarker.Read(w.Handle, _scope) is string id && !tagged.ContainsKey(id))
                tagged[id] = w.Handle;

        foreach (var def in wanted.Values)
        {
            if (_hosts.TryGetValue(def.Id, out var host))
            {
                host.Update(def, _monitors);
                continue;
            }
            host = new WidgetHost(def, _scope, _launcher, _finder, _layer, _log, _monitors);
            _hosts[def.Id] = host;
            if (tagged.TryGetValue(def.Id, out var hwnd)) host.Adopt(hwnd);
            else host.RequestStart();
        }

        // Tagged windows whose widget no longer exists: close them.
        foreach (var (id, hwnd) in tagged)
        {
            if (_hosts.ContainsKey(id)) continue;
            _log(LogLevel.Info, $"closing leftover window 0x{hwnd:X} of removed widget {id}");
            WidgetMarker.Unmark(hwnd);
            Native.NativeMethods.PostMessage(hwnd, Native.NativeMethods.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
        }
    }

    /// <summary>Re-applies the page clip on every running widget (see <see cref="WidgetHost.EnsureClip"/>).</summary>
    public void EnsureClips()
    {
        foreach (var h in _hosts.Values) h.EnsureClip();
    }

    public void Tick()
    {
        var now = DateTime.UtcNow;
        if (!_hosts.Values.Any(h => h.IsLaunching))
            _hosts.Values.FirstOrDefault(h => h.ReadyToLaunch(now))?.BeginLaunch();

        foreach (var h in _hosts.Values.ToList())
        {
            try { h.Tick(); }
            catch (Exception ex) { _log(LogLevel.Error, $"[{h.Definition.Id}] tick error: {ex}"); }
        }
    }

    /// <summary>Stops supervising. Closes the widget windows, or leaves them tagged for re-adoption.</summary>
    public void Shutdown(bool closeWidgets)
    {
        foreach (var h in _hosts.Values)
        {
            if (closeWidgets) h.Close();
            else h.Detach();
        }
        _hosts.Clear();
    }

    public void Dispose()
    {
        _layer.Dispose();
    }
}
