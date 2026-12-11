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

/// <summary>Trailers and screenshot sizes, as the storefront gives them and as /api/query sends them on.</summary>
public class StorefrontMediaParsingTests
{
    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement;

    private const string Halo = "https://cdn.trailers.xboxservices.com/trailers/53D0C6AE/is/content/microsoftassets/";

    // Three trailers as the storefront lists them; the second has no picture, so the
    // desktop app (DanStore.Core StorefrontClient.ParseTrailers) skips it.
    internal static readonly string ThreeTrailers = $$$"""
    {"Payload":{"ProductId":"9PP5G1F0C2B6","Title":"Halo Infinite",
      "Trailers":[
        {"Title":"Halo Infinite - Campaign","Url":"{{{Halo}}}e6307196-AVS.mpd",
         "Image":{"Url":"https://store-images.s-microsoft.com/image/apps.campaign","Width":1920,"Height":1080}},
        {"Title":"No picture","Url":"{{{Halo}}}aaaaaaaa-AVS.mpd","Image":{"Width":1920,"Height":1080}},
        {"Title":"Operation Infinite","Url":"{{{Halo}}}d8418c63-AVS.mpd",
         "Image":{"Url":"//store-images.s-microsoft.com/image/apps.operation","Width":"1280","Height":"720"}}
      ]}}
    """;

    [Fact]
    public void Storefront_trailers_skip_one_without_a_picture_and_keep_the_order()
    {
        var product = StorefrontClient.ParseProduct(Parse(ThreeTrailers))!;

        Assert.Equal(2, product.Trailers.Count);
        var (first, second) = (product.Trailers[0], product.Trailers[1]);
        Assert.Equal("Halo Infinite - Campaign", first.Title);
        Assert.Equal("https://store-images.s-microsoft.com/image/apps.campaign", first.ImageUrl);
        Assert.Equal((1920, 1080), (first.Width, first.Height));
        Assert.Equal(Halo + "e6307196-AVS.m3u8", first.Hls);
        Assert.Equal("Operation Infinite", second.Title);
        // Scheme-relative pictures and sizes written as text, read as the app reads them.
        Assert.Equal("https://store-images.s-microsoft.com/image/apps.operation", second.ImageUrl);
        Assert.Equal((1280, 720), (second.Width, second.Height));
        Assert.EndsWith(".m3u8", second.Hls);
    }

    [Fact]
    public void Storefront_trailers_follow_the_apps_other_rules()
    {
        var product = StorefrontClient.ParseProduct(Parse($$$"""
        {"Payload":{"ProductId":"9N0DX20HK701","Title":"Windows Terminal",
          "Trailers":[
            {"Url":"{{{Halo}}}one-AVS.mpd","Image":{"Url":"https://img.test/one"}},
            {"Title":"Same video again","Url":"{{{Halo}}}one-AVS.mpd","Image":{"Url":"https://img.test/again"}},
            {"Title":"No video","Image":{"Url":"https://img.test/none"}},
            {"Title":"Not a link","Url":"trailer.mpd","Image":{"Url":"https://img.test/rel"}},
            {"Title":"Elsewhere","Url":"https://video.example.test/clip.mpd","Image":{"Url":"https://img.test/else"}},
            "not a trailer"
          ]}}
        """))!;

        Assert.Equal(new[] { "Windows Terminal trailer", "Elsewhere" }, product.Trailers.Select(t => t.Title));
        // Only the Xbox trailer servers keep an HLS copy beside the manifest; other links stay as they are.
        Assert.Equal(Halo + "one-AVS.m3u8", product.Trailers[0].Hls);
        Assert.Equal("https://video.example.test/clip.mpd", product.Trailers[1].Hls);
        Assert.Equal((0, 0), (product.Trailers[0].Width, product.Trailers[0].Height));
    }

    [Fact]
    public void A_product_without_trailers_has_an_empty_list()
    {
        var product = StorefrontClient.ParseProduct(Parse("""{"Payload":{"ProductId":"XPFNZKSKLBP7RJ","Title":"PuTTY"}}"""))!;
        Assert.NotNull(product.Trailers);
        Assert.Empty(product.Trailers);
    }

    [Fact]
    public void Storefront_images_keep_their_width_and_height()
    {
        var product = StorefrontClient.ParseProduct(Parse("""
        {"Payload":{"ProductId":"XPFNZKSKLBP7RJ","Title":"PuTTY",
          "Images":[
            {"ImageType":"screenshot","Url":"https://img.test/shot1","Width":677,"Height":676},
            {"ImageType":"screenshot","Url":"https://img.test/shot2","Width":"1280","Height":"745"},
            {"ImageType":"logo","Url":"https://img.test/logo"}
          ]}}
        """))!;

        Assert.Equal(new int?[] { 677, 1280, null }, product.Images.Select(i => i.Width));
        Assert.Equal(new int?[] { 676, 745, null }, product.Images.Select(i => i.Height));
    }
}

/// <summary>/api/query on the storefront path (Win32 apps), with the storefront faked.</summary>
[Collection("Api")]
public class ProductQueryMediaTests
{
    private readonly ApiFixture _fx;
    public ProductQueryMediaTests(ApiFixture fx) => _fx = fx;

    /// <summary>The storefront, answering every product request with <paramref name="json"/>.</summary>
    private sealed class FakeStorefront(string json) : MSHttpClient
    {
        public List<string> Asked { get; } = [];

        public override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (Asked) Asked.Add(request.RequestUri!.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
        }
    }

    private async Task<(JsonElement Body, FakeStorefront Storefront)> QueryAsync(string id, string storefrontJson)
    {
        var storefront = new FakeStorefront(storefrontJson);
        // Disposed straight after, so this host lets go of the donation ledger the shared one writes to.
        await using var factory = _fx.Factory.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddSingleton<MSHttpClient>(storefront)));
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-DanStore-Secret", "test-shared-secret");
        var res = await client.GetAsync($"/api/query?id={id}&type=ProductId");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return (JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement, storefront);
    }

    [Fact]
    public async Task A_win32_apps_details_list_its_trailers()
    {
        var json = StorefrontMediaParsingTests.ThreeTrailers.Replace("9PP5G1F0C2B6", "XP9KHM4BK9FZ7Q");
        var (body, storefront) = await QueryAsync("XP9KHM4BK9FZ7Q", json);

        var trailers = body.GetProperty("trailers").EnumerateArray().ToList();
        Assert.Equal(2, trailers.Count);
        Assert.Equal("Halo Infinite - Campaign", trailers[0].GetProperty("title").GetString());
        Assert.Equal("https://store-images.s-microsoft.com/image/apps.campaign", trailers[0].GetProperty("image").GetString());
        Assert.Equal(1920, trailers[0].GetProperty("width").GetInt32());
        Assert.Equal(1080, trailers[0].GetProperty("height").GetInt32());
        Assert.EndsWith("e6307196-AVS.m3u8", trailers[0].GetProperty("hls").GetString());
        Assert.Equal("Operation Infinite", trailers[1].GetProperty("title").GetString());
        // One storefront call gives both the details and the trailers.
        Assert.Single(storefront.Asked);
    }

    [Fact]
    public async Task A_product_with_no_trailers_answers_an_empty_list()
    {
        var (body, _) = await QueryAsync("XPFNZKSKLBP7RJ", """{"Payload":{"ProductId":"XPFNZKSKLBP7RJ","Title":"PuTTY"}}""");

        Assert.True(body.TryGetProperty("trailers", out var trailers));
        Assert.Equal(JsonValueKind.Array, trailers.ValueKind);
        Assert.Equal(0, trailers.GetArrayLength());
    }

    [Fact]
    public async Task A_win32_apps_screenshots_come_with_their_sizes()
    {
        var (body, _) = await QueryAsync("XP89DCGQ3K6VLD", """
        {"Payload":{"ProductId":"XP89DCGQ3K6VLD","Title":"Microsoft PowerToys",
          "Images":[{"ImageType":"screenshot","Url":"https://img.test/shot1","Width":1500,"Height":1000},
                    {"ImageType":"logo","Url":"https://img.test/logo"}]}}
        """);

        var images = body.GetProperty("images").EnumerateArray().ToList();
        Assert.Equal("Screenshot", images[0].GetProperty("purpose").GetString());
        Assert.Equal(1500, images[0].GetProperty("width").GetInt32());
        Assert.Equal(1000, images[0].GetProperty("height").GetInt32());
        Assert.Equal(JsonValueKind.Null, images[1].GetProperty("width").ValueKind);
    }
}

/// <summary>
/// /api/query on the DisplayCatalog path (every app that isn't Win32), with DisplayCatalog,
/// the storefront and the clock faked: the trailers come from the storefront, and a slow
/// storefront doesn't hold the answer (app pages wait on it before sending anything).
/// </summary>
[Collection("Api")]
public class CatalogQueryTrailerTests
{
    private readonly ApiFixture _fx;
    public CatalogQueryTrailerTests(ApiFixture fx) => _fx = fx;

    private const string HaloId = "9PP5G1F0C2B6";

    private static readonly string HaloListing = $$$"""
    {"Product":{"ProductId":"{{{HaloId}}}","ProductKind":"Game",
      "LocalizedProperties":[{"ProductTitle":"Halo Infinite","PublisherName":"Xbox Game Studios","Images":[]}]}}
    """;

    /// <summary>
    /// DisplayCatalog and the storefront, by host. The storefront waits for <see cref="Hold"/>
    /// when set, and notes when the backend stops waiting for it.
    /// </summary>
    private sealed class FakeStore : MSHttpClient
    {
        public HttpStatusCode CatalogStatus { get; set; } = HttpStatusCode.OK;
        public string Catalog { get; set; } = HaloListing;
        public string Storefront { get; set; } = StorefrontMediaParsingTests.ThreeTrailers;
        public Task? Hold { get; set; }

        private int _catalogAsked, _storefrontAsked, _storefrontCancelled;
        public int CatalogAsked => Volatile.Read(ref _catalogAsked);
        public int StorefrontAsked => Volatile.Read(ref _storefrontAsked);
        public bool StorefrontCancelled => Volatile.Read(ref _storefrontCancelled) > 0;

        public override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.Host.StartsWith("displaycatalog.", StringComparison.Ordinal))
            {
                Interlocked.Increment(ref _catalogAsked);
                return Json(CatalogStatus, CatalogStatus == HttpStatusCode.OK ? Catalog : "{}");
            }
            Interlocked.Increment(ref _storefrontAsked);
            try
            {
                if (Hold is { } hold) await hold.WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                Interlocked.Increment(ref _storefrontCancelled);
                throw;
            }
            return Json(HttpStatusCode.OK, Storefront);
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

        public Task<HttpResponseMessage> QueryAsync(string id, string type = "ProductId") =>
            Client.GetAsync($"/api/query?id={id}&type={type}");

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await factory.DisposeAsync();
        }
    }

    private Host Start(FakeStore store, TimeProvider? time = null) =>
        new(_fx.Factory.WithWebHostBuilder(b => b.ConfigureServices(s =>
        {
            s.AddSingleton<MSHttpClient>(store);
            if (time is not null) s.AddSingleton(time);
        })));

    private static async Task<JsonElement> BodyAsync(HttpResponseMessage res)
    {
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement;
    }

    private static List<string?> TrailerTitles(JsonElement body) =>
        body.GetProperty("trailers").EnumerateArray().Select(t => t.GetProperty("title").GetString()).ToList();

    private static async Task Until(Func<bool> condition, int seconds = 10)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("Condition not met in time.");
            await Task.Delay(10);
        }
    }

    [Fact]
    public async Task A_catalog_apps_details_list_its_storefront_trailers()
    {
        var store = new FakeStore();
        await using var host = Start(store);

        var res = await host.QueryAsync(HaloId);
        var body = await BodyAsync(res);

        Assert.Equal("Halo Infinite", body.GetProperty("title").GetString());
        Assert.Equal(new[] { "Halo Infinite - Campaign", "Operation Infinite" }, TrailerTitles(body));
        var first = body.GetProperty("trailers")[0];
        Assert.Equal("https://store-images.s-microsoft.com/image/apps.campaign", first.GetProperty("image").GetString());
        Assert.EndsWith("e6307196-AVS.m3u8", first.GetProperty("hls").GetString());
        // A whole answer: caches in between may keep it as they always have.
        Assert.False(res.Headers.CacheControl?.NoStore ?? false);
        Assert.Equal((1, 1), (store.CatalogAsked, store.StorefrontAsked));

        // Looked up by package family name: the trailers are asked for by the product ID the catalog gave.
        var byFamily = await BodyAsync(await host.QueryAsync("Microsoft.HaloInfinite_8wekyb3d8bbwe", "PackageFamilyName"));
        Assert.Equal(new[] { "Halo Infinite - Campaign", "Operation Infinite" }, TrailerTitles(byFamily));
        Assert.Equal((2, 2), (store.CatalogAsked, store.StorefrontAsked));
    }

    [Fact]
    public async Task A_slow_trailer_lookup_answers_without_them_and_a_later_query_has_them()
    {
        var release = new TaskCompletionSource();
        var store = new FakeStore { Hold = release.Task };
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 11, 9, 0, 0, TimeSpan.Zero));
        await using var host = Start(store, time);

        // The catalog answers at once; the storefront doesn't. The clock moves on in small steps until
        // the answer comes: well before the storefront's own 10 s limit.
        var asking = host.QueryAsync(HaloId);
        var waited = TimeSpan.Zero;
        while (!asking.IsCompleted && waited < TimeSpan.FromSeconds(30))
        {
            await Task.Delay(20);
            time.Advance(TimeSpan.FromMilliseconds(100));
            waited += TimeSpan.FromMilliseconds(100);
        }
        var res = await asking;
        var early = await BodyAsync(res);
        Assert.InRange(waited, TimeSpan.FromSeconds(1.5), TimeSpan.FromSeconds(5));
        Assert.Equal("Halo Infinite", early.GetProperty("title").GetString());
        Assert.Empty(TrailerTitles(early));
        // Not kept by caches in between, so a look a few seconds later can find the trailers.
        Assert.True(res.Headers.CacheControl?.NoStore);
        Assert.False(store.StorefrontCancelled);

        // Until they come, the backend's copy says the same.
        var meanwhile = await host.QueryAsync(HaloId);
        Assert.Empty(TrailerTitles(await BodyAsync(meanwhile)));
        Assert.True(meanwhile.Headers.CacheControl?.NoStore);

        // They come: the next query has them, from the backend's copy, without asking either again.
        release.SetResult();
        var deadline = DateTime.UtcNow.AddSeconds(10);
        HttpResponseMessage laterRes;
        JsonElement later;
        while (true)
        {
            laterRes = await host.QueryAsync(HaloId);
            later = await BodyAsync(laterRes);
            if (TrailerTitles(later).Count > 0 || DateTime.UtcNow > deadline) break;
            await Task.Delay(20);
        }
        Assert.Equal(new[] { "Halo Infinite - Campaign", "Operation Infinite" }, TrailerTitles(later));
        Assert.False(laterRes.Headers.CacheControl?.NoStore ?? false);
        Assert.Equal((1, 1), (store.CatalogAsked, store.StorefrontAsked));
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.InternalServerError, HttpStatusCode.BadGateway)]
    public async Task When_the_catalog_has_no_answer_the_trailer_lookup_is_stopped(HttpStatusCode catalog, HttpStatusCode expected)
    {
        var store = new FakeStore { CatalogStatus = catalog, Hold = new TaskCompletionSource().Task };
        await using var host = Start(store);

        var res = await host.QueryAsync(HaloId);

        Assert.Equal(expected, res.StatusCode);
        Assert.Equal(1, store.StorefrontAsked);
        // Stopped then and there (the storefront's own limit is 10 s).
        await Until(() => store.StorefrontCancelled, seconds: 3);
    }
}
