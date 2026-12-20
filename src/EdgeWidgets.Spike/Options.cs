namespace EdgeWidgets.Spike;

internal sealed class Options
{
    public string Command { get; private set; } = "help";
    public string Url { get; private set; } = "https://calendar.google.com/calendar/r/week";
    public string Profile { get; private set; } = "Default";
    public string TitleMatch { get; private set; } = "Calendar";
    public bool Attach { get; private set; }
    /// <summary>Clip the window to the page area, hiding Edge's self-drawn title bar.</summary>
    public bool Crop { get; private set; } = true;
    public int? X, Y, W, H;
    public List<string> Strategies { get; private set; } = new();
    public string OutDir { get; private set; } = Path.Combine(AppContext.BaseDirectory, "spike-out");

    public static Options Parse(string[] args)
    {
        var o = new Options();
        int i = 0;
        if (args.Length > 0 && !args[0].StartsWith("--")) o.Command = args[i++].ToLowerInvariant();
        for (; i < args.Length; i++)
        {
            string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} needs a value");
            switch (args[i].ToLowerInvariant())
            {
                case "--url": o.Url = Next(); break;
                case "--profile": o.Profile = Next(); break;
                case "--title": o.TitleMatch = Next(); break;
                case "--attach": o.Attach = true; break;
                case "--no-crop": o.Crop = false; break;
                case "--x": o.X = int.Parse(Next()); break;
                case "--y": o.Y = int.Parse(Next()); break;
                case "--w": o.W = int.Parse(Next()); break;
                case "--h": o.H = int.Parse(Next()); break;
                case "--strategy":
                case "--strategies":
                    o.Strategies = Next().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
                    break;
                case "--out": o.OutDir = Path.GetFullPath(Next()); break;
                default: throw new ArgumentException($"Unknown option {args[i]}");
            }
        }
        return o;
    }

    public const string Help = """
        EdgeWidgets M1 spike

        Usage: EdgeWidgets.Spike <command> [options]

        Commands
          selftest   Automated, non-intrusive checks of every strategy (no mouse/keyboard input).
          manual     Guided test: applies each strategy and asks you to try Win+D, Alt-Tab,
                     scrolling, typing. Answers are written to spike-out\manual-results.md.
          run        Apply one strategy and keep the widget alive until you press Q.
                     Keys: Q quit (restores the window), P print probe.

        Options
          --url <url>            Default https://calendar.google.com/calendar/r/week
          --profile <dir>        Edge profile directory, default "Default"
          --title <text>         Title substring used to recognise the window, default "Calendar"
          --attach               Use an already-open Edge app window instead of launching one
          --x --y --w --h <px>   Widget rectangle in physical pixels (default: top right of the
                                 primary monitor, 420x560 at 100% scaling, scaled by DPI)
          --strategy <list>      Comma list of: wallpaper, icons, bottom, wallpaper-child, icons-child
          --no-crop              Do not clip away Edge's self-drawn title bar
          --out <dir>           Output folder for results and screenshots
        """;
}
