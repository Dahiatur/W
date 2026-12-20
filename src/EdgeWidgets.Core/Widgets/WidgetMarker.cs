using System.Text;
using static EdgeWidgets.Core.Native.NativeMethods;

namespace EdgeWidgets.Core.Widgets;

/// <summary>
/// Tags a browser window with its widget id (a window property holding a global atom), so a
/// restarted manager can find and re-adopt its widgets instead of launching duplicates.
/// </summary>
public static class WidgetMarker
{
    private const string PropName = "EdgeWidgets.WidgetId";
    private const string AtomPrefix = "EdgeWidgets:";

    public static void Mark(IntPtr hwnd, string widgetId)
    {
        ushort atom = GlobalAddAtom(AtomPrefix + widgetId);
        if (atom != 0) SetProp(hwnd, PropName, new IntPtr(atom));
    }

    public static void Unmark(IntPtr hwnd)
    {
        if (IsWindow(hwnd)) RemoveProp(hwnd, PropName);
    }

    /// <summary>The widget id the window was tagged with, or null.</summary>
    public static string? Read(IntPtr hwnd)
    {
        IntPtr v = GetProp(hwnd, PropName);
        if (v == IntPtr.Zero) return null;
        var sb = new StringBuilder(256);
        uint n = GlobalGetAtomName((ushort)v.ToInt64(), sb, sb.Capacity);
        if (n == 0) return null;
        string s = sb.ToString();
        return s.StartsWith(AtomPrefix, StringComparison.Ordinal) ? s[AtomPrefix.Length..] : null;
    }
}
