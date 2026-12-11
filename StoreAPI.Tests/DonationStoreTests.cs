using Microsoft.Extensions.Logging.Abstractions;
using StoreAPI.Donations;
using Xunit;

namespace StoreAPI.Tests;

public class DonationStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "danstore-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
    }

    private static DonationRecord Record(
        string id,
        decimal amount = 3m,
        string currency = "USD",
        bool isPublic = true,
        bool isTest = false,
        string? transactionId = null,
        string? donor = "d1",
        DateTime? receivedAt = null,
        bool subscription = false) => new()
    {
        Id = id,
        TransactionId = transactionId ?? "tx-" + id,
        ReceivedAtUtc = receivedAt ?? DateTime.UtcNow,
        PaidAtUtc = receivedAt ?? DateTime.UtcNow,
        Type = subscription ? DonationType.Subscription : DonationType.Donation,
        FromName = "Name " + id,
        Message = "msg " + id,
        Amount = amount,
        Currency = currency,
        IsPublic = isPublic,
        IsSubscription = subscription,
        IsTest = isTest,
        DonorHash = donor,
    };

    [Fact]
    public void Persists_and_reloads_records_and_totals()
    {
        using var store = new DonationStore(_dir, NullLogger.Instance);
        Assert.True(store.IsPersistent);
        Assert.Equal(AddResult.Added, store.TryAdd(Record("a", 3m)));
        Assert.Equal(AddResult.Added, store.TryAdd(Record("b", 4.5m, donor: "d2")));
        Assert.Equal(AddResult.Added, store.TryAdd(Record("c", 10m, currency: "EUR", donor: "d2", subscription: true)));
        // A restart: the old process lets go of the ledger before the new one reads it.
        store.Dispose();

        using var reloaded = new DonationStore(_dir, NullLogger.Instance);
        var totals = reloaded.Totals();

        Assert.Equal(3, totals.Count);
        Assert.Equal(2, totals.SupporterCount);
        Assert.Equal(1, totals.SubscriptionCount);
        Assert.Equal(7.5m, totals.ByCurrency.Single(c => c.Currency == "USD").Amount);
        Assert.Equal(10m, totals.ByCurrency.Single(c => c.Currency == "EUR").Amount);
        Assert.Equal(AddResult.Duplicate, reloaded.TryAdd(Record("a")));
    }

    [Fact]
    public void Deduplicates_by_message_id_and_by_transaction_id()
    {
        using var store = new DonationStore(_dir, NullLogger.Instance);
        Assert.Equal(AddResult.Added, store.TryAdd(Record("m1", transactionId: "tx-1")));
        Assert.Equal(AddResult.Duplicate, store.TryAdd(Record("m1", transactionId: "tx-other")));
        Assert.Equal(AddResult.Duplicate, store.TryAdd(Record("m2", transactionId: "TX-1")));
        Assert.Equal(1, store.Totals().Count);
    }

    [Fact]
    public void Test_deliveries_are_stored_but_never_counted_or_listed()
    {
        using var store = new DonationStore(_dir, NullLogger.Instance);
        Assert.Equal(AddResult.Added, store.TryAdd(Record("t1", isTest: true, transactionId: KofiWebhookParser.TestTransactionId)));
        Assert.Equal(AddResult.Added, store.TryAdd(Record("t2", isTest: true, transactionId: KofiWebhookParser.TestTransactionId)));

        Assert.Equal(0, store.Totals().Count);
        Assert.Empty(store.Recent(10, publicOnly: false));
        Assert.Equal(0, store.CountSince(DateTime.MinValue));
    }

    [Fact]
    public void Recent_respects_public_flag_since_and_order()
    {
        using var store = new DonationStore(_dir, NullLogger.Instance);
        var t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        store.TryAdd(Record("old", receivedAt: t0));
        store.TryAdd(Record("private", isPublic: false, receivedAt: t0.AddMinutes(1)));
        store.TryAdd(Record("new", receivedAt: t0.AddMinutes(2)));

        var publicOnly = store.Recent(10);
        Assert.Equal(new[] { "new", "old" }, publicOnly.Select(r => r.Id));

        var everything = store.Recent(10, publicOnly: false);
        Assert.Equal(new[] { "new", "private", "old" }, everything.Select(r => r.Id));

        var since = store.Recent(10, publicOnly: false, sinceUtc: t0.AddSeconds(30));
        Assert.Equal(new[] { "new", "private" }, since.Select(r => r.Id));
        Assert.Equal(2, store.CountSince(t0.AddSeconds(30)));
        Assert.Single(store.Recent(1, publicOnly: false));
    }

    [Fact]
    public void Survives_a_torn_line_in_the_ledger()
    {
        using var store = new DonationStore(_dir, NullLogger.Instance);
        store.TryAdd(Record("ok"));
        // The crash: the process ends, leaving half a line at the end of the ledger.
        store.Dispose();
        File.AppendAllText(Path.Combine(_dir, DonationStore.FileName), "{\"Id\":\"broken\",\"Amou\n");

        using var reloaded = new DonationStore(_dir, NullLogger.Instance);

        Assert.Equal(1, reloaded.Totals().Count);
        Assert.True(reloaded.IsPersistent);
        Assert.Equal(AddResult.Added, reloaded.TryAdd(Record("after")));
    }

    [Fact]
    public void Lets_go_of_the_ledger_when_disposed()
    {
        var store = new DonationStore(_dir, NullLogger.Instance);
        store.TryAdd(Record("kept"));

        store.Dispose();
        store.Dispose(); // Twice is harmless: the host disposes it at shutdown too.

        // Nothing else holds the file, so even an exclusive open works.
        using (File.Open(store.FilePath!, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
        Assert.False(store.IsPersistent);
        // Late webhooks still count in memory instead of throwing.
        Assert.Equal(AddResult.Added, store.TryAdd(Record("late")));
        Assert.Equal(2, store.Totals().Count);
    }

    [Fact]
    public void Falls_back_to_memory_when_the_directory_is_unusable()
    {
        Directory.CreateDirectory(_dir);
        var blocker = Path.Combine(_dir, "not-a-dir");
        File.WriteAllText(blocker, "x");

        using var store = new DonationStore(blocker, NullLogger.Instance);

        Assert.False(store.IsPersistent);
        Assert.Equal(AddResult.Added, store.TryAdd(Record("mem")));
        Assert.Equal(1, store.Totals().Count);
    }

    [Fact]
    public void Memory_only_when_no_directory_configured()
    {
        using var store = new DonationStore(null, NullLogger.Instance);
        Assert.False(store.IsPersistent);
        Assert.Null(store.FilePath);
        Assert.Equal(AddResult.Added, store.TryAdd(Record("x")));
    }
}
