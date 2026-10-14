using StoreLib.Services;
using Xunit;

namespace StoreAPI.Tests;

/// <summary>
/// Runs the parser over a real SyncUpdates response for Windows Terminal
/// (trimmed to six updates). In the fixture the ExtendedUpdateInfo entries
/// are in reverse order relative to NewUpdates, so these tests only pass if
/// files are paired with their metadata by update ID, not by position.
/// </summary>
public class FE3UpdateParserTests
{
    private static readonly string Xml = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "sync-updates-windows-terminal.xml"));
    private static readonly IReadOnlyList<FE3UpdateFile> Files = FE3UpdateParser.Parse(Xml);

    [Fact]
    public void Lists_each_downloadable_file_once()
    {
        // Six updates in the fixture: one is a category (no file) and one is
        // a second listing of the same VCLibs file, so four files remain.
        Assert.Equal(4, Files.Count);
        Assert.Single(Files, f => f.PackageMoniker == "Microsoft.VCLibs.140.00.UWPDesktop_14.0.33728.0_x86__8wekyb3d8bbwe");
    }

    [Fact]
    public void Pairs_each_update_with_its_own_file_metadata()
    {
        var vclibs = Files.Single(f => f.PackageMoniker.StartsWith("Microsoft.VCLibs", StringComparison.Ordinal));
        Assert.Equal("b31ee448-ace5-4715-95ea-2494974d2576", vclibs.UpdateId, ignoreCase: true);
        Assert.Equal("appx", vclibs.Extension);
        Assert.Equal(6050794, vclibs.Size);
        // The SHA-1 of the file actually served for this update (verified by download).
        Assert.Equal("8765690e29d119449163d7f4e1925b268403583f", StoreLib.Utilities.PackageHelpers.DigestToHex(vclibs.Digest));
        Assert.Equal("SHA1", vclibs.DigestAlgorithm);
        Assert.True(vclibs.IsFramework);
        Assert.False(vclibs.IsBundle);
        Assert.Equal("Microsoft.VCLibs.140.00.UWPDesktop", vclibs.PackageIdentityName);

        var terminal = Files.Single(f => f.PackageMoniker == "Microsoft.WindowsTerminal_3001.24.12741.0_neutral_~_8wekyb3d8bbwe");
        Assert.Equal("msixbundle", terminal.Extension);
        Assert.Equal(22314574, terminal.Size);
        Assert.False(terminal.IsFramework);
        Assert.True(terminal.IsBundle);
        Assert.Equal("Microsoft.WindowsTerminal", terminal.PackageIdentityName);
        Assert.Equal(new DateTime(2026, 10, 1, 23, 2, 57, DateTimeKind.Utc), terminal.ModifiedUtc!.Value, TimeSpan.FromSeconds(1));
    }

    [Fact]
    public void Reads_bundle_contents_and_minimum_windows_version()
    {
        var terminal = Files.Single(f => f.PackageMoniker.StartsWith("Microsoft.WindowsTerminal_3001.24.12741.0", StringComparison.Ordinal));
        Assert.Equal(new[] { "x64", "x86", "arm64" }, terminal.BundledArchitectures);
        Assert.Equal("10.0.19041.0", terminal.MinWindowsVersion);

        var xaml = Files.Single(f => f.PackageMoniker.StartsWith("Microsoft.UI.Xaml", StringComparison.Ordinal));
        Assert.Empty(xaml.BundledArchitectures);
        Assert.Equal("10.0.17763.0", xaml.MinWindowsVersion);
    }

    [Fact]
    public void Returns_nothing_for_a_response_without_updates()
    {
        Assert.Empty(FE3UpdateParser.Parse("<Envelope><Body><SyncUpdatesResponse/></Body></Envelope>"));
    }

    [Fact]
    public void Picks_the_location_whose_digest_matches_the_file()
    {
        var blockmap = new Uri("http://dl.delivery.mp.microsoft.com/filestreamingservice/files/96d790f6-8d97-4a54-8389-df02985003fc");
        var package = new Uri("http://tlu.dl.delivery.mp.microsoft.com/filestreamingservice/files/4d4bd923-57d2-48a4-a037-0322b22463ac?P1=1791931791&P2=x");
        var other = new Uri("http://tlu.dl.delivery.mp.microsoft.com/filestreamingservice/files/00000000-0000-0000-0000-000000000000?P1=1791931791&P2=y");
        var locations = new[]
        {
            new FE3Handler.FileLocation(blockmap, "blockmap-digest"),
            new FE3Handler.FileLocation(other, "other-digest"),
            new FE3Handler.FileLocation(package, "file-digest"),
        };

        Assert.Equal(package, FE3Handler.SelectPackageUrl(locations, "file-digest"));
        // Without a digest match, the first non-blockmap URL is used.
        Assert.Equal(other, FE3Handler.SelectPackageUrl(locations, "no-such-digest"));
        Assert.Null(FE3Handler.SelectPackageUrl(new[] { new FE3Handler.FileLocation(blockmap, null!) }, null!));
    }
}
