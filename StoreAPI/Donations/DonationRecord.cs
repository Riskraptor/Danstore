using System.Text.Json.Serialization;

namespace StoreAPI.Donations;

[JsonConverter(typeof(JsonStringEnumConverter<DonationType>))]
public enum DonationType
{
    Donation,
    Subscription,
    ShopOrder,
    Commission,
}

/// <summary>
/// One verified Ko-fi payment as DanStore stores it. Deliberately contains
/// no email address, shipping details or anything else that would make the
/// on-disk log sensitive: the supporter's email is reduced to
/// <see cref="DonorHash"/>.
/// </summary>
public sealed record DonationRecord
{
    /// <summary>Ko-fi <c>message_id</c>; the de-duplication key.</summary>
    public required string Id { get; init; }

    public string? TransactionId { get; init; }

    /// <summary>When DanStore's webhook accepted the record (server clock).</summary>
    public DateTime ReceivedAtUtc { get; init; }

    /// <summary>When Ko-fi says the payment happened.</summary>
    public DateTime PaidAtUtc { get; init; }

    public DonationType Type { get; init; }

    public required string FromName { get; init; }

    public string? Message { get; init; }

    public decimal Amount { get; init; }

    /// <summary>ISO-4217 code, upper-case.</summary>
    public required string Currency { get; init; }

    /// <summary>Supporter opted in to being shown publicly.</summary>
    public bool IsPublic { get; init; }

    public bool IsSubscription { get; init; }

    public bool IsFirstSubscriptionPayment { get; init; }

    public string? TierName { get; init; }

    /// <summary>Sample delivery from Ko-fi's "Send test" button.</summary>
    public bool IsTest { get; init; }

    public string? DonorHash { get; init; }

    /// <summary>Ko-fi receipt URL. Never exposed publicly.</summary>
    public string? ReceiptUrl { get; init; }
}
