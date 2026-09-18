using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace StoreAPI.Donations;

/// <summary>
/// Turns a raw Ko-fi webhook body into a validated <see cref="DonationRecord"/>.
///
/// Ko-fi delivers webhooks as <c>POST</c> with
/// <c>Content-Type: application/x-www-form-urlencoded</c> and a single form
/// field named <c>data</c> whose value is a JSON document (see
/// <see cref="KofiWebhookPayload"/>). Some tooling (and our own tests) send
/// the JSON directly with <c>application/json</c>; both are accepted.
/// </summary>
public static partial class KofiWebhookParser
{
    public const int MaxNameLength = 50;
    public const int MaxMessageLength = 280;
    public const int MaxTierLength = 80;
    public const decimal MaxAmount = 1_000_000m;

    /// <summary>
    /// The transaction id and supporter Ko-fi uses for the "Send test" button
    /// on the webhooks settings page. Test deliveries are acknowledged and
    /// surfaced in the webhook status endpoint, but never counted as money.
    /// </summary>
    public const string TestTransactionId = "00000000-1111-2222-3333-444444444444";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString,
    };

    public enum ParseStatus
    {
        Ok,
        EmptyBody,
        InvalidJson,
        MissingRequiredFields,
    }

    /// <summary>Parses the JSON document carried in the webhook body.</summary>
    public static ParseStatus TryParse(string? json, out KofiWebhookPayload? payload)
    {
        payload = null;
        if (string.IsNullOrWhiteSpace(json)) return ParseStatus.EmptyBody;

        try
        {
            payload = JsonSerializer.Deserialize<KofiWebhookPayload>(json, JsonOptions);
        }
        catch (JsonException)
        {
            return ParseStatus.InvalidJson;
        }

        if (payload is null) return ParseStatus.InvalidJson;

        // A payload without a message id cannot be de-duplicated and one
        // without an amount is not a payment. Ko-fi always sends both.
        if (string.IsNullOrWhiteSpace(payload.MessageId) || string.IsNullOrWhiteSpace(payload.Amount))
            return ParseStatus.MissingRequiredFields;

        return ParseStatus.Ok;
    }

    /// <summary>
    /// If <paramref name="raw"/> is a JSON object of the form
    /// <c>{"data": "&lt;payload json&gt;"}</c> (what you get when a form body
    /// is re-encoded as JSON), returns the inner payload; otherwise returns
    /// <paramref name="raw"/> unchanged.
    /// </summary>
    public static string? UnwrapDataEnvelope(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return raw;
        try
        {
            using var doc = JsonDocument.Parse(raw);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("data", out var data))
            {
                if (data.ValueKind == JsonValueKind.String) return data.GetString();
                if (data.ValueKind == JsonValueKind.Object) return data.GetRawText();
            }
        }
        catch (JsonException)
        {
            // Not JSON at all; let TryParse report it.
        }
        return raw;
    }

    /// <summary>
    /// Constant-time comparison of the payload's verification token against
    /// the one configured for this deployment.
    /// </summary>
    public static bool VerifyToken(KofiWebhookPayload payload, string expectedToken)
    {
        if (string.IsNullOrEmpty(expectedToken) || string.IsNullOrEmpty(payload.VerificationToken))
            return false;

        var a = Encoding.UTF8.GetBytes(payload.VerificationToken.Trim());
        var b = Encoding.UTF8.GetBytes(expectedToken.Trim());
        // FixedTimeEquals requires equal lengths; a length mismatch is a
        // mismatch, and revealing the length of the secret through timing
        // is not a concern here (it is not attacker-chosen).
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }

    /// <summary>Detects the sample payload Ko-fi's "Send test" button emits.</summary>
    public static bool IsTestPayload(KofiWebhookPayload payload)
    {
        if (string.Equals(payload.KofiTransactionId?.Trim(), TestTransactionId, StringComparison.OrdinalIgnoreCase))
            return true;

        var email = payload.Email?.Trim();
        if (!string.IsNullOrEmpty(email))
        {
            var at = email.LastIndexOf('@');
            if (at >= 0)
            {
                var domain = email[(at + 1)..].ToLowerInvariant();
                if (domain == "example.com" || domain.EndsWith(".example.com", StringComparison.Ordinal))
                    return true;
            }
        }

        return false;
    }

    /// <summary>Normalises a validated payload into the record DanStore stores.</summary>
    public static DonationRecord ToRecord(KofiWebhookPayload payload, DateTime receivedUtc)
    {
        var amount = ParseAmount(payload.Amount);
        var currency = NormalizeCurrency(payload.Currency);
        var paidAt = ParseTimestamp(payload.Timestamp) ?? receivedUtc;

        var type = payload.Type?.Trim() switch
        {
            null or "" => DonationType.Donation,
            var t when t.Equals("Subscription", StringComparison.OrdinalIgnoreCase) => DonationType.Subscription,
            var t when t.Equals("Shop Order", StringComparison.OrdinalIgnoreCase) => DonationType.ShopOrder,
            var t when t.Equals("Commission", StringComparison.OrdinalIgnoreCase) => DonationType.Commission,
            _ => DonationType.Donation,
        };

        return new DonationRecord
        {
            Id = payload.MessageId!.Trim(),
            TransactionId = SanitizeText(payload.KofiTransactionId, 64),
            ReceivedAtUtc = receivedUtc,
            PaidAtUtc = paidAt,
            Type = type,
            FromName = SanitizeText(payload.FromName, MaxNameLength) ?? "Anonymous",
            Message = SanitizeText(payload.Message, MaxMessageLength),
            Amount = amount,
            Currency = currency,
            IsPublic = payload.IsPublic,
            IsSubscription = payload.IsSubscriptionPayment || type == DonationType.Subscription,
            IsFirstSubscriptionPayment = payload.IsFirstSubscriptionPayment,
            TierName = SanitizeText(payload.TierName, MaxTierLength),
            IsTest = IsTestPayload(payload),
            DonorHash = HashEmail(payload.Email),
            ReceiptUrl = SanitizeUrl(payload.Url),
        };
    }

    public static decimal ParseAmount(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return 0m;
        if (!decimal.TryParse(raw.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var value))
            return 0m;
        if (value < 0m) return 0m;
        if (value > MaxAmount) return MaxAmount;
        return decimal.Round(value, 2, MidpointRounding.AwayFromZero);
    }

    public static string NormalizeCurrency(string? raw)
    {
        var code = (raw ?? string.Empty).Trim().ToUpperInvariant();
        return CurrencyRegex().IsMatch(code) ? code : "USD";
    }

    public static DateTime? ParseTimestamp(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        return DateTimeOffset.TryParse(raw.Trim(), CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var dto)
            ? dto.UtcDateTime
            : null;
    }

    /// <summary>
    /// Trims, collapses whitespace, strips control characters and caps the
    /// length. Returns null for empty input so callers can treat "no value"
    /// uniformly.
    /// </summary>
    public static string? SanitizeText(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;

        var sb = new StringBuilder(Math.Min(value.Length, maxLength));
        var lastWasSpace = false;
        foreach (var rune in value.EnumerateRunes())
        {
            var isSpace = Rune.IsWhiteSpace(rune);
            if (Rune.IsControl(rune) && !isSpace) continue;
            if (isSpace)
            {
                if (lastWasSpace) continue;
                sb.Append(' ');
                lastWasSpace = true;
                continue;
            }
            lastWasSpace = false;
            sb.Append(rune.ToString());
        }

        var result = sb.ToString().Trim();
        if (result.Length == 0) return null;
        if (result.Length > maxLength)
        {
            // Never cut a surrogate pair in half.
            var cut = maxLength;
            if (char.IsHighSurrogate(result[cut - 1])) cut--;
            result = result[..cut].TrimEnd();
        }
        return result;
    }

    /// <summary>Only https Ko-fi URLs are kept; anything else is dropped.</summary>
    public static string? SanitizeUrl(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (!Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri)) return null;
        if (uri.Scheme != Uri.UriSchemeHttps) return null;
        var host = uri.Host.ToLowerInvariant();
        if (host != "ko-fi.com" && !host.EndsWith(".ko-fi.com", StringComparison.Ordinal)) return null;
        return uri.ToString().Length <= 512 ? uri.ToString() : null;
    }

    /// <summary>
    /// A one-way, salted-by-deployment digest of the supporter's email. Lets
    /// DanStore count distinct supporters and recognise returning ones without
    /// ever storing the address itself.
    /// </summary>
    public static string? HashEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) return null;
        var normalized = email.Trim().ToLowerInvariant();
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes("danstore-kofi:" + normalized));
        return Convert.ToHexString(bytes, 0, 12).ToLowerInvariant();
    }

    [GeneratedRegex("^[A-Z]{3}$")]
    private static partial Regex CurrencyRegex();
}
