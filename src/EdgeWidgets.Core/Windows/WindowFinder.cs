using System.Diagnostics;
using EdgeWidgets.Core.Native;
using static EdgeWidgets.Core.Native.NativeMethods;

namespace EdgeWidgets.Core.Windows;

public sealed record BrowserWindow(IntPtr Handle, uint ProcessId, string Title, string ClassName);

/// <summary>
/// Finds Chromium top-level windows. Edge runs every window in one browser process, so the
/// launcher's PID is useless: windows are matched by class, owning process name, and either a
/// before/after snapshot (new window appeared) or a title substring.
/// </summary>
public sealed class WindowFinder
{
    public const string ChromiumWindowClass = "Chrome_WidgetWin_1";

    private readonly HashSet<string> _processNames;

    public WindowFinder(IEnumerable<string> processNames)
    {
        _processNames = new HashSet<string>(processNames, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>All visible, titled, top-level Chromium windows of the browser.</summary>
    public List<BrowserWindow> Enumerate()
    {
        var result = new List<BrowserWindow>();
        var nameCache = new Dictionary<uint, string?>();
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h)) return true;
            if (ClassOf(h) != ChromiumWindowClass) return true;
            var title = TitleOf(h);
            if (string.IsNullOrEmpty(title)) return true;
            GetWindowThreadProcessId(h, out uint pid);
            if (!nameCache.TryGetValue(pid, out var name))
            {
                try { using var p = Process.GetProcessById((int)pid); name = p.ProcessName; }
                catch { name = null; }
                nameCache[pid] = name;
            }
            if (name is not null && _processNames.Contains(name))
                result.Add(new BrowserWindow(h, pid, title, ChromiumWindowClass));
            return true;
        }, IntPtr.Zero);
        return result;
    }

    /// <summary>Snapshot of the handles that exist now, to diff against after a launch.</summary>
    public HashSet<IntPtr> Snapshot() => Enumerate().Select(w => w.Handle).ToHashSet();

    /// <summary>
    /// Waits for a browser window that was not in <paramref name="before"/>. If
    /// <paramref name="titleContains"/> is given, the window must also contain it (pages can
    /// take a moment to set their title, so the wait keeps polling).
    /// </summary>
    public BrowserWindow? WaitForNewWindow(HashSet<IntPtr> before, string? titleContains, TimeSpan timeout)
    {
        var sw = Stopwatch.StartNew();
        BrowserWindow? anyNew = null;
        while (sw.Elapsed < timeout)
        {
            foreach (var w in Enumerate())
            {
                if (before.Contains(w.Handle)) continue;
                anyNew ??= w;
                if (titleContains is null || w.Title.Contains(titleContains, StringComparison.OrdinalIgnoreCase))
                    return w;
            }
            Thread.Sleep(200);
        }
        // Fall back to any new window: the title may not have matched (e.g. a sign-in page).
        return anyNew;
    }

    /// <summary>
    /// Normal browser windows (with tabs) end their title with the browser name, e.g.
    /// "Inbox - Personal - Microsoft​ Edge" (Edge puts a zero-width space in the name). App-mode
    /// windows show only the page title.
    /// </summary>
    public static bool IsTabbedBrowserWindow(string title)
    {
        string t = title.Replace("\u200B", "").TrimEnd();
        return t.EndsWith("Microsoft Edge", StringComparison.OrdinalIgnoreCase);
    }

    public BrowserWindow? FindByTitle(string titleContains) =>
        Enumerate().FirstOrDefault(w => w.Title.Contains(titleContains, StringComparison.OrdinalIgnoreCase));
}
