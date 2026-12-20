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

    /// <summary>
    /// Tags the window. <paramref name="scope"/> identifies the manager's config file, so two
    /// managers with different configs never adopt or close each other's widgets.
    /// </summary>
    public static void Mark(IntPtr hwnd, string scope, string widgetId)
    {
        ushort atom = GlobalAddAtom(AtomPrefix + scope + ":" + widgetId);
        if (atom != 0) SetProp(hwnd, PropName, new IntPtr(atom));
    }

    public static void Unmark(IntPtr hwnd)
    {
        if (IsWindow(hwnd)) RemoveProp(hwnd, PropName);
    }

    /// <summary>The widget id the window was tagged with by a manager of <paramref name="scope"/>, or null.</summary>
    public static string? Read(IntPtr hwnd, string scope)
    {
        var (s, id) = ReadAny(hwnd);
        // Tags without a scope come from M2 builds, which only ever used one config.
        return s == scope || s == "" ? id : null;
    }

    /// <summary>True if any EdgeWidgets manager owns the window.</summary>
    public static bool IsTagged(IntPtr hwnd) => ReadAny(hwnd).Id is not null;

    private static (string? Scope, string? Id) ReadAny(IntPtr hwnd)
    {
        IntPtr v = GetProp(hwnd, PropName);
        if (v == IntPtr.Zero) return (null, null);
        var sb = new StringBuilder(256);
        uint n = GlobalGetAtomName((ushort)v.ToInt64(), sb, sb.Capacity);
        if (n == 0) return (null, null);
        string s = sb.ToString();
        if (!s.StartsWith(AtomPrefix, StringComparison.Ordinal)) return (null, null);
        string rest = s[AtomPrefix.Length..];
        int colon = rest.IndexOf(':');
        return colon < 0 ? ("", rest) : (rest[..colon], rest[(colon + 1)..]);
    }
}
