using DanStore.Core.Store;

namespace DanStore.Tests;

public class PackagePlannerTests
{
    private static readonly Version Win11 = new(10, 0, 22631, 0);

    private static Fe3File File(string fullName, bool framework = false, string ext = "appx", string[]? bundled = null, long size = 100, Version? minOs = null) => new()
    {
        UpdateId = Guid.NewGuid().ToString(),
        RevisionNumber = "1",
        PackageFullName = fullName,
        Extension = ext,
        Size = size,
        Digest = "AAAA",
        IdentityName = fullName.Split('_')[0],
        IsFramework = framework,
        IsBundle = ext.EndsWith("bundle", StringComparison.Ordinal),
        BundledArchitectures = bundled ?? [],
        MinWindowsVersion = minOs,
    };

    private static readonly Fe3File[] TerminalFiles =
    [
        File("Microsoft.UI.Xaml.2.8_8.2310.30001.0_x64__8wekyb3d8bbwe", framework: true),
        File("Microsoft.UI.Xaml.2.8_8.2310.30001.0_x86__8wekyb3d8bbwe", framework: true),
        File("Microsoft.UI.Xaml.2.8_8.2310.30001.0_arm64__8wekyb3d8bbwe", framework: true),
        File("Microsoft.UI.Xaml.2.8_8.2306.22001.0_x64__8wekyb3d8bbwe", framework: true),
        File("Microsoft.VCLibs.140.00.UWPDesktop_14.0.33728.0_x64__8wekyb3d8bbwe", framework: true),
        File("Microsoft.VCLibs.140.00.UWPDesktop_14.0.33728.0_arm64__8wekyb3d8bbwe", framework: true),
        File("Microsoft.WindowsTerminal_3001.23.20211.0_neutral_~_8wekyb3d8bbwe", ext: "msixbundle", bundled: ["x64", "x86", "arm64"]),
        File("Microsoft.WindowsTerminal_3001.24.12741.0_neutral_~_8wekyb3d8bbwe", ext: "msixbundle", bundled: ["x64", "x86", "arm64"], size: 1000),
    ];

    private static CatalogProduct Terminal(params FrameworkDependency[] deps) => new()
    {
        ProductId = "9N0DX20HK701",
        Title = "Windows Terminal",
        PackageFamilyName = "Microsoft.WindowsTerminal_8wekyb3d8bbwe",
        PackageIdentityName = "Microsoft.WindowsTerminal",
        Packages =
        [
            new CatalogPackage("Microsoft.WindowsTerminal_3001.24.12741.0_neutral_~_8wekyb3d8bbwe", "MsixBundle", ["x64", "x86", "arm64"],
                deps, ["Microsoft.WindowsTerminal_1.24.12741.0_x64__8wekyb3d8bbwe", "Microsoft.WindowsTerminal_1.24.12741.0_arm64__8wekyb3d8bbwe"],
                "6+EAfnXbo3Xu7q5NwGRtbMiKkx16K8TPObOasJV+f7w=", "SHA256", 1000, 1000, null, 30055, []),
        ],
    };

    [Fact]
    public void Picks_newest_bundle_and_native_framework()
    {
        var plan = PackagePlanner.Plan(TerminalFiles, Terminal(new FrameworkDependency("Microsoft.UI.Xaml.2.8", new Version(8, 2306, 0, 0))), "x64", Win11, (_, _) => null);
        Assert.Equal("Microsoft.WindowsTerminal_3001.24.12741.0_neutral_~_8wekyb3d8bbwe", plan.Main.PackageFullName);
        Assert.Equal("x64", plan.Architecture);
        var dep = Assert.Single(plan.Dependencies);
        Assert.Equal("Microsoft.UI.Xaml.2.8_8.2310.30001.0_x64__8wekyb3d8bbwe", dep.PackageFullName);
        Assert.NotNull(plan.ExpectedSha256);
        Assert.Equal(1100, plan.TotalSize);
    }

    [Fact]
    public void Arm64_gets_arm64_frameworks()
    {
        var plan = PackagePlanner.Plan(TerminalFiles, Terminal(new FrameworkDependency("Microsoft.UI.Xaml.2.8", null)), "arm64", Win11, (_, _) => null);
        Assert.Equal("arm64", plan.Architecture);
        Assert.Equal("Microsoft.UI.Xaml.2.8_8.2310.30001.0_arm64__8wekyb3d8bbwe", Assert.Single(plan.Dependencies).PackageFullName);
    }

    [Fact]
    public void Skips_frameworks_already_installed_at_required_version()
    {
        var plan = PackagePlanner.Plan(TerminalFiles, Terminal(new FrameworkDependency("Microsoft.UI.Xaml.2.8", new Version(8, 2306, 0, 0))), "x64", Win11,
            (name, arch) => name == "Microsoft.UI.Xaml.2.8" && arch == "x64" ? new Version(8, 2306, 22001, 0) : null);
        Assert.Empty(plan.Dependencies);
        Assert.Contains("Microsoft.UI.Xaml.2.8", plan.AlreadyInstalledDependencies);
    }

    [Fact]
    public void Installs_framework_when_installed_one_is_too_old()
    {
        var plan = PackagePlanner.Plan(TerminalFiles, Terminal(new FrameworkDependency("Microsoft.UI.Xaml.2.8", new Version(8, 2310, 0, 0))), "x64", Win11,
            (_, _) => new Version(8, 2306, 22001, 0));
        Assert.Single(plan.Dependencies);
    }

    [Fact]
    public void Without_catalog_every_offered_framework_is_planned()
    {
        var plan = PackagePlanner.Plan(TerminalFiles, null, "x64", Win11, (_, _) => null);
        Assert.Equal(2, plan.Dependencies.Count);
        Assert.All(plan.Dependencies, d => Assert.Equal("x64", d.Architecture));
        Assert.Null(plan.ExpectedSha256);
    }

    [Fact]
    public void Encrypted_only_apps_are_blocked()
    {
        var files = new[] { File("Contoso.Game_1.0.0.0_x64__abcdefghijklm", ext: "eappx") };
        var ex = Assert.Throws<InstallBlockedException>(() => PackagePlanner.Plan(files, null, "x64", Win11, (_, _) => null));
        Assert.Contains("DRM", ex.Message);
        // So the app page can say, before Install, that only the Microsoft Store can install it.
        Assert.Equal(BlockedBecause.CopyProtected, ex.Because);
    }

    [Fact]
    public void Nothing_but_frameworks_on_offer_is_no_download()
    {
        // What Windows Update offers for games the Xbox app installs.
        var files = TerminalFiles.Where(f => f.IsFramework).ToArray();
        var ex = Assert.Throws<InstallBlockedException>(() => PackagePlanner.Plan(files, null, "x64", Win11, (_, _) => null));
        Assert.Equal(BlockedBecause.NoDownload, ex.Because);
    }

    [Fact]
    public void Arm64_only_app_is_blocked_on_x64()
    {
        var files = new[] { File("Contoso.App_1.0.0.0_arm64__abcdefghijklm") };
        var ex = Assert.Throws<InstallBlockedException>(() => PackagePlanner.Plan(files, null, "x64", Win11, (_, _) => null));
        Assert.Contains("64-bit", ex.Message);
        // The Microsoft Store can't install it on this PC either: not a reason to send people there.
        Assert.Equal(BlockedBecause.Other, ex.Because);
    }

    [Fact]
    public void Old_windows_gets_older_compatible_version()
    {
        var files = new[]
        {
            File("Contoso.App_2.0.0.0_x64__abcdefghijklm", minOs: new Version(10, 0, 26100, 0)),
            File("Contoso.App_1.0.0.0_x64__abcdefghijklm", minOs: new Version(10, 0, 17763, 0)),
        };
        var plan = PackagePlanner.Plan(files, null, "x64", new Version(10, 0, 19045, 0), (_, _) => null);
        Assert.Equal(new Version(1, 0, 0, 0), plan.Main.Version);

        var ex = Assert.Throws<InstallBlockedException>(() => PackagePlanner.Plan(files.Take(1).ToList(), null, "x64", new Version(10, 0, 19045, 0), (_, _) => null));
        Assert.Contains("26100", ex.Message);
    }

    [Fact]
    public void Native_package_beats_emulated_one_at_same_version()
    {
        var files = new[]
        {
            File("Contoso.App_1.0.0.0_x86__abcdefghijklm"),
            File("Contoso.App_1.0.0.0_x64__abcdefghijklm"),
        };
        Assert.Equal("x64", PackagePlanner.Plan(files, null, "x64", Win11, (_, _) => null).Main.Architecture);
    }
}
