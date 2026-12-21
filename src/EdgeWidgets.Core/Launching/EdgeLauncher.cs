using System.Diagnostics;
using Microsoft.Win32;

namespace EdgeWidgets.Core.Launching;

/// <summary>Launches Microsoft Edge with <c>--app=&lt;url&gt;</c> using the user's real profile.</summary>
public sealed class EdgeLauncher : IBrowserLauncher
{
    public string Name => "Microsoft Edge";

    public string? ExecutablePath { get; } = FindEdge();

    public string? Version { get; } = ReadVersion();

    private static string? ReadVersion()
    {
        var path = FindEdge();
        if (path is null || !File.Exists(path)) return null;
        try { return FileVersionInfo.GetVersionInfo(path).ProductVersion; }
        catch { return null; }
    }

    public IReadOnlyCollection<string> ProcessNames { get; } = new[] { "msedge" };

    public string BuildArguments(AppWindowRequest r)
    {
        var args = new List<string>
        {
            $"--app=\"{r.Url}\"",
            $"--profile-directory=\"{r.ProfileDirectory}\"",
        };
        // Initial geometry is only a hint: Edge remembers app-window placement per app URL
        // and may ignore these. The manager moves the window itself after it appears.
        if (r.Width is int w && r.Height is int h) args.Add($"--window-size={w},{h}");
        if (r.X is int x && r.Y is int y) args.Add($"--window-position={x},{y}");
        return string.Join(' ', args);
    }

    public void Launch(AppWindowRequest request)
    {
        if (ExecutablePath is null)
            throw new InvalidOperationException("Microsoft Edge is not installed.");
        using var _ = Process.Start(new ProcessStartInfo(ExecutablePath, BuildArguments(request))
        {
            UseShellExecute = false,
        });
    }

    private static string? FindEdge()
    {
        // App Paths registration is the documented way to locate msedge.exe.
        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            using var key = hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\msedge.exe");
            if (key?.GetValue(null) is string p && File.Exists(p)) return p;
        }
        foreach (var root in new[]
                 {
                     Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                     Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                 })
        {
            var p = Path.Combine(root, "Microsoft", "Edge", "Application", "msedge.exe");
            if (File.Exists(p)) return p;
        }
        return null;
    }
}
