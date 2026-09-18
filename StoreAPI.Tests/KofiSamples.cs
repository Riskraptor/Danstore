using System.Text.Json;
using System.Text.Json.Nodes;

namespace StoreAPI.Tests;

/// <summary>
/// Builders for Ko-fi webhook payloads shaped exactly like the documented
/// examples, so every test starts from a realistic body.
/// </summary>
public static class KofiSamples
{
    public const string Token = "test-verification-token-0123456789";

    public static JsonObject Donation(
        string? messageId = null,
        string? transactionId = null,
        string amount = "3.00",
        string currency = "USD",
        string fromName = "Jo Example",
        string? message = "Good luck with the integration!",
        bool isPublic = true,
        string email = "jo@supporter.test",
        string token = Token,
        string type = "Donation")
    {
        messageId ??= Guid.NewGuid().ToString();
        transactionId ??= Guid.NewGuid().ToString();
        return new JsonObject
        {
            ["verification_token"] = token,
            ["message_id"] = messageId,
            ["timestamp"] = "2022-08-21T13:04:30Z",
            ["type"] = type,
            ["is_public"] = isPublic,
            ["from_name"] = fromName,
            ["message"] = message,
            ["amount"] = amount,
            ["url"] = $"https://ko-fi.com/Home/CoffeeShop?txid={transactionId}",
            ["email"] = email,
            ["currency"] = currency,
            ["is_subscription_payment"] = false,
            ["is_first_subscription_payment"] = false,
            ["kofi_transaction_id"] = transactionId,
            ["shop_items"] = null,
            ["tier_name"] = null,
            ["shipping"] = null,
        };
    }

    public static JsonObject Subscription(string tier = "Gold", bool first = true)
    {
        var o = Donation(type: "Subscription", amount: "5.00");
        o["is_subscription_payment"] = true;
        o["is_first_subscription_payment"] = first;
        o["tier_name"] = tier;
        return o;
    }

    /// <summary>What Ko-fi's "Send test" button on the webhooks page emits.</summary>
    public static JsonObject KofiTestButton() =>
        Donation(
            transactionId: "00000000-1111-2222-3333-444444444444",
            email: "jo.example@example.com");

    public static string ToJson(JsonObject o) => o.ToJsonString(new JsonSerializerOptions { WriteIndented = false });

    /// <summary>The wire format Ko-fi actually uses: a form with one <c>data</c> field.</summary>
    public static FormUrlEncodedContent ToForm(JsonObject o) =>
        new(new[] { new KeyValuePair<string, string>("data", ToJson(o)) });
}
