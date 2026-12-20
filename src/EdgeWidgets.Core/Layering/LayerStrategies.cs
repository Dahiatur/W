using EdgeWidgets.Core.Windows;
using static EdgeWidgets.Core.Native.NativeMethods;

namespace EdgeWidgets.Core.Layering;

/// <summary>Keeps a widget window on the desktop layer.</summary>
public interface ILayerStrategy : IDisposable
{
    string Name { get; }

    /// <summary>Places the window at <paramref name="screenRect"/> (physical screen pixels).</summary>
    void Attach(IntPtr hwnd, RECT screenRect);

    /// <summary>Moves/resizes an attached window without changing its layer.</summary>
    void Reposition(IntPtr hwnd, RECT screenRect);

    /// <summary>Puts the window back as a normal top-level window.</summary>
    void Detach(IntPtr hwnd, OriginalWindowState original);

    /// <summary>Called periodically and on window events to repair the layering.</summary>
    void Maintain(IntPtr hwnd);

    /// <summary>Log sink for diagnostics.</summary>
    Action<string>? Log { get; set; }
}

/// <summary>
/// Strategy 1: make the widget a child of a desktop window, so it is part of the desktop and
/// survives Win+D. <see cref="ReparentTarget.Wallpaper"/> puts it in the wallpaper WorkerW
/// (under the icons); <see cref="ReparentTarget.Icons"/> puts it in the window holding the
/// icons, above SHELLDLL_DefView, so it can receive mouse input.
/// </summary>
public sealed class ReparentStrategy : ILayerStrategy
{
    private readonly ReparentTarget _target;
    private readonly bool _childStyle;
    private DesktopHost? _host;
    private RECT _screenRect;

    public ReparentStrategy(ReparentTarget target, bool childStyle)
    {
        _target = target;
        _childStyle = childStyle;
    }

    public string Name => $"reparent-{_target.ToString().ToLowerInvariant()}{(_childStyle ? "+WS_CHILD" : "")}";
    public Action<string>? Log { get; set; }
    public DesktopHost? Host => _host;

    private IntPtr ParentWindow => _target == ReparentTarget.Wallpaper ? _host!.WallpaperHost : _host!.IconsHost;

    public void Attach(IntPtr hwnd, RECT screenRect)
    {
        _host = DesktopHost.Discover();
        Log?.Invoke($"desktop: {_host}");
        if (ParentWindow == IntPtr.Zero)
            throw new InvalidOperationException($"No {_target} host window on this desktop.");
        _screenRect = screenRect;

        if (_childStyle)
            SetStyle(hwnd, (Style(hwnd) | WS_CHILD) & ~WS_POPUP);

        IntPtr prev = SetParent(hwnd, ParentWindow);
        int err = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
        Log?.Invoke($"SetParent(0x{hwnd:X}, 0x{ParentWindow:X}) -> prev 0x{prev:X}, lastError {err}");
        Place(hwnd);
    }

    private void Place(IntPtr hwnd)
    {
        var p = new POINT(_screenRect.Left, _screenRect.Top);
        ScreenToClient(ParentWindow, ref p);
        // Above DefView for the icons host; top of the wallpaper host otherwise.
        SetWindowPos(hwnd, HWND_TOP, p.X, p.Y, _screenRect.Width, _screenRect.Height,
            SWP_NOACTIVATE | SWP_SHOWWINDOW | SWP_FRAMECHANGED);
    }

    public void Reposition(IntPtr hwnd, RECT screenRect)
    {
        _screenRect = screenRect;
        if (_host is not null) Place(hwnd);
    }

    public void Maintain(IntPtr hwnd)
    {
        if (_host is null) return;
        if (!IsWindow(ParentWindow))
        {
            // Explorer restarted: rediscover and re-attach.
            Log?.Invoke("desktop host is gone (Explorer restarted?), re-attaching");
            Attach(hwnd, _screenRect);
            return;
        }
        if (RealParent(hwnd) != ParentWindow)
        {
            Log?.Invoke("widget lost its parent, re-attaching");
            Attach(hwnd, _screenRect);
        }
    }

    public void Detach(IntPtr hwnd, OriginalWindowState original)
    {
        SetParent(hwnd, IntPtr.Zero);
        SetStyle(hwnd, original.Style);
    }

    public void Dispose() { }
}

public enum ReparentTarget { Wallpaper, Icons }

/// <summary>
/// Strategy 2: keep the widget a top-level window, push it to the bottom of the z-order and
/// push it back whenever it is activated. Win+D is handled by restoring it if minimized and
/// by raising it while the desktop is the foreground window.
/// </summary>
public sealed class BottomStrategy : ILayerStrategy
{
    private IntPtr _hwnd;
    private IntPtr _hook;
    private WinEventDelegate? _callback; // kept alive for the hook
    private bool _raisedForDesktop;

    public string Name => "bottom";
    public Action<string>? Log { get; set; }

    /// <summary>When true, the widget is made topmost while the desktop has focus (Win+D).</summary>
    public bool RaiseOnShowDesktop { get; set; } = true;

    public void Attach(IntPtr hwnd, RECT r)
    {
        _hwnd = hwnd;
        SetWindowPos(hwnd, HWND_BOTTOM, r.Left, r.Top, r.Width, r.Height, SWP_NOACTIVATE | SWP_SHOWWINDOW);
        _callback = OnWinEvent;
        _hook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_MINIMIZEEND, IntPtr.Zero, _callback,
            0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
        Log?.Invoke($"WinEvent hook 0x{_hook:X}");
    }

    private void OnWinEvent(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (idObject != 0) return;
        switch (ev)
        {
            case EVENT_SYSTEM_FOREGROUND:
                OnForeground(hwnd);
                break;
            case EVENT_SYSTEM_MINIMIZESTART when hwnd == _hwnd:
                Log?.Invoke("widget minimized (Win+D?), restoring");
                ShowWindow(_hwnd, SW_SHOWNOACTIVATE);
                ToBottom();
                break;
        }
    }

    private void OnForeground(IntPtr fg)
    {
        string cls = fg == IntPtr.Zero ? "" : ClassOf(fg);
        bool desktop = cls is "Progman" or "WorkerW";
        if (desktop && RaiseOnShowDesktop)
        {
            if (IsIconic(_hwnd)) ShowWindow(_hwnd, SW_SHOWNOACTIVATE);
            SetWindowPos(_hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            _raisedForDesktop = true;
            Log?.Invoke($"desktop is foreground ({cls}), widget raised");
            return;
        }
        if (fg == _hwnd)
        {
            // User clicked the widget: leave it where it is while they use it, but don't keep it
            // topmost. It goes back to the bottom when something else is activated.
            if (_raisedForDesktop) { _raisedForDesktop = false; }
            return;
        }
        ToBottom();
    }

    private void ToBottom()
    {
        if (_raisedForDesktop)
        {
            SetWindowPos(_hwnd, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            _raisedForDesktop = false;
        }
        SetWindowPos(_hwnd, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    public void Reposition(IntPtr hwnd, RECT r) =>
        SetWindowPos(hwnd, IntPtr.Zero, r.Left, r.Top, r.Width, r.Height, SWP_NOZORDER | SWP_NOACTIVATE);

    public void Maintain(IntPtr hwnd)
    {
        if (IsIconic(hwnd))
        {
            Log?.Invoke("widget is minimized, restoring");
            ShowWindow(hwnd, SW_SHOWNOACTIVATE);
            ToBottom();
        }
    }

    public void Detach(IntPtr hwnd, OriginalWindowState original)
    {
        Dispose();
        SetWindowPos(hwnd, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    public void Dispose()
    {
        if (_hook != IntPtr.Zero) { UnhookWinEvent(_hook); _hook = IntPtr.Zero; }
    }
}
