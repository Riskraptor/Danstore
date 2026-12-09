using System.IO.Pipes;
using System.Text;
using DanStore.Core;

namespace DanStore.App.Services;

/// <summary>
/// One DanStore window per user. Later launches pass their arguments (a
/// danstore:// link, a Store link, a package file) to the first one.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    // string.GetHashCode differs per process, so hash the user name ourselves.
    // A copy with its own data folder (DANSTORE_DATA) shares no files, so it gets its own lock.
    private static readonly string Name = "DanStore-" + Convert.ToHexString(
        System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(Environment.UserDomainName + "\\" + Environment.UserName
            + (Environment.GetEnvironmentVariable("DANSTORE_DATA") is { Length: > 0 } data ? "|" + Path.GetFullPath(data) : ""))))[..16];
    private readonly Mutex _mutex;
    private readonly CancellationTokenSource _stop = new();

    private SingleInstance(Mutex mutex) => _mutex = mutex;

    /// <summary>Arguments from later launches, delivered on a background thread.</summary>
    public event Action<string[]>? Activated;

    public static SingleInstance? TryAcquire()
    {
        try
        {
            var mutex = new Mutex(true, Name, out var created);
            if (created) return new SingleInstance(mutex);
            mutex.Dispose();
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or WaitHandleCannotBeOpenedException)
        {
            // Can't tell; behave as the only instance rather than refuse to start.
            return new SingleInstance(new Mutex());
        }
    }

    public static void Forward(string[] args)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", Name, PipeDirection.Out);
            pipe.Connect(3000);
            var payload = Encoding.UTF8.GetBytes(string.Join('\n', args.Length == 0 ? ["--show"] : args));
            pipe.Write(payload);
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException)
        {
            // The first window is closing or stuck; nothing useful to do.
        }
    }

    public void Listen()
    {
        _ = Task.Run(async () =>
        {
            while (!_stop.IsCancellationRequested)
            {
                try
                {
                    await using var server = new NamedPipeServerStream(Name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                    await server.WaitForConnectionAsync(_stop.Token);
                    using var reader = new StreamReader(server, Encoding.UTF8);
                    var text = await reader.ReadToEndAsync(_stop.Token);
                    var args = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    Activated?.Invoke(args);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception ex)
                {
                    Log.Warn($"Activation pipe: {ex.Message}");
                    await Task.Delay(500);
                }
            }
        });
    }

    public void Dispose()
    {
        _stop.Cancel();
        try { _mutex.ReleaseMutex(); } catch (ApplicationException) { }
        _mutex.Dispose();
    }
}
