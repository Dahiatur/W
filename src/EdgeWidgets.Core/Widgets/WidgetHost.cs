using System.Diagnostics;
using EdgeWidgets.Core.Config;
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
    private readonly Action<string> _log;

    private HashSet<IntPtr>? _snapshot;
    private readonly Stopwatch _launchClock = new();
    private readonly Stopwatch _runningClock = new();
    private DateTime _nextLaunchAt;
    private int _failures;
    private Insets? _insets;
    private bool _insetsMeasured;
    private RECT _expectedWindowRect;

    public WidgetDefinition Definition { get; private set; }
    public IntPtr Hwnd { get; private set; }
    public WidgetState State { get; private set; } = WidgetState.Stopped;
    public string Status { get; private set; } = "stopped";

    private readonly string _scope;

    public WidgetHost(WidgetDefinition def, string scope, IBrowserLauncher launcher, WindowFinder finder, DesktopLayer layer, Action<string> log)
    {
        _scope = scope;
        Definition = def.Clone();
        _launcher = launcher;
        _finder = finder;
        _layer = layer;
        _log = m => log($"[{Definition.Name}#{Definition.Id}] {m}");
    }

    public bool IsLaunching => State == WidgetState.Launching;

    /// <summary>How long the current window has been attached.</summary>
    public TimeSpan RunningFor => State == WidgetState.Running ? _runningClock.Elapsed : TimeSpan.Zero;

    /// <summary>Takes over an existing window (one this manager tagged in an earlier run).</summary>
    public void Adopt(IntPtr hwnd)
    {
        _log($"re-adopting existing window 0x{hwnd:X}");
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
        var req = new AppWindowRequest(Definition.Id, Definition.Url, Definition.EdgeProfile,
            Definition.X, Definition.Y, Definition.Width, Definition.Height);
        _log($"launching: {_launcher.BuildArguments(req)}");
        try
        {
            _launcher.Launch(req);
            State = WidgetState.Launching;
            Status = "launching";
            _launchClock.Restart();
        }
        catch (Exception ex)
        {
            Fail($"launch failed: {ex.Message}");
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
            anyNew ??= w;
            if (title is null || w.Title.Contains(title, StringComparison.OrdinalIgnoreCase))
            {
                Attach(w.Handle);
                return;
            }
        }
        // A sign-in page or slow title: after a while accept any new window.
        if (anyNew is not null && _launchClock.Elapsed > TimeSpan.FromSeconds(10))
        {
            _log($"title \"{title}\" not seen, taking new window \"{anyNew.Title}\"");
            Attach(anyNew.Handle);
            return;
        }
        if (_launchClock.Elapsed > LaunchTimeout) Fail("no window appeared within 30 s");
    }

    private void Attach(IntPtr hwnd)
    {
        Hwnd = hwnd;
        WidgetMarker.Mark(hwnd, _scope, Definition.Id);
        _insetsMeasured = false;
        _insets = null;
        WindowStyler.StripFrame(hwnd);
        // Size first so Chromium lays out the page at the final size, then measure.
        var r = TargetRect;
        SetWindowPos(hwnd, IntPtr.Zero, r.Left, r.Top, r.Width, r.Height, SWP_NOZORDER | SWP_NOACTIVATE);
        TryMeasureInsets();
        ApplyGeometry();
        _layer.Add(hwnd);
        State = WidgetState.Running;
        Status = "running";
        _runningClock.Restart();
        _log($"attached 0x{hwnd:X} \"{TitleOf(hwnd)}\" at {TargetRect}, insets {Insets}");
    }

    private RECT TargetRect => new()
    {
        Left = Definition.X, Top = Definition.Y,
        Right = Definition.X + Definition.Width, Bottom = Definition.Y + Definition.Height,
    };

    private double Scale => Hwnd == IntPtr.Zero ? 1.0 : Math.Max(1, GetDpiForWindow(Hwnd)) / 96.0;

    private Insets Insets => _insets ?? Scaled(FallbackInsets96);

    private Insets Scaled(Insets i)
    {
        double s = Scale;
        return new Insets((int)Math.Round(i.Left * s), (int)Math.Round(i.Top * s), (int)Math.Round(i.Right * s), (int)Math.Round(i.Bottom * s));
    }

    private void TryMeasureInsets()
    {
        if (WindowStyler.MeasureContentInsets(Hwnd) is not Insets m) return;
        // Ignore a measurement taken before the page HWND has been laid out.
        if (m.Top > 200 || m.Left > 100 || m.Right > 100 || m.Bottom > 100) return;
        _insetsMeasured = true;
        if (_insets != m)
        {
            _insets = m;
            if (State == WidgetState.Running) ApplyGeometry();
        }
    }

    /// <summary>Places the window so its page area covers the target rect, then clips and fades it.</summary>
    private void ApplyGeometry()
    {
        var target = TargetRect;
        _expectedWindowRect = WindowStyler.Expand(target, Insets);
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
        var i = Insets;
        int type = GetWindowRgnBox(Hwnd, out var box);
        bool ok = type > 1 && box.Left == i.Left && box.Top == i.Top &&
                  Math.Abs(box.Width - Definition.Width) <= 1 && Math.Abs(box.Height - Definition.Height) <= 1;
        if (!ok) WindowStyler.ClipToContent(Hwnd, TargetRect, i, (int)Math.Round(Definition.CornerRadius * Scale));
    }

    private void TickRunning()
    {
        if (!IsWindow(Hwnd))
        {
            _layer.Remove(Hwnd);
            Hwnd = IntPtr.Zero;
            Fail("window closed or Edge exited");
            return;
        }
        if (_runningClock.Elapsed > StableAfter) _failures = 0;

        if (WindowStyler.NeedsRestyle(Hwnd))
        {
            _log("Edge restored the frame or taskbar style, re-stripping");
            WindowStyler.StripFrame(Hwnd);
            ApplyGeometry();
        }
        _layer.Enforce(Hwnd);
        EnsureClip();
        if (!_insetsMeasured) TryMeasureInsets();

        // Locked widgets never move: put them back if anything moved or resized them.
        GetWindowRect(Hwnd, out var now);
        if (!IsIconic(Hwnd) && (now.Left != _expectedWindowRect.Left || now.Top != _expectedWindowRect.Top ||
                                now.Width != _expectedWindowRect.Width || now.Height != _expectedWindowRect.Height))
        {
            _log($"moved to {now}, putting back to {_expectedWindowRect}");
            ApplyGeometry();
        }
    }

    private void Fail(string why)
    {
        _failures++;
        // 2 s, 5 s, 15 s, 30 s, then every 60 s.
        int[] delays = { 2, 5, 15, 30, 60 };
        int delay = delays[Math.Min(_failures - 1, delays.Length - 1)];
        _nextLaunchAt = DateTime.UtcNow.AddSeconds(delay);
        State = WidgetState.WaitingToLaunch;
        Status = $"{why}; retrying in {delay}s";
        _log(Status);
    }

    /// <summary>Applies an edited definition. Returns false if the window must be relaunched.</summary>
    public void Update(WidgetDefinition def)
    {
        var old = Definition;
        Definition = def.Clone();
        if (State != WidgetState.Running) return;
        if (old.NeedsRelaunch(def))
        {
            _log("URL or profile changed, relaunching");
            Close();
            RequestStart();
        }
        else if (!old.SameGeometry(def))
        {
            _log($"geometry changed to {TargetRect}");
            ApplyGeometry();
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
        _log(ok ? $"zoom set to {ZoomController.Snap(Definition.Zoom):P0}" : "could not focus the widget to set zoom");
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
            _log("closed");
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
