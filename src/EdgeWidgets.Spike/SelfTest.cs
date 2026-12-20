using System.Drawing;
using System.Drawing.Imaging;
using System.Text;
using System.Windows.Forms;
using EdgeWidgets.Core.Windows;
using static EdgeWidgets.Core.Native.NativeMethods;

namespace EdgeWidgets.Spike;

/// <summary>
/// Automated checks that need no keyboard or mouse input from the user and do not move the
/// cursor. Covers frame stripping, taskbar/Alt-Tab styles, re-parenting, rendering after
/// re-parenting (via PrintWindow), wheel scrolling, z-order, self-repair and restore.
/// </summary>
internal sealed class SelfTest
{
    private readonly Options _o;
    private readonly Log _log;
    private readonly StringBuilder _md = new();

    public SelfTest(Options o, Log log) { _o = o; _log = log; }

    public int Run(WidgetSession s)
    {
        var strategies = _o.Strategies.Count > 0
            ? _o.Strategies
            : new List<string> { "wallpaper", "icons", "bottom", "wallpaper-child", "icons-child" };

        _md.AppendLine("# Self-test results");
        _md.AppendLine();
        _md.AppendLine($"- Run: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        _md.AppendLine($"- OS: {Environment.OSVersion.VersionString}");
        _md.AppendLine($"- Monitors: {string.Join("; ", Screen.AllScreens.Select(sc => $"{sc.DeviceName} {sc.Bounds} primary={sc.Primary}"))}");
        _md.AppendLine($"- Edge window DPI: {GetDpiForWindow(s.Hwnd)}, awareness {GetAwarenessFromDpiAwarenessContext(GetWindowDpiAwarenessContext(s.Hwnd))} (2 = per-monitor)");
        _md.AppendLine($"- Widget rect: {s.Rect}");
        _md.AppendLine();

        int failures = 0;
        foreach (var name in strategies)
        {
            _md.AppendLine($"## {name}");
            _md.AppendLine();
            _md.AppendLine("| Check | Result | Detail |");
            _md.AppendLine("|---|---|---|");
            try { failures += RunOne(s, name); }
            catch (Exception ex)
            {
                failures++;
                Row("strategy ran", false, ex.Message);
                _log.Info($"{name} threw: {ex}");
            }
            finally
            {
                s.Release();
                Pump.For(TimeSpan.FromSeconds(1));
                var p = s.Probe();
                Row("restored to normal window", p.Exists && p.ParentClass == "(desktop)" && p.HasCaption == ((s.Original.Style & WS_CAPTION) == WS_CAPTION) && !p.Child,
                    p.ToString());
            }
            _md.AppendLine();
        }

        string path = Path.Combine(_o.OutDir, "selftest-results.md");
        File.WriteAllText(path, _md.ToString());
        _log.Info($"wrote {path} ({failures} failing checks)");
        return failures;
    }

    private int _fails;

    private void Row(string check, bool ok, string detail)
    {
        if (!ok) _fails++;
        _md.AppendLine($"| {check} | {(ok ? "pass" : "FAIL")} | {detail.Replace("|", "/")} |");
        _log.Info($"  {(ok ? "PASS" : "FAIL")} {check}: {detail}");
    }

    private void Info(string check, string detail)
    {
        _md.AppendLine($"| {check} | info | {detail.Replace("|", "/")} |");
        _log.Info($"  INFO {check}: {detail}");
    }

    private int RunOne(WidgetSession s, string name)
    {
        _fails = 0;
        _log.Info($"=== {name} ===");
        s.Apply(name);
        Pump.For(TimeSpan.FromSeconds(2), s.Maintain);

        var p = s.Probe();
        bool reparent = name != "bottom";
        Row("frame stripped", !p.HasCaption && !p.HasThickFrame, $"caption={p.HasCaption} thickframe={p.HasThickFrame}");
        Row("hidden from taskbar/Alt-Tab (toolwindow, no appwindow)", p.ToolWindow && !p.AppWindow, $"toolwin={p.ToolWindow} appwin={p.AppWindow}");
        Row("visible, not minimized, not cloaked", p.Visible && !p.Iconic && !p.Cloaked, $"visible={p.Visible} iconic={p.Iconic} cloaked={p.Cloaked}");
        Row(reparent ? "parented to desktop window" : "still top-level", reparent ? p.ParentClass is "WorkerW" or "Progman" : p.ParentClass == "(desktop)", $"parent={p.ParentClass}");
        Info("page insets (Edge's own title bar is clipped away)", s.ContentInsets?.ToString() ?? "none, not cropped");
        var r = s.VisibleRect();
        Row("page area placed at requested rect", Math.Abs(r.Left - s.Rect.Left) <= 2 && Math.Abs(r.Top - s.Rect.Top) <= 2 && Math.Abs(r.Width - s.Rect.Width) <= 2 && Math.Abs(r.Height - s.Rect.Height) <= 2,
            $"want {s.Rect} got {r}");
        Info("window under widget centre right now", $"{p.AtCenter} (widget on top there: {p.OnTopAtCenter})");
        if (!reparent) Info("z-order", $"{CountTopLevelBelow(s.Hwnd)} visible top-level windows below the widget");

        // Rendering after re-parenting: capture the window's own content.
        using var shot1 = Capture(s.Hwnd, s.ContentInsets);
        int colors = DistinctColors(shot1);
        Save(shot1, $"{name}-1.png");
        Row("page renders (PrintWindow capture has content)", colors > 30, $"{colors} distinct colours in sampled pixels");

        // Scrolling: post a wheel message to the window at its centre, capture again.
        var c = new POINT(r.Left + r.Width / 2, r.Top + r.Height / 2);
        for (int i = 0; i < 3; i++)
        {
            PostMessage(s.Hwnd, WM_MOUSEWHEEL, new IntPtr(unchecked((-120) << 16)), new IntPtr((c.Y << 16) | (c.X & 0xFFFF)));
            Pump.For(TimeSpan.FromMilliseconds(150));
        }
        Pump.For(TimeSpan.FromSeconds(1.5), s.Maintain);
        using var shot2 = Capture(s.Hwnd, s.ContentInsets);
        Save(shot2, $"{name}-2-after-wheel.png");
        double diff = Difference(shot1, shot2);
        Info("wheel scroll changed the page (posted WM_MOUSEWHEEL)", $"{diff:P1} of sampled pixels changed (real wheel input is in the manual test)");

        Pump.For(TimeSpan.FromMilliseconds(500), s.Maintain);

        // Self-repair: Edge restoring its frame, or the widget losing its parent.
        SetStyle(s.Hwnd, Style(s.Hwnd) | WS_CAPTION | WS_THICKFRAME);
        if (reparent) SetParent(s.Hwnd, IntPtr.Zero);
        s.Maintain();
        Pump.For(TimeSpan.FromMilliseconds(500));
        p = s.Probe();
        Row("repairs restored frame / lost parent", !p.HasCaption && (!reparent || p.ParentClass is "WorkerW" or "Progman"), p.ToString());

        Info("final probe", p.ToString());
        return _fails;
    }

    private static int CountTopLevelBelow(IntPtr hwnd)
    {
        int n = 0;
        for (IntPtr h = GetWindow(hwnd, 2 /* GW_HWNDNEXT */); h != IntPtr.Zero; h = GetWindow(h, 2))
        {
            if (!IsWindowVisible(h) || IsCloaked(h)) continue;
            string cls = ClassOf(h);
            if (cls is "Progman" or "WorkerW") continue;
            GetWindowRect(h, out var rr);
            if (rr.Width <= 0 || rr.Height <= 0) continue;
            n++;
        }
        return n;
    }

    /// <summary>The window's own pixels (works while covered), cropped to the page area.</summary>
    private static Bitmap Capture(IntPtr hwnd, Insets? insets)
    {
        GetWindowRect(hwnd, out var w);
        using var full = new Bitmap(Math.Max(1, w.Width), Math.Max(1, w.Height), PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(full))
        {
            IntPtr hdc = g.GetHdc();
            try { PrintWindow(hwnd, hdc, PW_RENDERFULLCONTENT); }
            finally { g.ReleaseHdc(hdc); }
        }
        var i = insets ?? new Insets(0, 0, 0, 0);
        var crop = new Rectangle(i.Left, i.Top, Math.Max(1, w.Width - i.Left - i.Right), Math.Max(1, w.Height - i.Top - i.Bottom));
        return full.Clone(crop, PixelFormat.Format32bppArgb);
    }

    private static int DistinctColors(Bitmap b)
    {
        var set = new HashSet<int>();
        for (int y = 0; y < b.Height; y += 7)
            for (int x = 0; x < b.Width; x += 7)
                set.Add(b.GetPixel(x, y).ToArgb());
        return set.Count;
    }

    private static double Difference(Bitmap a, Bitmap b)
    {
        int w = Math.Min(a.Width, b.Width), h = Math.Min(a.Height, b.Height), diff = 0, total = 0;
        for (int y = 0; y < h; y += 7)
            for (int x = 0; x < w; x += 7)
            {
                total++;
                if (a.GetPixel(x, y).ToArgb() != b.GetPixel(x, y).ToArgb()) diff++;
            }
        return total == 0 ? 0 : (double)diff / total;
    }

    private void Save(Bitmap b, string file)
    {
        Directory.CreateDirectory(_o.OutDir);
        b.Save(Path.Combine(_o.OutDir, file), ImageFormat.Png);
    }
}
