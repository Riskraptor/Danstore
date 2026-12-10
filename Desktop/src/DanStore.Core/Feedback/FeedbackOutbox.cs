using DanStore.Core.Serialization;
using DanStore.Core.Settings;

namespace DanStore.Core.Feedback;

/// <summary>A report waiting to be sent: when it was written, and when it may be tried again.</summary>
public sealed class FeedbackOutboxItem
{
    public FeedbackReport Report { get; set; } = new();
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Not before this (the site answered the last try); null: at the next chance.</summary>
    public DateTimeOffset? NextTry { get; set; }
}

/// <summary>feedback-outbox.json.</summary>
public sealed class FeedbackOutboxFile
{
    public List<FeedbackOutboxItem> Items { get; set; } = [];
}

/// <summary>
/// Sends reports, and keeps the ones the site couldn't take just then
/// (no connection, trouble at its end) to send later, with the same id so
/// the site files each once. While any wait, they're tried every hour, as
/// well as when DanStore starts and when the internet comes back. A report
/// the site answered is tried at most once an hour; one that got no answer
/// goes at the next chance. After 14 days a report is let go.
/// </summary>
public sealed class FeedbackOutbox(string path, FeedbackClient client, TimeProvider time) : IDisposable
{
    /// <summary>
    /// How often waiting reports are tried. Every try carries the report's id, and the site
    /// files an id once: it remembers the ids it filed, and after a restart looks for the id
    /// on GitHub first. If that look-up fails it files the report anyway, so a rare second
    /// copy is possible; trying only this often keeps such tries few.
    /// </summary>
    public static readonly TimeSpan RetryEvery = TimeSpan.FromHours(1);
    public static readonly TimeSpan KeepFor = TimeSpan.FromDays(14);

    /// <summary>
    /// A report counts as due this long before its time. The hourly clock keeps its own
    /// count, not the wall clock's, so its next go can read the wall clock a moment before
    /// the hour a report was given (an hour after the last go began); without this the
    /// report would wait for the go after, two hours on.
    /// </summary>
    public static readonly TimeSpan DueLeeway = TimeSpan.FromSeconds(30);

    private readonly Lock _gate = new();
    private List<FeedbackOutboxItem>? _items;

    /// <summary>Set while a flush runs; done when it ends.</summary>
    private TaskCompletionSource? _flushing;

    /// <summary>Another flush was asked for while one ran: it goes round once more.</summary>
    private bool _again;

    /// <summary>The hourly try, running only while reports wait.</summary>
    private ITimer? _timer;
    private bool _disposed;

    /// <summary>How many reports are waiting.</summary>
    public int Pending
    {
        get
        {
            lock (_gate) return Items.Count;
        }
    }

    /// <summary>Sends it now; when it can't go now, keeps it to send later and says so.</summary>
    public async Task<FeedbackSendResult> SubmitAsync(FeedbackReport report, CancellationToken ct = default)
    {
        var tried = time.GetUtcNow();
        var result = await client.SendAsync(report, ct).ConfigureAwait(false);
        if (result is FeedbackSendResult.Later later)
        {
            lock (_gate)
            {
                var item = Items.Find(i => i.Report.ReportId == report.ReportId);
                if (item is null) Items.Add(item = new FeedbackOutboxItem { Report = report, CreatedAt = time.GetUtcNow() });
                item.NextTry = Next(later, tried);
                Save();
                KeepTrying();
            }
            Log.Info($"A report waits to be sent later ({later.Reason}).");
        }
        return result;
    }

    /// <summary>
    /// Sends the reports that are due; returns how many were sent. One flush
    /// at a time: asked for while one runs, that one goes round once more
    /// when it's done, and this waits for it (returning 0: the one running
    /// counts what it sends).
    /// </summary>
    public async Task<int> FlushAsync(CancellationToken ct = default)
    {
        Task? running;
        lock (_gate)
        {
            running = _flushing?.Task;
            if (running is not null) _again = true;
            else _flushing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        if (running is not null)
        {
            await running.WaitAsync(ct).ConfigureAwait(false);
            return 0;
        }

        var sent = 0;
        var done = false;
        try
        {
            while (!done)
            {
                sent += await SendDueAsync(ct).ConfigureAwait(false);
                lock (_gate)
                {
                    // Asked for again meanwhile: what's due now goes too. Otherwise it ends
                    // here, under the same lock, so a flush asked for next starts afresh.
                    if (_again) _again = false;
                    else
                    {
                        done = true;
                        EndFlush();
                    }
                }
            }
        }
        finally
        {
            // Stopped short (DanStore is closing): those waiting are let go.
            if (!done)
            {
                lock (_gate) EndFlush();
            }
        }
        if (sent > 0) Log.Info(sent == 1 ? "Sent a saved report." : $"Sent {sent} saved reports.");
        return sent;
    }

    /// <summary>The flush running is over: those waiting for it go on. Called holding the gate.</summary>
    private void EndFlush()
    {
        var finished = _flushing!;
        _flushing = null;
        _again = false;
        finished.TrySetResult();
        KeepTrying();
    }

    /// <summary>Stops the hourly try (DanStore is closing).</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _timer?.Dispose();
            _timer = null;
        }
    }

    /// <summary>
    /// One go through the reports that are due; how many were sent. The next
    /// try counts from when this go began, not from when a slow answer came,
    /// so the hourly clock's next tick finds it due. A wait the site asked for
    /// counts from its answer, and is never cut short.
    /// </summary>
    private async Task<int> SendDueAsync(CancellationToken ct)
    {
        List<FeedbackOutboxItem> due;
        DateTimeOffset now;
        lock (_gate)
        {
            now = time.GetUtcNow();
            if (Items.RemoveAll(i => now - i.CreatedAt >= KeepFor) > 0)
            {
                Log.Info("Let go of a report that couldn't be sent for 14 days.");
                Save();
            }
            due = Items.Where(i => i.NextTry is not { } next || next <= now + DueLeeway).ToList();
        }

        var sent = 0;
        foreach (var item in due)
        {
            var result = await client.SendAsync(item.Report, ct).ConfigureAwait(false);
            lock (_gate)
            {
                switch (result)
                {
                    case FeedbackSendResult.Sent:
                        Items.Remove(item);
                        sent++;
                        break;
                    case FeedbackSendResult.Invalid invalid:
                        // It will never be taken; keeping it would only ask again and again.
                        Items.Remove(item);
                        Log.Warn($"The DanStore site turned down a saved report: {invalid.Message}");
                        break;
                    case FeedbackSendResult.TooMany tooMany:
                        // The site's wait runs from its answer, and is over only when it has all passed:
                        // the leeway that lets a report go a moment early is added to it here.
                        var answered = time.GetUtcNow();
                        var asked = answered + tooMany.RetryAfter + DueLeeway;
                        item.NextTry = asked > now + RetryEvery ? asked : now + RetryEvery;
                        break;
                    case FeedbackSendResult.Later later:
                        item.NextTry = Next(later, now);
                        break;
                }
                Save();
            }
            // Too many: the rest would be turned away too.
            if (result is FeedbackSendResult.TooMany) break;
        }
        return sent;
    }

    /// <summary>While reports wait, a flush every hour; none once none do. Called holding the gate.</summary>
    private void KeepTrying()
    {
        if (_disposed) return;
        if (Items.Count > 0)
        {
            _timer ??= time.CreateTimer(_ => _ = TryAgainAsync(), null, RetryEvery, RetryEvery);
        }
        else if (_timer is not null)
        {
            _timer.Dispose();
            _timer = null;
        }
    }

    private async Task TryAgainAsync()
    {
        try
        {
            await FlushAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log.Error("Couldn't send the saved reports", ex);
        }
    }

    /// <summary>
    /// When the site answered the try that began at <paramref name="tried"/>, not within
    /// the hour from then; when no answer came, at the next chance.
    /// </summary>
    private static DateTimeOffset? Next(FeedbackSendResult.Later later, DateTimeOffset tried) => later.Unanswered ? null : tried + RetryEvery;

    private List<FeedbackOutboxItem> Items => _items ??= JsonFile.Load(path, CoreJson.Default.FeedbackOutboxFile, () => new FeedbackOutboxFile()).Items;

    private void Save() => JsonFile.Save(path, new FeedbackOutboxFile { Items = Items }, CoreJson.Default.FeedbackOutboxFile);
}
