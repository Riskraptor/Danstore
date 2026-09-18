using System.Text.Json.Serialization;

namespace StoreAPI.Donations;

/// <summary>
/// The JSON document Ko-fi POSTs to a webhook URL. Ko-fi sends it as an
/// <c>application/x-www-form-urlencoded</c> body with a single <c>data</c>
/// field whose value is this JSON (see <see cref="KofiWebhookParser"/>).
///
/// Field names follow Ko-fi's documented payload exactly:
/// https://help.ko-fi.com/hc/en-us/articles/8664772389661-Ko-fi-Webhooks
/// </summary>
public sealed record KofiWebhookPayload
{
    /// <summary>Shared secret shown on the Ko-fi webhooks settings page.</summary>
    [JsonPropertyName("verification_token")]
    public string? VerificationToken { get; init; }

    /// <summary>Unique id of this webhook message (stable across retries).</summary>
    [JsonPropertyName("message_id")]
    public string? MessageId { get; init; }

    /// <summary>ISO-8601 timestamp of the payment, e.g. 2022-08-21T13:04:30Z.</summary>
    [JsonPropertyName("timestamp")]
    public string? Timestamp { get; init; }

    /// <summary>"Donation", "Subscription", "Commission" or "Shop Order".</summary>
    [JsonPropertyName("type")]
    public string? Type { get; init; }

    /// <summary>Whether the supporter chose to make the message public.</summary>
    [JsonPropertyName("is_public")]
    public bool IsPublic { get; init; }

    [JsonPropertyName("from_name")]
    public string? FromName { get; init; }

    [JsonPropertyName("message")]
    public string? Message { get; init; }

    /// <summary>Decimal amount as a string, e.g. "3.00".</summary>
    [JsonPropertyName("amount")]
    public string? Amount { get; init; }

    /// <summary>Ko-fi receipt / transaction page URL.</summary>
    [JsonPropertyName("url")]
    public string? Url { get; init; }

    /// <summary>Supporter's email. Never persisted or exposed by DanStore.</summary>
    [JsonPropertyName("email")]
    public string? Email { get; init; }

    /// <summary>ISO-4217 currency code, e.g. "USD".</summary>
    [JsonPropertyName("currency")]
    public string? Currency { get; init; }

    [JsonPropertyName("is_subscription_payment")]
    public bool IsSubscriptionPayment { get; init; }

    [JsonPropertyName("is_first_subscription_payment")]
    public bool IsFirstSubscriptionPayment { get; init; }

    [JsonPropertyName("kofi_transaction_id")]
    public string? KofiTransactionId { get; init; }

    [JsonPropertyName("shop_items")]
    public List<KofiShopItem>? ShopItems { get; init; }

    [JsonPropertyName("tier_name")]
    public string? TierName { get; init; }

    [JsonPropertyName("shipping")]
    public KofiShipping? Shipping { get; init; }
}

public sealed record KofiShopItem
{
    [JsonPropertyName("direct_link_code")]
    public string? DirectLinkCode { get; init; }

    [JsonPropertyName("variation_name")]
    public string? VariationName { get; init; }

    [JsonPropertyName("quantity")]
    public int Quantity { get; init; }
}

/// <summary>
/// Shipping block Ko-fi attaches to physical shop orders. DanStore never
/// stores it; it is modelled only so the payload deserializes cleanly.
/// </summary>
public sealed record KofiShipping
{
    [JsonPropertyName("full_name")]
    public string? FullName { get; init; }

    [JsonPropertyName("street_address")]
    public string? StreetAddress { get; init; }

    [JsonPropertyName("city")]
    public string? City { get; init; }

    [JsonPropertyName("state_or_province")]
    public string? StateOrProvince { get; init; }

    [JsonPropertyName("postal_code")]
    public string? PostalCode { get; init; }

    [JsonPropertyName("country")]
    public string? Country { get; init; }

    [JsonPropertyName("country_code")]
    public string? CountryCode { get; init; }

    [JsonPropertyName("telephone")]
    public string? Telephone { get; init; }
}
