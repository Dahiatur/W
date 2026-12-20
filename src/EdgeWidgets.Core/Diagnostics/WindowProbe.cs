using static EdgeWidgets.Core.Native.NativeMethods;

namespace EdgeWidgets.Core.Diagnostics;

/// <summary>A snapshot of everything we care about for one widget window.</summary>
public sealed record ProbeResult(
    bool Exists,
    string ParentClass,
    bool HasCaption,
    bool HasThickFrame,
    bool ToolWindow,
    bool AppWindow,
    bool Child,
    bool Visible,
    bool Iconic,
    bool Cloaked,
    bool Topmost,
    string Rect,
    uint Dpi,
    string AtCenter,
    bool OnTopAtCenter,
    string Foreground)
{
    public override string ToString() => !Exists ? "window is gone" :
        $"parent={ParentClass} caption={HasCaption} thickframe={HasThickFrame} toolwin={ToolWindow} appwin={AppWindow} " +
        $"child={Child} visible={Visible} iconic={Iconic} cloaked={Cloaked} topmost={Topmost} rect={Rect} dpi={Dpi} " +
        $"onTopAtCenter={OnTopAtCenter} atCenter={AtCenter} fg={Foreground}";
}

public static class WindowProbe
{
    public static ProbeResult Probe(IntPtr hwnd)
    {
        if (!IsWindow(hwnd))
            return new ProbeResult(false, "", false, false, false, false, false, false, false, false, false, "", 0, "", false, "");

        long s = Style(hwnd), ex = ExStyle(hwnd);
        GetWindowRect(hwnd, out var r);
        IntPtr parent = RealParent(hwnd);

        var center = new POINT(r.Left + r.Width / 2, r.Top + r.Height / 2);
        IntPtr at = WindowFromPoint(center);
        bool onTop = at == hwnd || IsDescendant(at, hwnd);
        IntPtr atRoot = GetAncestor(at, GA_ROOT);
        IntPtr fg = GetForegroundWindow();

        return new ProbeResult(
            true,
            parent == IntPtr.Zero ? "(desktop)" : ClassOf(parent),
            (s & WS_CAPTION) == WS_CAPTION,
            (s & WS_THICKFRAME) != 0,
            (ex & WS_EX_TOOLWINDOW) != 0,
            (ex & WS_EX_APPWINDOW) != 0,
            (s & WS_CHILD) != 0,
            IsWindowVisible(hwnd),
            IsIconic(hwnd),
            IsCloaked(hwnd),
            (ex & WS_EX_TOPMOST) != 0,
            r.ToString(),
            GetDpiForWindow(hwnd),
            at == IntPtr.Zero ? "(none)" : $"{ClassOf(at)} in {ClassOf(atRoot)}",
            onTop,
            fg == IntPtr.Zero ? "(none)" : $"{ClassOf(fg)} \"{Trim(TitleOf(fg))}\"");
    }

    public static bool IsDescendant(IntPtr h, IntPtr ancestor)
    {
        for (int i = 0; h != IntPtr.Zero && i < 64; i++)
        {
            if (h == ancestor) return true;
            h = GetAncestor(h, 1 /* GA_PARENT: never the owner */);
        }
        return false;
    }

    private static string Trim(string s) => s.Length <= 40 ? s : s[..40] + "...";
}
