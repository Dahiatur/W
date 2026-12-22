using EdgeWidgets.Core.Bridge;
using EdgeWidgets.Core.Config;
using EdgeWidgets.Core.Diagnostics;
using EdgeWidgets.Core.Widgets;
using EdgeWidgets.Core.Windows;
using static EdgeWidgets.Core.Native.NativeMethods;

namespace EdgeWidgets.App;

/// <summary>
/// The manager's side of the companion extension. Matches the tabs the extension reports to
/// running widgets (by window title, and by window position when titles repeat), then applies each widget's zoom and CSS to its tab only,
/// and reloads tabs on request or on the widget's refresh interval, all without focusing them.
/// </summary>
internal sealed class CompanionBridge : IDisposable
{
    private readonly BridgeServer _server;
    private readonly WidgetSupervisor _supervisor;
    private readonly Func<EdgeWidgetsConfig> _config;
    private readonly FileLog _log;
    private readonly System.Windows.Forms.Timer _refreshTimer;
    private readonly Dictionary<string, (BridgeConnection Conn, int TabId)> _map = new();
    private readonly Dictionary<string, DateTime> _lastRefresh = new();
    private readonly HashSet<string> _failed = new();

    public CompanionBridge(string scope, WidgetSupervisor supervisor, Func<EdgeWidgetsConfig> config, FileLog log)
    {
        _supervisor = supervisor;
        _config = config;
        _log = log;
        _server = new BridgeServer(scope) { Log = m => _log.Info(m) };
        _server.MessageReceived += OnMessage;
        _server.Disconnected += _ => Rematch();
        _server.Start();

        try
        {
            if (BridgeRegistration.Register(Application.ExecutablePath))
                _log.Info($"registered native messaging host for the companion extension ({Application.ExecutablePath})");
        }
        catch (Exception ex) { _log.Warn("could not register the native messaging host: " + ex.Message); }

        _refreshTimer = new System.Windows.Forms.Timer { Interval = 30_000 };
        _refreshTimer.Tick += (_, _) =>
        {
            try { RefreshDue(); }
            catch (Exception ex) { _log.Error("auto refresh error", ex); }
        };
        _refreshTimer.Start();
    }

    /// <summary>True if at least one Edge profile has the extension running.</summary>
    public bool IsConnected => _server.Connections.Count > 0;

    public bool IsLinked(string widgetId) => _map.ContainsKey(widgetId);

    /// <summary>
    /// The Edge profiles that shown widgets use, and whether the extension is working in each
    /// (a widget of that profile is linked to its tab). A profile with no running widget yet counts as not known.
    /// </summary>
    public IReadOnlyList<(string Profile, bool Connected)> ProfileStatus() =>
        _config().Widgets.Where(w => w.Enabled)
            .GroupBy(w => string.IsNullOrWhiteSpace(w.EdgeProfile) ? "Default" : w.EdgeProfile, StringComparer.OrdinalIgnoreCase)
            .Select(g => (g.Key, g.Any(w => _map.ContainsKey(w.Id))))
            .ToList();

    /// <summary>The extension version shipped with this app (from extension\manifest.json).</summary>
    public string? ExpectedVersion { get; } = BridgeRegistration.ReadExtensionVersion(
        BridgeRegistration.FindExtensionFolder(AppContext.BaseDirectory));

    /// <summary>
    /// The version Edge is running if it differs from the one installed with the app (Edge keeps
    /// running the old code of an unpacked extension until it's reloaded), else null.
    /// </summary>
    public string? OutdatedVersion
    {
        get
        {
            if (ExpectedVersion is null) return null;
            foreach (var c in _server.Connections)
            {
                if (c.Version is null && DateTime.UtcNow - c.ConnectedUtc < TimeSpan.FromSeconds(5)) continue; // hello not here yet
                if (c.Version != ExpectedVersion) return c.Version ?? "older";
            }
            return null;
        }
    }

    /// <summary>The extension's "Add as widget" button: url, page title, and the Edge profile
    /// that sent it if known (learned from widgets already linked through the same connection).</summary>
    public event Action<string, string, string?>? AddWidgetRequested;

    public int LinkedCount => _map.Count;

    /// <summary>True while the widget's page is on an error page (offline, DNS, ...).</summary>
    public bool HasFailed(string widgetId) => _failed.Contains(widgetId);

    /// <summary>Reloads every linked widget in the background (e.g. after the PC wakes up).</summary>
    public int ReloadAll()
    {
        int n = 0;
        foreach (var id in _map.Keys.ToList())
            if (TryReload(id)) n++;
        return n;
    }

    private readonly HashSet<string> _selfReloadAsked = new();

    /// <summary>
    /// Asks an outdated extension (0.12 or later knows how) to reload itself, so Edge picks up the
    /// files the app update installed without a click in edge://extensions. Once per old version,
    /// so an extension loaded from some other folder can't loop.
    /// </summary>
    private void TrySelfReload(BridgeConnection conn, string? running)
    {
        if (!BridgeVersions.ShouldSelfReload(running, ExpectedVersion)) return;
        if (!_selfReloadAsked.Add(running!)) return;
        _log.Info($"asking companion extension {running} to reload itself to pick up {ExpectedVersion}");
        conn.Send(new BridgeMessage { Type = "selfReload" });
    }

    private void OnMessage(BridgeConnection conn, BridgeMessage msg)
    {
        if (msg.Type == "hello")
        {
            conn.Version = msg.Version;
            _log.Info($"companion extension {msg.Version} (installed with the app: {ExpectedVersion ?? "unknown"})");
            TrySelfReload(conn, msg.Version);
        }
        else if (msg.Type == "tabs" && msg.Tabs is not null)
        {
            conn.Tabs = msg.Tabs;
            Rematch();
            foreach (var (id, link) in _map)
                if (link.Conn == conn && conn.Tabs.Any(t => t.TabId == link.TabId && t.Status == "complete") && _failed.Remove(id))
                    _log.Info($"[{id}] page loaded again");
        }
        else if (msg.Type == "loadFailed" && msg.TabId is int tab)
        {
            var id = _map.FirstOrDefault(kv => kv.Value.Conn == conn && kv.Value.TabId == tab).Key;
            if (id is not null && _failed.Add(id))
                _log.Warn($"[{id}] page failed to load ({msg.Error}); the extension retries when the network is back");
        }
        else if (msg.Type == "addWidget" && !string.IsNullOrWhiteSpace(msg.Url))
        {
            string? profile = _map
                .Where(kv => kv.Value.Conn == conn)
                .Select(kv => _supervisor.Get(kv.Key)?.Definition.EdgeProfile)
                .FirstOrDefault(p => !string.IsNullOrEmpty(p));
            _log.Info($"extension asked to add {msg.Url} as a widget (profile {profile ?? "unknown"})");
            AddWidgetRequested?.Invoke(msg.Url!, msg.Title ?? "", profile);
        }
        else if (msg.Type == "picked" && msg.RequestId is { } rid && _picks.Remove(rid, out var onPicked))
        {
            onPicked(msg.Selector, msg.Background);
        }
        else if (msg.Type == "done" && msg.Ok == false)
        {
            _log.Warn($"companion extension: {msg.Error}");
        }
    }

    /// <summary>Re-pairs widgets with tabs and (re)applies zoom and CSS. Cheap; the extension skips no-ops.</summary>
    public void Rematch()
    {
        bool sameScale = MonitorLayout.QueryAll().Select(m => m.Dpi).Distinct().Count() <= 1;
        var running = _config().Widgets
            .Select(w => _supervisor.Get(w.Id))
            .Where(h => h is { State: WidgetState.Running } && IsWindow(h.Hwnd))
            .Select(h => WindowOf(h!.Definition.Id, h.Hwnd, comparePosition: sameScale && !h.Parked))
            .ToList();

        // The tabs of every Edge profile are compared together, so the best fit wins, not the first profile.
        var before = new Dictionary<string, (BridgeConnection Conn, int TabId)>(_map);
        var owner = new Dictionary<BridgeTab, BridgeConnection>(ReferenceEqualityComparer.Instance);
        foreach (var conn in _server.Connections)
            foreach (var tab in conn.Tabs) owner[tab] = conn;
        _map.Clear();
        foreach (var (id, tab) in BridgeMatcher.Match(running, owner.Keys,
                     (id, t) => before.TryGetValue(id, out var b) && b.Conn == owner[t] && b.TabId == t.TabId))
            _map[id] = (owner[tab], tab.TabId);

        foreach (var id in _map.Keys.Except(before.Keys)) _log.Info($"[{id}] linked to its Edge tab through the companion extension");
        ApplyAll();
    }

    private static WidgetWindow WindowOf(string id, IntPtr hwnd, bool comparePosition)
    {
        GetWindowRect(hwnd, out var r);
        uint dpi = GetDpiForWindow(hwnd);
        return new WidgetWindow(id, TitleOf(hwnd), r.Left, r.Top, r.Width, r.Bottom - r.Top, dpi > 0 ? dpi / 96.0 : 1, comparePosition);
    }

    /// <summary>The address the linked tab reported last, also while it's still loading.</summary>
    private static string? PageUrl((BridgeConnection Conn, int TabId) link) =>
        link.Conn.Tabs.FirstOrDefault(t => t.TabId == link.TabId)?.Url;

    private void ApplyAll()
    {
        foreach (var (id, link) in _map)
        {
            var def = _supervisor.Get(id)?.Definition;
            if (def is null) continue;
            string css = def.CssFor(PageUrl(link));
            bool sent = link.Conn.Send(BridgeMessage.Apply(link.TabId, def.Zoom, css, def.Look));
            // Logged when a widget's style changes, so a style that doesn't show can be traced.
            string key = $"{link.TabId}|{def.Zoom}|{def.Look}|{css}";
            if (!_sentStyle.TryGetValue(id, out var last) || last != key || !sent)
            {
                _log.Info($"[{id}] {(sent ? "sent" : "could not send")} style to tab {link.TabId} ({css.Length} chars of CSS, zoom {def.Zoom:0.##}{(def.Look.Length > 0 ? ", look " + def.Look : "")})");
                if (sent) _sentStyle[id] = key; else _sentStyle.Remove(id);
            }
        }
    }

    private readonly Dictionary<string, string> _sentStyle = new();

    private readonly Dictionary<string, Action<string?, string?>> _picks = new();

    /// <summary>
    /// Lets the person click the part of the widget's page to keep. The callback gets the part's
    /// selector and background (null selector if cancelled). False if the widget isn't linked.
    /// </summary>
    public bool StartPick(string widgetId, Action<string?, string?> onPicked)
    {
        if (!_map.TryGetValue(widgetId, out var link)) return false;
        string rid = "pick-" + Guid.NewGuid().ToString("N")[..8];
        _picks[rid] = onPicked;
        if (link.Conn.Send(BridgeMessage.Pick(link.TabId, rid))) return true;
        _picks.Remove(rid);
        return false;
    }

    /// <summary>Sends the widget's current zoom and CSS to its tab now (live preview while editing).</summary>
    public void ApplyNow(string widgetId)
    {
        if (!_map.TryGetValue(widgetId, out var link)) return;
        var def = _supervisor.Get(widgetId)?.Definition;
        if (def is not null) link.Conn.Send(BridgeMessage.Apply(link.TabId, def.Zoom, def.CssFor(PageUrl(link)), def.Look));
    }

    /// <summary>True if the extension reports the widget's tab as still loading.</summary>
    public bool IsLoading(string widgetId) =>
        _map.TryGetValue(widgetId, out var link) && link.Conn.Tabs.FirstOrDefault(t => t.TabId == link.TabId) is { Status: not "complete" };

    /// <summary>The address the widget's tab shows now, once loaded, if the extension reported it.</summary>
    public string? CurrentUrl(string widgetId) =>
        _map.TryGetValue(widgetId, out var link) && link.Conn.Tabs.FirstOrDefault(t => t.TabId == link.TabId) is { Status: "complete" } tab
            ? tab.Url : null;

    /// <summary>Opens the widget's own page again in its tab, in the background. False if it isn't linked.</summary>
    public bool TryNavigate(string widgetId, string url)
    {
        if (!_map.TryGetValue(widgetId, out var link)) return false;
        if (!link.Conn.Send(BridgeMessage.Navigate(link.TabId, url))) return false;
        _log.Info($"[{widgetId}] back to its page");
        return true;
    }

    /// <summary>Reloads the widget's tab in the background. False if it isn't linked.</summary>
    public bool TryReload(string widgetId)
    {
        if (!_map.TryGetValue(widgetId, out var link)) return false;
        if (!link.Conn.Send(BridgeMessage.Reload(link.TabId))) return false;
        _lastRefresh[widgetId] = DateTime.UtcNow;
        _log.Info($"[{widgetId}] refreshed in the background");
        return true;
    }

    private void RefreshDue()
    {
        var now = DateTime.UtcNow;
        foreach (var w in _config().Widgets)
        {
            if (w.RefreshMinutes <= 0 || !w.Enabled || !_map.ContainsKey(w.Id)) continue;
            if (!_lastRefresh.TryGetValue(w.Id, out var last))
            {
                _lastRefresh[w.Id] = now; // start counting from when it was linked
                continue;
            }
            if (now - last >= TimeSpan.FromMinutes(w.RefreshMinutes)) TryReload(w.Id);
        }
    }

    public void Dispose()
    {
        _refreshTimer.Dispose();
        _server.Dispose();
    }
}
