using System.Diagnostics;
using System.Windows.Forms;
using EdgeWidgets.Core.Diagnostics;
using EdgeWidgets.Core.Launching;
using EdgeWidgets.Core.Layering;
using EdgeWidgets.Core.Windows;
using static EdgeWidgets.Core.Native.NativeMethods;

namespace EdgeWidgets.Spike;

/// <summary>One Edge app window under test, with its original state so it can be put back.</summary>
internal sealed class WidgetSession : IDisposable
{
    private readonly Options _o;
    private readonly Log _log;
    private ILayerStrategy? _strategy;

    public IntPtr Hwnd { get; private set; }
    public OriginalWindowState Original { get; private set; } = null!;
    public RECT Rect { get; private set; }
    public ILayerStrategy? Strategy => _strategy;

    public WidgetSession(Options o, Log log)
    {
        _o = o;
        _log = log;
    }

    public void Acquire()
    {
        IBrowserLauncher launcher = new EdgeLauncher();
        var finder = new WindowFinder(launcher.ProcessNames);
        _log.Info($"{launcher.Name}: {launcher.ExecutablePath ?? "NOT FOUND"}");

        BrowserWindow? w;
        if (_o.Attach)
        {
            w = finder.FindByTitle(_o.TitleMatch);
            if (w is null) throw new InvalidOperationException($"No open Edge window with \"{_o.TitleMatch}\" in its title.");
        }
        else
        {
            var before = finder.Snapshot();
            var req = new AppWindowRequest("spike", _o.Url, _o.Profile);
            _log.Info($"launch: msedge {launcher.BuildArguments(req)}");
            var sw = Stopwatch.StartNew();
            launcher.Launch(req);
            w = finder.WaitForNewWindow(before, _o.TitleMatch, TimeSpan.FromSeconds(30));
            if (w is null) throw new InvalidOperationException("No new Edge window appeared within 30 s.");
            _log.Info($"window appeared after {sw.ElapsedMilliseconds} ms");
        }

        Hwnd = w.Handle;
        Original = WindowStyler.Capture(Hwnd);
        _log.Info($"window 0x{Hwnd:X} pid {w.ProcessId} \"{w.Title}\" original style 0x{Original.Style:X} ex 0x{Original.ExStyle:X} rect {Original.Rect}");
        Rect = DefaultRect();
    }

    private RECT DefaultRect()
    {
        // The process is per-monitor DPI aware, so Screen reports physical pixels.
        var wa = Screen.PrimaryScreen!.WorkingArea;
        double scale = GetDpiForWindow(Hwnd) / 96.0;
        int w = _o.W ?? (int)(420 * scale), h = _o.H ?? (int)(560 * scale);
        int margin = (int)(24 * scale);
        int x = _o.X ?? wa.Right - w - margin, y = _o.Y ?? wa.Top + margin;
        return new RECT { Left = x, Top = y, Right = x + w, Bottom = y + h };
    }

    public static ILayerStrategy Create(string name) => name.ToLowerInvariant() switch
    {
        "wallpaper" or "workerw" => new ReparentStrategy(ReparentTarget.Wallpaper, childStyle: false),
        "wallpaper-child" => new ReparentStrategy(ReparentTarget.Wallpaper, childStyle: true),
        "icons" or "defview" => new ReparentStrategy(ReparentTarget.Icons, childStyle: false),
        "icons-child" => new ReparentStrategy(ReparentTarget.Icons, childStyle: true),
        "bottom" => new BottomStrategy(),
        _ => throw new ArgumentException($"Unknown strategy {name}"),
    };

    public Insets? ContentInsets { get; private set; }
    private Insets? _lastInsets;

    /// <summary>Window rect for the current target, enlarged so the page area lands on it.</summary>
    private RECT WindowRect => ContentInsets is Insets i ? WindowStyler.Expand(Rect, i) : Rect;

    public void Apply(string strategyName)
    {
        Release();
        WindowStyler.StripFrame(Hwnd);
        _strategy = Create(strategyName);
        _strategy.Log = m => _log.Info($"[{_strategy.Name}] {m}");

        ContentInsets = null;
        if (_o.Crop)
        {
            // Size it first, let Chromium lay out, then measure where the page sits.
            SetWindowPos(Hwnd, IntPtr.Zero, Rect.Left, Rect.Top, Rect.Width, Rect.Height, SWP_NOZORDER | SWP_NOACTIVATE);
            Pump.For(TimeSpan.FromMilliseconds(600));
            // The title bar and borders do not change between strategies, so reuse the last good value.
            ContentInsets = WindowStyler.MeasureContentInsets(Hwnd) ?? _lastInsets;
            _lastInsets = ContentInsets;
            _log.Info($"page insets inside the window: {ContentInsets?.ToString() ?? "not found (no Chrome_RenderWidgetHostHWND), not cropping"}");
        }
        else
        {
            WindowStyler.RoundCorners(Hwnd);
        }

        _strategy.Attach(Hwnd, WindowRect);
        if (ContentInsets is Insets ins)
        {
            Pump.For(TimeSpan.FromMilliseconds(600));
            // Insets can change once Chromium relayouts at the new size; settle once.
            if (WindowStyler.MeasureContentInsets(Hwnd) is Insets again && again != ins)
            {
                _log.Info($"insets changed to {again}, repositioning");
                ContentInsets = again;
                _strategy.Reposition(Hwnd, WindowRect);
            }
            WindowStyler.ClipToContent(Hwnd, Rect, ContentInsets!.Value, cornerRadius: (int)(12 * GetDpiForWindow(Hwnd) / 96.0));
        }
        _log.Info($"applied {_strategy.Name}: widget {Rect}, window {WindowRect}");
    }

    /// <summary>The screen rect of the page area right now (what the user sees).</summary>
    public RECT VisibleRect()
    {
        GetWindowRect(Hwnd, out var w);
        if (ContentInsets is not Insets i) return w;
        return new RECT { Left = w.Left + i.Left, Top = w.Top + i.Top, Right = w.Right - i.Right, Bottom = w.Bottom - i.Bottom };
    }

    /// <summary>Re-apply styles if Edge put its frame back, and let the strategy repair itself.</summary>
    public void Maintain()
    {
        if (_strategy is null || !IsWindow(Hwnd)) return;
        if (WindowStyler.NeedsRestyle(Hwnd))
        {
            _log.Info("frame or taskbar style came back, re-stripping");
            WindowStyler.StripFrame(Hwnd);
        }
        _strategy.Maintain(Hwnd);
    }

    /// <summary>Undo the current strategy and the frame changes.</summary>
    public void Release()
    {
        if (_strategy is null) return;
        if (IsWindow(Hwnd))
        {
            _strategy.Detach(Hwnd, Original);
            WindowStyler.Restore(Hwnd, Original);
        }
        _strategy.Dispose();
        _log.Info($"released {_strategy.Name}");
        _strategy = null;
    }

    public ProbeResult Probe() => WindowProbe.Probe(Hwnd);

    public void Dispose() => Release();
}

/// <summary>Pumps window messages (needed for WinEvent hooks and WinForms) while waiting.</summary>
internal static class Pump
{
    public static void For(TimeSpan t, Action? tick = null)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < t)
        {
            Application.DoEvents();
            tick?.Invoke();
            Thread.Sleep(30);
        }
    }

    /// <summary>Reads a line from the console without blocking the message pump.</summary>
    public static string ReadLine(Action? tick = null)
    {
        var buf = new System.Text.StringBuilder();
        var lastTick = Stopwatch.StartNew();
        while (true)
        {
            Application.DoEvents();
            if (lastTick.ElapsedMilliseconds > 500) { tick?.Invoke(); lastTick.Restart(); }
            while (Console.KeyAvailable)
            {
                var k = Console.ReadKey(intercept: true);
                if (k.Key == ConsoleKey.Enter) { Console.WriteLine(); return buf.ToString(); }
                if (k.Key == ConsoleKey.Backspace)
                {
                    if (buf.Length > 0) { buf.Length--; Console.Write("\b \b"); }
                    continue;
                }
                if (k.KeyChar != '\0') { buf.Append(k.KeyChar); Console.Write(k.KeyChar); }
            }
            Thread.Sleep(30);
        }
    }
}

internal sealed class Log : IDisposable
{
    private readonly StreamWriter _file;

    public Log(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        _file = new StreamWriter(path, append: true) { AutoFlush = true };
    }

    public void Info(string m)
    {
        string line = $"{DateTime.Now:HH:mm:ss.fff} {m}";
        Console.WriteLine(line);
        _file.WriteLine(line);
    }

    public void Dispose() => _file.Dispose();
}
