using EdgeWidgets.Core.Diagnostics;
using static EdgeWidgets.Core.Native.NativeMethods;

namespace EdgeWidgets.Core.Layering;

/// <summary>
/// Keeps any number of widget windows on the desktop layer using the strategy chosen in M1
/// (see FINDINGS.md): top-level windows at the bottom of the z-order, pushed back down whenever
/// another window is activated, raised while the desktop itself is in front (Win+D), and
/// un-minimised immediately.
/// <para>One WinEvent hook serves all widgets. Must be created on a thread with a message loop
/// (the WinForms UI thread).</para>
/// </summary>
public sealed class DesktopLayer : IDisposable
{
    private readonly HashSet<IntPtr> _widgets = new();
    private readonly WinEventDelegate _callback;
    private IntPtr _hook;
    private bool _raised;
    private IntPtr _beforePeek;

    public Action<string>? Log { get; set; }
    public Action<LogLevel, string>? LogEx { get; set; }

    private void WriteLog(LogLevel level, string msg)
    {
        if (LogEx is not null) LogEx(level, msg);
        else Log?.Invoke(msg);
    }

    public DesktopLayer()
    {
        _callback = OnWinEvent;
        _hook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_MINIMIZEEND, IntPtr.Zero, _callback,
            0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
        if (_hook == IntPtr.Zero) throw new InvalidOperationException("SetWinEventHook failed.");
    }

    public IReadOnlyCollection<IntPtr> Widgets => _widgets;

    private bool _editMode;

    /// <summary>
    /// In edit mode every widget is raised above normal windows (so it can be seen while its
    /// overlay is dragged) and focus changes are ignored. Leaving edit mode sends them back down.
    /// </summary>
    public bool EditMode
    {
        get => _editMode;
        set
        {
            _editMode = value;
            foreach (var w in _widgets.ToArray())
            {
                if (!IsWindow(w)) continue;
                if (value) Raise(w); else ToBottom(w);
            }
            _raised = false;
        }
    }

    public void Add(IntPtr hwnd)
    {
        _widgets.Add(hwnd);
        if (_editMode || (_raised && DesktopIsForeground())) Raise(hwnd);
        else ToBottom(hwnd);
    }

    public void Remove(IntPtr hwnd)
    {
        if (_widgets.Remove(hwnd) && IsWindow(hwnd))
            SetWindowPos(hwnd, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    /// <summary>Re-applies the layer to one window (called by the supervisor).</summary>
    public void Enforce(IntPtr hwnd)
    {
        if (!_widgets.Contains(hwnd)) return;
        if (IsIconic(hwnd))
        {
            WriteLog(LogLevel.Warn, $"0x{hwnd:X} was minimised, restoring");
            ShowWindow(hwnd, SW_SHOWNOACTIVATE);
            if (_raised) Raise(hwnd); else ToBottom(hwnd);
        }
    }

    /// <summary>True while widgets are shown above other windows by <see cref="Peek"/> (or Win+D).</summary>
    public bool IsRaised => _raised;

    /// <summary>
    /// Toggles "peek": brings every widget above all windows and focuses the first one, so that
    /// clicking any other window (a foreground change) sends them back down, as does calling
    /// this again. Must be called from a hotkey or a click, which lets us take the foreground.
    /// </summary>
    public void Peek()
    {
        if (_editMode) return;
        var live = _widgets.Where(IsWindow).ToArray();
        if (live.Length == 0) return;
        if (_raised && !DesktopIsForeground())
        {
            _raised = false;
            foreach (var w in live) ToBottom(w);
            // Give focus back to the window that had it before the peek.
            if (_beforePeek != IntPtr.Zero && IsWindow(_beforePeek) && !_widgets.Contains(_beforePeek))
                SetForegroundWindow(_beforePeek);
            _beforePeek = IntPtr.Zero;
            return;
        }
        IntPtr fg = GetForegroundWindow();
        _beforePeek = _widgets.Contains(fg) || IsDesktop(fg) ? IntPtr.Zero : fg;
        _raised = true;
        foreach (var w in live)
        {
            if (IsIconic(w)) ShowWindow(w, SW_SHOWNOACTIVATE);
            Raise(w);
        }
        SetForegroundWindow(live[0]);
    }

    /// <summary>Re-enforces the desktop layer on all managed widgets (e.g. after Explorer restarts).</summary>
    public void ReapplyAll()
    {
        bool raise = _editMode || DesktopIsForeground();
        _raised = !_editMode && raise;
        foreach (var w in _widgets.ToArray())
        {
            if (!IsWindow(w)) continue;
            if (IsIconic(w)) ShowWindow(w, SW_SHOWNOACTIVATE);
            if (raise) Raise(w); else ToBottom(w);
        }
    }

    private void OnWinEvent(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (idObject != 0) return;
        try
        {
            if (ev == EVENT_SYSTEM_FOREGROUND) OnForeground(hwnd);
            else if (ev == EVENT_SYSTEM_MINIMIZESTART && _widgets.Contains(hwnd)) Enforce(hwnd);
        }
        catch (Exception ex) { WriteLog(LogLevel.Error, $"WinEvent handler error: {ex.Message}"); }
    }

    private static bool IsDesktop(IntPtr h)
    {
        if (h == IntPtr.Zero) return false;
        string cls = ClassOf(h);
        return cls is "Progman" or "WorkerW";
    }

    private static bool DesktopIsForeground() => IsDesktop(GetForegroundWindow());

    private void OnForeground(IntPtr fg)
    {
        if (_editMode) return;
        if (IsDesktop(fg))
        {
            // Win+D or a click on the desktop: show widgets over the desktop.
            _raised = true;
            foreach (var w in _widgets.ToArray())
            {
                if (!IsWindow(w)) continue;
                if (IsIconic(w)) ShowWindow(w, SW_SHOWNOACTIVATE);
                Raise(w);
            }
            return;
        }
        // The user is using a widget: leave everything where it is.
        if (_widgets.Contains(fg)) return;

        _raised = false;
        foreach (var w in _widgets.ToArray())
            if (IsWindow(w) && w != _pinned) ToBottom(w);
    }

    private IntPtr _pinned;

    /// <summary>Keeps one widget above other windows until <see cref="Unpin"/> (e.g. while picking a part of its page).</summary>
    public void Pin(IntPtr hwnd)
    {
        _pinned = hwnd;
        if (IsWindow(hwnd)) Raise(hwnd);
    }

    public void Unpin()
    {
        var w = _pinned;
        _pinned = IntPtr.Zero;
        if (w != IntPtr.Zero && IsWindow(w) && !_editMode && !_raised) ToBottom(w);
    }

    private static void Raise(IntPtr w) =>
        SetWindowPos(w, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);

    private static void ToBottom(IntPtr w)
    {
        SetWindowPos(w, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        SetWindowPos(w, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    public void Dispose()
    {
        if (_hook != IntPtr.Zero) { UnhookWinEvent(_hook); _hook = IntPtr.Zero; }
        foreach (var w in _widgets.ToArray()) Remove(w);
    }
}
