using DanStore.Core.Serialization;
using DanStore.Core.Settings;

namespace DanStore.Core.Feedback;

/// <summary>A report waiting to be sent: when it was written, and when it may be tried again.</summary>
public sealed class FeedbackOutboxItem
{
    public FeedbackReport Report { get; set; } = new();
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Not before this (the site saw the last try); null: at the next chance.</summary>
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
/// the site files each once. A report the site saw is tried at most once an
/// hour; one that never reached it goes at the next chance (the internet is
/// back, DanStore starts). After 14 days a report is let go.
/// </summary>
public sealed class FeedbackOutbox(string path, FeedbackClient client, TimeProvider time)
{
    public static readonly TimeSpan RetryEvery = TimeSpan.FromHours(1);
    public static readonly TimeSpan KeepFor = TimeSpan.FromDays(14);

    private readonly Lock _gate = new();
    private readonly SemaphoreSlim _flushing = new(1, 1);
    private List<FeedbackOutboxItem>? _items;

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
        var result = await client.SendAsync(report, ct).ConfigureAwait(false);
        if (result is FeedbackSendResult.Later later)
        {
            lock (_gate)
            {
                var item = Items.Find(i => i.Report.ReportId == report.ReportId);
                if (item is null) Items.Add(item = new FeedbackOutboxItem { Report = report, CreatedAt = time.GetUtcNow() });
                item.NextTry = Next(later);
                Save();
            }
            Log.Info($"A report waits to be sent later ({later.Reason}).");
        }
        return result;
    }

    /// <summary>
    /// Sends the reports that are due; returns how many were sent. One flush
    /// at a time: one that starts while another runs leaves it to that one.
    /// </summary>
    public async Task<int> FlushAsync(CancellationToken ct = default)
    {
        if (!await _flushing.WaitAsync(0, ct).ConfigureAwait(false)) return 0;
        try
        {
            List<FeedbackOutboxItem> due;
            lock (_gate)
            {
                var now = time.GetUtcNow();
                if (Items.RemoveAll(i => now - i.CreatedAt >= KeepFor) > 0)
                {
                    Log.Info("Let go of a report that couldn't be sent for 14 days.");
                    Save();
                }
                due = Items.Where(i => i.NextTry is not { } next || next <= now).ToList();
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
                            item.NextTry = time.GetUtcNow() + (tooMany.RetryAfter > RetryEvery ? tooMany.RetryAfter : RetryEvery);
                            break;
                        case FeedbackSendResult.Later later:
                            item.NextTry = Next(later);
                            break;
                    }
                    Save();
                }
                // Too many: the rest would be turned away too.
                if (result is FeedbackSendResult.TooMany) break;
            }
            if (sent > 0) Log.Info(sent == 1 ? "Sent a saved report." : $"Sent {sent} saved reports.");
            return sent;
        }
        finally
        {
            _flushing.Release();
        }
    }

    /// <summary>When the site saw the try, not within the hour; when it never reached it, at the next chance.</summary>
    private DateTimeOffset? Next(FeedbackSendResult.Later later) => later.Unanswered ? null : time.GetUtcNow() + RetryEvery;

    private List<FeedbackOutboxItem> Items => _items ??= JsonFile.Load(path, CoreJson.Default.FeedbackOutboxFile, () => new FeedbackOutboxFile()).Items;

    private void Save() => JsonFile.Save(path, new FeedbackOutboxFile { Items = Items }, CoreJson.Default.FeedbackOutboxFile);
}
