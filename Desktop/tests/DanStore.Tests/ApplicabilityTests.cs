using DanStore.Core.Jobs;
using DanStore.Core.Library;
using DanStore.Core.Platform;
using DanStore.Core.Settings;
using DanStore.Core.Store;

namespace DanStore.Tests;

/// <summary>
/// Drivers, Windows builds and device families: what Microsoft publishes
/// with each package, and what DanStore does with it. The fixtures are real
/// answers for AMD Software: Adrenalin Edition, whose packages each need a
/// minimum AMD graphics driver.
/// </summary>
public sealed class ApplicabilityTests : IDisposable
{
    private const string AmdDriver = "Advanced_Micro_Devices,_Inc.-UWPPair.inf";
    private const string AmdFamily = "AdvancedMicroDevicesInc-2.AMDRadeonSoftware_0a9344xs7nr4m";
    private static readonly Version Win11 = new(10, 0, 26100, 0);

    private readonly string _dir = Directory.CreateTempSubdirectory("danstore-appl-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); }
        catch (IOException) { }
    }

    private static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    private static CatalogProduct Amd() => CatalogClient.ParseProductJson(Fixture("dcat-amd.json"))!;

    private static IReadOnlyList<Fe3File> AmdFiles() => Fe3UpdateParser.Parse(Fixture("fe3-amd.xml"));

    /// <summary>This PC as the audit found it: AMD's UWP driver component at 32.2520 (as Windows stores it: lower-case INF).</summary>
    private static InstalledDriver AmdAt(string version, DateTime? date = null) =>
        new(InstalledDriver.ConstraintNameFor("Advanced Micro Devices, Inc.", "uwppair.inf"), "Advanced Micro Devices, Inc.", "uwppair.inf", Version.Parse(version), date ?? new DateTime(2025, 3, 5));

    private static PcProfile Pc(params InstalledDriver[] drivers) => new("x64", Win11, PcProfile.Desktop, drivers);

    private static PcProfile PcWithUnknownDrivers() => new("x64", Win11, PcProfile.Desktop, null);

    // ---- Reading the blobs ----

    [Fact]
    public void Catalog_reads_each_packages_driver_and_platform_requirements()
    {
        var product = Amd();
        var byVersion = product.Packages.ToDictionary(p => p.Version.ToString());
        Assert.Equal(["10.19.50010.0", "10.25.20179.0", "10.25.30167.0", "10.26.20224.0"], byVersion.Keys.Order());

        var newest = byVersion["10.26.20224.0"].Requirements;
        var group = Assert.Single(newest.Drivers);
        var constraint = Assert.Single(group);
        Assert.Equal(AmdDriver, constraint.Name);
        Assert.Equal(new Version(32, 2620, 0, 0), constraint.MinVersion);
        Assert.Null(constraint.MinDate);
        Assert.Equal(new Version(10, 0, 17701, 0), newest.MinWindowsVersion);
        Assert.Equal([PcProfile.Desktop], newest.DeviceFamilies);

        Assert.Equal(new Version(32, 2520, 0, 0), byVersion["10.25.20179.0"].Requirements.Drivers[0][0].MinVersion);
        Assert.Equal(new Version(32, 2530, 0, 0), byVersion["10.25.30167.0"].Requirements.Drivers[0][0].MinVersion);
        Assert.Equal(new Version(26, 2050, 0, 0), byVersion["10.19.50010.0"].Requirements.Drivers[0][0].MinVersion);
    }

    [Fact]
    public void Windows_Update_reads_the_same_requirements_from_its_applicability_blob()
    {
        var files = AmdFiles();
        var amd = files.Where(f => !f.IsFramework).ToDictionary(f => f.Version.ToString());
        Assert.Equal(["10.22.40044.0", "10.25.20179.0", "10.25.30167.0", "10.26.20224.0"], amd.Keys.Order());

        var newest = Assert.Single(Assert.Single(amd["10.26.20224.0"].Requirements.Drivers));
        Assert.Equal(AmdDriver, newest.Name);
        Assert.Equal(new Version(32, 2620, 0, 0), newest.MinVersion);
        Assert.Equal(new Version(10, 0, 17701, 0), amd["10.26.20224.0"].MinWindowsVersion);
        Assert.Equal([PcProfile.Desktop], amd["10.26.20224.0"].Requirements.DeviceFamilies);

        // Older builds were made for a differently named driver INF.
        var old = Assert.Single(Assert.Single(amd["10.22.40044.0"].Requirements.Drivers));
        Assert.Equal("Advanced_Micro_Devices,_Inc.-UWPPair2240.inf", old.Name);
        Assert.Equal(new Version(31, 2240, 0, 0), old.MinVersion);

        // Frameworks need no drivers and run on any Windows device.
        var vclibs = files.First(f => f.IsFramework);
        Assert.Empty(vclibs.Requirements.Drivers);
        Assert.Equal(["Windows.Universal"], vclibs.Requirements.DeviceFamilies);
    }

    [Fact]
    public void Blob_reads_all_of_and_any_of_groups_with_dates()
    {
        // Shaped like Realtek Audio Console's blob, with a second group added.
        var blob = ApplicabilityBlob.Parse("""
            {"blob.version":1688867040526336,"content.isMain":false,
             "content.driverDependencies":[
               [{"driverConstraint.minDate":"2026-11-03","driverConstraint.minVersion":"12.0.6000.399","driverConstraint.name":"Realtek-RealtekRS5HSA.inf"},
                {"driverConstraint.minVersion":"11.0.6000.399","driverConstraint.name":"Realtek-RealtekHSA.inf"}],
               [{"driverConstraint.minVersion":"1.0.0.0","driverConstraint.name":"Contoso-Helper.inf"}]],
             "content.targetPlatforms":[{"platform.maxVersionTested":2814751012290560,"platform.minVersion":2814750927159296,"platform.target":3},
                                        {"platform.minVersion":2814750438195200,"platform.target":5}],
             "content.type":7,"policy":{"category.first":"app","category.second":"Utilities & tools","category.third":"Audio"}}
            """);
        var r = blob.Requirements;
        Assert.Equal(2, r.Drivers.Count);
        Assert.Equal(2, r.Drivers[0].Count);
        Assert.Equal(new DateTime(2026, 11, 3), r.Drivers[0][0].MinDate);
        Assert.Null(r.Drivers[0][1].MinDate);
        // The Windows version for PCs, not the lower one for Xbox.
        Assert.Equal(new Version(10, 0, 17701, 0), r.MinWindowsVersion);
        Assert.Equal([PcProfile.Desktop, "Windows.Xbox"], r.DeviceFamilies);

        static InstalledDriver D(string provider, string inf, string version) =>
            new(InstalledDriver.ConstraintNameFor(provider, inf), provider, inf, Version.Parse(version), new DateTime(2025, 1, 1));
        var helper = D("Contoso", "Helper.inf", "1.2.0.0");

        // Either Realtek driver meets the first group; the helper the second.
        Assert.Null(Applicability.Check(r, Pc(D("Realtek", "RealtekHSA.inf", "11.0.6000.400"), helper)));
        // Both groups must be met.
        var missing = Applicability.Check(r, Pc(D("Realtek", "RealtekHSA.inf", "11.0.6000.400")));
        Assert.Equal("Contoso-Helper.inf", missing!.Driver!.Name);
        // A new enough version from too early a date doesn't count.
        var dated = Applicability.Check(r, Pc(D("Realtek", "RealtekRS5HSA.inf", "12.0.6000.399"), helper));
        Assert.Equal(UnmetKind.Driver, dated!.Kind);
        Assert.Equal("Realtek-RealtekRS5HSA.inf", dated.Driver!.Name);
        Assert.Contains("from 1 Jan 2025", dated.Need);
        Assert.Contains("3 Nov 2026", dated.Need);
    }

    [Fact]
    public void A_broken_or_missing_blob_costs_only_the_details()
    {
        Assert.Same(ApplicabilityBlob.Empty, ApplicabilityBlob.Parse("{not json"));
        Assert.Same(ApplicabilityBlob.Empty, ApplicabilityBlob.Parse(null));
        Assert.Null(Applicability.Check(ApplicabilityBlob.Parse("{}").Requirements, Pc()));
    }

    // ---- Comparing with this PC ----

    [Theory]
    [InlineData("32.2520.0.0", false)]
    [InlineData("32.2619.9.9", false)]
    [InlineData("32.2620.0.0", true)]
    [InlineData("32.2620.0.1", true)]
    [InlineData("33.0.0.0", true)]
    public void Driver_versions_compare_part_by_part(string installed, bool met)
    {
        var requirements = Amd().Packages.Single(p => p.Version == new Version(10, 26, 20224, 0)).Requirements;
        Assert.Equal(met, Applicability.Check(requirements, Pc(AmdAt(installed))) is null);
    }

    [Fact]
    public void Driver_names_match_whatever_the_case_and_the_provider_keeps_its_punctuation()
    {
        Assert.Equal("Advanced_Micro_Devices,_Inc.-uwppair.inf", AmdAt("1.0").ConstraintName);
        Assert.Equal(AmdAt("32.2620.0.0"), Pc(AmdAt("32.2620.0.0")).Driver(AmdDriver));
        // "Advanced Micro Devices, Inc" without the full stop is another provider.
        var other = new InstalledDriver(InstalledDriver.ConstraintNameFor("Advanced Micro Devices, Inc", "UWPPair.inf"), "Advanced Micro Devices, Inc", "UWPPair.inf", new Version(40, 0));
        Assert.Null(Pc(other).Driver(AmdDriver));
    }

    [Fact]
    public void Unreadable_drivers_leave_the_decision_to_Windows_but_a_missing_one_is_named()
    {
        var requirements = Amd().Packages.Single(p => p.Version == new Version(10, 26, 20224, 0)).Requirements;
        Assert.Null(Applicability.Check(requirements, PcWithUnknownDrivers()));

        var none = Applicability.Check(requirements, Pc());
        Assert.Equal("This app needs the AMD graphics driver (version 32.2620 or newer), which isn't installed on this PC. If this PC has AMD hardware, install AMD's latest driver first.",
            none!.Describe("This app"));
    }

    [Fact]
    public void Device_families_and_windows_builds_are_checked()
    {
        var xbox = new PackageRequirements { DeviceFamilies = ["Windows.Xbox"] };
        Assert.Equal(UnmetKind.DeviceFamily, Applicability.Check(xbox, Pc())!.Kind);
        Assert.Contains("Xbox", Applicability.Check(xbox, Pc())!.Need);
        Assert.Null(Applicability.Check(new PackageRequirements { DeviceFamilies = ["Windows.Universal"] }, Pc()));
        // A family code DanStore doesn't know doesn't block anything.
        Assert.Null(Applicability.Check(new PackageRequirements { DeviceFamilies = ["target 9"] }, Pc()));

        var newer = Applicability.Check(new PackageRequirements { MinWindowsVersion = new Version(10, 0, 26200, 0) }, Pc());
        Assert.Equal("This app needs Windows build 26200 or newer (this PC has build 26100). Update Windows first.", newer!.Describe("This app"));
        // The monthly patch number never decides it.
        Assert.Null(Applicability.Check(new PackageRequirements { MinWindowsVersion = new Version(10, 0, 26100, 5000) }, Pc()));
    }

    [Theory]
    [InlineData(AmdDriver, "AMD graphics driver", "AMD")]
    [InlineData("Realtek-RealtekRS5HSA.inf", "Realtek audio driver", "Realtek")]
    [InlineData("NVIDIA-nvlt.inf", "NVIDIA graphics driver", "NVIDIA")]
    [InlineData("Contoso_Ltd.-widget.inf", "Contoso driver", "Contoso")]
    public void Drivers_get_plain_names(string constraint, string described, string vendor)
    {
        Assert.Equal(described, DriverNames.Describe(constraint));
        Assert.Equal(vendor, DriverNames.Vendor(constraint));
    }

    // ---- Planning an install ----

    [Theory]
    [InlineData("32.2520.0.0", "10.25.20179.0")]
    [InlineData("32.2530.0.0", "10.25.30167.0")]
    [InlineData("32.2620.0.0", "10.26.20224.0")]
    public void Planner_installs_the_newest_version_the_driver_allows(string driver, string expected)
    {
        var plan = PackagePlanner.Plan(AmdFiles(), Amd(), "x64", Win11, (_, _) => null, pc: Pc(AmdAt(driver)));
        Assert.Equal(expected, plan.Main.Version.ToString());
    }

    [Fact]
    public void Planner_says_what_is_missing_before_downloading_anything()
    {
        var ex = Assert.Throws<InstallBlockedException>(() => PackagePlanner.Plan(AmdFiles(), Amd(), "x64", Win11, (_, _) => null, pc: Pc()));
        Assert.Equal(UnmetKind.Driver, ex.Unmet!.Kind);
        Assert.StartsWith("This app needs the AMD graphics driver (version 32.2620 or newer)", ex.Message);
        Assert.EndsWith("DanStore didn't download anything.", ex.Message);

        // Without driver information (and by default) it leaves the check to Windows.
        Assert.Equal(new Version(10, 26, 20224, 0), PackagePlanner.Plan(AmdFiles(), Amd(), "x64", Win11, (_, _) => null, pc: PcWithUnknownDrivers()).Main.Version);
        Assert.Equal(new Version(10, 26, 20224, 0), PackagePlanner.Plan(AmdFiles(), Amd(), "x64", Win11, (_, _) => null).Main.Version);
    }

    [Fact]
    public void App_page_note_explains_a_newer_version_this_pc_cant_install()
    {
        var pc = Pc(AmdAt("32.2520.0.0"));
        Assert.Equal("A newer version (10.26.20224.0) needs a newer AMD graphics driver (you have 32.2520, it needs 32.2620). Update your AMD driver first.",
            Applicability.Note(Amd(), pc, new Version(10, 25, 20179, 0)));
        Assert.Equal("The newest version (10.26.20224.0) needs a newer AMD graphics driver (you have 32.2520, it needs 32.2620). DanStore updates to 10.25.20179.0, the newest this PC can run.",
            Applicability.Note(Amd(), pc, new Version(10, 19, 50010, 0)));
        Assert.Null(Applicability.Note(Amd(), Pc(AmdAt("32.2620.0.0")), new Version(10, 25, 20179, 0)));
        Assert.Null(Applicability.Note(Amd(), pc, new Version(10, 26, 20224, 0)));
    }

    // ---- Update check ----

    private sealed class DriverPlatform : IPlatform
    {
        public List<InstalledDriver>? Drivers { get; set; } = [];
        public Version OsVersion { get; set; } = Win11;
        public string SystemArchitecture => "x64";
        public string OsDescription => "Test";
        public bool IsElevated => false;
        public bool CanInstall => true;
        public string DeviceFamily => PcProfile.Desktop;
        public IReadOnlyList<InstalledDriver>? GetInstalledDrivers() => Drivers?.ToList();
        public Task<IReadOnlyList<InstalledApp>> GetInstalledAppsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<InstalledApp>>([]);
        public Version? GetFrameworkVersion(string identityName, string architecture) => null;
        public Version? GetPackageVersion(string packageFamilyName) => null;
        public Task InstallPackageAsync(string packagePath, IReadOnlyList<string> dependencyPaths, PackageInstallOptions options, InstallProgress progress, CancellationToken ct) => Task.CompletedTask;
        public Task<int> RunInstallerAsync(string fileName, string? arguments, bool elevate, CancellationToken ct) => Task.FromResult(0);
        public Task UninstallAsync(InstalledApp app, CancellationToken ct) => Task.CompletedTask;
        public Task LaunchAsync(InstalledApp app) => Task.CompletedTask;
        public void OpenFolder(string path) { }
        public void OpenUri(string uri) { }
        public Task<IReadOnlyList<SystemCheckItem>> CheckAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<SystemCheckItem>>([]);
        public Task<RepairResult> RepairAsync(IReadOnlyCollection<WindowsFix> fixes, CancellationToken ct) => Task.FromResult(RepairResult.Nothing);
    }

    private static InstalledApp InstalledAmd(string version) => new()
    {
        Id = AmdFamily,
        Name = "AMD Software: Adrenalin Edition",
        Version = version,
        Kind = InstalledKind.Package,
        Architecture = "x64",
        FromStore = true,
    };

    private (UpdateChecker Checker, LibraryStore Library) Checker(DriverPlatform platform)
    {
        var library = new LibraryStore(new AppPaths(_dir));
        return (new UpdateChecker(new StoreService(new StoreHttp(), platform, () => StoreMarket.UnitedStates), platform, library), library);
    }

    [Fact]
    public void Update_check_doesnt_offer_a_version_the_driver_cant_take()
    {
        var platform = new DriverPlatform { Drivers = [AmdAt("32.2520.0.0")] };
        var (checker, _) = Checker(platform);
        var blocked = new Dictionary<string, BlockedUpdate>();
        Assert.Null(checker.Compare(Amd(), InstalledAmd("10.25.20179.0"), PcProfile.Of(platform), blocked));
        var note = Assert.Single(blocked).Value;
        Assert.Equal("10.26.20224.0", note.NewVersion);
        Assert.Contains("you have 32.2520, it needs 32.2620", note.Note);

        // An older install is offered the newest version that fits.
        blocked.Clear();
        var update = checker.Compare(Amd(), InstalledAmd("10.19.50010.0"), PcProfile.Of(platform), blocked);
        Assert.Equal("10.25.20179.0", update!.NewVersion);
        Assert.Contains("DanStore updates to 10.25.20179.0", Assert.Single(blocked).Value.Note);

        // Once the driver is updated, so is the app.
        platform.Drivers = [AmdAt("32.2620.0.0")];
        blocked.Clear();
        Assert.Equal("10.26.20224.0", checker.Compare(Amd(), InstalledAmd("10.25.20179.0"), PcProfile.Of(platform), blocked)!.NewVersion);
        Assert.Empty(blocked);
    }

    [Fact]
    public void An_update_Windows_refused_stays_held_until_the_driver_changes()
    {
        var platform = new DriverPlatform { Drivers = null };
        var (checker, library) = Checker(platform);
        var installed = InstalledAmd("10.25.20179.0");
        Assert.Equal("10.26.20224.0", checker.Compare(Amd(), installed)!.NewVersion);

        // Windows refused 10.26 (DanStore couldn't read the drivers, so it tried).
        var pc = PcProfile.Of(platform);
        library.HoldUpdate("9NZ1BJQN6BHL", new Version(10, 26, 20224, 0), "It needs a newer AMD graphics driver.", [AmdDriver], pc.Fingerprint([AmdDriver]));
        var blocked = new Dictionary<string, BlockedUpdate>();
        Assert.Null(new UpdateChecker(new StoreService(new StoreHttp(), platform, () => StoreMarket.UnitedStates), platform, new LibraryStore(new AppPaths(_dir)))
            .Compare(Amd(), installed, PcProfile.Of(platform), blocked));
        Assert.StartsWith("The update to 10.26.20224.0 didn't install: It needs a newer AMD graphics driver.", Assert.Single(blocked).Value.Note);

        // It doesn't wear off after a week: it's held until something changes...
        var held = new LibraryStore(new AppPaths(_dir)).HeldUpdateDetails("9NZ1BJQN6BHL", PcProfile.Of(platform).Fingerprint);
        Assert.True(held!.UntilPcChanges);

        // ...like the driver (here: becoming readable, at a new enough version).
        platform.Drivers = [AmdAt("32.2620.0.0")];
        Assert.Equal("10.26.20224.0", checker.Compare(Amd(), installed, PcProfile.Of(platform))!.NewVersion);
    }

    [Fact]
    public void A_refused_hold_is_released_by_a_new_windows_build_or_a_newer_version()
    {
        var library = new LibraryStore(new AppPaths(_dir));
        var pc = Pc(AmdAt("32.2520.0.0"));
        library.HoldUpdate("9NZ1BJQN6BHL", new Version(10, 26, 20224, 0), "Refused.", [AmdDriver], pc.Fingerprint([AmdDriver]));

        Assert.Equal(new Version(10, 26, 20224, 0), library.HeldUpdate("9NZ1BJQN6BHL", pc.Fingerprint));
        // A plain hold of the same version doesn't replace it.
        library.HoldUpdate("9NZ1BJQN6BHL", new Version(10, 26, 20224, 0));
        Assert.Equal("Refused.", library.HeldUpdateDetails("9NZ1BJQN6BHL", pc.Fingerprint)!.Reason);

        var upgradedWindows = pc with { OsVersion = new Version(10, 0, 26200, 0) };
        Assert.Null(library.HeldUpdate("9NZ1BJQN6BHL", upgradedWindows.Fingerprint));
        var otherDate = Pc(AmdAt("32.2520.0.0", new DateTime(2025, 9, 1)));
        Assert.Null(library.HeldUpdate("9NZ1BJQN6BHL", otherDate.Fingerprint));
        // Drivers the package doesn't use don't matter.
        var extra = Pc(AmdAt("32.2520.0.0"), new InstalledDriver("Realtek-RealtekHSA.inf", "Realtek", "RealtekHSA.inf", new Version(11, 0)));
        Assert.NotNull(library.HeldUpdate("9NZ1BJQN6BHL", extra.Fingerprint));
    }

    // ---- When Windows refuses anyway ----

    [Fact]
    public void A_missing_prerequisite_with_a_driver_dependency_names_the_driver()
    {
        var requirements = Amd().Packages.Single(p => p.Version == new Version(10, 26, 20224, 0)).Requirements;
        var refused = InstallFailedException.FromDeployment(unchecked((int)0x80073CFD), null);
        Assert.Equal(Remedy.AllFrameworks, refused.Remedy);

        var explained = Applicability.ExplainFailure(refused, requirements, Pc(AmdAt("32.2520.0.0")), "AMD Software 10.26.20224.0");
        Assert.NotNull(explained);
        Assert.Equal("AMD Software 10.26.20224.0 needs a newer AMD graphics driver (you have 32.2520, it needs 32.2620). Update your AMD driver first.", explained.Message);
        Assert.True(explained.NotForThisPc);
        Assert.Equal(Remedy.None, explained.Remedy);
        Assert.Equal(refused.Code, explained.Code);

        // Drivers unreadable: still almost certainly the driver.
        var guessed = Applicability.ExplainFailure(refused, requirements, PcWithUnknownDrivers(), "AMD Software");
        Assert.Contains("AMD graphics driver 32.2620 or newer", guessed!.Message);
        Assert.True(guessed.NotForThisPc);

        // Drivers fine, or no driver dependency: the usual framework retry applies.
        Assert.Null(Applicability.ExplainFailure(refused, requirements, Pc(AmdAt("32.2620.0.0")), "AMD Software"));
        Assert.Null(Applicability.ExplainFailure(refused, PackageRequirements.None, Pc(), "Contoso"));
        // Other failures aren't about requirements.
        Assert.Null(Applicability.ExplainFailure(InstallFailedException.FromDeployment(unchecked((int)0x80073CF4), null), requirements, Pc(), "AMD Software"));
    }

    [Theory]
    // Windows' own words for AMD Software 10.26 on a PC with the 32.2520 driver.
    [InlineData("Windows cannot install package AdvancedMicroDevicesInc-2.AMDRadeonSoftware_10.26.20224.0_x64__0a9344xs7nr4m because this package depends on a device driver that could not be found.  One of the following device drivers must be installed: {[Advanced_Micro_Devices,_Inc.-UWPPair.inf, 32.2620.0.0]}", "driver")]
    [InlineData("This package requires a newer version of Windows (OS version 10.0.26200.0).", "Windows")]
    public void Windows_saying_driver_or_os_means_no_retry(string errorText, string word)
    {
        var d = DeploymentErrors.Describe(unchecked((int)0x80073CFD), errorText);
        Assert.Equal(Remedy.None, d.Remedy);
        Assert.True(d.NotForThisPc);
        Assert.Contains(word, d.Message);
        Assert.DoesNotContain("0x", d.Message);
        Assert.True(InstallFailedException.FromDeployment(unchecked((int)0x80073D10), null).NotForThisPc);
        Assert.False(InstallFailedException.FromDeployment(unchecked((int)0x80073D0A), null).NotForThisPc);
    }

    // ---- Each error once ----

    [Fact]
    public void A_failed_rows_status_line_doesnt_repeat_the_error()
    {
        var job = new InstallJob(new JobRequest { Title = "AMD Software", ProductId = "9NZ1BJQN6BHL" });
        Assert.True(job.ShowStatus);
        job.Error = "It needs a newer AMD graphics driver.";
        job.StatusText = job.Error;
        job.State = JobState.Failed;
        Assert.False(job.ShowStatus);
        // Something new while still failed (a repair starting) is shown.
        job.StatusText = "Turning back on what Windows needs to install apps…";
        Assert.True(job.ShowStatus);
    }
}
