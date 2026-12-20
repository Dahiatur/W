namespace EdgeWidgets.Core.Diagnostics;

/// <summary>Minimal thread-safe log file with one rollover at 1 MB.</summary>
public sealed class FileLog : IDisposable
{
    private const long MaxBytes = 1024 * 1024;
    private readonly object _gate = new();
    private readonly string _path;
    private StreamWriter _w;

    public FileLog(string path)
    {
        _path = path;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        _w = Open();
    }

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "EdgeWidgets", "logs", "edgewidgets.log");

    private StreamWriter Open() =>
        new(new FileStream(_path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete)) { AutoFlush = true };

    public void Write(string message)
    {
        lock (_gate)
        {
            _w.WriteLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {message}");
            if (_w.BaseStream.Length > MaxBytes)
            {
                _w.Dispose();
                File.Move(_path, _path + ".1", overwrite: true);
                _w = Open();
            }
        }
    }

    public void Dispose()
    {
        lock (_gate) _w.Dispose();
    }
}
