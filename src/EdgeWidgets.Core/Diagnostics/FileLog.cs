namespace EdgeWidgets.Core.Diagnostics;

public enum LogLevel
{
    Debug = 0,
    Info = 1,
    Warn = 2,
    Error = 3,
}

public static class LogLevelParser
{
    public static bool TryParse(string? value, out LogLevel level)
    {
        switch (value?.Trim().ToLowerInvariant())
        {
            case "debug": level = LogLevel.Debug; return true;
            case "info": level = LogLevel.Info; return true;
            case "warn":
            case "warning": level = LogLevel.Warn; return true;
            case "error": level = LogLevel.Error; return true;
            default: level = LogLevel.Info; return false;
        }
    }

    public static string ToConfigString(LogLevel level) => level switch
    {
        LogLevel.Debug => "debug",
        LogLevel.Warn => "warn",
        LogLevel.Error => "error",
        _ => "info",
    };

    public static string Tag(LogLevel level) => level switch
    {
        LogLevel.Debug => "DEBUG",
        LogLevel.Info => "INFO ",
        LogLevel.Warn => "WARN ",
        LogLevel.Error => "ERROR",
        _ => "INFO ",
    };
}

/// <summary>Thread-safe log file with level filtering and one rollover at 1 MB.</summary>
public sealed class FileLog : IDisposable
{
    private const long MaxBytes = 1024 * 1024;
    private readonly object _gate = new();
    private readonly string _path;
    private StreamWriter _w;

    public LogLevel MinimumLevel { get; set; } = LogLevel.Info;

    public FileLog(string path, LogLevel minimumLevel = LogLevel.Info)
    {
        _path = path;
        MinimumLevel = minimumLevel;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        _w = Open();
    }

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "EdgeWidgets", "logs", "edgewidgets.log");

    private StreamWriter Open() =>
        new(new FileStream(_path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete)) { AutoFlush = true };

    public void Write(string message) => Write(LogLevel.Info, message);

    public void Debug(string message) => Write(LogLevel.Debug, message);
    public void Info(string message) => Write(LogLevel.Info, message);
    public void Warn(string message) => Write(LogLevel.Warn, message);

    public void Error(string message, Exception? ex = null) =>
        Write(LogLevel.Error, ex is null ? message : $"{message}: {ex}");

    public void Write(LogLevel level, string message)
    {
        if (level < MinimumLevel) return;
        lock (_gate)
        {
            _w.WriteLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{LogLevelParser.Tag(level)}] {message}");
            if (_w.BaseStream.Length > MaxBytes)
            {
                _w.Dispose();
                File.Move(_path, _path + ".1", overwrite: true);
                _w = Open();
            }
        }
    }

    public void Flush()
    {
        lock (_gate) _w.Flush();
    }

    public void Dispose()
    {
        lock (_gate) _w.Dispose();
    }
}
