using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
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
