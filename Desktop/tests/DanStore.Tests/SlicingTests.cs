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

        /// <summary>Families Windows installed from a whole bundle.</summary>
        public System.Collections.Concurrent.ConcurrentDictionary<string, bool> Bundles { get; } = new(StringComparer.OrdinalIgnoreCase);
        public bool IsInstalledAsBundle(string packageFamilyName) => Bundles.ContainsKey(packageFamilyName);

        /// <summary>The package file of each install Windows was asked for, in order.</summary>
        public System.Collections.Concurrent.ConcurrentQueue<string> Installed { get; } = new();
        /// <summary>Windows' answer to an install of this package file: null installs it.</summary>
        public Func<string, Exception?> Answer { get; set; } = _ => null;

        public Task InstallPackageAsync(string packagePath, IReadOnlyList<string> dependencyPaths, PackageInstallOptions options, InstallProgress progress, CancellationToken ct)
        {
            Installed.Enqueue(Path.GetFileName(packagePath));
            return Answer(packagePath) is { } refused ? Task.FromException(refused) : Task.CompletedTask;
        }
        public Task<int> RunInstallerAsync(string fileName, string? arguments, bool elevate, CancellationToken ct) => Task.FromResult(0);
        public Task UninstallAsync(InstalledApp app, CancellationToken ct) => Task.CompletedTask;
        public Task LaunchAsync(InstalledApp app) => Task.CompletedTask;
        public void OpenFolder(string path) { }
        public void OpenUri(string uri) { }
        public Task<IReadOnlyList<SystemCheckItem>> CheckAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<SystemCheckItem>>([]);
        public Task<RepairResult> RepairAsync(IReadOnlyCollection<WindowsFix> fixes, CancellationToken ct) => Task.FromResult(new RepairResult(true, false, ""));
    }

    /// <summary>Stands in for the Store's servers: every request to them is counted and refused.</summary>
    private sealed class NoStore : HttpMessageHandler
    {
        private int _calls;
        public int Calls => _calls;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref _calls);
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable));
        }
    }

    private sealed record Setup(InstallManager Manager, AppSettings Settings, FileServer Server, string Folder, NoStore Store, QuietPlatform Platform)
    {
        public string PlanKey => ResolvedPlanCache.Key("9TEST", StoreMarket.UnitedStates, "x64", Settings.PreferUserScope);
    }

    private Setup Create(byte[] bundle, PackageSignatureVerifier? verifier = null, bool ranges = true, Version? os = null)
    {
        var server = new FileServer(bundle) { SupportsRanges = ranges };
        var paths = new AppPaths(_dir);
        var settings = new AppSettings();
        var platform = new QuietPlatform(os ?? new Version(10, 0, 22631, 0));
        var storeServers = new NoStore();
        var store = new StoreService(new StoreHttp(storeServers), platform, () => StoreMarket.UnitedStates);
        var manager = new InstallManager(store, platform, new Downloader(server), new LibraryStore(paths), () => settings, paths, a => a())
        {
            Slicer = new BundleSlicer(server, verifier ?? Signer.Verifier()),
            Device = () => new DeviceProfile("x64", [125], ["en-US"]),
        };
        return new Setup(manager, settings, server, Path.Combine(_dir, "Downloads", "9TEST"), storeServers, platform);
    }

    private static readonly Uri BundleUrl = new("https://cdn.test/notes.msixbundle");

    /// <summary>The byte span each part for this PC occupies inside the bundle.</summary>
    private static List<(long From, long To)> PartSpans(byte[] bundle, Dictionary<string, byte[]> packages) =>
        PartsFor125.Select(p => (DataOffset(bundle, p), DataOffset(bundle, p) + packages[p].Length - 1)).ToList();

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
        Assert.Contains("(the whole app is ", job.SizeNote);
    }

    [Fact]
    public async Task A_bundle_whose_files_have_a_space_in_their_names_is_taken_apart_too()
    {
        // As ChatGPT Classic's: the manifest says "Big Notes_x64.msix", the zip "Big%20Notes_x64.msix".
        var (bundle, packages) = TestPackages.SampleBundle(Signer, files: "Big Notes");
        Assert.True(DataOffset(bundle, "Big%20Notes_x64.msix") > 0);
        var setup = Create(bundle);
        var job = Job();
        var files = await setup.Manager.DownloadAsync(job, Source(bundle), setup.Folder, CancellationToken.None);

        Assert.NotNull(job.Slice);
        Assert.Equal(["Big Notes_scale-125.msix", "Big Notes_scale-150.msix", "Big Notes_x64.msix"], files.Select(Path.GetFileName));
        foreach (var file in files) Assert.Equal(packages[Path.GetFileName(file)], File.ReadAllBytes(file));
    }

    [Fact]
    public async Task Two_files_with_one_name_once_decoded_mean_the_whole_bundle()
    {
        var bundle = await new BundleSlicer(new FileServer(Sample.Value.Bundle), Signer.Verifier()).ReadAsync(BundleUrl, Sample.Value.Bundle.Length, null, null, CancellationToken.None);
        var x64 = bundle.Entries["Notes_x64.msix"];
        var twice = bundle with { Entries = new Dictionary<string, ZipEntry>(bundle.Entries) { ["Notes%5Fx64.msix"] = x64 with { Name = "Notes%5Fx64.msix" } } };
        var device = new DeviceProfile("x64", [125], ["en-US"]);

        Assert.NotNull(BundleSlicer.Plan(bundle, device));
        Assert.Throws<PackageVerificationException>(() => BundleSlicer.Plan(twice, device));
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

    [Fact]
    public async Task Two_reads_of_one_bundle_at_once_share_one_set_of_requests()
    {
        var (bundle, _) = Sample.Value;
        var server = new FileServer(bundle);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        server.Hold = (_, _) => release.Task;
        using var slicer = new BundleSlicer(server, Signer.Verifier());

        var first = slicer.ReadAsync(BundleUrl, bundle.Length, "notes", null, CancellationToken.None);
        var second = slicer.ReadAsync(BundleUrl, bundle.Length, "notes", null, CancellationToken.None);
        Assert.Equal(1, server.Requests);
        release.SetResult();

        Assert.Same(await first, await second);
        var alone = new FileServer(bundle);
        using var once = new BundleSlicer(alone, Signer.Verifier());
        await once.ReadAsync(BundleUrl, bundle.Length, null, null, CancellationToken.None);
        Assert.Equal(alone.Requests, server.Requests);
    }

    [Fact]
    public async Task A_table_of_contents_request_that_gets_no_answer_is_raced_by_a_second_one()
    {
        var (bundle, _) = Sample.Value;
        var server = new FileServer(bundle);
        // The first request never answers (a slow server, a lost connection); the rest do.
        var stuck = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var asked = 0;
        server.Hold = (_, _) => Interlocked.Increment(ref asked) == 1 ? stuck.Task : Task.CompletedTask;
        using var slicer = new BundleSlicer(server, Signer.Verifier()) { HedgeDelay = TimeSpan.FromMilliseconds(200) };
        try
        {
            var read = await slicer.ReadAsync(BundleUrl, bundle.Length, null, null, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(20));
            Assert.Equal("Contoso.Notes", read.Manifest.Identity.Name);
        }
        finally
        {
            stuck.SetResult();
        }
    }

    [Fact]
    public async Task A_table_of_contents_read_torn_down_under_it_is_asked_for_again()
    {
        var (bundle, _) = Sample.Value;
        var server = new FileServer(bundle);
        var tearing = new TearsFirstAnswer(server);
        using var slicer = new BundleSlicer(tearing, Signer.Verifier());

        var read = await slicer.ReadAsync(BundleUrl, bundle.Length, null, null, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(20));

        Assert.Equal("Contoso.Notes", read.Manifest.Identity.Name);
        Assert.Equal(1, tearing.Torn);
        Assert.True(server.Requests >= 2, $"{server.Requests} requests");
    }

    [Fact]
    public async Task A_table_of_contents_read_torn_down_by_giving_up_stops_as_a_cancellation()
    {
        var (bundle, _) = Sample.Value;
        var server = new FileServer(bundle);
        using var giveUp = new CancellationTokenSource();
        // The caller gives up, and that tears the connection down under the read.
        var tearing = new TearsFirstAnswer(server, onTear: giveUp.Cancel);
        using var slicer = new BundleSlicer(tearing, Signer.Verifier());

        var stopped = await Record.ExceptionAsync(() => slicer.ReadAsync(BundleUrl, bundle.Length, null, null, giveUp.Token).WaitAsync(TimeSpan.FromSeconds(20)));

        Assert.IsAssignableFrom<OperationCanceledException>(stopped);
        Assert.Equal(1, tearing.Torn);
        Assert.Equal(1, server.Requests);
    }

    /// <summary>
    /// Tears the first answer's connection down under its first read, as
    /// SocketsHttpHandler does when a timeout fires just as the bytes arrive:
    /// the read throws ObjectDisposedException (NetworkStream).
    /// <paramref name="onTear"/> runs just before, as whatever fired would.
    /// </summary>
    private sealed class TearsFirstAnswer(HttpMessageHandler inner, Action? onTear = null) : DelegatingHandler(inner)
    {
        private int _torn;
        public int Torn => Volatile.Read(ref _torn);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var response = await base.SendAsync(request, ct);
            if (Interlocked.Exchange(ref _torn, 1) != 0) return response;
            var torn = new StreamContent(new TornStream(onTear));
            foreach (var header in response.Content.Headers) torn.Headers.TryAddWithoutValidation(header.Key, header.Value);
            response.Content = torn;
            return response;
        }

        private sealed class TornStream(Action? onTear) : Stream
        {
            public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
            {
                onTear?.Invoke();
                return ValueTask.FromException<int>(new ObjectDisposedException("System.Net.Sockets.NetworkStream"));
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                onTear?.Invoke();
                throw new ObjectDisposedException("System.Net.Sockets.NetworkStream");
            }
            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }
    }

    [Fact]
    public async Task Giving_up_on_a_shared_read_leaves_it_going_for_the_other_reader()
    {
        var (bundle, _) = Sample.Value;
        var server = new FileServer(bundle);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        server.Hold = (_, _) => release.Task;
        using var slicer = new BundleSlicer(server, Signer.Verifier());
        using var cts = new CancellationTokenSource();

        var givesUp = slicer.ReadAsync(BundleUrl, bundle.Length, "notes", null, cts.Token);
        var waits = slicer.ReadAsync(BundleUrl, bundle.Length, "notes", null, CancellationToken.None);
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => givesUp);
        release.SetResult();

        Assert.Equal("Contoso.Notes", (await waits).Manifest.Identity.Name);
    }

    [Fact]
    public async Task A_table_of_contents_read_ahead_lets_the_install_ask_only_for_the_parts()
    {
        var (bundle, packages) = Sample.Value;
        var setup = Create(bundle);
        await setup.Manager.ReadBundleAheadAsync(Source(bundle));
        var readAhead = setup.Server.Ranges.Count;
        Assert.True(readAhead > 0, "nothing was read ahead");

        var files = await setup.Manager.DownloadAsync(Job(), Source(bundle), setup.Folder, CancellationToken.None);

        Assert.Equal(PartsFor125, files.Select(Path.GetFileName));
        var spans = PartSpans(bundle, packages);
        foreach (var (from, to) in setup.Server.Ranges.Skip(readAhead))
            Assert.True(spans.Any(s => from >= s.From && to <= s.To), $"bytes {from}-{to} aren't part of a part for this PC");
    }

    [Fact]
    public async Task Installing_while_the_read_ahead_is_on_its_way_waits_for_it_instead_of_reading_again()
    {
        var (bundle, packages) = Sample.Value;
        var setup = Create(bundle);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tail = Math.Max(0, bundle.Length - 65536);
        setup.Server.Hold = (from, _) => from == tail ? release.Task : Task.CompletedTask;

        var ahead = setup.Manager.ReadBundleAheadAsync(Source(bundle));
        var job = Job();
        var download = setup.Manager.DownloadAsync(job, Source(bundle), setup.Folder, CancellationToken.None);
        release.SetResult();
        await ahead;
        var files = await download;

        Assert.Equal(PartsFor125, files.Select(Path.GetFileName));
        Assert.Equal(1, setup.Server.Ranges.Count(r => r.From == tail));
        foreach (var file in files) Assert.Equal(packages[Path.GetFileName(file)], File.ReadAllBytes(file));
    }

    [Fact]
    public async Task A_failed_read_ahead_is_quiet_and_the_install_reads_it_again()
    {
        var (bundle, _) = Sample.Value;
        var setup = Create(bundle);
        // Only the first read of the manifest is damaged: the one read ahead.
        setup.Server.CorruptAt = DataOffset(bundle, "AppxMetadata/AppxBundleManifest.xml") + 10;
        await setup.Manager.ReadBundleAheadAsync(Source(bundle));

        var job = Job();
        var files = await setup.Manager.DownloadAsync(job, Source(bundle), setup.Folder, CancellationToken.None);

        Assert.Equal(PartsFor125, files.Select(Path.GetFileName));
        Assert.NotNull(job.Slice);
    }

    [Fact]
    public async Task Nothing_is_read_ahead_when_the_whole_bundle_is_downloaded_anyway()
    {
        var (bundle, _) = Sample.Value;
        var setup = Create(bundle);
        setup.Settings.KeepInstallers = true;
        await setup.Manager.ReadBundleAheadAsync(Source(bundle));
        Assert.Equal(0, setup.Server.Requests);
    }

    [Fact]
    public async Task The_size_for_this_pc_comes_from_the_plan_install_uses_without_asking_the_store_again()
    {
        var (bundle, packages) = Sample.Value;
        var setup = Create(bundle);
        await setup.Manager.Plans.GetAsync(setup.PlanKey, _ => Task.FromResult<InstallSource>(Source(bundle)), CancellationToken.None);

        var sizes = await setup.Manager.MeasureAsync("9TEST", CancellationToken.None);

        Assert.NotNull(sizes);
        Assert.Equal(PartsFor125.Sum(p => (long)packages[p].Length), sizes.ThisPc);
        Assert.Equal(bundle.Length, sizes.Full);
        Assert.Equal(0, setup.Store.Calls);
    }

    // ---- Apps Windows installed from a whole bundle ----
    // Windows refuses an update made of a bundle's parts for an app it installed
    // from the whole bundle (0x80073CF3, seen on a real PC and on CI). An app
    // installed from parts takes updates either way, whole bundles included.

    private const string Family = "Contoso.Notes_8wekyb3d8bbwe";

    [Fact]
    public async Task An_app_windows_installed_from_a_whole_bundle_is_updated_with_the_whole_bundle()
    {
        var (bundle, _) = Sample.Value;
        var setup = Create(bundle);
        setup.Platform.Bundles[Family] = true;
        var job = Job(JobKind.Update);

        var files = await setup.Manager.DownloadAsync(job, Source(bundle), setup.Folder, CancellationToken.None);

        AssertWholeBundle(setup, job, files, bundle);
        // Chosen before downloading, not after parts failed.
        Assert.False(job.WholeBundle);
    }

    [Fact]
    public async Task An_app_installed_from_parts_is_updated_with_parts()
    {
        var (bundle, _) = Sample.Value;
        var setup = Create(bundle);
        setup.Platform.Bundles["Contoso.Other_8wekyb3d8bbwe"] = true;

        var files = await setup.Manager.DownloadAsync(Job(JobKind.Update), Source(bundle), setup.Folder, CancellationToken.None);

        Assert.Equal(PartsFor125, files.Select(Path.GetFileName));
    }

    [Fact]
    public async Task An_app_windows_installed_from_a_whole_bundle_is_not_read_ahead_and_measures_as_the_whole_bundle()
    {
        var (bundle, _) = Sample.Value;
        var setup = Create(bundle);
        setup.Platform.Bundles[Family] = true;

        await setup.Manager.ReadBundleAheadAsync(Source(bundle));
        Assert.Equal(0, setup.Server.Requests);

        await setup.Manager.Plans.GetAsync(setup.PlanKey, _ => Task.FromResult<InstallSource>(Source(bundle)), CancellationToken.None);
        var sizes = await setup.Manager.MeasureAsync("9TEST", CancellationToken.None);
        Assert.NotNull(sizes);
        Assert.Equal(bundle.Length, sizes.ThisPc);
        Assert.Equal(bundle.Length, sizes.Full);
        Assert.Equal(0, setup.Server.Requests);
    }

    [Fact]
    public async Task Parts_windows_refuses_are_installed_as_the_whole_bundle_before_every_framework_is_tried()
    {
        var (bundle, _) = Sample.Value;
        var setup = Create(bundle);
        await setup.Manager.Plans.GetAsync(setup.PlanKey, _ => Task.FromResult<InstallSource>(Source(bundle)), CancellationToken.None);
        // Windows takes the whole bundle and refuses the parts with the error that
        // also means "a framework is missing". Every framework would mean asking the
        // Store for a new plan, and these Store servers answer nothing.
        setup.Platform.Answer = path => path.EndsWith(".msixbundle", StringComparison.OrdinalIgnoreCase)
            ? null
            : InstallFailedException.FromDeployment(unchecked((int)0x80073CF3), "Package failed updates, dependency or conflict validation.");
        var done = new TaskCompletionSource<InstallJob>(TaskCreationOptions.RunContinuationsAsynchronously);
        setup.Manager.JobFinished += j => done.TrySetResult(j);

        setup.Manager.Enqueue(new JobRequest { ProductId = "9TEST", Title = "Notes", Kind = JobKind.Update });
        var job = await done.Task.WaitAsync(TimeSpan.FromSeconds(60));

        Assert.True(job.State == JobState.Completed, $"{job.State}: {job.StatusText} (Windows was asked for: {string.Join(", ", setup.Platform.Installed)})");
        Assert.Equal(["Notes_x64.msix", "Contoso.Notes_1.2.3.0_neutral_~_8wekyb3d8bbwe.msixbundle"], setup.Platform.Installed);
    }
}
