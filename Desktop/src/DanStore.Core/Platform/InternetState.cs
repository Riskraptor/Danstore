namespace DanStore.Core.Platform;

/// <summary>
/// Whether Windows says this PC is on the internet. A download or install
/// that fails while it isn't waits for it to come back, however long that
/// takes, instead of failing. It starts online, so where nothing tells it
/// otherwise (the command line, tests) everything behaves as before.
/// </summary>
public sealed class InternetState
{
    private readonly object _gate = new();
    private bool _online = true;
    private long _backAt;
    private TaskCompletionSource _back = Done();

    public bool IsOnline
    {
        get
        {
            lock (_gate) return _online;
        }
        set
        {
            TaskCompletionSource? release = null;
            lock (_gate)
            {
                if (_online == value) return;
                _online = value;
                if (value)
                {
                    release = _back;
                    _backAt = System.Diagnostics.Stopwatch.GetTimestamp();
                }
                else
                {
                    _back = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                }
            }
            release?.TrySetResult();
        }
    }

    /// <summary>
    /// Offline now, or back for less than <paramref name="span"/>: a request
    /// that failed for want of a connection just as the internet came back
    /// was still sent without one, so it's tried again rather than failed.
    /// </summary>
    public bool OfflineWithin(TimeSpan span)
    {
        lock (_gate) return !_online || (_backAt != 0 && System.Diagnostics.Stopwatch.GetElapsedTime(_backAt) < span);
    }

    /// <summary>
    /// Returns once the PC is online, or after <paramref name="atMost"/>:
    /// Windows can wrongly say there's no internet (its check blocked by a
    /// firewall or a tweak), so callers try again now and then anyway.
    /// </summary>
    public async Task WaitAsync(TimeSpan atMost, CancellationToken ct)
    {
        Task back;
        lock (_gate) back = _back.Task;
        if (back.IsCompleted) return;
        try
        {
            await back.WaitAsync(atMost, ct).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
        }
    }

    private static TaskCompletionSource Done()
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        done.SetResult();
        return done;
    }
}
