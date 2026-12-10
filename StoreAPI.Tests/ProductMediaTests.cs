using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using StoreAPI.Catalog;
using StoreLib.Services;
using Xunit;

namespace StoreAPI.Tests;

/// <summary>Screenshot sizes, as the storefront gives them and as /api/query sends them on.</summary>
public class StorefrontMediaParsingTests
{
    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement;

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
