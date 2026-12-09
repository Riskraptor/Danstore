using DanStore.Core.Store;

namespace DanStore.Tests;

public class StoreParsingTests
{
    private static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    [Fact]
    public void Collection_reads_cards()
    {
        var collection = StorefrontClient.ParseCollection("TopFree", Fixture("sf-topfree.json"));
        Assert.NotEmpty(collection.Apps);
        Assert.All(collection.Apps, a =>
        {
            Assert.False(string.IsNullOrWhiteSpace(a.ProductId));
            Assert.False(string.IsNullOrWhiteSpace(a.Title));
        });
        Assert.Contains(collection.Apps, a => a.IconUrl?.StartsWith("https://", StringComparison.Ordinal) == true);
        Assert.Equal(collection.Apps.Count, collection.Apps.Select(a => a.ProductId).Distinct().Count());
    }

    [Fact]
    public void Product_page_reads_details()
    {
        var details = StorefrontClient.ParseProduct(Fixture("sf-product.json"));
        Assert.NotNull(details);
        Assert.False(string.IsNullOrWhiteSpace(details.Title));
        Assert.NotNull(details.IconUrl);
        Assert.All(details.Screenshots, s => Assert.StartsWith("https://", s));
    }

    [Fact]
    public void Catalog_reads_terminal_packages_and_dependencies()
    {
        var product = CatalogClient.ParseProductJson(Fixture("dcat-terminal.json"));
        Assert.NotNull(product);
        Assert.Equal("9N0DX20HK701", product.ProductId);
        Assert.Equal("Microsoft.WindowsTerminal_8wekyb3d8bbwe", product.PackageFamilyName);
        Assert.Equal("Microsoft.WindowsTerminal", product.PackageIdentityName);
        Assert.False(string.IsNullOrEmpty(product.WuCategoryId));
        Assert.False(product.IsPaid);
        Assert.NotNull(product.HeroUrl);

        var latest = product.LatestFor(PackageNames.RunnableArchitectures("x64"));
        Assert.NotNull(latest);
        Assert.True(latest.IsBundle);
        Assert.Contains(latest.Dependencies, d => d.Name.StartsWith("Microsoft.UI.Xaml", StringComparison.Ordinal) || d.Name.StartsWith("Microsoft.VCLibs", StringComparison.Ordinal));
        var version = latest.VersionFor(["x64", "x86"]);
        Assert.NotNull(version);
        Assert.Equal(1, version.Major);
        Assert.Equal(64, PackageNames.DigestToHex(latest.Hash)!.Length);
    }

    [Fact]
    public void Catalog_lookup_by_family_name_reads_product()
    {
        var products = CatalogClient.ParseProducts(Fixture("dcat-pfn.json"));
        Assert.Single(products);
        Assert.Equal("9N0DX20HK701", products[0].ProductId);
    }

    [Theory]
    [InlineData(3940651686166528UL, "14.0.30704.0")]
    [InlineData(2814751014977536UL, "10.0.19041.0")]
    public void Packed_versions_decode(ulong packed, string expected) =>
        Assert.Equal(Version.Parse(expected), PackageNames.DecodeVersion(packed));

    [Fact]
    public void Full_names_parse()
    {
        Assert.True(PackageNames.TryParseFullName("Microsoft.VCLibs.140.00_14.0.33519.0_x64__8wekyb3d8bbwe", out var name, out var version, out var arch, out var publisher));
        Assert.Equal("Microsoft.VCLibs.140.00", name);
        Assert.Equal(new Version(14, 0, 33519, 0), version);
        Assert.Equal("x64", arch);
        Assert.Equal("8wekyb3d8bbwe", publisher);
        Assert.Equal("Microsoft.VCLibs.140.00_8wekyb3d8bbwe", PackageNames.FamilyNameOf("Microsoft.VCLibs.140.00_14.0.33519.0_x64__8wekyb3d8bbwe"));
        Assert.False(PackageNames.TryParseFullName("not_a_package", out _, out _, out _, out _));
    }

    [Fact]
    public void Search_cursor_is_read_from_next_uri()
    {
        const string json = """
            {"Payload":{"SearchResults":[{"ProductId":"9n0dx20hk701","Title":"Windows Terminal","Images":[{"ImageType":"logo","Url":"//store-images.s-microsoft.com/x","Width":100}]}],
            "NextUri":"/v9.0/search?market=US&query=term&cursor=abc%3D%3D&locale=en-US"}}
            """;
        var page = StorefrontClient.ParseSearch(json);
        Assert.Single(page.Results);
        Assert.Equal("9N0DX20HK701", page.Results[0].ProductId);
        Assert.Equal("https://store-images.s-microsoft.com/x", page.Results[0].IconUrl);
        Assert.Equal("abc==", page.NextCursor);
    }

    [Fact]
    public void Win32_manifest_skips_prohibited_and_storeless_installers()
    {
        const string json = """
            {"Data":{"PackageIdentifier":"XP9KHM4BK9FZ7Q","Versions":[{"PackageVersion":"1.2.3",
              "DefaultLocale":{"PackageName":"Code","Publisher":"Microsoft"},
              "Installers":[
                {"InstallerUrl":"https://example.com/a.exe","Architecture":"x64","InstallerType":"inno","Scope":"user","InstallerLocale":"en-US"},
                {"InstallerUrl":"https://example.com/b.exe","Architecture":"x64","InstallerType":"inno","Scope":"machine","DownloadCommandProhibited":true},
                {"MSStoreProductIdentifier":"9XYZ","InstallerType":"msstore"},
                {"InstallerUrl":"https://example.com/c.msi","Architecture":"arm64","InstallerType":"wix","Scope":"machine","InstallerSwitches":{"Custom":"ALLUSERS=1"}}
              ]}]}}
            """;
        var manifest = StorefrontClient.ParseManifest(json);
        Assert.NotNull(manifest);
        Assert.Equal(2, manifest.Installers.Count);
        Assert.Equal(1, manifest.ProhibitedCount);

        var x64 = Win32InstallerPicker.Pick(manifest, "x64", "en-US", preferUserScope: true);
        Assert.NotNull(x64);
        Assert.Equal("https://example.com/a.exe", x64.Installer.Url);
        Assert.Equal("/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-", x64.SilentArguments);
        Assert.False(x64.NeedsElevation);
        Assert.Equal("a.exe", x64.FileName);

        var arm = Win32InstallerPicker.Pick(manifest, "arm64", "en-US", preferUserScope: true);
        Assert.NotNull(arm);
        Assert.Equal("https://example.com/c.msi", arm.Installer.Url);
        Assert.True(arm.IsMsi);
        Assert.True(arm.NeedsElevation);
        Assert.Equal("/qn /norestart ALLUSERS=1", arm.SilentArguments);

        Assert.Null(Win32InstallerPicker.Pick(manifest, "x86", "en-US", true));
    }
}
