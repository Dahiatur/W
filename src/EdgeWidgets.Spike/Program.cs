using System.Windows.Forms;
using EdgeWidgets.Spike;

// Physical pixels everywhere, matching Edge (which is per-monitor DPI aware).
Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);

Options o;
try { o = Options.Parse(args); }
catch (Exception ex)
{
    Console.Error.WriteLine(ex.Message);
    Console.WriteLine(Options.Help);
    return 2;
}

if (o.Command is "help" or "-h" or "--help" or "/?")
{
    Console.WriteLine(Options.Help);
    return 0;
}

Directory.CreateDirectory(o.OutDir);
using var log = new Log(Path.Combine(o.OutDir, "spike.log"));
log.Info($"--- {o.Command} {string.Join(' ', args)}");

using var session = new WidgetSession(o, log);

// Always put the Edge window back, also on Ctrl+C.
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    session.Release();
    Environment.Exit(130);
};

try
{
    session.Acquire();
    // Let the page settle so the first probes see real content.
    Pump.For(TimeSpan.FromSeconds(3));

    switch (o.Command)
    {
        case "selftest":
            return new SelfTest(o, log).Run(session) == 0 ? 0 : 1;

        case "manual":
            new ManualTest(o, log).Run(session);
            return 0;

        case "run":
            session.Apply(o.Strategies.FirstOrDefault() ?? "wallpaper");
            Console.WriteLine("Widget applied. Q = quit and restore, P = print probe.");
            string last = "";
            while (true)
            {
                Application.DoEvents();
                session.Maintain();
                var probe = session.Probe().ToString();
                if (probe != last) { log.Info(probe); last = probe; }
                if (Console.KeyAvailable)
                {
                    var k = Console.ReadKey(true).Key;
                    if (k == ConsoleKey.Q) break;
                    if (k == ConsoleKey.P) log.Info(session.Probe().ToString());
                }
                Thread.Sleep(100);
            }
            return 0;

        default:
            Console.Error.WriteLine($"Unknown command {o.Command}");
            Console.WriteLine(Options.Help);
            return 2;
    }
}
catch (Exception ex)
{
    log.Info($"ERROR: {ex}");
    return 1;
}
