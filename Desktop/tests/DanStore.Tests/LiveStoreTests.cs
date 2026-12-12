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
    public async Task Microsoft_365_personal_is_a_membership_only_the_store_can_sign_you_up_for()
    {
        if (!Enabled) return;
        using var http = new StoreHttp();
        var details = await new StorefrontClient(http).GetProductAsync("CFQ7TTC0K5BF", Market, CancellationToken.None);
        Assert.NotNull(details);
        Assert.Contains("Microsoft 365", details.Title);
        Assert.True(details.IsSubscription);
        Assert.Equal("This is a membership, so only the Microsoft Store can sign you up for it.", StoreOnly.Reason(details));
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
    public async Task To_do_bundle_is_listed_checked_and_sliced_without_installing()
    {
        if (!Enabled) return;
        using var http = new StoreHttp();
        var product = await new CatalogClient(http).GetProductAsync("9NBLGGH5R558", Market, CancellationToken.None);
        Assert.NotNull(product?.WuCategoryId);
        var fe3 = new Fe3Client(http);
        var plan = PackagePlanner.Plan(await fe3.GetFilesAsync(product.WuCategoryId, CancellationToken.None), product, "x64", new Version(10, 0, 22631, 0), (_, _) => null);
        Assert.True(plan.Main.IsBundle);
        var url = await fe3.GetDownloadUrlAsync(plan.Main, CancellationToken.None);

        // Microsoft's real signature, checked against the pinned roots; one or two range requests.
        using var slicer = new Core.Packages.BundleSlicer();
        var bundle = await slicer.ReadAsync(url, plan.Main.Size, null, null, CancellationToken.None);
        Assert.Equal("Microsoft.Todos", bundle.Manifest.Identity.Name);
        Assert.True(bundle.Requests <= 2, $"{bundle.Requests} requests");

        var slice = Core.Packages.BundleSlicer.Plan(bundle, new Core.Packages.DeviceProfile("x64", [125], ["en-US"], new Version(10, 0, 22631, 0)));
        Assert.NotNull(slice);
        Assert.Equal("x64", slice.Application.Package.Architecture);
        Assert.Equal(["split.scale-125", "split.scale-150"], slice.Resources.Select(r => r.Package.ResourceId));
        Assert.True(slice.Size < plan.Main.Size / 2, $"{slice.Size:N0} of {plan.Main.Size:N0}");

        // Each part downloads by range and passes the complete check.
        var dir = Path.Combine(Path.GetTempPath(), "danstore-live", Guid.NewGuid().ToString("N"));
        try
        {
            using var downloader = new Core.Downloads.Downloader();
            foreach (var part in slice.Parts)
            {
                var path = Path.Combine(dir, part.FileName);
                await downloader.DownloadAsync(new Core.Downloads.DownloadRequest(url, path) { Offset = part.Package.Offset, ExpectedSize = part.Package.Size }, null, CancellationToken.None);
                slicer.VerifyPackage(path, part.Package, bundle.Manifest.Identity);
            }
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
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
