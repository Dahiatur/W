namespace EdgeWidgets.Core.Launching;

/// <summary>A request to open one widget as a chromeless app window.</summary>
public sealed record AppWindowRequest(
    string WidgetId,
    string Url,
    string ProfileDirectory,
    int? X = null,
    int? Y = null,
    int? Width = null,
    int? Height = null);

/// <summary>
/// Launches a Chromium-family browser in app mode. Edge is the only implementation for now;
/// Chrome, Brave, etc. can be added later behind the same interface.
/// </summary>
public interface IBrowserLauncher
{
    /// <summary>Display name, e.g. "Microsoft Edge".</summary>
    string Name { get; }

    /// <summary>Full path of the browser executable, or null if it is not installed.</summary>
    string? ExecutablePath { get; }

    /// <summary>Browser product version, or null if unavailable.</summary>
    string? Version => null;

    /// <summary>Process names whose windows belong to this browser (e.g. "msedge").</summary>
    IReadOnlyCollection<string> ProcessNames { get; }

    /// <summary>The command line arguments that would be used for a request.</summary>
    string BuildArguments(AppWindowRequest request);

    /// <summary>
    /// Starts the browser. The returned process is usually short-lived: when the browser is
    /// already running it hands the request to the existing process and exits, so its PID
    /// must never be used to find the window.
    /// </summary>
    void Launch(AppWindowRequest request);
}
