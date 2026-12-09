using System.Security.Cryptography;
using DanStore.Core.Downloads;
using DanStore.Core.Jobs;
using DanStore.Core.Library;
using DanStore.Core.Packages;
using DanStore.Core.Platform;
using DanStore.Core.Settings;
using DanStore.Core.Store;

namespace DanStore.Tests;

/// <summary>
/// Installing from a bundle downloads only the parts this PC needs, and
/// anything that doesn't check out means downloading the whole bundle,
/// verified by its SHA-256 as before.
/// </summary>
public sealed class SlicingTests : IDisposable
{
    private static readonly TestSigner Signer = TestSigner.Create(TestPackages.Publisher);
    private static readonly Lazy<(byte[] Bundle, Dictionary<string, byte[]> Packages)> Sample = new(() => TestPackages.SampleBundle(Signer));
    private static readonly string[] PartsFor125 = ["Notes_scale-125.msix", "Notes_scale-150.msix", "Notes_x64.msix"];

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "danstore-tests", Guid.NewGuid().ToString("N"));

    public SlicingTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private sealed class QuietPlatform(Version os) : IPlatform
    {
        public string SystemArchitecture => "x64";
        public Version OsVersion => os;
        public string OsDescription => "Test";
        public bool IsElevated => false;
        public bool CanInstall => true;
        public string DeviceFamily => PcProfile.Desktop;
        public IReadOnlyList<InstalledDriver>? GetInstalledDrivers() => [];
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
        public Task<RepairResult> RepairAsync(IReadOnlyCollection<WindowsFix> fixes, CancellationToken ct) => Task.FromResult(new RepairResult(true, false, ""));
    }

    private sealed record Setup(InstallManager Manager, AppSettings Settings, FileServer Server, string Folder);

    private Setup Create(byte[] bundle, PackageSignatureVerifier? verifier = null, bool ranges = true, Version? os = null)
    {
        var server = new FileServer(bundle) { SupportsRanges = ranges };
        var paths = new AppPaths(_dir);
        var settings = new AppSettings();
        var platform = new QuietPlatform(os ?? new Version(10, 0, 22631, 0));
        var store = new StoreService(new StoreHttp(), platform, () => StoreMarket.UnitedStates);
        var manager = new InstallManager(store, platform, new Downloader(server), new LibraryStore(paths), () => settings, paths, a => a())
        {
            Slicer = new BundleSlicer(server, verifier ?? Signer.Verifier()),
            Device = () => new DeviceProfile("x64", [125], ["en-US"]),
        };
        return new Setup(manager, settings, server, Path.Combine(_dir, "Downloads", "9TEST"));
    }

    private static MsixSource Source(byte[] bundle, string version = "1.2.3.0")
    {
        var fullName = $"Contoso.Notes_{version}_neutral_~_8wekyb3d8bbwe";
        var main = new Fe3File { UpdateId = "u", RevisionNumber = "1", PackageFullName = fullName, Extension = "msixbundle", Size = bundle.Length, IsBundle = true };
        var plan = new InstallPlan(main, [], [], "x64", Convert.ToHexString(SHA256.HashData(bundle)).ToLowerInvariant());
        return new MsixSource("9TEST", "Notes", new CatalogProduct { ProductId = "9TEST", Title = "Notes" }, plan,
            new Dictionary<string, Uri> { [fullName] = new("https://cdn.test/notes.msixbundle") }, version);
    }

    private static InstallJob Job(JobKind kind = JobKind.Install) => new(new JobRequest { ProductId = "9TEST", Title = "Notes", Kind = kind });

    private static long DataOffset(byte[] zip, string name)
    {
        var tailStart = Math.Max(0, zip.Length - 65536);
        var end = ZipDirectory.ReadEnd(zip.AsSpan(tailStart), tailStart, zip.Length);
        var entry = ZipDirectory.ReadEntries(zip.AsSpan((int)end.CentralDirectoryOffset, (int)end.CentralDirectorySize), end).Single(e => e.Name == name);
        return entry.LocalHeaderOffset + ZipDirectory.LocalHeaderLength(zip.AsSpan((int)entry.LocalHeaderOffset), entry, checkName: true);
    }

    private static void AssertWholeBundle(Setup setup, InstallJob job, List<string> files, byte[] bundle)
    {
        Assert.Equal(["Contoso.Notes_1.2.3.0_neutral_~_8wekyb3d8bbwe.msixbundle"], files.Select(Path.GetFileName));
        Assert.Equal(bundle, File.ReadAllBytes(files[0]));
        Assert.Null(job.Slice);
        Assert.Null(job.SizeNote);
        foreach (var part in PartsFor125) Assert.False(File.Exists(Path.Combine(setup.Folder, part)), $"{part} was left behind");
    }

    [Fact]
    public async Task Only_the_parts_this_pc_needs_are_downloaded_and_checked()
    {
        var (bundle, packages) = Sample.Value;
        var setup = Create(bundle);
        var job = Job();
        var files = await setup.Manager.DownloadAsync(job, Source(bundle), setup.Folder, CancellationToken.None);

        // Resources first, the app last (Windows takes the last file as the package).
        Assert.Equal(PartsFor125, files.Select(Path.GetFileName));
        foreach (var file in files) Assert.Equal(packages[Path.GetFileName(file)], File.ReadAllBytes(file));
        var parts = PartsFor125.Sum(p => packages[p].Length);
        Assert.True(setup.Server.BytesServed <= parts + 65536, $"served {setup.Server.BytesServed:N0} of {bundle.Length:N0} for {parts:N0} of parts");
        Assert.NotNull(job.Slice);
        Assert.StartsWith("Only the parts this PC needs: ", job.SizeNote);
        Assert.Contains("(full package ", job.SizeNote);
    }

    [Fact]
    public async Task A_damaged_part_means_the_whole_bundle_checked_by_its_sha256()
    {
        var (bundle, _) = Sample.Value;
        var setup = Create(bundle);
        var x64 = DataOffset(bundle, "Notes_x64.msix");
        setup.Server.CorruptAt = x64 + 1000;
        var job = Job();
        var files = await setup.Manager.DownloadAsync(job, Source(bundle), setup.Folder, CancellationToken.None);
        AssertWholeBundle(setup, job, files, bundle);
        Assert.True(job.WholeBundle);
        // The part was downloaded (and damaged) first, then the whole bundle.
        Assert.Contains(setup.Server.Ranges, r => r.From == x64);
        Assert.True(setup.Server.BytesServed > bundle.Length, $"served {setup.Server.BytesServed:N0}");
    }

    [Fact]
    public async Task A_signature_that_isnt_microsofts_means_the_whole_bundle()
    {
        var (bundle, _) = Sample.Value;
        var setup = Create(bundle, verifier: PackageSignatureVerifier.Microsoft);
        var job = Job();
        var files = await setup.Manager.DownloadAsync(job, Source(bundle), setup.Folder, CancellationToken.None);
        AssertWholeBundle(setup, job, files, bundle);
    }

    [Fact]
    public async Task A_bundle_with_a_damaged_table_of_contents_means_the_whole_bundle()
    {
        var (bundle, _) = Sample.Value;
        var setup = Create(bundle);
        // The listing reads the manifest; only that first read is damaged.
        setup.Server.CorruptAt = DataOffset(bundle, "AppxMetadata/AppxBundleManifest.xml") + 10;
        var job = Job();
        var files = await setup.Manager.DownloadAsync(job, Source(bundle), setup.Folder, CancellationToken.None);
        AssertWholeBundle(setup, job, files, bundle);
        // Nothing was trusted from the damaged listing: no part was asked for.
        Assert.DoesNotContain(setup.Server.Ranges, r => r.From == DataOffset(bundle, "Notes_x64.msix"));
        Assert.False(job.WholeBundle);
    }

    [Fact]
    public async Task A_server_without_ranges_means_the_whole_bundle()
    {
        var (bundle, _) = Sample.Value;
        var setup = Create(bundle, ranges: false);
        var job = Job();
        var files = await setup.Manager.DownloadAsync(job, Source(bundle), setup.Folder, CancellationToken.None);
        AssertWholeBundle(setup, job, files, bundle);
    }

    [Fact]
    public async Task A_bundle_other_than_the_one_offered_is_not_taken_apart()
    {
        var (bundle, _) = Sample.Value;
        var setup = Create(bundle);
        var source = Source(bundle);
        // Windows Update says 1.2.4.0; the signed manifest says 1.2.3.0.
        var other = source with
        {
            Plan = source.Plan with { Main = source.Plan.Main with { PackageFullName = "Contoso.Notes_1.2.4.0_neutral_~_8wekyb3d8bbwe" } },
            Urls = new Dictionary<string, Uri> { ["Contoso.Notes_1.2.4.0_neutral_~_8wekyb3d8bbwe"] = new("https://cdn.test/notes.msixbundle") },
        };
        var job = Job();
        var files = await setup.Manager.DownloadAsync(job, other, setup.Folder, CancellationToken.None);
        Assert.Equal(["Contoso.Notes_1.2.4.0_neutral_~_8wekyb3d8bbwe.msixbundle"], files.Select(Path.GetFileName));
        Assert.Equal(bundle, File.ReadAllBytes(files[0]));
        Assert.Null(job.Slice);
    }

    [Fact]
    public async Task Keeping_installer_files_keeps_the_whole_bundle()
    {
        var (bundle, _) = Sample.Value;
        var setup = Create(bundle);
        setup.Settings.KeepInstallers = true;
        var job = Job();
        AssertWholeBundle(setup, job, await setup.Manager.DownloadAsync(job, Source(bundle), setup.Folder, CancellationToken.None), bundle);
    }

    [Fact]
    public async Task Download_installer_files_saves_the_whole_bundle()
    {
        var (bundle, _) = Sample.Value;
        var setup = Create(bundle);
        var job = Job(JobKind.Download);
        AssertWholeBundle(setup, job, await setup.Manager.DownloadAsync(job, Source(bundle), setup.Folder, CancellationToken.None), bundle);
    }

    [Fact]
    public async Task Windows_before_2004_gets_the_whole_bundle()
    {
        var (bundle, _) = Sample.Value;
        var setup = Create(bundle, os: new Version(10, 0, 18363, 0));
        var job = Job();
        AssertWholeBundle(setup, job, await setup.Manager.DownloadAsync(job, Source(bundle), setup.Folder, CancellationToken.None), bundle);
    }

    [Fact]
    public async Task Without_a_slicer_nothing_changes()
    {
        var (bundle, _) = Sample.Value;
        var server = new FileServer(bundle);
        var paths = new AppPaths(_dir);
        var settings = new AppSettings();
        var platform = new QuietPlatform(new Version(10, 0, 22631, 0));
        var manager = new InstallManager(new StoreService(new StoreHttp(), platform, () => StoreMarket.UnitedStates), platform, new Downloader(server), new LibraryStore(paths), () => settings, paths, a => a());
        var folder = Path.Combine(_dir, "Downloads", "9TEST");
        var files = await manager.DownloadAsync(Job(), Source(bundle), folder, CancellationToken.None);
        Assert.Equal(bundle, File.ReadAllBytes(Assert.Single(files)));
    }

    [Fact]
    public async Task A_retried_job_reuses_the_listing()
    {
        var (bundle, _) = Sample.Value;
        var setup = Create(bundle);
        await setup.Manager.DownloadAsync(Job(), Source(bundle), setup.Folder, CancellationToken.None);
        var listingRequests = setup.Server.Ranges.Count(r => r.To == bundle.Length - 1);
        await setup.Manager.DownloadAsync(Job(), Source(bundle), Path.Combine(_dir, "again"), CancellationToken.None);
        Assert.Equal(listingRequests, setup.Server.Ranges.Count(r => r.To == bundle.Length - 1));
    }
}
