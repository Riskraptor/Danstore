using System.Text.Json;

namespace StoreAPI.Donations;

public enum AddResult
{
    Added,
    Duplicate,
}

public sealed record CurrencyTotal(string Currency, decimal Amount, int Count);

public sealed record DonationTotals(
    int Count,
    int SupporterCount,
    int SubscriptionCount,
    IReadOnlyList<CurrencyTotal> ByCurrency,
    DateTime? FirstAtUtc,
    DateTime? LatestAtUtc);

/// <summary>
/// Operational counters for the webhook so the site owner can confirm the
/// Ko-fi integration is wired up without reading logs. Contains no secrets
/// and no supporter data.
/// </summary>
public sealed class WebhookStatus
{
    public long Received;
    public long Accepted;
    public long Duplicates;
    public long TestDeliveries;
    public long RejectedToken;
    public long Malformed;
    public DateTime? LastReceivedAtUtc;
    public DateTime? LastAcceptedAtUtc;
    public DateTime? LastTestAtUtc;
    public DateTime? LastRejectedAtUtc;
    public DateTime? LastMalformedAtUtc;
}

/// <summary>
/// Thread-safe, append-only donation ledger.
///
/// Persistence is a JSON-lines file (one <see cref="DonationRecord"/> per
/// line) under the configured data directory. Every accepted webhook is
/// appended synchronously before the 200 goes back to Ko-fi, so a crash
/// right after acknowledging never loses a record. On start-up the file is
/// replayed to rebuild the in-memory index and totals.
///
/// If the directory is missing and cannot be created, or the file is not
/// writable, the store degrades to memory-only and says so in the status
/// endpoint: the webhook keeps working, records just don't survive a
/// restart.
///
/// The store holds the ledger open for writing while it lives, and lets go
/// of it when disposed (the host disposes it at shutdown). Windows will not
/// let anything else write to the file, or read it while sharing writes,
/// until then.
/// </summary>
public sealed class DonationStore : IDisposable
{
    public const string FileName = "donations.jsonl";

    /// <summary>Upper bound on records kept in memory for listing.</summary>
    private const int MaxInMemory = 20_000;

    private static readonly JsonSerializerOptions LineOptions = new()
    {
        WriteIndented = false,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly object _gate = new();
    private readonly List<DonationRecord> _records = new();
    private readonly HashSet<string> _ids = new(StringComparer.Ordinal);
    private readonly HashSet<string> _transactionIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _donors = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (decimal Amount, int Count)> _byCurrency = new(StringComparer.Ordinal);
    private readonly ILogger _logger;

    private int _count;
    private int _subscriptionCount;
    private DateTime? _firstAt;
    private DateTime? _latestAt;
    private StreamWriter? _writer;

    public WebhookStatus Status { get; } = new();

    /// <summary>Absolute path of the ledger file, or null when memory-only.</summary>
    public string? FilePath { get; }

    public bool IsPersistent => _writer is not null;

    public DonationStore(string? dataDirectory, ILogger logger)
    {
        _logger = logger;

        if (string.IsNullOrWhiteSpace(dataDirectory))
        {
            _logger.LogWarning("Donation store: no data directory configured; running memory-only (records reset on restart)");
            return;
        }

        try
        {
            Directory.CreateDirectory(dataDirectory);
            FilePath = Path.GetFullPath(Path.Combine(dataDirectory, FileName));
            Load(FilePath);
            var stream = new FileStream(FilePath, FileMode.Append, FileAccess.Write, FileShare.Read);
            _writer = new StreamWriter(stream) { AutoFlush = true };
            _logger.LogInformation("Donation store: {Count} record(s) loaded from {Path}", _count, FilePath);
        }
        catch (Exception ex)
        {
            _writer = null;
            _logger.LogWarning(ex, "Donation store: {Path} is not usable; running memory-only (records reset on restart)", FilePath ?? dataDirectory);
        }
    }

    private void Load(string path)
    {
        if (!File.Exists(path)) return;

        var skipped = 0;
        foreach (var line in File.ReadLines(path))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            DonationRecord? record = null;
            try
            {
                record = JsonSerializer.Deserialize<DonationRecord>(line, LineOptions);
            }
            catch (JsonException)
            {
                // A torn write from a crash mid-append. Skip it; the
                // webhook will re-deliver if Ko-fi never got the 200.
            }

            if (record is null || string.IsNullOrEmpty(record.Id)) { skipped++; continue; }
            Index(record);
        }

        if (skipped > 0)
            _logger.LogWarning("Donation store: skipped {Skipped} unreadable line(s) in {Path}", skipped, path);
    }

    /// <summary>Adds to the in-memory index and totals. Caller holds the gate (or is the loader).</summary>
    private bool Index(DonationRecord record)
    {
        if (!_ids.Add(record.Id)) return false;
        if (!string.IsNullOrEmpty(record.TransactionId) && !record.IsTest && !_transactionIds.Add(record.TransactionId))
        {
            _ids.Remove(record.Id);
            return false;
        }

        _records.Add(record);
        if (_records.Count > MaxInMemory)
            _records.RemoveRange(0, _records.Count - MaxInMemory);

        if (record.IsTest) return true;

        _count++;
        if (record.IsSubscription) _subscriptionCount++;
        if (!string.IsNullOrEmpty(record.DonorHash)) _donors.Add(record.DonorHash);
        _byCurrency[record.Currency] = _byCurrency.TryGetValue(record.Currency, out var t)
            ? (t.Amount + record.Amount, t.Count + 1)
            : (record.Amount, 1);
        if (_firstAt is null || record.PaidAtUtc < _firstAt) _firstAt = record.PaidAtUtc;
        if (_latestAt is null || record.ReceivedAtUtc > _latestAt) _latestAt = record.ReceivedAtUtc;
        return true;
    }

    /// <summary>
    /// Records a verified payment. Returns <see cref="AddResult.Duplicate"/>
    /// when the same Ko-fi message (or transaction) was already stored -
    /// Ko-fi retries deliveries it did not get a 200 for.
    /// </summary>
    public AddResult TryAdd(DonationRecord record)
    {
        lock (_gate)
        {
            if (!Index(record)) return AddResult.Duplicate;

            if (_writer is not null)
            {
                try
                {
                    _writer.WriteLine(JsonSerializer.Serialize(record, LineOptions));
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Donation store: failed to append {Id}; disabling persistence", record.Id);
                    try { _writer.Dispose(); } catch { /* best effort */ }
                    _writer = null;
                }
            }

            return AddResult.Added;
        }
    }

    public DonationTotals Totals()
    {
        lock (_gate)
        {
            var byCurrency = _byCurrency
                .Select(kv => new CurrencyTotal(kv.Key, decimal.Round(kv.Value.Amount, 2), kv.Value.Count))
                .OrderByDescending(c => c.Count)
                .ThenBy(c => c.Currency, StringComparer.Ordinal)
                .ToList();
            return new DonationTotals(_count, _donors.Count, _subscriptionCount, byCurrency, _firstAt, _latestAt);
        }
    }

    /// <summary>
    /// Most recent real (non-test) records, newest first. With
    /// <paramref name="publicOnly"/> only supporters who opted in to a public
    /// message are returned. <paramref name="sinceUtc"/> filters on the
    /// server-side receive time, which is what the frontend uses to detect
    /// "a payment landed after I opened this page".
    /// </summary>
    public IReadOnlyList<DonationRecord> Recent(int take, bool publicOnly = true, DateTime? sinceUtc = null)
    {
        if (take <= 0) return Array.Empty<DonationRecord>();
        lock (_gate)
        {
            IEnumerable<DonationRecord> query = Enumerable.Reverse(_records).Where(r => !r.IsTest);
            if (publicOnly) query = query.Where(r => r.IsPublic);
            if (sinceUtc.HasValue) query = query.Where(r => r.ReceivedAtUtc > sinceUtc.Value);
            return query.Take(take).ToList();
        }
    }

    /// <summary>Number of real records received after <paramref name="sinceUtc"/>, public or not.</summary>
    public int CountSince(DateTime sinceUtc)
    {
        lock (_gate)
        {
            return _records.Count(r => !r.IsTest && r.ReceivedAtUtc > sinceUtc);
        }
    }

    /// <summary>Closes the ledger. Later records stay in memory only. Safe to call more than once.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            try { _writer?.Dispose(); } catch { /* best effort */ }
            _writer = null;
        }
    }

    public void MarkReceived(DateTime nowUtc)
    {
        Interlocked.Increment(ref Status.Received);
        Status.LastReceivedAtUtc = nowUtc;
    }

    public void MarkAccepted(DateTime nowUtc)
    {
        Interlocked.Increment(ref Status.Accepted);
        Status.LastAcceptedAtUtc = nowUtc;
    }

    public void MarkDuplicate() => Interlocked.Increment(ref Status.Duplicates);

    public void MarkTest(DateTime nowUtc)
    {
        Interlocked.Increment(ref Status.TestDeliveries);
        Status.LastTestAtUtc = nowUtc;
    }

    public void MarkRejectedToken(DateTime nowUtc)
    {
        Interlocked.Increment(ref Status.RejectedToken);
        Status.LastRejectedAtUtc = nowUtc;
    }

    public void MarkMalformed(DateTime nowUtc)
    {
        Interlocked.Increment(ref Status.Malformed);
        Status.LastMalformedAtUtc = nowUtc;
    }
}
