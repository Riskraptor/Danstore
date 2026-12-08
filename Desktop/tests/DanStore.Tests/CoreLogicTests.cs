using DanStore.Core;
using DanStore.Core.Jobs;
using DanStore.Core.Library;
using DanStore.Core.Store;

namespace DanStore.Tests;

public class CoreLogicTests
{
    private static Win32Installer Installer(int[]? success = null, Dictionary<int, string>? codes = null) =>
        new("https://example.com/setup.exe", "x64", "exe", "user", "en-US", null, "/S", null, null, success ?? [], codes ?? [], [], []);

    [Fact]
    public void Microsoft_roots_are_bundled() => Assert.Equal(3, MicrosoftRoots.Count);

    [Fact]
    public void Microsoft_roots_add_trust_without_accepting_anything_else()
    {
        using var key = System.Security.Cryptography.RSA.Create(2048);
        var request = new System.Security.Cryptography.X509Certificates.CertificateRequest(
            "CN=fe3cr.delivery.mp.microsoft.com", key, System.Security.Cryptography.HashAlgorithmName.SHA256,
            System.Security.Cryptography.RSASignaturePadding.Pkcs1);
        using var forged = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));

        Assert.True(MicrosoftRoots.Validate(this, forged, null, System.Net.Security.SslPolicyErrors.None));
        // A certificate that doesn't chain to a Microsoft root is still refused...
        Assert.False(MicrosoftRoots.Validate(this, forged, null, System.Net.Security.SslPolicyErrors.RemoteCertificateChainErrors));
        // ...and a wrong host name or a missing certificate is never reconsidered.
        Assert.False(MicrosoftRoots.Validate(this, forged, null,
            System.Net.Security.SslPolicyErrors.RemoteCertificateChainErrors | System.Net.Security.SslPolicyErrors.RemoteCertificateNameMismatch));
        Assert.False(MicrosoftRoots.Validate(this, null, null, System.Net.Security.SslPolicyErrors.RemoteCertificateNotAvailable));
    }

    [Fact]
    public void Invariant_culture_falls_back_to_a_real_market()
    {
        var (culture, ui) = (System.Globalization.CultureInfo.CurrentCulture, System.Globalization.CultureInfo.CurrentUICulture);
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
            System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.InvariantCulture;
            Assert.Equal(StoreMarket.UnitedStates, StoreMarket.FromSystem());
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = culture;
            System.Globalization.CultureInfo.CurrentUICulture = ui;
        }
    }

    [Theory]
    [InlineData("ke", "sw", "KE", "sw")]
    [InlineData("IV", "iv", "US", "en")]
    [InlineData("USA", "eng", "US", "en")]
    [InlineData(null, null, "US", "en")]
    public void Market_codes_are_validated(string? market, string? language, string expectedMarket, string expectedLanguage) =>
        Assert.Equal(new StoreMarket(expectedMarket, expectedLanguage), StoreMarket.Parse(market, language));

    [Theory]
    [InlineData(0, true)]
    [InlineData(3010, true)]
    [InlineData(1641, true)]
    [InlineData(1602, false)]
    [InlineData(5, false)]
    public void Exit_codes(int code, bool success) =>
        Assert.Equal(success, InstallManager.InterpretExitCode(code, Installer()) is null);

    [Fact]
    public void Manifest_return_codes_explain_failures()
    {
        var installer = Installer([42], new() { [2] = "cancelledByUser", [7] = "packageInUse", [9] = "alreadyInstalled" });
        Assert.Null(InstallManager.InterpretExitCode(42, installer));
        Assert.Null(InstallManager.InterpretExitCode(9, installer));
        Assert.Equal("The installer was cancelled.", InstallManager.InterpretExitCode(2, installer));
        Assert.Contains("Close it", InstallManager.InterpretExitCode(7, installer));
    }

    [Theory]
    [InlineData("1.113.0", "1.112.9", true)]
    [InlineData("1.113.0", "1.113.0.0", false)]
    [InlineData("2.0", "v1.9-beta", true)]
    [InlineData("1.2.10", "1.2.9", true)]
    [InlineData("1.2.9", "1.2.10", false)]
    [InlineData("1.0", null, false)]
    public void Lenient_version_compare(string latest, string? current, bool newer) =>
        Assert.Equal(newer, UpdateChecker.IsNewer(latest, current));

    [Fact]
    public void Self_update_offers_only_newer_https_builds()
    {
        const string json = """
            {"version":"9.1.0","notes":"Faster.","setup":{"x64":{"url":"https://danstore.kavangi.co.ke/downloads/windows/DanStore-Setup-x64.exe","sha256":"ab","size":10},
            "arm64":{"url":"http://insecure.example/setup.exe","size":10}}}
            """;
        var release = SelfUpdate.Evaluate(json, new Version(1, 0, 0), "x64");
        Assert.NotNull(release);
        Assert.Equal(new Version(9, 1, 0), release.Version);
        Assert.Null(SelfUpdate.Evaluate(json, new Version(9, 1, 0, 0), "x64"));
        Assert.Null(SelfUpdate.Evaluate(json, new Version(1, 0), "arm64"));
        Assert.Null(SelfUpdate.Evaluate("not json", new Version(1, 0), "x64"));
    }

    [Fact]
    public void App_list_round_trips_and_drops_junk()
    {
        var list = new AppListExport
        {
            Exported = DateTime.UtcNow,
            Apps =
            [
                new ExportedApp { ProductId = "9N0DX20HK701", Title = "Windows Terminal" },
                new ExportedApp { ProductId = "9n0dx20hk701", Title = "dupe" },
                new ExportedApp { ProductId = "XP9KHM4BK9FZ7Q", Title = "VS Code" },
                new ExportedApp { ProductId = "not-an-id", Title = "junk" },
            ],
        };
        var parsed = AppListExport.Parse(AppListExport.Serialize(list));
        Assert.NotNull(parsed);
        Assert.Equal(["9N0DX20HK701", "XP9KHM4BK9FZ7Q"], parsed.Apps.Select(a => a.ProductId));
        Assert.Null(AppListExport.Parse("""{"format":"something-else","apps":[]}"""));
        Assert.Null(AppListExport.Parse("{"));
    }

    [Fact]
    public void Link_expiry_is_read_from_signed_urls()
    {
        var expiry = PackageNames.LinkExpiryUtc(new Uri("http://tlu.dl.delivery.mp.microsoft.com/filestreamingservice/files/abc?P1=1765000000&P2=404&P3=2"));
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1765000000).UtcDateTime, expiry);
        Assert.Null(PackageNames.LinkExpiryUtc(new Uri("https://example.com/file")));
    }

    [Theory]
    [InlineData(0, "—")]
    [InlineData(512, "512 B")]
    [InlineData(1536, "1.50 KB")]
    [InlineData(38691663, "36.9 MB")]
    public void Sizes_format(long bytes, string expected) =>
        Assert.Equal(expected, PackageNames.FormatSize(bytes).Replace(',', '.'));
}
