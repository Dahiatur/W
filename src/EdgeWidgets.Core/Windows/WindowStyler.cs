using static EdgeWidgets.Core.Native.NativeMethods;

namespace EdgeWidgets.Core.Windows;

/// <summary>Distance from the window edges to the page area.</summary>
public readonly record struct Insets(int Left, int Top, int Right, int Bottom)
{
    public override string ToString() => $"l{Left} t{Top} r{Right} b{Bottom}";
}

/// <summary>The styles a window had before we touched it, so it can be put back.</summary>
public sealed record OriginalWindowState(long Style, long ExStyle, IntPtr Parent, RECT Rect, int BackdropType = 0);

/// <summary>Strips the frame from a browser window and hides it from the taskbar and Alt-Tab.</summary>
public static class WindowStyler
{
    public const long FrameBits = WS_CAPTION | WS_THICKFRAME | WS_SYSMENU | WS_MINIMIZEBOX | WS_MAXIMIZEBOX;

    public static OriginalWindowState Capture(IntPtr hwnd)
    {
        GetWindowRect(hwnd, out var r);
        int sbt = DwmGetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, out int val, sizeof(int)) == 0 ? val : 0;
        return new OriginalWindowState(Style(hwnd), ExStyle(hwnd), RealParent(hwnd), r, sbt);
    }

    /// <summary>True if the frame or taskbar presence has come back (Edge sometimes restores it).</summary>
    public static bool NeedsRestyle(IntPtr hwnd) =>
        (Style(hwnd) & (WS_CAPTION | WS_THICKFRAME)) != 0 ||
        (ExStyle(hwnd) & WS_EX_TOOLWINDOW) == 0 ||
        (ExStyle(hwnd) & WS_EX_APPWINDOW) != 0;

    public static void StripFrame(IntPtr hwnd)
    {
        long style = Style(hwnd) & ~FrameBits;
        long ex = (ExStyle(hwnd) | WS_EX_TOOLWINDOW) & ~WS_EX_APPWINDOW;

        // Changing WS_EX_TOOLWINDOW on a visible window does not update the taskbar until the
        // window is hidden and shown again.
        bool visible = IsWindowVisible(hwnd);
        if (visible) ShowWindow(hwnd, SW_HIDE);
        SetStyle(hwnd, style);
        SetExStyle(hwnd, ex);
        if (visible) ShowWindow(hwnd, SW_SHOWNOACTIVATE);
        SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0,
            SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
        DisableDwmBackdrop(hwnd);
    }

    /// <summary>
    /// On Windows 11, Edge sets DWMWA_SYSTEMBACKDROP_TYPE (Mica) on its frame, which DWM paints
    /// across the entire unclipped WindowRect ignoring SetWindowRgn. Disable it so the clipped
    /// title-bar and border strips stay transparent.
    /// </summary>
    public static void DisableDwmBackdrop(IntPtr hwnd)
    {
        var zero = new MARGINS();
        DwmExtendFrameIntoClientArea(hwnd, ref zero);
        int backdropNone = DWMSBT_NONE;
        DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref backdropNone, sizeof(int));
        int ncrpDisabled = DWMNCRP_DISABLED;
        DwmSetWindowAttribute(hwnd, DWMWA_NCRENDERING_POLICY, ref ncrpDisabled, sizeof(int));
    }

    public static bool HasDwmBackdrop(IntPtr hwnd) =>
        DwmGetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, out int sbt, sizeof(int)) == 0 &&
        sbt > DWMSBT_NONE;

    public static bool IsPlausibleInsets(Insets m, double scale)
    {
        double s = Math.Max(0.5, scale);
        int minSide = Math.Max(2, (int)Math.Floor(3 * s));
        int maxSide = (int)Math.Ceiling(24 * s);
        int minTop = Math.Max(14, (int)Math.Floor(20 * s));
        int maxTop = (int)Math.Ceiling(72 * s);
        return m.Left >= minSide && m.Left <= maxSide &&
               m.Right >= minSide && m.Right <= maxSide &&
               m.Bottom >= minSide && m.Bottom <= maxSide &&
               m.Top >= minTop && m.Top <= maxTop;
    }

    public const string ContentWindowClass = "Chrome_RenderWidgetHostHWND";

    /// <summary>
    /// Screen rect of the web-page area: the largest visible Chrome_RenderWidgetHostHWND child.
    /// Null if Chromium did not create one.
    /// </summary>
    public static RECT? FindContentRect(IntPtr hwnd)
    {
        RECT? best = null;
        EnumChildWindows(hwnd, (h, _) =>
        {
            // Not filtered on visibility: Chromium hides this HWND while the window is occluded.
            if (ClassOf(h) != ContentWindowClass) return true;
            GetWindowRect(h, out var r);
            if (r.Width <= 0 || r.Height <= 0) return true;
            if (best is null || (long)r.Width * r.Height > (long)best.Value.Width * best.Value.Height) best = r;
            return true;
        }, IntPtr.Zero);
        return best;
    }

    /// <summary>
    /// Edge draws its app-window title bar (icon, title, min/max/close) itself, inside the client
    /// area, so removing WS_CAPTION does not remove it. Instead the window is made larger than the
    /// widget and clipped with a window region to just the page area.
    /// Returns the inset of the page inside the window, or null if it could not be measured.
    /// </summary>
    public static Insets? MeasureContentInsets(IntPtr hwnd)
    {
        if (FindContentRect(hwnd) is not RECT c) return null;
        GetWindowRect(hwnd, out var w);
        var i = new Insets(c.Left - w.Left, c.Top - w.Top, w.Right - c.Right, w.Bottom - c.Bottom);
        return i.Left < 0 || i.Top < 0 || i.Right < 0 || i.Bottom < 0 ? null : i;
    }

    /// <summary>Window rect that puts the page area exactly on <paramref name="target"/>.</summary>
    public static RECT Expand(RECT target, Insets i) => new()
    {
        Left = target.Left - i.Left,
        Top = target.Top - i.Top,
        Right = target.Right + i.Right,
        Bottom = target.Bottom + i.Bottom,
    };

    /// <summary>Clips the window to the page area (window coordinates), optionally rounded.</summary>
    public static void ClipToContent(IntPtr hwnd, RECT target, Insets i, int cornerRadius)
    {
        DisableDwmBackdrop(hwnd);
        int l = i.Left, t = i.Top, r = i.Left + target.Width, b = i.Top + target.Height;
        IntPtr rgn = cornerRadius > 0
            ? CreateRoundRectRgn(l, t, r + 1, b + 1, cornerRadius * 2, cornerRadius * 2)
            : CreateRectRgn(l, t, r, b);
        // The system owns the region after this call; do not delete it.
        SetWindowRgn(hwnd, rgn, true);
    }

    public static void ClearClip(IntPtr hwnd) => SetWindowRgn(hwnd, IntPtr.Zero, true);

    public static void RoundCorners(IntPtr hwnd)
    {
        int pref = DWMWCP_ROUND;
        DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
    }

    public static void SetOpacity(IntPtr hwnd, double opacity)
    {
        long ex = ExStyle(hwnd);
        if (opacity >= 0.999)
        {
            if ((ex & WS_EX_LAYERED) != 0) SetExStyle(hwnd, ex & ~WS_EX_LAYERED);
            return;
        }
        SetExStyle(hwnd, ex | WS_EX_LAYERED);
        SetLayeredWindowAttributes(hwnd, 0, (byte)Math.Clamp(opacity * 255, 0, 255), LWA_ALPHA);
    }

    public static void Restore(IntPtr hwnd, OriginalWindowState s)
    {
        ClearClip(hwnd);
        int ncrp = DWMNCRP_USEWINDOWSTYLE;
        DwmSetWindowAttribute(hwnd, DWMWA_NCRENDERING_POLICY, ref ncrp, sizeof(int));
        int sbt = s.BackdropType;
        DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref sbt, sizeof(int));
        bool visible = IsWindowVisible(hwnd);
        if (visible) ShowWindow(hwnd, SW_HIDE);
        SetStyle(hwnd, s.Style);
        SetExStyle(hwnd, s.ExStyle);
        if (visible) ShowWindow(hwnd, SW_SHOWNOACTIVATE);
        SetWindowPos(hwnd, IntPtr.Zero, s.Rect.Left, s.Rect.Top, s.Rect.Width, s.Rect.Height,
            SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
    }
}
