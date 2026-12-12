using System.Globalization;
using System.Text.Json;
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

    /// <summary>Broken outbox files kept beside it (the newest), for someone to look at.</summary>
    public const int BadFilesKept = 3;

    private readonly Lock _gate = new();
    private List<FeedbackOutboxItem>? _items;

    /// <summary>The file was there but couldn't be read, and isn't moved aside yet: nothing may be saved over it.</summary>
    private bool _unreadable;

    /// <summary>
    /// A save in a flush failed, so the file still lists reports already sent or let go:
    /// after a restart they'd go again. It's saved again at the next chance.
    /// </summary>
    private bool _unsaved;

    /// <summary>Set while a flush runs; done when it ends.</summary>
    private TaskCompletionSource? _flushing;

    /// <summary>Another flush was asked for while one ran: it goes round once more.</summary>
    private bool _again;

    /// <summary>Reports the flush running has let go of (too old, or turned down for good).</summary>
    private int _dropped;

    /// <summary>The hourly try, running only while reports wait.</summary>
    private ITimer? _timer;
    private bool _disposed;

    /// <summary>
    /// Raised, on the flush's thread, at the end of a flush that let go of any saved report
    /// (14 days old, or one the site will never take), once however many went: the person
    /// can still send it from the feedback page on the DanStore website.
    /// </summary>
    public event Action? Dropped;

    /// <summary>How many reports are waiting.</summary>
    public int Pending
    {
        get
        {
            lock (_gate) return Items.Count;
        }
    }

    /// <summary>
    /// Sends it now; when it can't go now, keeps it to send later and says so. When it can't
    /// be kept either, <see cref="FeedbackSendResult.NotSaved"/>: nothing of it is kept.
    /// </summary>
    public async Task<FeedbackSendResult> SubmitAsync(FeedbackReport report, CancellationToken ct = default)
    {
        var tried = time.GetUtcNow();
        var result = await client.SendAsync(report, ct).ConfigureAwait(false);
        switch (result)
        {
            case FeedbackSendResult.Later later:
                lock (_gate)
                {
                    var item = Items.Find(i => i.Report.ReportId == report.ReportId);
                    var added = item is null;
                    if (item is null) Items.Add(item = new FeedbackOutboxItem { Report = report, CreatedAt = time.GetUtcNow() });
                    item.NextTry = Next(later, tried);
                    if (!Save() && added)
                    {
                        // Not on disk, so it would be lost when DanStore closes: the form says so instead.
                        Items.Remove(item);
                        KeepTrying();
                        Log.Error($"A report couldn't be sent ({later.Reason}) or saved on this PC.");
                        return new FeedbackSendResult.NotSaved(later.Reason);
                    }
                    KeepTrying();
                }
                Log.Info($"A report waits to be sent later ({later.Reason}).");
                break;
            case FeedbackSendResult.Rejected:
                // Sent again from the form while a copy waited: that copy would only be turned away too.
                lock (_gate)
                {
                    if (Items.RemoveAll(i => i.Report.ReportId == report.ReportId) > 0)
                    {
                        Save();
                        KeepTrying();
                    }
                }
                break;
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
            else
            {
                _flushing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _dropped = 0;
            }
        }
        if (running is not null)
        {
            await running.WaitAsync(ct).ConfigureAwait(false);
            return 0;
        }

        var sent = 0;
        var done = false;
        var dropped = 0;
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
                        dropped = EndFlush();
                    }
                }
            }
        }
        finally
        {
            // Stopped short (DanStore is closing): those waiting are let go.
            if (!done)
            {
                lock (_gate) dropped = EndFlush();
            }
            if (dropped > 0) Dropped?.Invoke();
        }
        if (sent > 0) Log.Info(sent == 1 ? "Sent a saved report." : $"Sent {sent} saved reports.");
        return sent;
    }

    /// <summary>
    /// The flush running is over: those waiting for it go on. Returns how many reports it
    /// let go of. Called holding the gate.
    /// </summary>
    private int EndFlush()
    {
        var finished = _flushing!;
        _flushing = null;
        _again = false;
        var dropped = _dropped;
        _dropped = 0;
        finished.TrySetResult();
        KeepTrying();
        return dropped;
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
            // The last save didn't take: now's the next chance.
            if (_unsaved) SaveInFlush();
            if (Items.RemoveAll(i => now - i.CreatedAt >= KeepFor) is var old and > 0)
            {
                Log.Warn(old == 1 ? "Let go of a report that couldn't be sent for 14 days." : $"Let go of {old} reports that couldn't be sent for 14 days.");
                _dropped += old;
                SaveInFlush();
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
                        _dropped++;
                        Log.Warn($"The DanStore site turned down a saved report: {invalid.Message}");
                        break;
                    case FeedbackSendResult.Rejected rejected:
                        Items.Remove(item);
                        _dropped++;
                        Log.Warn($"The DanStore site won't take a saved report from here ({rejected.Reason}).");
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
                SaveInFlush();
            }
            // Too many: the rest would be turned away too.
            if (result is FeedbackSendResult.TooMany) break;
        }
        return sent;
    }

    /// <summary>
    /// Saves after a flush has sent or let go of reports. If it can't be saved, that's said once
    /// and it's saved again at the next chance (the next flush, at the latest the hourly try),
    /// so nothing goes twice or is said twice after a restart. Called holding the gate.
    /// </summary>
    private void SaveInFlush()
    {
        if (Save())
        {
            if (_unsaved) Log.Info("Saved the reports waiting to be sent after all.");
            _unsaved = false;
        }
        else if (!_unsaved)
        {
            _unsaved = true;
            Log.Error("Couldn't update the saved reports on this PC; trying again at the next chance.");
        }
    }

    /// <summary>While reports wait (or the file is behind), a flush every hour; none once none do. Called holding the gate.</summary>
    private void KeepTrying()
    {
        if (_disposed) return;
        if (Items.Count > 0 || _unsaved)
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

    private List<FeedbackOutboxItem> Items => _items ??= Load();

    /// <summary>
    /// What the file holds. A file that is there but can't be read (broken, or held open by
    /// another program) is moved aside first, so the reports in it are never written over;
    /// one that can't be moved yet is read again at the next save (<see cref="ReadAgain"/>).
    /// </summary>
    private List<FeedbackOutboxItem> Load()
    {
        try
        {
            if (!File.Exists(path)) return [];
            var file = JsonSerializer.Deserialize(File.ReadAllText(path), CoreJson.Default.FeedbackOutboxFile);
            return file?.Items?.Where(i => i?.Report is not null).ToList() ?? [];
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Log.Error($"Couldn't read {Path.GetFileName(path)}", ex);
            _unreadable = true;
            MoveAside();
            return [];
        }
    }

    /// <summary>
    /// Moves the unreadable file to feedback-outbox.json.bad-{when}, keeping the newest
    /// <see cref="BadFilesKept"/>. If it can't be moved yet, nothing is saved over it.
    /// </summary>
    private void MoveAside()
    {
        try
        {
            if (File.Exists(path))
            {
                // The same digits in any language (Thai's calendar would make 2026 "2569").
                var when = time.GetUtcNow().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
                var aside = $"{path}.bad-{when}";
                for (var n = 2; File.Exists(aside); n++) aside = $"{path}.bad-{when}-{n}";
                File.Move(path, aside);
                Log.Error($"Moved the outbox that couldn't be read aside, to {Path.GetFileName(aside)}.");
            }
            _unreadable = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error($"Couldn't move {Path.GetFileName(path)} aside; nothing is saved over it until it can be", ex);
            return;
        }

        try
        {
            var folder = Path.GetDirectoryName(path)!;
            var old = Directory.GetFiles(folder, Path.GetFileName(path) + ".bad-*").Order(StringComparer.Ordinal).ToList();
            foreach (var extra in old.Take(Math.Max(0, old.Count - BadFilesKept))) File.Delete(extra);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Couldn't tidy away old broken outbox files: {ex.Message}");
        }
    }

    /// <summary>Writes the reports waiting to the file; false when they couldn't be. Called holding the gate.</summary>
    private bool Save()
    {
        if (_unreadable) ReadAgain();
        return !_unreadable && JsonFile.TrySave(path, new FeedbackOutboxFile { Items = Items }, CoreJson.Default.FeedbackOutboxFile);
    }

    /// <summary>
    /// The file couldn't be read at first, nor moved aside (another program had it open). Before
    /// anything is saved, it's read again: if it reads now, its reports join those since (each
    /// once) and are sent like them. Only one that still can't be read is moved aside. Called
    /// holding the gate.
    /// </summary>
    private void ReadAgain()
    {
        try
        {
            var file = File.Exists(path) ? JsonSerializer.Deserialize(File.ReadAllText(path), CoreJson.Default.FeedbackOutboxFile) : null;
            var known = Items.Select(i => i.Report.ReportId).ToHashSet();
            var found = file?.Items?.Where(i => i?.Report is not null && known.Add(i.Report.ReportId)).ToList() ?? [];
            Items.InsertRange(0, found);
            _unreadable = false;
            if (found.Count > 0) Log.Info(found.Count == 1 ? "Read the saved report after all." : $"Read the {found.Count} saved reports after all.");
            return;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // Still can't be read: moved aside if it can be, never written over.
        }
        MoveAside();
    }
}
