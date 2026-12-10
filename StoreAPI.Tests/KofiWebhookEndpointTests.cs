using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using StoreAPI.Donations;
using Xunit;

namespace StoreAPI.Tests;

/// <summary>
/// Hosts the real API in-process and drives the Ko-fi webhook end to end:
/// form-encoded delivery → ledger → public supporters feed.
/// </summary>
public sealed class ApiFixture : IDisposable
{
    public const string AdminToken = "test-admin-token-9876543210";
    public WebApplicationFactory<Program> Factory { get; }
    public string DataDir { get; } = Path.Combine(Path.GetTempPath(), "danstore-tests", "api-" + Guid.NewGuid().ToString("N"));

    public ApiFixture()
    {
        // Program.cs reads configuration from the environment at startup, so
        // it must be in place before the factory builds the host.
        Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", "Testing");
        Environment.SetEnvironmentVariable("DANSTORE_API_SECRET", "test-shared-secret");
        Environment.SetEnvironmentVariable("DANSTORE_KOFI_USERNAME", "danstore");
        Environment.SetEnvironmentVariable("DANSTORE_KOFI_VERIFICATION_TOKEN", KofiSamples.Token);
        Environment.SetEnvironmentVariable("DANSTORE_KOFI_CURRENCY", "USD");
        Environment.SetEnvironmentVariable("DANSTORE_ADMIN_TOKEN", AdminToken);
        Environment.SetEnvironmentVariable("DANSTORE_DONATION_GOAL_AMOUNT", "100");
        Environment.SetEnvironmentVariable("DANSTORE_DONATION_GOAL_TITLE", "One year of hosting");
        Environment.SetEnvironmentVariable("DANSTORE_MILESTONE_1_AMOUNT", "25");
        Environment.SetEnvironmentVariable("DANSTORE_MILESTONE_1_TITLE", "Coffee");
        Environment.SetEnvironmentVariable("DANSTORE_DATA_DIR", DataDir);
        // Keep the rate limiter out of the way for a burst of test requests.
        Environment.SetEnvironmentVariable("DANSTORE_RATE_LIMIT_PER_MIN", "10000");

        Factory = new WebApplicationFactory<Program>();
    }

    public HttpClient Client() => Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    public DonationStore Store => Factory.Services.GetRequiredService<DonationStore>();

    public void Dispose()
    {
        Factory.Dispose();
        try { Directory.Delete(DataDir, recursive: true); } catch { /* best effort */ }
    }
}

/// <summary>
/// ApiFixture sets process-wide environment variables (including the donation
/// data directory) before building a host, so every class that hosts the API
/// shares one fixture and runs one after another.
/// </summary>
[CollectionDefinition("Api")]
public sealed class ApiCollection : ICollectionFixture<ApiFixture>;

[Collection("Api")]
public class KofiWebhookEndpointTests
{
    private const string WebhookPath = "/api/donate/kofi/webhook";
    private readonly ApiFixture _fx;

    public KofiWebhookEndpointTests(ApiFixture fx) => _fx = fx;

    private static async Task<JsonElement> Json(HttpResponseMessage res)
    {
        var text = await res.Content.ReadAsStringAsync();
        return JsonDocument.Parse(text).RootElement;
    }

    [Fact]
    public async Task Accepts_form_encoded_delivery_and_exposes_it_publicly()
    {
        var client = _fx.Client();
        var before = _fx.Store.Totals().Count;
        var payload = KofiSamples.Donation(fromName: "Form Supporter", amount: "7.50", message: "Great tool!");

        var res = await client.PostAsync(WebhookPath, KofiSamples.ToForm(payload));

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var body = await Json(res);
        Assert.True(body.GetProperty("ok").GetBoolean());
        Assert.False(body.GetProperty("duplicate").GetBoolean());
        Assert.False(body.GetProperty("test").GetBoolean());
        Assert.Equal(before + 1, _fx.Store.Totals().Count);

        var feed = await Json(await client.GetAsync("/api/donate/supporters?limit=50"));
        var recent = feed.GetProperty("recent").EnumerateArray().ToList();
        var mine = Assert.Single(recent, e => e.GetProperty("name").GetString() == "Form Supporter");
        Assert.Equal(7.50m, mine.GetProperty("amount").GetDecimal());
        Assert.Equal("USD", mine.GetProperty("currency").GetString());
        Assert.Equal("Great tool!", mine.GetProperty("message").GetString());
        Assert.Equal("Donation", mine.GetProperty("type").GetString());
        // The supporter's email must never appear anywhere in a public response.
        Assert.DoesNotContain("supporter.test", feed.GetRawText());
        Assert.DoesNotContain("txid", feed.GetRawText());
    }

    [Fact]
    public async Task Accepts_raw_json_delivery_too()
    {
        var client = _fx.Client();
        var payload = KofiSamples.Donation(fromName: "JSON Supporter");

        var res = await client.PostAsync(WebhookPath,
            new StringContent(KofiSamples.ToJson(payload), Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var feed = await Json(await client.GetAsync("/api/donate/supporters?limit=50"));
        Assert.Contains(feed.GetProperty("recent").EnumerateArray(), e => e.GetProperty("name").GetString() == "JSON Supporter");
    }

    [Fact]
    public async Task Duplicate_deliveries_are_acknowledged_but_counted_once()
    {
        var client = _fx.Client();
        var payload = KofiSamples.Donation(messageId: "dup-" + Guid.NewGuid());
        var before = _fx.Store.Totals().Count;

        var first = await client.PostAsync(WebhookPath, KofiSamples.ToForm(payload));
        var second = await client.PostAsync(WebhookPath, KofiSamples.ToForm(payload));

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.False((await Json(first)).GetProperty("duplicate").GetBoolean());
        Assert.True((await Json(second)).GetProperty("duplicate").GetBoolean());
        Assert.Equal(before + 1, _fx.Store.Totals().Count);
    }

    [Fact]
    public async Task Wrong_token_is_rejected_and_not_stored()
    {
        var client = _fx.Client();
        var before = _fx.Store.Totals().Count;
        var payload = KofiSamples.Donation(token: "definitely-not-the-token", fromName: "Impostor");

        var res = await client.PostAsync(WebhookPath, KofiSamples.ToForm(payload));

        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        Assert.Equal(before, _fx.Store.Totals().Count);
        var feed = await Json(await client.GetAsync("/api/donate/supporters?limit=50"));
        Assert.DoesNotContain(feed.GetProperty("recent").EnumerateArray(), e => e.GetProperty("name").GetString() == "Impostor");
    }

    [Theory]
    [InlineData("")]
    [InlineData("data=")]
    [InlineData("data=not-json")]
    [InlineData("data=%7B%7D")]
    [InlineData("other=field")]
    public async Task Malformed_bodies_are_bad_requests(string form)
    {
        var client = _fx.Client();
        var res = await client.PostAsync(WebhookPath,
            new StringContent(form, Encoding.UTF8, "application/x-www-form-urlencoded"));

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task Kofi_test_button_is_acknowledged_but_not_counted()
    {
        var client = _fx.Client();
        var before = _fx.Store.Totals().Count;

        var res = await client.PostAsync(WebhookPath, KofiSamples.ToForm(KofiSamples.KofiTestButton()));

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.True((await Json(res)).GetProperty("test").GetBoolean());
        Assert.Equal(before, _fx.Store.Totals().Count);

        var statusReq = new HttpRequestMessage(HttpMethod.Get, "/api/donate/webhook/status");
        statusReq.Headers.Add("X-DanStore-Admin-Token", ApiFixture.AdminToken);
        var status = await Json(await client.SendAsync(statusReq));
        Assert.True(status.GetProperty("configured").GetBoolean());
        Assert.True(status.GetProperty("kofiConfigured").GetBoolean());
        Assert.True(status.GetProperty("persistent").GetBoolean());
        Assert.True(status.GetProperty("testDeliveries").GetInt64() >= 1);
        Assert.NotEqual(JsonValueKind.Null, status.GetProperty("lastTestAtUtc").ValueKind);
    }

    [Fact]
    public async Task Since_reports_new_payments_and_hides_private_names()
    {
        var client = _fx.Client();
        var since = DateTime.UtcNow.AddSeconds(-1).ToString("o");

        await client.PostAsync(WebhookPath, KofiSamples.ToForm(KofiSamples.Donation(fromName: "Shy Person", isPublic: false, amount: "2.00")));

        var feed = await Json(await client.GetAsync($"/api/donate/supporters?since={Uri.EscapeDataString(since)}"));
        var newSince = feed.GetProperty("newSince");
        Assert.True(newSince.GetProperty("count").GetInt32() >= 1);
        var entry = Assert.Single(newSince.GetProperty("entries").EnumerateArray(), e => e.GetProperty("amount").GetDecimal() == 2.00m && e.GetProperty("name").GetString() == "A supporter");
        Assert.Equal(JsonValueKind.Null, entry.GetProperty("message").ValueKind);
        Assert.DoesNotContain("Shy Person", feed.GetRawText());
    }

    [Fact]
    public async Task Since_must_be_a_timestamp()
    {
        var client = _fx.Client();
        var res = await client.GetAsync("/api/donate/supporters?since=yesterday");
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task Config_describes_kofi_and_live_confirmation()
    {
        var client = _fx.Client();
        var cfg = await Json(await client.GetAsync("/api/donate"));

        Assert.True(cfg.GetProperty("enabled").GetBoolean());
        Assert.Equal("kofi", cfg.GetProperty("provider").GetString());
        Assert.Equal("danstore", cfg.GetProperty("kofi").GetProperty("username").GetString());
        Assert.Equal("https://ko-fi.com/danstore", cfg.GetProperty("kofi").GetProperty("url").GetString());
        Assert.StartsWith("https://ko-fi.com/danstore/?", cfg.GetProperty("kofi").GetProperty("embedUrl").GetString());
        Assert.True(cfg.GetProperty("liveConfirmation").GetBoolean());
        Assert.Equal("USD", cfg.GetProperty("currency").GetString());
        Assert.Equal(100m, cfg.GetProperty("goal").GetProperty("amount").GetDecimal());
        Assert.Equal("Coffee", cfg.GetProperty("milestones")[0].GetProperty("title").GetString());
        // Nothing crypto-shaped survives.
        Assert.DoesNotContain("wallet", cfg.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("binance", cfg.GetRawText(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Goal_progress_tracks_verified_total()
    {
        var client = _fx.Client();
        await client.PostAsync(WebhookPath, KofiSamples.ToForm(KofiSamples.Donation(amount: "10.00")));

        var feed = await Json(await client.GetAsync("/api/donate/supporters"));
        var goal = feed.GetProperty("goal");
        var raised = feed.GetProperty("totals").GetProperty("raised").GetDecimal();

        Assert.True(raised >= 10m);
        Assert.Equal(raised, goal.GetProperty("raised").GetDecimal());
        Assert.Equal(Math.Clamp(Math.Round(raised / 100m * 100m, 1), 0m, 100m), goal.GetProperty("percent").GetDecimal());
    }

    [Fact]
    public async Task Webhook_and_public_endpoints_need_no_shared_secret_but_catalog_does()
    {
        var client = _fx.Client();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/donate")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/donate/supporters")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/convert?id=9WZDNCRFJ3TJ")).StatusCode);
    }

    [Fact]
    public async Task Webhook_status_is_invisible_without_the_admin_token()
    {
        var client = _fx.Client();

        var anonymous = await client.GetAsync("/api/donate/webhook/status");
        Assert.Equal(HttpStatusCode.NotFound, anonymous.StatusCode);

        var wrong = new HttpRequestMessage(HttpMethod.Get, "/api/donate/webhook/status");
        wrong.Headers.Add("X-DanStore-Admin-Token", "not-the-token");
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(wrong)).StatusCode);

        // The shared API secret is not enough either: it is embedded in the
        // public proxy, so it must never unlock owner-only views.
        var apiSecret = new HttpRequestMessage(HttpMethod.Get, "/api/donate/webhook/status");
        apiSecret.Headers.Add("X-DanStore-Secret", "test-shared-secret");
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(apiSecret)).StatusCode);

        var right = new HttpRequestMessage(HttpMethod.Get, "/api/donate/webhook/status");
        right.Headers.Add("X-DanStore-Admin-Token", ApiFixture.AdminToken);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(right)).StatusCode);
    }

    [Fact]
    public async Task Oversized_bodies_are_refused()
    {
        var client = _fx.Client();
        var huge = "data=" + new string('a', 70 * 1024);
        var res = await client.PostAsync(WebhookPath, new StringContent(huge, Encoding.UTF8, "application/x-www-form-urlencoded"));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, res.StatusCode);
    }
}
