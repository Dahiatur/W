using System.IO.Pipes;
using System.Text;

namespace EdgeWidgets.Core.Bridge;

/// <summary>
/// Runs inside "EdgeWidgets.exe --native-host", started by Edge for the companion extension
/// (one per Edge profile). Relays extension messages to every running manager's pipe and the
/// managers' replies back to the extension. Exits when Edge closes stdin.
/// </summary>
public sealed class NativeHostRelay
{
    private readonly Stream _stdin, _stdout;
    private readonly object _outLock = new();
    private readonly Dictionary<string, StreamWriter> _managers = new();
    private readonly object _mLock = new();
    private readonly Action<string> _log;

    public NativeHostRelay(Stream stdin, Stream stdout, Action<string>? log = null)
    {
        _stdin = stdin;
        _stdout = stdout;
        _log = log ?? (_ => { });
    }

    public void Run()
    {
        using var cts = new CancellationTokenSource();
        var scanner = new Thread(() => ScanLoop(cts.Token)) { IsBackground = true, Name = "pipe scan" };
        scanner.Start();
        try
        {
            while (NativeMessageFraming.Read(_stdin) is { } msg)
            {
                string line = msg.Replace('\n', ' ').Replace('\r', ' ');
                lock (_mLock)
                {
                    foreach (var (name, w) in _managers.ToArray())
                    {
                        try { w.WriteLine(line); }
                        catch { _managers.Remove(name); }
                    }
                }
            }
        }
        finally { cts.Cancel(); }
    }

    private void ScanLoop(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                foreach (string path in Directory.GetFiles(@"\\.\pipe\"))
                {
                    string name = Path.GetFileName(path);
                    if (!name.StartsWith(BridgeNames.PipePrefix, StringComparison.Ordinal)) continue;
                    lock (_mLock) if (_managers.ContainsKey(name)) continue;
                    Connect(name);
                }
            }
            catch (Exception ex) { _log("scan: " + ex.Message); }
            ct.WaitHandle.WaitOne(3000);
        }
    }

    private void Connect(string name)
    {
        var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        try { pipe.Connect(500); }
        catch { pipe.Dispose(); return; }
        var writer = new StreamWriter(pipe, new UTF8Encoding(false)) { AutoFlush = true };
        lock (_mLock) _managers[name] = writer;
        _log("connected to " + name);
        var reader = new Thread(() =>
        {
            try
            {
                using var r = new StreamReader(pipe, new UTF8Encoding(false));
                while (r.ReadLine() is { } line)
                    lock (_outLock) NativeMessageFraming.Write(_stdout, line);
            }
            catch (Exception ex) { _log(name + ": " + ex.Message); }
            finally
            {
                lock (_mLock) _managers.Remove(name);
                pipe.Dispose();
            }
        }) { IsBackground = true, Name = "pipe " + name };
        reader.Start();
        // Ask the extension for its tabs so the new manager can match its widgets right away.
        lock (_outLock) NativeMessageFraming.Write(_stdout, new BridgeMessage { Type = "report" }.Serialize());
    }
}

/// <summary>One connected native host (one Edge profile with the extension).</summary>
public sealed class BridgeConnection
{
    private readonly StreamWriter _writer;
    internal BridgeConnection(int id, StreamWriter writer) { Id = id; _writer = writer; }

    public int Id { get; }
    public List<BridgeTab> Tabs { get; set; } = new();

    /// <summary>The extension's version from its "hello" (null for extensions older than 0.11).</summary>
    public string? Version { get; set; }

    public DateTime ConnectedUtc { get; } = DateTime.UtcNow;

    public bool Send(BridgeMessage msg)
    {
        try
        {
            lock (_writer) _writer.WriteLine(msg.Serialize());
            return true;
        }
        catch { return false; }
    }
}

/// <summary>
/// The manager's end: a named pipe that native hosts connect to. Events are raised on the
/// synchronization context the server was created on (the WinForms UI thread).
/// </summary>
public sealed class BridgeServer : IDisposable
{
    private readonly string _pipeName;
    private readonly SynchronizationContext? _ui;
    private readonly CancellationTokenSource _cts = new();
    private readonly List<BridgeConnection> _connections = new();
    private int _nextId;

    public event Action<BridgeConnection, BridgeMessage>? MessageReceived;
    public event Action<BridgeConnection>? Disconnected;
    public Action<string>? Log { get; set; }

    public BridgeServer(string scope)
    {
        _pipeName = BridgeNames.PipeName(scope);
        _ui = SynchronizationContext.Current;
    }

    public IReadOnlyList<BridgeConnection> Connections
    {
        get { lock (_connections) return _connections.ToList(); }
    }

    public void Start() => _ = AcceptLoop(_cts.Token);

    private async Task AcceptLoop(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            NamedPipeServerStream? pipe = null;
            try
            {
                pipe = new NamedPipeServerStream(_pipeName, PipeDirection.InOut,
                    NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(ct).ConfigureAwait(false);
                _ = Serve(pipe, ct);
            }
            catch (OperationCanceledException) { pipe?.Dispose(); return; }
            catch (Exception ex)
            {
                pipe?.Dispose();
                Log?.Invoke("bridge accept failed: " + ex.Message);
                await Task.Delay(2000, ct).ConfigureAwait(false);
            }
        }
    }

    private async Task Serve(NamedPipeServerStream pipe, CancellationToken ct)
    {
        var writer = new StreamWriter(pipe, new UTF8Encoding(false)) { AutoFlush = true };
        var conn = new BridgeConnection(Interlocked.Increment(ref _nextId), writer);
        lock (_connections) _connections.Add(conn);
        Post(() => Log?.Invoke($"companion extension connected (#{conn.Id})"));
        try
        {
            using var reader = new StreamReader(pipe, new UTF8Encoding(false));
            while (!ct.IsCancellationRequested && await reader.ReadLineAsync(ct).ConfigureAwait(false) is { } line)
            {
                if (BridgeMessage.Parse(line) is not { } msg) continue;
                Post(() => MessageReceived?.Invoke(conn, msg));
            }
        }
        catch (Exception) { /* host went away */ }
        finally
        {
            lock (_connections) _connections.Remove(conn);
            pipe.Dispose();
            Post(() =>
            {
                Log?.Invoke($"companion extension disconnected (#{conn.Id})");
                Disconnected?.Invoke(conn);
            });
        }
    }

    private void Post(Action a)
    {
        if (_ui is null) a();
        else _ui.Post(_ => a(), null);
    }

    public void Dispose() => _cts.Cancel();
}
