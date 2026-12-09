using DanStore.Core.Store;

namespace DanStore.Tests;

/// <summary>
/// Against Microsoft's real services. They run when DANSTORE_LIVE_TESTS=1, so
/// a normal build stays offline and deterministic.
/// </summary>
public class LiveStoreTests
{
    private static bool Enabled => Environment.GetEnvironmentVariable("DANSTORE_LIVE_TESTS") == "1";

    private static readonly StoreMarket Market = StoreMarket.UnitedStates;

    [Fact]
    public async Task Search_finds_windows_terminal()
    {
        if (!Enabled) return;
        using var http = new StoreHttp();
        var page = await new StorefrontClient(http).SearchAsync("windows terminal", Market, null, CancellationToken.None);
        Assert.Contains(page.Results, r => r.ProductId == "9N0DX20HK701");
    }

    [Fact]
    public async Task Top_free_chart_loads()
    {
        if (!Enabled) return;
        using var http = new StoreHttp();
        var chart = await new StorefrontClient(http).GetCollectionAsync("TopFree", ProductKind.App, Market, 24, CancellationToken.None);
        Assert.True(chart.Apps.Count >= 10, $"only {chart.Apps.Count} apps");
    }

    [Fact]
    public async Task Win32_manifest_loads_for_vscode()
    {
        if (!Enabled) return;
        using var http = new StoreHttp();
        var manifest = await new StorefrontClient(http).GetManifestAsync("XP9KHM4BK9FZ7Q", Market, CancellationToken.None);
        Assert.NotNull(manifest);
        var choice = Win32InstallerPicker.Pick(manifest, "x64", "en-US", preferUserScope: true);
        Assert.NotNull(choice);
        Assert.StartsWith("https://", choice.Installer.Url);
        Assert.Equal("x64", choice.Installer.Architecture);
    }

    [Fact]
    public async Task The_update_service_answers_the_copy_sent_over_a_new_http_1_1_connection()
    {
        if (!Enabled) return;
        // Every HTTP/2 request to Windows Update is held back, so each answer has to come from the HTTP/1.1 copy.
        var holdBack = new HoldBackHttp2ToWindowsUpdate(StoreHttp.CreateHandler());
        using var http = new StoreHttp(holdBack);
        var product = await new CatalogClient(http).GetProductAsync("9N0DX20HK701", Market, CancellationToken.None);
        Assert.NotNull(product?.WuCategoryId);

        var fe3 = new Fe3Client(http) { HedgeAfter = TimeSpan.FromMilliseconds(200) };
        var files = await fe3.GetFilesAsync(product.WuCategoryId, CancellationToken.None);

        Assert.Contains(files, f => f.PackageFullName.StartsWith("Microsoft.WindowsTerminal_", StringComparison.Ordinal));
        // GetCookie and SyncUpdates both came back over HTTP/1.1.
        Assert.True(holdBack.Http11Answers >= 2, $"{holdBack.Http11Answers} HTTP/1.1 answers");
    }

    private sealed class HoldBackHttp2ToWindowsUpdate(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        public int Http11Answers;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.Version == System.Net.HttpVersion.Version20 && request.RequestUri!.Host.StartsWith("fe3", StringComparison.OrdinalIgnoreCase))
                await Task.Delay(Timeout.Infinite, ct);
            var response = await base.SendAsync(request, ct);
            if (response.Version == System.Net.HttpVersion.Version11) Interlocked.Increment(ref Http11Answers);
            return response;
        }
    }

    [Fact]
    public async Task Terminal_resolves_to_signed_download_links()
    {
        if (!Enabled) return;
        using var http = new StoreHttp();
        var product = await new CatalogClient(http).GetProductAsync("9N0DX20HK701", Market, CancellationToken.None);
        Assert.NotNull(product?.WuCategoryId);

        var fe3 = new Fe3Client(http);
        var files = await fe3.GetFilesAsync(product.WuCategoryId, CancellationToken.None);
        Assert.NotEmpty(files);

        var plan = PackagePlanner.Plan(files, product, "x64", new Version(10, 0, 22631, 0), (_, _) => null);
        Assert.Equal("Microsoft.WindowsTerminal", plan.Main.IdentityName);
        Assert.NotEmpty(plan.Dependencies);

        var url = await fe3.GetDownloadUrlAsync(plan.Main, CancellationToken.None);
        Assert.Contains("microsoft.com", url.Host);
        Assert.NotEqual(99, url.OriginalString.Length);
    }

    [Fact]
    public async Task Installed_family_name_maps_back_to_listing()
    {
        if (!Enabled) return;
        using var http = new StoreHttp();
        var product = await new CatalogClient(http).LookupByFamilyNameAsync("Microsoft.WindowsTerminal_8wekyb3d8bbwe", Market, CancellationToken.None);
        Assert.Equal("9N0DX20HK701", product?.ProductId);
    }
}
