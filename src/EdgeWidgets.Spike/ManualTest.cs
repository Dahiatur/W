using System.Text;
using System.Windows.Forms;

namespace EdgeWidgets.Spike;

/// <summary>
/// Guided test for the things only a person can judge: Win+D, Alt-Tab, taskbar, real mouse
/// wheel, typing, multi-monitor. Each answer is stored with a probe taken at that moment.
/// </summary>
internal sealed class ManualTest
{
    private readonly Options _o;
    private readonly Log _log;
    private readonly StringBuilder _md = new();

    public ManualTest(Options o, Log log) { _o = o; _log = log; }

    private static readonly (string Id, string Ask)[] Steps =
    {
        ("visible", "Look at the top-right of your screen (minimise windows if needed). Is the Calendar widget there with no title bar or border?"),
        ("win-d", "Press Win+D (show desktop). Is the widget still visible afterwards?"),
        ("win-d-again", "Press Win+D again to bring your windows back. Did the widget go back behind them (not on top)?"),
        ("click-stays-below", "With the desktop showing, click inside the widget, then click another window. Does the widget stay behind that window?"),
        ("scroll", "Hover the widget and scroll with the mouse wheel. Does the calendar scroll and redraw correctly?"),
        ("click", "Click a day or an event in the widget. Does the page react (opens it, highlights it)?"),
        ("typing", "Click the search icon (magnifier) in the widget and type a few letters. Do they appear in the search box?"),
        ("alt-tab", "Press and hold Alt+Tab. Is the widget missing from the Alt-Tab list (it should be)?"),
        ("taskbar", "Look at the taskbar. Is there NO extra Edge/Calendar button for the widget (there should be none)?"),
        ("multi-monitor", "Only if you have 2+ monitors: run again later with --x on the other screen. Type s to skip now."),
    };

    public void Run(WidgetSession s)
    {
        var strategies = _o.Strategies.Count > 0 ? _o.Strategies : new List<string> { "wallpaper", "icons", "bottom" };

        _md.AppendLine("# Manual test results");
        _md.AppendLine();
        _md.AppendLine($"- Run: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        _md.AppendLine($"- OS: {Environment.OSVersion.VersionString}");
        _md.AppendLine($"- Monitors: {string.Join("; ", Screen.AllScreens.Select(sc => $"{sc.DeviceName} {sc.Bounds} primary={sc.Primary}"))}");
        _md.AppendLine();

        Console.WriteLine();
        Console.WriteLine("Answer each question with y (yes), n (no) or s (skip), optionally followed by a note,");
        Console.WriteLine("e.g. \"n page went black\". Type q to stop testing this strategy.");

        foreach (var name in strategies)
        {
            Console.WriteLine();
            Console.WriteLine($"===== Strategy: {name} =====");
            _md.AppendLine($"## {name}");
            _md.AppendLine();
            _md.AppendLine("| Step | Answer | Note | Probe |");
            _md.AppendLine("|---|---|---|---|");
            try
            {
                s.Apply(name);
                Pump.For(TimeSpan.FromSeconds(1.5), s.Maintain);
                foreach (var (id, ask) in Steps)
                {
                    Console.WriteLine();
                    Console.WriteLine($"[{name}] {ask}");
                    Console.Write("> ");
                    string line = Pump.ReadLine(s.Maintain).Trim();
                    if (line.Equals("q", StringComparison.OrdinalIgnoreCase)) break;
                    string answer = line.Length == 0 ? "?" : line[..1].ToLowerInvariant();
                    string note = line.Length > 1 ? line[1..].Trim() : "";
                    var probe = s.Probe();
                    _log.Info($"[{name}] {id}: {answer} {note} | {probe}");
                    _md.AppendLine($"| {id} | {answer} | {Esc(note)} | {Esc(probe.ToString())} |");
                }
            }
            catch (Exception ex)
            {
                _log.Info($"{name} failed: {ex}");
                _md.AppendLine($"| error | | {Esc(ex.Message)} | |");
            }
            finally
            {
                s.Release();
                Pump.For(TimeSpan.FromSeconds(1));
            }
            _md.AppendLine();
            File.WriteAllText(Path.Combine(_o.OutDir, "manual-results.md"), _md.ToString());
        }

        string path = Path.Combine(_o.OutDir, "manual-results.md");
        _log.Info($"wrote {path}");
        Console.WriteLine();
        Console.WriteLine("All done, thanks! You can close this window. The Edge window has been put back to normal.");
    }

    private static string Esc(string s) => s.Replace("|", "/").Replace("\n", " ");
}
