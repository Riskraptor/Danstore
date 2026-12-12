using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using DanStore.Core.Downloads;
using DanStore.Core.Jobs;
using DanStore.Core.Library;
using DanStore.Core.Platform;
using DanStore.Core.Settings;
using DanStore.Core.Store;

namespace DanStore.Tests;

/// <summary>What happens when Windows, the network or the certificates aren't as they should be.</summary>
public sealed class ReliabilityTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("danstore-rel-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); }
        catch (IOException) { }
    }

    // ---- Windows' deployment errors ----

    [Theory]
    [InlineData(0x80073D0A, Remedy.Repair, WindowsFix.Firewall)]
    [InlineData(0x80073CFF, Remedy.Repair, WindowsFix.AppInstallPolicy)]
    [InlineData(0x80073D01, Remedy.Repair, WindowsFix.AppInstallPolicy)]
    [InlineData(0x80070422, Remedy.CheckWindows, null)]
    [InlineData(0x80073CF6, Remedy.CheckWindows, null)]
    [InlineData(0x80073CF3, Remedy.AllFrameworks, null)]
    [InlineData(0x80073CF0, Remedy.Redownload, null)]
    [InlineData(0x80073D06, Remedy.AlreadyNewer, null)]
    [InlineData(0x80073D02, Remedy.WaitAndRetry, null)]
    [InlineData(0x80073D00, Remedy.WaitAndRetry, null)]
    [InlineData(0x80073CF4, Remedy.None, null)]
    [InlineData(0x80073D10, Remedy.None, null)]
    public void Deployment_errors_carry_the_right_remedy(uint hresult, Remedy remedy, WindowsFix? fix)
    {
        var d = DeploymentErrors.Describe(unchecked((int)hresult));
        Assert.Equal(remedy, d.Remedy);
        Assert.Equal(fix, d.Fix);
        Assert.DoesNotContain("0x", d.Message);
    }

    [Fact]
    public void Deployment_errors_say_what_they_mean()
    {
        Assert.Contains("Firewall", DeploymentErrors.Describe(unchecked((int)0x80073D0A)).Message);
        Assert.Contains("space", DeploymentErrors.Describe(unchecked((int)0x80073CF4)).Message);
        Assert.Contains("cancelled", DeploymentErrors.Describe(DeploymentErrors.Cancelled).Message);
        // Unknown codes, and Windows' own words, go to the log and the details, never the message.
        var unknown = DeploymentErrors.Describe(unchecked((int)0x80073D99), "Something odd happened.\r\nMore detail here.");
        Assert.Equal("Windows couldn't install the app.", unknown.Message);
        Assert.Equal("Windows couldn't install the app.",
            DeploymentErrors.Describe(unchecked((int)0x80073CF9), "Deployment of package failed. See http://go.microsoft.com/fwlink/?LinkId=235160 for help.").Message);
        var e = InstallFailedException.FromDeployment(unchecked((int)0x80073D0A), null);
        Assert.Equal(Remedy.Repair, e.Remedy);
        Assert.Equal(WindowsFix.Firewall, e.Fix);
        Assert.Equal(unchecked((int)0x80073D0A), e.Code);
        var said = InstallFailedException.FromDeployment(unchecked((int)0x80073CF9), "Deployment of package failed. See http://go.microsoft.com/fwlink/?LinkId=235160 for help.");
        Assert.True(said.FromWindows);
        Assert.Equal("Deployment of package failed.", said.WindowsText);
        Assert.DoesNotContain("Windows said", said.Message);
    }

    // ---- Hosts file ----

    private const string Hosts =
        "# Copyright (c) 1993-2009 Microsoft Corp.\r\n" +
        "127.0.0.1 localhost\r\n" +
        "0.0.0.0 vortex.data.microsoft.com\r\n" +
        "0.0.0.0 fe3cr.delivery.mp.microsoft.com # blocked by a tweak\r\n" +
        "0.0.0.0\tdisplaycatalog.mp.microsoft.com settings-win.data.microsoft.com\r\n";

    [Fact]
    public void Hosts_file_entries_for_store_servers_are_found()
    {
        var found = HostsFile.FindEntries(Hosts, HostsFile.StoreHosts);
        Assert.Equal(["fe3cr.delivery.mp.microsoft.com", "displaycatalog.mp.microsoft.com"], found.Select(f => f.Host));
        Assert.All(found, f => Assert.Equal("0.0.0.0", f.Address));
        Assert.Empty(HostsFile.FindEntries("# 0.0.0.0 fe3cr.delivery.mp.microsoft.com\n", HostsFile.StoreHosts));
    }

    [Fact]
    public void Unblocking_removes_only_store_servers_and_keeps_the_rest()
    {
        var updated = HostsFile.Unblock(Hosts, HostsFile.StoreHosts)!;
        Assert.Empty(HostsFile.FindEntries(updated, HostsFile.StoreHosts));
        // Telemetry blocks the user chose stay; line endings stay Windows-style.
        Assert.Contains("0.0.0.0 vortex.data.microsoft.com\r\n", updated);
        Assert.Contains("0.0.0.0 settings-win.data.microsoft.com", updated);
        Assert.Contains("127.0.0.1 localhost", updated);
        Assert.Contains("# Unblocked by DanStore: 0.0.0.0 fe3cr.delivery.mp.microsoft.com", updated);
        Assert.DoesNotContain("\n\n", updated.Replace("\r\n", "\n"));
        Assert.Null(HostsFile.Unblock(updated, HostsFile.StoreHosts));
        Assert.Null(HostsFile.Unblock("127.0.0.1 localhost\n", HostsFile.StoreHosts));
    }

    [Fact]
    public void Sinkhole_addresses_are_recognised()
    {
        Assert.True(HostsFile.IsSinkhole(IPAddress.Parse("0.0.0.0")));
        Assert.True(HostsFile.IsSinkhole(IPAddress.Parse("127.0.0.1")));
        Assert.True(HostsFile.IsSinkhole(IPAddress.Parse("::1")));
        Assert.True(HostsFile.IsSinkhole(IPAddress.Parse("::")));
        Assert.False(HostsFile.IsSinkhole(IPAddress.Parse("23.45.67.89")));
    }

    // ---- Network check ----

    private sealed class DateServer(DateTimeOffset date, Exception? fail = null, Func<HttpRequestMessage, int, bool>? failWhen = null) : HttpMessageHandler
    {
        public int Requests;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var n = Interlocked.Increment(ref Requests);
            if (fail is not null && (failWhen is null || failWhen(request, n))) throw fail;
            var response = new HttpResponseMessage(HttpStatusCode.NotFound);
            response.Headers.Date = date;
            return Task.FromResult(response);
        }
    }

    private static Func<string, CancellationToken, Task<IPAddress[]>> Resolve(Func<string, IPAddress[]?> answer) => (host, _) =>
        answer(host) is { } a ? Task.FromResult(a) : Task.FromException<IPAddress[]>(new System.Net.Sockets.SocketException(11001));

    [Fact]
    public async Task Network_check_passes_on_a_healthy_connection()
    {
        var now = DateTime.UtcNow;
        var check = new NetworkCheck(new DateServer(now), Resolve(_ => [IPAddress.Parse("23.45.67.89")]), () => "127.0.0.1 localhost", () => now);
        var items = await check.RunAsync(CancellationToken.None);
        Assert.All(items, i => Assert.Equal(CheckStatus.Ok, i.Status));
        Assert.Contains(items, i => i.Title == "Clock");
    }

    [Fact]
    public async Task Network_check_offers_to_unblock_the_hosts_file()
    {
        var check = new NetworkCheck(new DateServer(DateTimeOffset.UtcNow),
            Resolve(h => h.StartsWith("fe3cr", StringComparison.Ordinal) ? [IPAddress.Any] : [IPAddress.Parse("23.45.67.89")]),
            () => "0.0.0.0 fe3cr.delivery.mp.microsoft.com\n");
        var lookup = (await check.RunAsync(CancellationToken.None))[0];
        Assert.Equal(CheckStatus.Problem, lookup.Status);
        Assert.Equal(WindowsFix.HostsFile, lookup.Fix);
        Assert.Contains("fe3cr.delivery.mp.microsoft.com", lookup.Detail);
        Assert.Equal((lookup.Detail, (WindowsFix?)WindowsFix.HostsFile), await check.ExplainAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Network_check_names_a_dns_filter_it_cant_fix()
    {
        var check = new NetworkCheck(new DateServer(DateTimeOffset.UtcNow),
            Resolve(h => h.Contains("delivery", StringComparison.Ordinal) ? [IPAddress.Any] : [IPAddress.Parse("23.45.67.89")]),
            () => null);
        var lookup = (await check.RunAsync(CancellationToken.None))[0];
        Assert.Equal(CheckStatus.Problem, lookup.Status);
        Assert.Null(lookup.Fix);
        Assert.Contains("Pi-hole", lookup.Detail);
    }

    [Fact]
    public async Task Network_check_spots_no_internet()
    {
        var server = new DateServer(DateTimeOffset.UtcNow);
        var check = new NetworkCheck(server, Resolve(_ => null), () => null);
        var items = await check.RunAsync(CancellationToken.None);
        Assert.Single(items);
        Assert.Contains("internet", items[0].Detail);
        Assert.Equal(0, server.Requests);
    }

    [Fact]
    public async Task Network_check_spots_a_wrong_clock()
    {
        var now = DateTime.UtcNow;
        var check = new NetworkCheck(new DateServer(now.AddDays(-3)), Resolve(_ => [IPAddress.Parse("23.45.67.89")]), () => null, () => now);
        var clock = (await check.RunAsync(CancellationToken.None)).Single(i => i.Title == "Clock");
        Assert.Equal(CheckStatus.Problem, clock.Status);
        Assert.Contains("3 days ahead", clock.Detail);
    }

    [Fact]
    public async Task Network_check_reports_failed_secure_connections()
    {
        var tls = new HttpRequestException("SSL failed", new System.Security.Authentication.AuthenticationException("The remote certificate is invalid"));
        var check = new NetworkCheck(new DateServer(DateTimeOffset.UtcNow, tls), Resolve(_ => [IPAddress.Parse("23.45.67.89")]), () => null);
        var connection = (await check.RunAsync(CancellationToken.None)).Single(i => i.Title == "Connection to Microsoft");
        Assert.Equal(CheckStatus.Problem, connection.Status);
        Assert.Contains("secure connection failed", connection.Detail);
        Assert.Contains("root certificates", connection.Detail);
    }

    [Fact]
    public async Task Network_check_tries_a_slow_server_twice()
    {
        // fe3cr times out once, then answers.
        var timeouts = 0;
        var server = new DateServer(DateTimeOffset.UtcNow, new TaskCanceledException("slow"),
            (r, _) => r.RequestUri!.Host.StartsWith("fe3cr", StringComparison.Ordinal) && Interlocked.Increment(ref timeouts) == 1);
        var check = new NetworkCheck(server, Resolve(_ => [IPAddress.Parse("23.45.67.89")]), () => null);
        var connection = (await check.RunAsync(CancellationToken.None)).Single(i => i.Title == "Connection to Microsoft");
        Assert.Equal(CheckStatus.Ok, connection.Status);
        Assert.Equal(2, timeouts);
    }

    [Fact]
    public async Task Network_check_calls_one_unreachable_server_a_warning_and_all_a_problem()
    {
        var one = new DateServer(DateTimeOffset.UtcNow, new HttpRequestException("Connection reset"),
            (r, _) => r.RequestUri!.Host.StartsWith("fe3cr", StringComparison.Ordinal));
        var check = new NetworkCheck(one, Resolve(_ => [IPAddress.Parse("23.45.67.89")]), () => null);
        var connection = (await check.RunAsync(CancellationToken.None)).Single(i => i.Title == "Connection to Microsoft");
        Assert.Equal(CheckStatus.Warning, connection.Status);
        Assert.Contains("fe3cr", connection.Detail);

        var all = new DateServer(DateTimeOffset.UtcNow, new HttpRequestException("Connection reset"));
        check = new NetworkCheck(all, Resolve(_ => [IPAddress.Parse("23.45.67.89")]), () => null);
        connection = (await check.RunAsync(CancellationToken.None)).Single(i => i.Title == "Connection to Microsoft");
        Assert.Equal(CheckStatus.Problem, connection.Status);
    }

    // ---- Certificates on a PC whose root store went stale ----

    [Fact]
    public void Public_roots_are_bundled() => Assert.True(RootTrust.PublicCount >= 100, $"{RootTrust.PublicCount} roots");

    [Fact]
    public void Bundled_roots_anchor_only_real_chains()
    {
        using var rootKey = RSA.Create(2048);
        var rootRequest = new CertificateRequest("CN=Test Root", rootKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        rootRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        rootRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
        using var root = rootRequest.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-90), DateTimeOffset.UtcNow.AddYears(5));

        X509Certificate2 Leaf(DateTimeOffset from, DateTimeOffset to)
        {
            using var key = RSA.Create(2048);
            var request = new CertificateRequest("CN=cdn.example.com", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            return request.Create(root, from, to, RandomNumberGenerator.GetBytes(8));
        }

        using var good = Leaf(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
        using var expired = Leaf(DateTimeOffset.UtcNow.AddDays(-30), DateTimeOffset.UtcNow.AddDays(-1));
        var anchors = new X509Certificate2Collection { root };
        Assert.True(RootTrust.ChainsTo(good, null, anchors));
        Assert.False(RootTrust.ChainsTo(expired, null, anchors));
        Assert.False(RootTrust.ChainsTo(good, null, []));
        // A test root isn't in the bundle, so the real validator still refuses it.
        Assert.False(RootTrust.Validate(this, good, null, System.Net.Security.SslPolicyErrors.RemoteCertificateChainErrors));
    }

    // ---- Install manager remedies ----

    private sealed class FakePlatform : IPlatform
    {
        public Queue<Exception> InstallFailures { get; } = new();
        public List<IReadOnlyCollection<WindowsFix>> Repairs { get; } = [];
        public RepairResult RepairOutcome { get; set; } = new(true, false, "Fixed.");
        public List<SystemCheckItem> Problems { get; } = [];
        public int Installs;

        public string SystemArchitecture => "x64";
        public Version OsVersion { get; } = new(10, 0, 22631, 0);
        public string OsDescription => "Test";
        public bool IsElevated => false;
        public bool CanInstall => true;
        public string DeviceFamily => PcProfile.Desktop;
        public List<InstalledDriver>? Drivers { get; set; } = [];
        public IReadOnlyList<InstalledDriver>? GetInstalledDrivers() => Drivers;
        public Task<IReadOnlyList<InstalledApp>> GetInstalledAppsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<InstalledApp>>([]);
        public Version? GetFrameworkVersion(string identityName, string architecture) => null;
        public Version? GetPackageVersion(string packageFamilyName) => null;

        /// <summary>When set, installs wait here (as if Windows were busy) until it completes.</summary>
        public TaskCompletionSource? Gate { get; set; }
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task InstallPackageAsync(string packagePath, IReadOnlyList<string> dependencyPaths, PackageInstallOptions options, InstallProgress progress, CancellationToken ct)
        {
            Interlocked.Increment(ref Installs);
            Started.TrySetResult();
            if (Gate is { } gate) await gate.Task.ConfigureAwait(false);
            if (InstallFailures.TryDequeue(out var failure)) throw failure;
            progress(1);
        }

        public Task<int> RunInstallerAsync(string fileName, string? arguments, bool elevate, CancellationToken ct) => Task.FromResult(0);
        public Task UninstallAsync(InstalledApp app, CancellationToken ct) => Task.CompletedTask;
        public Task LaunchAsync(InstalledApp app) => Task.CompletedTask;
        public void OpenFolder(string path) { }
        public void OpenUri(string uri) { }
        public Task<IReadOnlyList<SystemCheckItem>> CheckAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<SystemCheckItem>>(Problems.ToList());

        public Task<RepairResult> RepairAsync(IReadOnlyCollection<WindowsFix> fixes, CancellationToken ct)
        {
            lock (Repairs) Repairs.Add(fixes.ToList());
            return Task.FromResult(RepairOutcome);
        }
    }

    private (InstallManager Manager, AppSettings Settings) Manager(FakePlatform platform)
    {
        var paths = new AppPaths(_dir);
        var settings = new AppSettings();
        var store = new StoreService(new StoreHttp(), platform, () => StoreMarket.UnitedStates);
        var manager = new InstallManager(store, platform, new Downloader(), new LibraryStore(paths), () => settings, paths, a => a())
        {
            BusyRetryDelay = TimeSpan.FromMilliseconds(10),
            Network = new NetworkCheck(resolve: Resolve(_ => [IPAddress.Parse("23.45.67.89")]), readHosts: () => null),
        };
        return (manager, settings);
    }

    private static async Task<InstallJob> RunToEndAsync(InstallManager manager, JobRequest request)
    {
        var done = new TaskCompletionSource<InstallJob>(TaskCreationOptions.RunContinuationsAsynchronously);
        manager.JobFinished += j => done.TrySetResult(j);
        manager.Enqueue(request);
        return await done.Task.WaitAsync(TimeSpan.FromSeconds(20));
    }

    private JobRequest LocalPackage(string name = "sample")
    {
        var path = Path.Combine(_dir, name + ".msix");
        File.WriteAllText(path, "package");
        return new() { Title = name, Kind = JobKind.LocalPackage, LocalPath = path };
    }

    [Fact]
    public async Task A_turned_off_firewall_is_fixed_and_the_install_retried()
    {
        var platform = new FakePlatform();
        platform.InstallFailures.Enqueue(InstallFailedException.FromDeployment(unchecked((int)0x80073D0A), null));
        var job = await RunToEndAsync(Manager(platform).Manager, LocalPackage());
        Assert.Equal(JobState.Completed, job.State);
        Assert.Equal(2, platform.Installs);
        Assert.Equal([WindowsFix.Firewall], Assert.Single(platform.Repairs));
    }

    [Fact]
    public async Task Other_install_blockers_are_fixed_in_the_same_prompt()
    {
        var platform = new FakePlatform();
        platform.Problems.Add(new SystemCheckItem("App install services", CheckStatus.Problem, "off", WindowsFix.AppServices));
        platform.Problems.Add(new SystemCheckItem("Hosts file", CheckStatus.Problem, "blocks", WindowsFix.HostsFile));
        platform.InstallFailures.Enqueue(InstallFailedException.FromDeployment(unchecked((int)0x80073D0A), null));
        var job = await RunToEndAsync(Manager(platform).Manager, LocalPackage());
        Assert.Equal(JobState.Completed, job.State);
        Assert.Equal([WindowsFix.Firewall, WindowsFix.AppServices], Assert.Single(platform.Repairs));
    }

    [Fact]
    public async Task A_repair_is_tried_once_not_forever()
    {
        var platform = new FakePlatform();
        for (var i = 0; i < 5; i++) platform.InstallFailures.Enqueue(InstallFailedException.FromDeployment(unchecked((int)0x80073D0A), null));
        var job = await RunToEndAsync(Manager(platform).Manager, LocalPackage());
        Assert.Equal(JobState.Failed, job.State);
        Assert.Equal(2, platform.Installs);
        Assert.Single(platform.Repairs);
        Assert.Contains("Firewall", job.Error);
    }

    [Fact]
    public async Task Without_automatic_repair_the_job_offers_fix_and_retry()
    {
        var platform = new FakePlatform();
        platform.InstallFailures.Enqueue(InstallFailedException.FromDeployment(unchecked((int)0x80073D0A), null));
        var (manager, settings) = Manager(platform);
        settings.RepairWindowsAutomatically = false;
        var job = await RunToEndAsync(manager, LocalPackage());
        Assert.Equal(JobState.Failed, job.State);
        Assert.True(job.CanFix);
        Assert.Equal([WindowsFix.Firewall], job.Fixes);
        Assert.Empty(platform.Repairs);

        var again = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        manager.JobFinished += j => { if (j.State == JobState.Completed) again.TrySetResult(); };
        var result = await manager.RepairAndRetryAsync(job);
        Assert.True(result.Succeeded);
        await again.Task.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(JobState.Completed, job.State);
        Assert.Null(job.Fixes);
    }

    [Fact]
    public async Task A_repair_that_needs_a_restart_says_so()
    {
        var platform = new FakePlatform { RepairOutcome = new RepairResult(true, true, "Turned it back on. Restart your PC to finish.") };
        platform.InstallFailures.Enqueue(InstallFailedException.FromDeployment(unchecked((int)0x80073D0A), null));
        var job = await RunToEndAsync(Manager(platform).Manager, LocalPackage());
        Assert.Equal(JobState.Failed, job.State);
        Assert.Contains("Restart your PC, then try again", job.Error);
        Assert.Equal(1, platform.Installs);
    }

    [Theory]
    [InlineData(true, true, "Turned Windows Firewall, Base Filtering Engine back on. Restart your PC to finish.",
        "Restart your PC, then try again.", "Turned Windows Firewall, Base Filtering Engine back on.")]
    [InlineData(true, true, "Fixed. Restart your PC to finish.",
        "Restart your PC, then try again.", "DanStore fixed what stopped the install, but Windows needs a restart first.")]
    [InlineData(false, false, "Turned Windows Firewall back on. Windows Installer: Windows didn't allow the change.",
        "Couldn't turn everything back on.", "Turned Windows Firewall back on. Windows Installer: Windows didn't allow the change.")]
    [InlineData(false, false, "The administrator prompt was declined, so nothing was changed.",
        "Couldn't turn everything back on.", "The administrator prompt was declined, so nothing was changed.")]
    public async Task Fix_and_retry_that_doesnt_get_going_leads_with_what_to_do(bool ok, bool restart, string message, string headline, string rest)
    {
        var platform = new FakePlatform();
        platform.InstallFailures.Enqueue(InstallFailedException.FromDeployment(unchecked((int)0x80073D0A), null));
        var (manager, settings) = Manager(platform);
        settings.RepairWindowsAutomatically = false;
        var job = await RunToEndAsync(manager, LocalPackage());
        platform.RepairOutcome = new RepairResult(ok, restart, message);

        await manager.RepairAndRetryAsync(job);

        Assert.Equal(JobState.Failed, job.State);
        Assert.Equal(headline, job.ErrorHeadline);
        Assert.Equal(rest, job.ErrorMore);
        Assert.Equal(job.Error, job.StatusText);
        Assert.True(job.CanFix);
    }

    [Fact]
    public async Task A_declined_repair_explains_and_keeps_the_fix_button()
    {
        var platform = new FakePlatform { RepairOutcome = new RepairResult(false, false, "The administrator prompt was declined, so nothing was changed.") };
        platform.InstallFailures.Enqueue(InstallFailedException.FromDeployment(unchecked((int)0x80073D0A), null));
        var job = await RunToEndAsync(Manager(platform).Manager, LocalPackage());
        Assert.Equal(JobState.Failed, job.State);
        Assert.Contains("declined", job.Error);
        Assert.True(job.CanFix);
    }

    [Fact]
    public async Task A_busy_windows_is_waited_for()
    {
        var platform = new FakePlatform();
        platform.InstallFailures.Enqueue(InstallFailedException.FromDeployment(unchecked((int)0x80073D00), null));
        platform.InstallFailures.Enqueue(InstallFailedException.FromDeployment(unchecked((int)0x80073D02), null));
        var job = await RunToEndAsync(Manager(platform).Manager, LocalPackage());
        Assert.Equal(JobState.Completed, job.State);
        Assert.Equal(3, platform.Installs);
        Assert.Empty(platform.Repairs);
    }

    [Fact]
    public async Task A_service_error_with_nothing_to_fix_fails_plainly()
    {
        var platform = new FakePlatform();
        platform.InstallFailures.Enqueue(InstallFailedException.FromDeployment(unchecked((int)0x80070422), null));
        var job = await RunToEndAsync(Manager(platform).Manager, LocalPackage());
        Assert.Equal(JobState.Failed, job.State);
        Assert.False(job.CanFix);
        Assert.Empty(platform.Repairs);
        Assert.Contains("service", job.Error);
    }

    // ---- Frameworks when the catalog describes another version ----

    [Fact]
    public void A_held_update_only_moves_up_and_is_kept()
    {
        var paths = new AppPaths(_dir);
        var library = new LibraryStore(paths);
        library.HoldUpdate("9N0DX20HK701", new Version(1, 25, 3131, 0));
        library.HoldUpdate("9N0DX20HK701", new Version(1, 20));
        Assert.Equal(new Version(1, 25, 3131, 0), new LibraryStore(paths).HeldUpdate("9N0DX20HK701"));
        Assert.Null(library.HeldUpdate("9NBLGGH4R32N"));

        // After a week it's offered again, in case Windows Update now has it.
        var data = JsonFile.Load(paths.LibraryFile, DanStore.Core.Serialization.CoreJson.Default.LibraryData, () => new LibraryData());
        data.HeldUpdates["9N0DX20HK701"].HeldUtc = DateTime.UtcNow - LibraryStore.HoldFor - TimeSpan.FromHours(1);
        JsonFile.Save(paths.LibraryFile, data, DanStore.Core.Serialization.CoreJson.Default.LibraryData);
        Assert.Null(new LibraryStore(paths).HeldUpdate("9N0DX20HK701"));
    }

    // ---- Surviving a restart ----

    private string QueueFile => Path.Combine(_dir, "jobs.json");

    private void SaveQueue(params SavedJob[] jobs) =>
        JsonFile.Save(QueueFile, new SavedQueue { Jobs = [.. jobs] }, DanStore.Core.Serialization.CoreJson.Default.SavedQueue);


    [Fact]
    public void Paused_and_finished_jobs_come_back_as_they_were()
    {
        SaveQueue(
            new SavedJob { Request = new() { Title = "Old", ProductId = "9OLD" }, State = JobState.Completed, StatusText = "Installed", FinishedAt = DateTime.Now.AddDays(-1), QueuedAt = DateTime.Now.AddDays(-1) },
            new SavedJob { Request = new() { Title = "Half", ProductId = "9HALF" }, State = JobState.Paused, Received = 250, Total = 1000, QueuedAt = DateTime.Now.AddHours(-2) },
            new SavedJob { Request = new() { Title = "Broken", ProductId = "9BROKEN" }, State = JobState.Failed, Error = "The server said no.", QueuedAt = DateTime.Now.AddHours(-1) });
        var platform = new FakePlatform();
        var manager = Manager(platform).Manager;
        manager.EnablePersistence(QueueFile);

        Assert.Equal(["Broken", "Half", "Old"], manager.Jobs.Select(j => j.Title));
        var half = manager.Jobs[1];
        Assert.Equal(JobState.Paused, half.State);
        Assert.Equal(0.25, half.Progress, 3);
        Assert.True(half.CanResume);
        Assert.Equal(JobState.Completed, manager.Jobs[2].State);
        Assert.Equal("Installed", manager.Jobs[2].StatusText);
        Assert.Equal("The server said no.", manager.Jobs[0].Error);
        Assert.Equal(0, platform.Installs);
    }

    [Fact]
    public async Task A_job_cut_off_mid_way_carries_on_by_itself()
    {
        var request = LocalPackage();
        SaveQueue(new SavedJob { Request = request, State = JobState.Installing, QueuedAt = DateTime.Now });
        var platform = new FakePlatform();
        var manager = Manager(platform).Manager;
        var done = new TaskCompletionSource<InstallJob>(TaskCreationOptions.RunContinuationsAsynchronously);
        manager.JobFinished += j => done.TrySetResult(j);
        manager.EnablePersistence(QueueFile);

        var job = await done.Task.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(JobState.Completed, job.State);
        Assert.Equal(1, platform.Installs);
        var saved = JsonFile.Load(QueueFile, DanStore.Core.Serialization.CoreJson.Default.SavedQueue, () => new SavedQueue());
        Assert.Equal(JobState.Completed, Assert.Single(saved.Jobs).State);
    }

    [Fact]
    public void A_classic_installer_that_was_running_is_not_started_twice()
    {
        SaveQueue(new SavedJob { Request = new() { Title = "Classic", ProductId = "XP89DCGQ3K6VLD" }, State = JobState.Installing, Win32 = true, QueuedAt = DateTime.Now });
        var platform = new FakePlatform();
        var manager = Manager(platform).Manager;
        manager.EnablePersistence(QueueFile);

        var job = Assert.Single(manager.Jobs);
        Assert.Equal(JobState.Failed, job.State);
        Assert.Contains("try again", job.Error);
        Assert.True(job.CanResume);
    }

    [Fact]
    public void A_damaged_queue_file_starts_an_empty_queue()
    {
        File.WriteAllText(QueueFile, "{ not json");
        var manager = Manager(new FakePlatform()).Manager;
        manager.EnablePersistence(QueueFile);
        Assert.Empty(manager.Jobs);

        manager.Enqueue(new JobRequest { Title = "Next", Kind = JobKind.LocalPackage, LocalPath = Path.Combine(_dir, "missing.msix") });
        var saved = JsonFile.Load(QueueFile, DanStore.Core.Serialization.CoreJson.Default.SavedQueue, () => new SavedQueue());
        Assert.Equal("Next", Assert.Single(saved.Jobs).Request.Title);
    }

    [Fact]
    public async Task Closing_keeps_waiting_jobs_for_next_time_and_lets_an_install_finish()
    {
        var platform = new FakePlatform { Gate = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var manager = Manager(platform).Manager;
        manager.EnablePersistence(QueueFile);
        var first = manager.Enqueue(LocalPackage("first"));
        await platform.Started.Task.WaitAsync(TimeSpan.FromSeconds(20));
        var second = manager.Enqueue(LocalPackage("second"));
        // The second waits its turn behind the first install.
        await Task.Delay(100);
        Assert.Equal(JobState.Installing, first.State);
        Assert.Equal(JobState.Queued, second.State);

        manager.Shutdown(TimeSpan.FromSeconds(5));
        Assert.Equal(JobState.Paused, second.State);
        Assert.Equal(JobState.Installing, first.State);
        platform.Gate.SetResult();

        // Next start: the install that was under way re-runs (Windows treats a
        // repeat as done) and the waiting one carries on; neither shows as paused.
        var saved = JsonFile.Load(QueueFile, DanStore.Core.Serialization.CoreJson.Default.SavedQueue, () => new SavedQueue());
        Assert.Equal([JobState.Queued, JobState.Installing], saved.Jobs.Select(j => j.State));
        var next = Manager(new FakePlatform()).Manager;
        var finished = 0;
        var allDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        next.JobFinished += _ => { if (Interlocked.Increment(ref finished) == 2) allDone.TrySetResult(); };
        next.EnablePersistence(QueueFile);
        await allDone.Task.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.All(next.Jobs, j => Assert.Equal(JobState.Completed, j.State));
    }

    [Fact]
    public void Frameworks_come_from_windows_update_when_the_catalog_is_out_of_date()
    {
        Fe3File F(string name, bool framework = false, string ext = "appx") => new()
        {
            UpdateId = Guid.NewGuid().ToString(),
            RevisionNumber = "1",
            PackageFullName = name,
            Extension = ext,
            Size = 100,
            Digest = "AAAA",
            IdentityName = name.Split('_')[0],
            IsFramework = framework,
        };
        var files = new[]
        {
            F("Microsoft.VCLibs.140.00_14.0.33519.0_x64__8wekyb3d8bbwe", framework: true),
            F("Microsoft.UI.Xaml.2.8_8.2310.30001.0_x64__8wekyb3d8bbwe", framework: true),
            F("Contoso.App_2.0.0.0_x64__abc", ext: "msix"),
        };
        CatalogProduct Product(string fullName) => new()
        {
            ProductId = "9TEST",
            Title = "Contoso",
            PackageFamilyName = "Contoso.App_abc",
            PackageIdentityName = "Contoso.App",
            Packages =
            [
                new CatalogPackage(fullName, "Msix", ["x64"], [new FrameworkDependency("Microsoft.VCLibs.140.00", null)], [], "", "SHA256", 100, 100, null, 0, []),
            ],
        };

        // The catalog describes exactly this version: its list is trusted.
        var exact = PackagePlanner.Plan(files, Product("Contoso.App_2.0.0.0_x64__abc"), "x64", new Version(10, 0, 22631, 0), (_, _) => null);
        Assert.Equal(["Microsoft.VCLibs.140.00"], exact.Dependencies.Select(d => d.IdentityName));

        // It describes an older version: everything Windows Update lists applies too.
        var stale = PackagePlanner.Plan(files, Product("Contoso.App_1.0.0.0_x64__abc"), "x64", new Version(10, 0, 22631, 0), (_, _) => null);
        Assert.Equal(["Microsoft.UI.Xaml.2.8", "Microsoft.VCLibs.140.00"], stale.Dependencies.Select(d => d.IdentityName!).Order());

        // And the retry after Windows reports a missing dependency takes everything.
        var all = PackagePlanner.Plan(files, Product("Contoso.App_2.0.0.0_x64__abc"), "x64", new Version(10, 0, 22631, 0), (_, _) => null, allFrameworks: true);
        Assert.Equal(2, all.Dependencies.Count);
    }
}
