using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using StoreAPI.Catalog;
using StoreLib.Services;
using Xunit;

namespace StoreAPI.Tests;

/// <summary>How long answers are kept, and what caches in between are told about them.</summary>
public class SharedAnswersPolicyTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Kept_answers_last_their_whole_time_however_rarely_asked_for()
    {
        var options = SharedAnswers.For(TimeSpan.FromHours(6));

        Assert.Equal(TimeSpan.FromHours(6), options.AbsoluteExpirationRelativeToNow);
        // A chart kept for six hours used to be dropped after fifteen quiet minutes.
        Assert.Null(options.SlidingExpiration);
        Assert.Equal(1, options.Size);
    }

    [Theory]
    [InlineData(1800.0, "public, s-maxage=1800")]
    [InlineData(90.9, "public, s-maxage=90")]
    [InlineData(1.0, "public, s-maxage=1")]
    public void Caches_in_between_may_keep_an_answer_as_long_as_the_backend_still_would(double secondsLeft, string expected)
    {
        Assert.Equal(expected, SharedAnswers.CacheControl(Now.AddSeconds(secondsLeft), Now));
    }

    [Theory]
    [InlineData(0.5)]
    [InlineData(0.0)]
    [InlineData(-60.0)]
    public void An_answer_with_under_a_second_left_isnt_offered_to_caches_in_between(double secondsLeft)
    {
        Assert.Null(SharedAnswers.CacheControl(Now.AddSeconds(secondsLeft), Now));
    }
}

/// <summary>
/// App details, add-ons and ID conversions through the real endpoints, with DisplayCatalog,
/// the storefront and the clock faked: a whole answer tells Vercel's edge how much longer the
/// backend keeps it, and anything that isn't a whole answer tells it nothing.
/// </summary>
[Collection("Api")]
public class SharedAnswersEndpointTests
{
    private readonly ApiFixture _fx;
    public SharedAnswersEndpointTests(ApiFixture fx) => _fx = fx;

    private const string HaloId = "9PP5G1F0C2B6";

    private static readonly string HaloListing = $$$"""
    {"Product":{"ProductId":"{{{HaloId}}}","ProductKind":"Game",
      "LocalizedProperties":[{"ProductTitle":"Halo Infinite","PublisherName":"Xbox Game Studios","Images":[]}]}}
    """;

    /// <summary>DisplayCatalog and the storefront, by host, counting what each is asked.</summary>
    private sealed class FakeStore : MSHttpClient
    {
        public HttpStatusCode CatalogStatus { get; set; } = HttpStatusCode.OK;

        private int _catalogAsked;
        public int CatalogAsked => Volatile.Read(ref _catalogAsked);

        public override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.Host.StartsWith("displaycatalog.", StringComparison.Ordinal))
            {
                Interlocked.Increment(ref _catalogAsked);
                return Task.FromResult(Json(CatalogStatus, CatalogStatus == HttpStatusCode.OK ? HaloListing : "{}"));
            }
            return Task.FromResult(Json(HttpStatusCode.OK, StorefrontMediaParsingTests.ThreeTrailers));
        }

        private static HttpResponseMessage Json(HttpStatusCode status, string json) =>
            new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }

    private sealed class Host(WebApplicationFactory<Program> factory) : IAsyncDisposable
    {
        public HttpClient Client { get; } = Configure(factory.CreateClient());

        private static HttpClient Configure(HttpClient client)
        {
            client.DefaultRequestHeaders.Add("X-DanStore-Secret", "test-shared-secret");
            return client;
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await factory.DisposeAsync();
        }
    }

    private Host Start(FakeStore store, TimeProvider time) =>
        new(_fx.Factory.WithWebHostBuilder(b => b.ConfigureServices(s =>
        {
            s.AddSingleton<MSHttpClient>(store);
            s.AddSingleton(time);
        })));

    private static FakeTimeProvider Clock() => new(new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero));

    private static TimeSpan? SharedFor(HttpResponseMessage res) => res.Headers.CacheControl?.SharedMaxAge;

    private static async Task<JsonElement> BodyAsync(HttpResponseMessage res)
    {
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement;
    }

    [Fact]
    public async Task App_details_are_shared_only_for_as_long_as_the_backend_keeps_them()
    {
        var store = new FakeStore();
        var time = Clock();
        await using var host = Start(store, time);

        var first = await host.Client.GetAsync($"/api/query?id={HaloId}&type=ProductId");
        Assert.Equal("Halo Infinite", (await BodyAsync(first)).GetProperty("title").GetString());
        Assert.True(first.Headers.CacheControl?.Public);
        Assert.Equal(TimeSpan.FromMinutes(30), SharedFor(first));

        // Ten minutes on, the backend's copy has twenty minutes left, and so does the edge's.
        time.Advance(TimeSpan.FromMinutes(10));
        var later = await host.Client.GetAsync($"/api/query?id={HaloId}&type=ProductId");
        Assert.Equal("Halo Infinite", (await BodyAsync(later)).GetProperty("title").GetString());
        Assert.Equal(TimeSpan.FromMinutes(20), SharedFor(later));
        Assert.Equal(1, store.CatalogAsked);

        // With its time up, nothing in between is told to keep it.
        time.Advance(TimeSpan.FromMinutes(20));
        var expired = await host.Client.GetAsync($"/api/query?id={HaloId}&type=ProductId");
        await BodyAsync(expired);
        Assert.Null(SharedFor(expired));
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.InternalServerError, HttpStatusCode.BadGateway)]
    public async Task App_details_that_arent_found_or_fail_are_never_shared(HttpStatusCode catalog, HttpStatusCode expected)
    {
        var store = new FakeStore { CatalogStatus = catalog };
        await using var host = Start(store, Clock());

        var res = await host.Client.GetAsync($"/api/query?id={HaloId}&type=ProductId");

        Assert.Equal(expected, res.StatusCode);
        Assert.Null(SharedFor(res));
    }

    [Fact]
    public async Task An_add_on_list_is_kept_and_shared_for_two_hours()
    {
        var store = new FakeStore();
        var time = Clock();
        await using var host = Start(store, time);

        var first = await host.Client.GetAsync($"/api/addons?id={HaloId}&type=ProductId");
        Assert.Equal(0, (await BodyAsync(first)).GetProperty("totalAddons").GetInt32());
        Assert.Equal(TimeSpan.FromHours(2), SharedFor(first));

        time.Advance(TimeSpan.FromMinutes(90));
        var later = await host.Client.GetAsync($"/api/addons?id={HaloId}&type=ProductId");
        await BodyAsync(later);
        Assert.Equal(TimeSpan.FromMinutes(30), SharedFor(later));
        Assert.Equal(1, store.CatalogAsked);
    }

    [Fact]
    public async Task An_add_on_list_that_couldnt_be_fetched_is_neither_kept_nor_shared()
    {
        var store = new FakeStore { CatalogStatus = HttpStatusCode.InternalServerError };
        await using var host = Start(store, Clock());

        // The page still gets an empty list, as before, but nothing keeps it.
        var first = await host.Client.GetAsync($"/api/addons?id={HaloId}&type=ProductId");
        Assert.Equal(0, (await BodyAsync(first)).GetProperty("totalAddons").GetInt32());
        Assert.Null(SharedFor(first));

        var again = await host.Client.GetAsync($"/api/addons?id={HaloId}&type=ProductId");
        await BodyAsync(again);
        Assert.Null(SharedFor(again));
        Assert.Equal(2, store.CatalogAsked);
    }

    [Fact]
    public async Task An_id_conversion_is_kept_and_shared_for_two_hours()
    {
        var store = new FakeStore();
        var time = Clock();
        await using var host = Start(store, time);

        var first = await host.Client.GetAsync($"/api/convert?id={HaloId}&type=ProductId");
        var body = await BodyAsync(first);
        Assert.Equal(HaloId, body.GetProperty("productId").GetString());
        Assert.Equal("Halo Infinite", body.GetProperty("title").GetString());
        Assert.False(body.GetProperty("isWin32").GetBoolean());
        Assert.Equal(TimeSpan.FromHours(2), SharedFor(first));

        time.Advance(TimeSpan.FromHours(1));
        var later = await host.Client.GetAsync($"/api/convert?id={HaloId}&type=ProductId");
        Assert.Equal(body.GetRawText(), (await BodyAsync(later)).GetRawText());
        Assert.Equal(TimeSpan.FromHours(1), SharedFor(later));
        Assert.Equal(1, store.CatalogAsked);
    }

    [Fact]
    public async Task An_id_that_isnt_found_is_neither_kept_nor_shared()
    {
        var store = new FakeStore { CatalogStatus = HttpStatusCode.NotFound };
        await using var host = Start(store, Clock());

        var first = await host.Client.GetAsync($"/api/convert?id={HaloId}&type=ProductId");
        Assert.Equal(HttpStatusCode.NotFound, first.StatusCode);
        Assert.Null(SharedFor(first));

        await host.Client.GetAsync($"/api/convert?id={HaloId}&type=ProductId");
        Assert.Equal(2, store.CatalogAsked);
    }
}
