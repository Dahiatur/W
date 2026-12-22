using System.Diagnostics;
using EdgeWidgets.Core.Config;
using EdgeWidgets.Core.Diagnostics;
using EdgeWidgets.Core.Launching;
using EdgeWidgets.Core.Layering;
using EdgeWidgets.Core.Windows;
using static EdgeWidgets.Core.Native.NativeMethods;

namespace EdgeWidgets.Core.Widgets;

public enum WidgetState { Stopped, WaitingToLaunch, Launching, Running }

/// <summary>
/// Owns one widget: launches or adopts its Edge app window, turns it into a widget (no frame,
/// hidden from taskbar/Alt-Tab, title bar clipped, desktop layer) and repairs it on every tick.
/// All methods run on the UI thread; nothing here blocks.
/// </summary>
public sealed class WidgetHost
{
    /// <summary>Page insets used until the real ones can be measured (Edge 159 at 120 DPI, scaled).</summary>
    private static readonly Insets FallbackInsets96 = new(6, 29, 6, 6);

    private static readonly TimeSpan LaunchTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan StableAfter = TimeSpan.FromSeconds(60);

    private readonly IBrowserLauncher _launcher;
    private readonly WindowFinder _finder;
    private readonly DesktopLayer _layer;
    private readonly Action<LogLevel, string> _log;

    private HashSet<IntPtr>? _snapshot;
    private readonly Stopwatch _launchClock = new();
    private readonly Stopwatch _runningClock = new();
    private DateTime _nextLaunchAt;
    private int _failures;
    private Insets? _insets;
    private bool _insetsMeasured;
    private RECT _expectedWindowRect;
    private uint _lastWindowDpi;
    private IReadOnlyList<MonitorSnapshot> _monitors;

    public WidgetDefinition Definition { get; private set; }
    public ResolvedPlacement Placement { get; private set; }
    public RECT EffectiveTargetRect => Placement.Rect;
    public IntPtr Hwnd { get; private set; }
    public WidgetState State { get; private set; } = WidgetState.Stopped;
    public string Status { get; private set; } = "stopped";

    private readonly string _scope;

    public WidgetHost(WidgetDefinition def, string scope, IBrowserLauncher launcher, WindowFinder finder, DesktopLayer layer, Action<string> log, IReadOnlyList<MonitorSnapshot>? monitors = null)
        : this(def, scope, launcher, finder, layer, (_, m) => log(m), monitors) { }

    public WidgetHost(WidgetDefinition def, string scope, IBrowserLauncher launcher, WindowFinder finder, DesktopLayer layer, Action<LogLevel, string> log, IReadOnlyList<MonitorSnapshot>? monitors = null)
    {
        _scope = scope;
        Definition = def.Clone();
        _monitors = monitors ?? MonitorLayout.QueryAll();
        Placement = MonitorLayout.Resolve(Definition, _monitors);
        _launcher = launcher;
        _finder = finder;
        _layer = layer;
        _log = (lvl, m) => log(lvl, $"[{Definition.Name}#{Definition.Id}] {m}");
    }

    public bool IsLaunching => State == WidgetState.Launching;

    /// <summary>How long the current window has been attached.</summary>
    public TimeSpan RunningFor => State == WidgetState.Running ? _runningClock.Elapsed : TimeSpan.Zero;

    /// <summary>Takes over an existing window (one this manager tagged in an earlier run).</summary>
    public void Adopt(IntPtr hwnd)
    {
        _log(LogLevel.Info, $"re-adopting existing window 0x{hwnd:X}");
        Attach(hwnd);
    }

    /// <summary>Asks for a launch as soon as the supervisor allows it.</summary>
    public void RequestStart()
    {
        if (State is WidgetState.Running or WidgetState.Launching) return;
        State = WidgetState.WaitingToLaunch;
        Status = "waiting to launch";
        _nextLaunchAt = DateTime.MinValue;
    }

    public bool ReadyToLaunch(DateTime now) => State == WidgetState.WaitingToLaunch && now >= _nextLaunchAt;

    /// <summary>Starts Edge. The window is picked up by <see cref="Tick"/>.</summary>
    public void BeginLaunch()
    {
        _snapshot = _finder.Snapshot();
        var t = EffectiveTargetRect;
        var req = new AppWindowRequest(Definition.Id, Definition.LaunchUrl, Definition.EdgeProfile,
            t.Left, t.Top, t.Width, t.Height);
        _log(LogLevel.Info, $"launching: {_launcher.BuildArguments(req)}");
        try
        {
            _launcher.Launch(req);
            State = WidgetState.Launching;
            Status = "launching";
            _launchClock.Restart();
        }
        catch (Exception ex)
        {
            Fail($"launch failed: {ex.Message}", LogLevel.Error);
        }
    }

    /// <summary>Called about once a second by the supervisor.</summary>
    public void Tick()
    {
        switch (State)
        {
            case WidgetState.Launching:
                TickLaunching();
                break;
            case WidgetState.Running:
                TickRunning();
                break;
        }
    }

    private void TickLaunching()
    {
        var title = string.IsNullOrWhiteSpace(Definition.TitleMatch) ? null : Definition.TitleMatch;
        BrowserWindow? anyNew = null;
        foreach (var w in _finder.Enumerate())
        {
            if (_snapshot!.Contains(w.Handle) || WidgetMarker.IsTagged(w.Handle)) continue;
            if (WindowFinder.IsTabbedBrowserWindow(w.Title)) continue; // the user opened a normal window
            // Edge's bubbles (translate, downloads, sign-in prompts) are owned popups of another
            // window; an app window never has an owner.
            if (GetWindow(w.Handle, GW_OWNER) != IntPtr.Zero) continue;
            anyNew ??= w;
            if (title is null || w.Title.Contains(title, StringComparison.OrdinalIgnoreCase) ||
                (Definition.SignInFirst && w.Title.Contains("Google", StringComparison.OrdinalIgnoreCase))) // the sign-in page
            {
                Attach(w.Handle);
                return;
            }
        }
        // A sign-in page or slow title: after a while accept any new window.
        if (anyNew is not null && _launchClock.Elapsed > TimeSpan.FromSeconds(10))
        {
            _log(LogLevel.Warn, $"title \"{title}\" not seen, taking new window \"{anyNew.Title}\"");
            Attach(anyNew.Handle);
            return;
        }
        if (_launchClock.Elapsed > LaunchTimeout) Fail("no window appeared within 30 s", LogLevel.Error);
    }

    private void Attach(IntPtr hwnd)
    {
        Hwnd = hwnd;
        WidgetMarker.Mark(hwnd, _scope, Definition.Id);
        _insetsMeasured = false;
        _insets = null;
        _lastWindowDpi = GetDpiForWindow(hwnd);
        WindowStyler.StripFrame(hwnd);
        // Size first so Chromium lays out the page at the final size, then measure.
        var r = EffectiveTargetRect;
        SetWindowPos(hwnd, IntPtr.Zero, r.Left, r.Top, r.Width, r.Height, SWP_NOZORDER | SWP_NOACTIVATE);
        TryMeasureInsets();
        ApplyGeometry();
        _layer.Add(hwnd);
        State = WidgetState.Running;
        Status = "running";
        _runningClock.Restart();
        string rescuedNote = Placement.IsRescued ? $" (rescued onto {Placement.Monitor})" : "";
        _log(Placement.IsRescued ? LogLevel.Warn : LogLevel.Info,
            $"attached 0x{hwnd:X} \"{TitleOf(hwnd)}\" at {r}{rescuedNote}, dpi {_lastWindowDpi}, insets {Insets}");
    }

    private double Scale => Hwnd == IntPtr.Zero ? Math.Max(1.0, Placement.Dpi / 96.0) : Math.Max(1, GetDpiForWindow(Hwnd)) / 96.0;

    private Insets Insets => _insets ?? Scaled(FallbackInsets96);

    /// <summary>The Edge frame around the page (title bar and borders) that the widget clips away.</summary>
    public Insets ContentInsets => Insets;

    private Insets Scaled(Insets i) => ScaleInsets(i, Scale);

    private static Insets ScaleInsets(Insets i, double ratio) => new(
        Math.Max(0, (int)Math.Round(i.Left * ratio)),
        Math.Max(0, (int)Math.Round(i.Top * ratio)),
        Math.Max(0, (int)Math.Round(i.Right * ratio)),
        Math.Max(0, (int)Math.Round(i.Bottom * ratio)));

    private void TryMeasureInsets()
    {
        if (WindowStyler.MeasureContentInsets(Hwnd) is not Insets m) return;
        // Ignore a measurement taken before the page HWND has been laid out.
        if (!WindowStyler.IsPlausibleInsets(m, Scale)) return;
        _insetsMeasured = true;
        if (_insets != m)
        {
            _insets = m;
            if (State == WidgetState.Running) ApplyGeometry();
        }
    }

    /// <summary>Places the window so its page area covers the target rect, then clips and fades it.</summary>
    private bool _parked;

    /// <summary>
    /// A stacked widget that isn't the one showing: its window stays open (so flipping to it is
    /// instant) but sits far off screen. Its saved place is not changed.
    /// </summary>
    public bool Parked
    {
        get => _parked;
        set
        {
            if (_parked == value) return;
            _parked = value;
            _log(LogLevel.Info, value ? "hidden off screen (quiet mode, or another widget of its stack is showing)" : "showing again");
            if (State == WidgetState.Running && IsWindow(Hwnd)) ApplyGeometry();
        }
    }

    /// <summary>How far off screen a parked widget's window goes.</summary>
    public const int ParkedX = -30000;

    private void ApplyGeometry()
    {
        var target = EffectiveTargetRect;
        _expectedWindowRect = WindowStyler.Expand(target, Insets);
        if (_parked)
        {
            int dx = ParkedX - _expectedWindowRect.Left;
            _expectedWindowRect.Left += dx;
            _expectedWindowRect.Right += dx;
        }
        var w = _expectedWindowRect;
        SetWindowPos(Hwnd, IntPtr.Zero, w.Left, w.Top, w.Width, w.Height, SWP_NOZORDER | SWP_NOACTIVATE);
        WindowStyler.ClipToContent(Hwnd, target, Insets, (int)Math.Round(Definition.CornerRadius * Scale));
        WindowStyler.SetOpacity(Hwnd, Definition.Opacity);
    }

    /// <summary>
    /// Chromium resets the window region itself whenever the window is resized (and on some
    /// other events), which brings back the black frame and title bar area. Re-applies the clip
    /// if it is gone or wrong. Cheap; called often.
    /// </summary>
    public void EnsureClip()
    {
        if (State != WidgetState.Running || !IsWindow(Hwnd)) return;
        try
        {
            var target = EffectiveTargetRect;
            var i = Insets;
            int type = GetWindowRgnBox(Hwnd, out var box);
            bool rgnOk = type > 1 && box.Left == i.Left && box.Top == i.Top &&
                         Math.Abs(box.Width - target.Width) <= 1 && Math.Abs(box.Height - target.Height) <= 1;
            bool backdropBad = WindowStyler.HasDwmBackdrop(Hwnd);
            if (!rgnOk || backdropBad)
            {
                _log(LogLevel.Warn, $"re-applying clip (rgnOk={rgnOk}, type={type}, box={box}, expected=({i.Left},{i.Top}) {target.Width}x{target.Height}, dwmBackdrop={backdropBad})");
                WindowStyler.ClipToContent(Hwnd, target, i, (int)Math.Round(Definition.CornerRadius * Scale));
            }
        }
        catch (Exception ex)
        {
            _log(LogLevel.Error, $"EnsureClip failed: {ex}");
        }
    }

    private void CheckDpiChange()
    {
        if (State != WidgetState.Running || !IsWindow(Hwnd)) return;
        uint dpi = GetDpiForWindow(Hwnd);
        if (dpi == 0 || dpi == _lastWindowDpi) return;
        _log(LogLevel.Info, $"window DPI changed {_lastWindowDpi} -> {dpi}, re-measuring insets");
        if (_insets is Insets prev && _lastWindowDpi > 0)
            _insets = ScaleInsets(prev, (double)dpi / _lastWindowDpi);
        _lastWindowDpi = dpi;
        _insetsMeasured = false;
        ApplyGeometry();
        TryMeasureInsets();
    }

    /// <summary>Re-resolves placement after a monitor topology or DPI change.</summary>
    public void OnDisplayChanged(IReadOnlyList<MonitorSnapshot> monitors)
    {
        _monitors = monitors;
        var prev = Placement;
        Placement = MonitorLayout.Resolve(Definition, monitors);
        if (prev.IsRescued != Placement.IsRescued)
        {
            _log(Placement.IsRescued ? LogLevel.Warn : LogLevel.Info,
                Placement.IsRescued
                    ? $"monitor \"{Definition.Monitor}\" unavailable; rescued widget to {Placement.Monitor} at {Placement.Rect}"
                    : $"monitor \"{Definition.Monitor}\" available again; restored widget to {Placement.Rect}");
        }
        else if (!prev.Rect.Equals(Placement.Rect))
        {
            _log(LogLevel.Info, $"display changed; updated target rect to {Placement.Rect} (dpi {Placement.Dpi})");
        }

        if (State != WidgetState.Running || !IsWindow(Hwnd)) return;
        _lastWindowDpi = GetDpiForWindow(Hwnd);
        _insetsMeasured = false;
        if (prev.Dpi != Placement.Dpi && _insets is Insets prevIns && prev.Dpi > 0)
            _insets = ScaleInsets(prevIns, (double)Placement.Dpi / prev.Dpi);
        ApplyGeometry();
        TryMeasureInsets();
    }

    private void TickRunning()
    {
        if (!IsWindow(Hwnd))
        {
            _layer.Remove(Hwnd);
            Hwnd = IntPtr.Zero;
            Fail("window closed or Edge exited", LogLevel.Warn);
            return;
        }
        if (_runningClock.Elapsed > StableAfter) _failures = 0;

        if (WindowStyler.NeedsRestyle(Hwnd))
        {
            _log(LogLevel.Warn, "Edge restored the frame or taskbar style, re-stripping");
            WindowStyler.StripFrame(Hwnd);
            ApplyGeometry();
        }
        _layer.Enforce(Hwnd);
        CheckDpiChange();
        EnsureClip();
        if (!_insetsMeasured) TryMeasureInsets();

        // Locked widgets never move: put them back if anything moved or resized them.
        GetWindowRect(Hwnd, out var now);
        if (!IsIconic(Hwnd) && (now.Left != _expectedWindowRect.Left || now.Top != _expectedWindowRect.Top ||
                                now.Width != _expectedWindowRect.Width || now.Height != _expectedWindowRect.Height))
        {
            _log(LogLevel.Warn, $"moved to {now}, putting back to {_expectedWindowRect}");
            ApplyGeometry();
        }
    }

    private void Fail(string why, LogLevel level = LogLevel.Error)
    {
        _failures++;
        // 2 s, 5 s, 15 s, 30 s, then every 60 s.
        int[] delays = { 2, 5, 15, 30, 60 };
        int delay = delays[Math.Min(_failures - 1, delays.Length - 1)];
        _nextLaunchAt = DateTime.UtcNow.AddSeconds(delay);
        State = WidgetState.WaitingToLaunch;
        Status = $"{why}; retrying in {delay}s";
        _log(level, Status);
    }

    /// <summary>Applies an edited definition.</summary>
    public void Update(WidgetDefinition def, IReadOnlyList<MonitorSnapshot>? monitors = null)
    {
        var old = Definition;
        var oldPlacement = Placement;
        Definition = def.Clone();
        if (monitors is not null) _monitors = monitors;
        Placement = MonitorLayout.Resolve(Definition, _monitors);
        if (State != WidgetState.Running) return;
        if (old.NeedsRelaunch(def))
        {
            _log(LogLevel.Info, "URL or profile changed, relaunching");
            Close();
            RequestStart();
        }
        else if (!old.SameGeometry(def) || !oldPlacement.Rect.Equals(Placement.Rect))
        {
            _log(LogLevel.Debug, $"geometry changed to {EffectiveTargetRect}");
            if (oldPlacement.Dpi != Placement.Dpi)
            {
                if (_insets is Insets prevIns && oldPlacement.Dpi > 0)
                    _insets = ScaleInsets(prevIns, (double)Placement.Dpi / oldPlacement.Dpi);
                _insetsMeasured = false;
            }
            ApplyGeometry();
            CheckDpiChange();
        }
    }

    /// <summary>
    /// Sets the page zoom to the definition's value (see <see cref="ZoomController"/>). Call only
    /// right after a user action in this app, while it is in the foreground.
    /// </summary>
    public bool ApplyZoom()
    {
        if (State != WidgetState.Running || !IsWindow(Hwnd)) return false;
        bool ok = ZoomController.Apply(Hwnd, Definition.Zoom);
        _log(ok ? LogLevel.Info : LogLevel.Warn,
            ok ? $"zoom set to {ZoomController.Snap(Definition.Zoom):P0}" : "could not focus the widget to set zoom");
        return ok;
    }

    /// <summary>Reloads the widget page on explicit user request.</summary>
    public bool Refresh()
    {
        if (State != WidgetState.Running || !IsWindow(Hwnd)) return false;
        bool ok = ZoomController.Reload(Hwnd);
        _log(ok ? LogLevel.Info : LogLevel.Warn, ok ? "refreshed page" : "could not focus the widget to refresh");
        return ok;
    }

    /// <summary>Closes the widget window and stops managing it.</summary>
    public void Close()
    {
        if (Hwnd != IntPtr.Zero)
        {
            _layer.Remove(Hwnd);
            if (IsWindow(Hwnd))
            {
                WidgetMarker.Unmark(Hwnd);
                PostMessage(Hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
            }
            _log(LogLevel.Info, "closed");
        }
        Hwnd = IntPtr.Zero;
        State = WidgetState.Stopped;
        Status = "stopped";
    }

    /// <summary>Stops managing the window but leaves it on screen (still styled and tagged).</summary>
    public void Detach()
    {
        if (Hwnd != IntPtr.Zero) _layer.Remove(Hwnd);
        Hwnd = IntPtr.Zero;
        State = WidgetState.Stopped;
        Status = "stopped";
    }
}
