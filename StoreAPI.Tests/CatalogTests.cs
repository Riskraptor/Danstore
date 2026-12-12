using System.Text.Json;
using StoreAPI.Catalog;
using StoreLib.Models;
using StoreLib.Utilities;
using Xunit;

namespace StoreAPI.Tests;

public class StoreIdsTests
{
    [Theory]
    [InlineData("9WZDNCRFJ3TJ", "9WZDNCRFJ3TJ")]
    [InlineData("  9wzdncrfj3tj ", "9WZDNCRFJ3TJ")]
    [InlineData("https://apps.microsoft.com/detail/9NKSQGP7F2NH?hl=en-US&gl=US", "9NKSQGP7F2NH")]
    [InlineData("https://apps.microsoft.com/store/detail/whatsapp/9NKSQGP7F2NH", "9NKSQGP7F2NH")]
    [InlineData("https://www.microsoft.com/store/productId/9WZDNCRFJ3TJ", "9WZDNCRFJ3TJ")]
    [InlineData("ms-windows-store://pdp/?productid=9NBLGGH4NNS1", "9NBLGGH4NNS1")]
    // Win32 apps: the old pattern returned "9KHM4BK9FZ7Q" for this one.
    [InlineData("XP9KHM4BK9FZ7Q", "XP9KHM4BK9FZ7Q")]
    [InlineData("https://apps.microsoft.com/detail/xp9khm4bk9fz7q?hl=en-us", "XP9KHM4BK9FZ7Q")]
    // Memberships (Microsoft 365, Game Pass): CFQ7TTC0 and four more.
    [InlineData("CFQ7TTC0K5BF", "CFQ7TTC0K5BF")]
    [InlineData("https://apps.microsoft.com/detail/cfq7ttc0k5bf?hl=en-US&gl=KE", "CFQ7TTC0K5BF")]
    public void Extracts_product_ids_from_ids_and_links(string input, string expected)
    {
        Assert.True(StoreIds.TryNormalize(input, IdentiferType.ProductID, out var clean));
        Assert.Equal(expected, clean);
    }

    [Fact]
    public void Leaves_other_identifier_types_untouched()
    {
        // A GUID whose last group starts with 9 used to be cut down to a fake product ID.
        const string contentId = "d9bdb5d4-1234-4c5d-8e9f-9abcdef01234";
        Assert.True(StoreIds.TryNormalize(contentId, IdentiferType.ContentID, out var clean));
        Assert.Equal(contentId, clean);

        Assert.True(StoreIds.TryNormalize(" Microsoft.WindowsTerminal_8wekyb3d8bbwe ", IdentiferType.PackageFamilyName, out var pfn));
        Assert.Equal("Microsoft.WindowsTerminal_8wekyb3d8bbwe", pfn);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("9WZ?x=1")]
    [InlineData("../../etc/passwd")]
    [InlineData("a b")]
    [InlineData("name/with/slashes")]
    public void Rejects_values_that_could_reshape_the_upstream_url(string input)
    {
        Assert.False(StoreIds.TryNormalize(input, IdentiferType.PackageFamilyName, out _));
    }

    [Fact]
    public void Rejects_overlong_values()
    {
        Assert.False(StoreIds.TryNormalize(new string('a', StoreIds.MaxLength + 1), IdentiferType.PackageFamilyName, out _));
        Assert.True(StoreIds.TryNormalize(new string('a', StoreIds.MaxLength), IdentiferType.PackageFamilyName, out _));
    }

    [Theory]
    [InlineData("ProductId", IdentiferType.ProductID)]
    [InlineData("url", IdentiferType.ProductID)]
    [InlineData(null, IdentiferType.ProductID)]
    [InlineData("packagefamilyname", IdentiferType.PackageFamilyName)]
    [InlineData("ContentId", IdentiferType.ContentID)]
    [InlineData("LegacyWindowsPhoneProductId", IdentiferType.LegacyWindowsPhoneProductID)]
    public void Parses_identifier_types_case_insensitively(string? type, IdentiferType expected)
    {
        Assert.Equal(expected, StoreIds.ParseType(type));
    }

    [Theory]
    [InlineData("XP9KHM4BK9FZ7Q", true)]
    [InlineData("xp9khm4bk9fz7q", true)]
    [InlineData("9WZDNCRFJ3TJ", false)]
    [InlineData(null, false)]
    public void Recognises_win32_product_ids(string? id, bool expected)
    {
        Assert.Equal(expected, StoreIds.IsWin32ProductId(id));
    }
}

public class PackageHelpersTests
{
    [Theory]
    [InlineData("Microsoft.VCLibs.140.00_14.0.33519.0_x64__8wekyb3d8bbwe", "x64")]
    [InlineData("Microsoft.WindowsTerminal_3001.24.12741.0_neutral_~_8wekyb3d8bbwe", "neutral")]
    [InlineData("Microsoft.UI.Xaml.2.8_8.2501.31001.0_arm64__8wekyb3d8bbwe", "arm64")]
    // Names containing an architecture-like substring used to be misread.
    [InlineData("Box64Tools_1.0.0.0_x86__abcdefghijklm", "x86")]
    [InlineData("Armory_1.0.0.0_neutral__abcdefghijklm", "neutral")]
    [InlineData(null, "neutral")]
    public void Reads_the_architecture_segment(string? moniker, string expected)
    {
        Assert.Equal(expected, PackageHelpers.ArchitectureFromMoniker(moniker!));
    }

    [Fact]
    public void Parses_moniker_parts()
    {
        Assert.True(PackageHelpers.TryParseMoniker("Microsoft.UI.Xaml.2.8_8.2501.31001.0_x86__8wekyb3d8bbwe", out var name, out var version, out var arch));
        Assert.Equal("Microsoft.UI.Xaml.2.8", name);
        Assert.Equal("8.2501.31001.0", version);
        Assert.Equal("x86", arch);
        Assert.False(PackageHelpers.TryParseMoniker("not-a-moniker", out _, out _, out _));
    }

    [Fact]
    public void Reads_link_expiry_from_the_p1_parameter()
    {
        var url = new Uri("http://tlu.dl.delivery.mp.microsoft.com/filestreamingservice/files/x?P1=1791931791&P2=sig&P3=2&P4=sig");
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1791931791).UtcDateTime, PackageHelpers.LinkExpiryUtc(url));
        Assert.Null(PackageHelpers.LinkExpiryUtc(new Uri("http://dl.delivery.mp.microsoft.com/filestreamingservice/files/x")));
        Assert.Null(PackageHelpers.LinkExpiryUtc(new Uri("http://example.test/x?P1=abc")));
        Assert.Null(PackageHelpers.LinkExpiryUtc(null!));
    }

    [Theory]
    [InlineData(2814751014977536UL, "10.0.19041.0")]
    [InlineData(2814750931222528UL, "10.0.17763.0")]
    [InlineData(0UL, null)]
    public void Decodes_packed_windows_versions(ulong packed, string? expected)
    {
        Assert.Equal(expected, PackageHelpers.DecodeWindowsVersion(packed));
    }

    [Fact]
    public void Converts_base64_digests_to_hex()
    {
        Assert.Equal("8765690e29d119449163d7f4e1925b268403583f", PackageHelpers.DigestToHex("h2VpDinRGUSRY9f04ZJbJoQDWD8="));
        Assert.Null(PackageHelpers.DigestToHex("not base64!"));
        Assert.Null(PackageHelpers.DigestToHex(null!));
    }
}

public class PackageLinkPolicyTests
{
    private static readonly DateTime Now = new(2026, 10, 13, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Caches_until_shortly_before_the_first_link_expires()
    {
        var expiry = PackageLinkPolicy.EarliestExpiry(new DateTime?[] { Now.AddMinutes(20), null, Now.AddMinutes(17) });
        Assert.Equal(Now.AddMinutes(17), expiry);
        Assert.Equal(TimeSpan.FromMinutes(14), PackageLinkPolicy.CacheDuration(expiry, Now));
    }

    [Fact]
    public void Does_not_cache_links_that_are_about_to_expire()
    {
        Assert.Null(PackageLinkPolicy.CacheDuration(Now.AddMinutes(2), Now));
        Assert.Null(PackageLinkPolicy.CacheDuration(Now.AddMinutes(-1), Now));
    }

    [Fact]
    public void Uses_a_short_fallback_when_no_link_reports_an_expiry()
    {
        Assert.Null(PackageLinkPolicy.EarliestExpiry(new DateTime?[] { null, null }));
        Assert.Equal(PackageLinkPolicy.Fallback, PackageLinkPolicy.CacheDuration(null, Now));
    }

    [Fact]
    public void Never_caches_longer_than_the_maximum()
    {
        Assert.Equal(PackageLinkPolicy.Max, PackageLinkPolicy.CacheDuration(Now.AddDays(3), Now));
    }
}

public class StorefrontParsingTests
{
    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement;

    [Fact]
    public void Parses_search_cards_and_the_next_page_cursor()
    {
        var page = StorefrontClient.ParseSearch(Parse("""
        {"Payload":{
          "SearchResults":[
            {"ProductId":"XP9KHM4BK9FZ7Q","Title":"Visual Studio Code","PublisherName":"Microsoft Corporation",
             "Images":[{"ImageType":"screenshot","Url":"https://img.test/shot"},{"ImageType":"logo","Url":"https://img.test/logo"}],
             "AverageRating":3.94,"RatingsCount":"8K","Price":0.0,"DisplayPrice":"Free","TypeTag":"app","Categories":["Developer tools"]},
            {"ProductId":"9nblggh4r32n","Title":"Some Game","TypeTag":"game","AverageRating":0},
            {"Title":"No id"}
          ],
          "NextUri":"/v9.0/search?market=US&query=code&cursor=abc%3D%3D&facets=false"}}
        """));

        Assert.Equal(2, page.Results.Count);
        var vscode = page.Results[0];
        Assert.Equal("https://img.test/logo", vscode.Thumbnail);
        Assert.Equal(3.9, vscode.AverageRating);
        Assert.True(vscode.IsWin32);
        Assert.Equal("Application", vscode.ProductKind);
        Assert.Equal(new[] { "Developer tools" }, vscode.Categories);

        var game = page.Results[1];
        Assert.Equal("9NBLGGH4R32N", game.ProductId);
        Assert.Equal("Game", game.ProductKind);
        Assert.Null(game.AverageRating); // 0 means "no rating", not a zero-star rating
        Assert.False(game.IsWin32);

        Assert.Equal("abc==", page.NextCursor);
    }

    [Fact]
    public void Parses_chart_cards_in_chart_order()
    {
        var chart = StorefrontClient.ParseCollection(Parse("""
        {"Payload":{"ListType":"Collection","ListId":"TopFree","Cards":[
          {"ProductId":"9NKSQGP7F2NH","Title":"WhatsApp","PublisherName":"WhatsApp Inc.","TypeTag":"app",
           "Images":[{"ImageType":"tile","Url":"https://img.test/tile"},{"ImageType":"logo","Url":"https://img.test/logo"}]},
          {"ProductId":"9nblggh4r32n","Title":"Some Game","TypeTag":"game"},
          {"Title":"No id"}
        ]}}
        """));

        Assert.Equal(new[] { "9NKSQGP7F2NH", "9NBLGGH4R32N" }, chart.Select(c => c.ProductId));
        Assert.Equal("https://img.test/logo", chart[0].Thumbnail);
        Assert.Equal("Game", chart[1].ProductKind);
        Assert.Empty(StorefrontClient.ParseCollection(Parse("""{"Payload":{}}""")));
        Assert.Empty(StorefrontClient.ParseCollection(null));
    }

    [Fact]
    public void Parses_installers_and_skips_ones_the_publisher_prohibits()
    {
        var manifest = StorefrontClient.ParseManifest(Parse("""
        {"Data":{"PackageIdentifier":"XP9KHM4BK9FZ7Q","Versions":[{
          "PackageVersion":"1.113.0",
          "DefaultLocale":{"PackageName":"Visual Studio Code","Publisher":"Microsoft Corporation"},
          "Installers":[
            {"InstallerUrl":"https://cdn.storeedgefd.dsx.mp.microsoft.com/x64/file","Architecture":"x64","InstallerType":"exe",
             "Scope":"user","InstallerLocale":"en-us","InstallerSha256":"ABCDEF","DownloadCommandProhibited":false,
             "InstallerSwitches":{"Silent":"/VERYSILENT"}},
            {"InstallerUrl":"https://cdn.storeedgefd.dsx.mp.microsoft.com/arm64/file","Architecture":"arm64","DownloadCommandProhibited":true},
            {"InstallerType":"msstore"}
          ]}]}}
        """));

        Assert.NotNull(manifest);
        Assert.Equal("1.113.0", manifest!.Version);
        Assert.Equal(1, manifest.ProhibitedCount);
        var installer = Assert.Single(manifest.Installers);
        Assert.Equal("x64", installer.Architecture);
        Assert.Equal("abcdef", installer.Sha256);
        Assert.Equal("/VERYSILENT", installer.SilentSwitch);
    }

    [Fact]
    public void Parses_product_details_with_store_image_purposes()
    {
        var product = StorefrontClient.ParseProduct(Parse("""
        {"Payload":{"ProductId":"XP9KHM4BK9FZ7Q","Title":"Visual Studio Code","PublisherName":"Microsoft Corporation",
          "AverageRating":3.9,"RatingCount":8849,"Platforms":["x64","ARM64"],"Categories":["Developer tools"],
          "LastUpdateDateUtc":"2021-08-16T19:35:01Z","PdpBackgroundColor":"#25D366",
          "Images":[{"ImageType":"logo","Url":"https://img.test/logo"},{"ImageType":"screenshot","Url":"https://img.test/shot"}]}}
        """));

        Assert.NotNull(product);
        Assert.True(product!.IsWin32);
        Assert.Equal(8849, product.RatingCount);
        // The app page's hero colour; the site decides whether it is worth showing.
        Assert.Equal("#25D366", product.BackgroundColor);
        Assert.Equal(new[] { "Logo", "Screenshot" }, product.Images.Select(i => i.Purpose));
        Assert.Equal(new DateTime(2021, 8, 16, 19, 35, 1, DateTimeKind.Utc), product.LastUpdatedUtc);
        Assert.Null(StorefrontClient.ParseProduct(Parse("{\"Payload\":{}}")));
    }
}
