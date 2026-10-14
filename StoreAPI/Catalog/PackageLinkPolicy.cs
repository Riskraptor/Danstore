namespace StoreAPI.Catalog;

/// <summary>
/// How long a packages response may be reused. Microsoft's download links are
/// signed and stop working after roughly 15-20 minutes (the P1 parameter), so
/// a response can only be served from cache while every link in it still has
/// time left for the visitor to click it.
/// </summary>
public static class PackageLinkPolicy
{
    /// <summary>Time a visitor needs between loading the list and clicking a link.</summary>
    public static readonly TimeSpan SafetyMargin = TimeSpan.FromMinutes(3);

    /// <summary>Used when no link reports an expiry (unexpected, so stay short).</summary>
    public static readonly TimeSpan Fallback = TimeSpan.FromMinutes(5);

    public static readonly TimeSpan Max = TimeSpan.FromHours(2);

    /// <summary>The earliest expiry among the links, or null when none report one.</summary>
    public static DateTime? EarliestExpiry(IEnumerable<DateTime?> expiries)
    {
        DateTime? earliest = null;
        foreach (var expiry in expiries)
        {
            if (expiry is { } value && (earliest is null || value < earliest)) earliest = value;
        }
        return earliest;
    }

    /// <summary>
    /// How long the response may be cached, or null when it must not be
    /// cached because its links are about to expire.
    /// </summary>
    public static TimeSpan? CacheDuration(DateTime? earliestExpiryUtc, DateTime nowUtc)
    {
        if (earliestExpiryUtc is null) return Fallback;
        var usable = earliestExpiryUtc.Value - nowUtc - SafetyMargin;
        if (usable <= TimeSpan.Zero) return null;
        return usable > Max ? Max : usable;
    }
}
