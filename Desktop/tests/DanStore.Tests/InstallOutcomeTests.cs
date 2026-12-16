using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using DanStore.Core;
using DanStore.Core.Downloads;
using DanStore.Core.Jobs;
using DanStore.Core.Library;
using DanStore.Core.Platform;
using DanStore.Core.Settings;
using DanStore.Core.Store;
using FakePlatform = DanStore.Tests.DownloadsQueueTests.FakePlatform;

namespace DanStore.Tests;

/// <summary>
/// How an install or update ends when it doesn't simply end "Installed": never
/// a lie, a raw code or lost work, and always what to do next.
/// </summary>
[Collection(DownloadsQueueTests.LogCollection)]
public sealed class InstallOutcomeTests : IDisposable
{
    private const string Contoso = "9NCONTOSO001";
    private const string ContosoFamily = "Contoso.App_8wekyb3d8bbwe";
    private const string VsCode = "XP9KHM4BK9FZ7Q";
    private const string VsCodeSite = "https://code.visualstudio.com/";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "danstore-tests", Guid.NewGuid().ToString("N"));
    private readonly byte[] _data;
    private readonly CatalogProduct _product;
    private readonly MsixSource _contoso;

    public InstallOutcomeTests()
    {
        Directory.CreateDirectory(_dir);
        _data = new byte[64 * 1024 + 7];
        new Random(5).NextBytes(_data);
        var file = new Fe3File
        {
            UpdateId = "6f3c0a7e-0000-0000-0000-000000000002",
            RevisionNumber = "1",
            PackageFullName = "Contoso.App_1.2.3.0_x64__8wekyb3d8bbwe",
            Extension = "msix",
            Size = _data.Length,
            Digest = Convert.ToBase64String(SHA256.HashData(_data)),
            DigestAlgorithm = "SHA256",
        };
        _product = new CatalogProduct
        {
            ProductId = Contoso,
            Title = "Contoso App",
            PackageFamilyName = ContosoFamily,
            Packages = [new CatalogPackage(file.PackageFullName, "msix", ["x64"], [], [], null, null, _data.Length, _data.Length, null, 0, [])],
        };
        _contoso = new MsixSource(Contoso, "Contoso App", _product, new InstallPlan(file, [], [], "x64", null),
            new Dictionary<string, Uri> { [file.PackageFullName] = new("https://cdn.test/contoso.msix") }, "1.2.3.0");
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    /// <summary>The Store, answering only for Visual Studio Code's manifest.</summary>
    private sealed class ManifestStore : HttpMessageHandler
    {
        public int ManifestRequests;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (!request.RequestUri!.AbsolutePath.Contains("/packageManifests/", StringComparison.Ordinal))
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("") });
            Interlocked.Increment(ref ManifestRequests);
            const string json = """
                {"Data":{"PackageIdentifier":"XP9KHM4BK9FZ7Q","Versions":[{"PackageVersion":"1.113.0",
                  "DefaultLocale":{"PackageName":"Visual Studio Code","Publisher":"Microsoft Corporation","PublisherUrl":"https://code.visualstudio.com/"},
                  "Installers":[{"InstallerUrl":"https://github.test/vscode-winsta11er-x64.exe","Architecture":"x64","InstallerType":"exe","Scope":"user"}]}]}}
                """;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) });
        }
    }

    private sealed record Setup(InstallManager Manager, AppSettings Settings, FakePlatform Platform, LibraryStore Library, ManifestStore Store, string Log);

    private Setup Create(Func<int, HttpStatusCode?>? cdnStatus = null, AppSettings? settings = null, FakePlatform? platform = null)
    {
        settings ??= new AppSettings();
        var paths = new AppPaths(_dir);
        platform ??= new FakePlatform();
        var store = new ManifestStore();
        var service = new StoreService(new StoreHttp(store), platform, () => StoreMarket.UnitedStates);
        var cdn = new FastDownloadTests.ScriptedServer(_data) { Status = cdnStatus };
        var downloader = new Downloader(cdn) { Patience = TimeSpan.FromMilliseconds(300), MaxRetryDelay = TimeSpan.FromMilliseconds(20) };
        var library = new LibraryStore(paths);
        var manager = new InstallManager(service, platform, downloader, library, () => settings, paths, a => a())
        {
            BusyRetryDelay = TimeSpan.FromMilliseconds(10),
            Network = new NetworkCheck(resolve: (_, _) => Task.FromResult(new[] { IPAddress.Parse("23.45.67.89") }), readHosts: () => null),
            ProgramWait = TimeSpan.FromMilliseconds(300),
            ProgramCheckEvery = TimeSpan.FromMilliseconds(20),
            SystemDriveFree = () => 200L << 30,
        };
        var log = Path.Combine(_dir, "danstore.log");
        DanStore.Core.Log.Initialize(log);
        return new Setup(manager, settings, platform, library, store, log);
    }

    private static async Task Seed(Setup s, InstallSource source)
    {
        var key = ResolvedPlanCache.Key(source.ProductId, StoreMarket.UnitedStates, "x64", s.Settings.PreferUserScope);
        s.Manager.Plans.Invalidate(key);
        await s.Manager.Plans.GetAsync(key, _ => Task.FromResult(source), CancellationToken.None);
    }

    private static async Task<InstallJob> Run(Setup s, InstallSource source, JobKind kind = JobKind.Install)
    {
        await Seed(s, source);
        var job = s.Manager.Enqueue(new JobRequest { Title = source.Title, ProductId = source.ProductId, Kind = kind });
        await Until(() => job.IsFinished);
        return job;
    }

    private static Win32Installer Installer(string type = "exe", string? silent = null, Dictionary<int, string>? codes = null, string[]? productCodes = null) =>
        new("https://github.test/vscode-winsta11er-x64.exe", "x64", type, "user", null, null, silent, null, null,
            [], codes ?? new Dictionary<int, string> { [2] = "cancelledByUser" }, [], productCodes ?? []);

    private static Win32Source DesktopApp(Win32Installer? installer = null)
    {
        installer ??= Installer();
        var manifest = new Win32Manifest(VsCode, "Visual Studio Code", "Microsoft Corporation", "1.113.0", [installer], 0, VsCodeSite);
        var silent = installer.SilentSwitch;
        return new Win32Source(VsCode, "Visual Studio Code", manifest, new Win32InstallChoice(installer, "vscode-winsta11er-x64.exe", silent, false, false));
    }

    private static string ReadLog(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static async Task Until(Func<bool> condition, int seconds = 20,
        [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(condition))] string what = "")
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"Still waiting after {seconds} s for: {what}");
            await Task.Delay(10);
        }
    }

    // ── 1. Updates never close an open app ─────────────────────────────

    [Fact]
    public async Task An_update_to_an_open_app_never_closes_it_and_says_it_switches_the_next_time_it_opens()
    {
        var s = Create();
        s.Platform.AppInUse = true;
        var checker = new UpdateChecker(new StoreService(new StoreHttp(new ManifestStore()), s.Platform, () => StoreMarket.UnitedStates), s.Platform, s.Library);
        var open = new InstalledApp { Id = ContosoFamily, Name = "Contoso App", Version = "1.0.0.0", Kind = InstalledKind.Package, Architecture = "x64", FromStore = true };
        Assert.Equal("1.2.3.0", checker.Compare(_product, open)!.NewVersion);

        var update = await Run(s, _contoso, JobKind.Update);
        Assert.Equal(JobState.Completed, update.State);
        Assert.False(Assert.Single(s.Platform.Options).ForceAppShutdown);
        Assert.Equal("Updated. Contoso App switches to the new version the next time you open it.", update.StatusText);
        Assert.Equal("Contoso App switches to the new version the next time you open it.", update.FollowUp);
        // Still 1.0 until it's reopened, and the waiting version isn't offered again meanwhile.
        Assert.Null(checker.Compare(_product, open));

        // A first install may close what's in the way.
        var install = await Run(s, _contoso);
        Assert.True(s.Platform.Options.Last().ForceAppShutdown);
        Assert.Equal("Installed", install.StatusText);
        Assert.Null(install.FollowUp);
    }

    // ── 2. Restarts ────────────────────────────────────────────────────

    [Fact]
    public async Task A_desktop_app_that_needs_a_restart_to_finish_says_so_and_so_does_one_the_installer_restarts_for()
    {
        var s = Create();
        s.Platform.ExitCode = 3010;
        var job = await Run(s, DesktopApp());
        Assert.Equal(JobState.Completed, job.State);
        Assert.Equal("Installed. Restart your PC to finish setting up Visual Studio Code.", job.StatusText);
        Assert.Equal("Restart your PC to finish setting up Visual Studio Code.", job.FollowUp);
        Assert.NotNull(s.Library.Find(VsCode));

        s.Platform.ExitCode = 1641;
        job = await Run(s, DesktopApp());
        Assert.Equal(JobState.Completed, job.State);
        Assert.Equal("Installed. The installer is restarting your PC to finish.", job.StatusText);

        // The manifest's own word for 3010-like codes counts too.
        s.Platform.ExitCode = 9;
        job = await Run(s, DesktopApp(Installer(codes: new() { [9] = "rebootRequiredToFinish" })));
        Assert.Equal("Installed. Restart your PC to finish setting up Visual Studio Code.", job.StatusText);
    }

    [Fact]
    public async Task A_restart_needed_before_installing_is_a_failure_that_says_to_restart_then_Retry()
    {
        var s = Create();
        s.Platform.ExitCode = 5;
        var job = await Run(s, DesktopApp(Installer(codes: new() { [5] = "rebootRequiredForInstall" })));
        Assert.Equal(JobState.Failed, job.State);
        Assert.Equal("Visual Studio Code needs a restart before it can install. Restart your PC, then try again.", job.Error);
        Assert.Equal("Exit code 5", job.ErrorDetails);
        Assert.Null(job.FollowUp);
    }

    // ── 3. Cancel only where it can work ───────────────────────────────

    [Fact]
    public async Task A_silent_desktop_installer_has_no_Cancel_but_a_Store_app_install_still_does()
    {
        var s = Create();
        s.Platform.InstallerGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await Seed(s, DesktopApp(Installer(silent: "/S")));
        var desktop = s.Manager.Enqueue(new JobRequest { Title = "Visual Studio Code", ProductId = VsCode });
        await Until(() => desktop.State == JobState.Installing && desktop.StopHint is not null);
        Assert.False(desktop.CanCancel);
        Assert.Equal("The installer is running without a window and stops by itself when it's done.", desktop.StopHint);
        Assert.Equal("Installing…", desktop.StatusText);
        s.Platform.InstallerGate.SetResult();
        await Until(() => desktop.IsFinished);
        Assert.Equal(JobState.Completed, desktop.State);
        Assert.Null(desktop.StopHint);

        // Windows can stop a Store app's install, so it keeps its Cancel.
        var held = Create(platform: new FakePlatform { Proceed = new SemaphoreSlim(0) });
        await Seed(held, _contoso);
        var store = held.Manager.Enqueue(new JobRequest { Title = "Contoso App", ProductId = Contoso });
        await Until(() => store.State == JobState.Installing && !held.Platform.Entered.IsEmpty);
        Assert.True(store.CanCancel);
        Assert.Null(store.StopHint);
        held.Manager.Cancel(store);
        await Until(() => store.IsFinished);
        Assert.Equal(JobState.Cancelled, store.State);
    }

    // ── 4. Done, but nothing installed ─────────────────────────────────

    [Fact]
    public async Task An_installer_that_closes_having_installed_nothing_says_where_to_finish_it()
    {
        var s = Create();
        s.Platform.InstallsProgram = null;
        var job = await Run(s, DesktopApp());
        Assert.Equal(JobState.Failed, job.State);
        Assert.Equal("The installer closed, but Visual Studio Code isn't in Installed apps yet. If its setup window is still open, finish it there.", job.Error);
        Assert.Equal("Exit code 0", job.ErrorDetails);
        Assert.Contains("Visual Studio Code: its installer exited, but after", ReadLog(s.Log));
    }

    [Fact]
    public async Task A_program_that_shows_up_under_another_name_counts_as_installed()
    {
        var s = Create();
        s.Platform.InstallsProgram = "Microsoft Visual Studio Code (User)";
        var job = await Run(s, DesktopApp());
        Assert.Equal(JobState.Completed, job.State);
        Assert.Equal("Installed", job.StatusText);
    }

    private const string AcrobatReader = "XPDP273C0XHQH2";

    /// <summary>The Store's Adobe Acrobat Reader DC: its listing names no program to look for.</summary>
    private static Win32Source AdobeReader()
    {
        var installer = Installer(silent: "/sAll /msi EULA_ACCEPT=YES");
        var manifest = new Win32Manifest(AcrobatReader, "Adobe Acrobat Reader DC", "ADOBE INC.", "26.003.22075", [installer], 0, null);
        return new Win32Source(AcrobatReader, "Adobe Acrobat Reader DC", manifest, new Win32InstallChoice(installer, "AcroRdrDCx642600322075_MUI.exe", installer.SilentSwitch, false, false));
    }

    [Fact]
    public async Task An_installer_that_finds_its_app_already_there_under_another_name_counts_as_installed()
    {
        // Reported from a real PC: Adobe's newer Acrobat (64-bit), which is also the
        // Reader, was installed, so the Reader's installer did nothing and said done.
        var s = Create();
        s.Platform.InstallsProgram = null;
        s.Platform.AlreadyInstalled(new InstalledApp
        {
            Id = "{AC76BA86-1033-FFFF-7760-BC15014EA700}", Name = "Adobe Acrobat (64-bit)", Publisher = "Adobe", Version = "26.003.22210", Kind = InstalledKind.Program,
        });
        var job = await Run(s, AdobeReader());
        Assert.Equal(JobState.Completed, job.State);
        Assert.Equal("26.003.22210", job.Version);
        Assert.Equal("Windows lists it as Adobe Acrobat (64-bit).", job.FollowUp);
        // Remembered, so its page, Library and update checks find it from now on.
        Assert.Contains("Adobe Acrobat (64-bit)", s.Library.Find(AcrobatReader)!.DisplayNames);
        Assert.Contains("is already installed as \"Adobe Acrobat (64-bit)\"", ReadLog(s.Log));
    }

    [Theory]
    [InlineData("Visual Studio Community 2022", "Microsoft Corporation")]
    [InlineData("Visual Studio Code Insiders", "Microsoft Corporation")]
    [InlineData("Visual", "Microsoft Corporation")]
    [InlineData("Visual Studio", "Someone Else")]
    public async Task A_program_with_only_a_similar_name_or_another_publisher_doesnt_count(string name, string publisher)
    {
        var s = Create();
        s.Platform.InstallsProgram = null;
        s.Platform.AlreadyInstalled(new InstalledApp { Id = name, Name = name, Publisher = publisher, Version = "1.0", Kind = InstalledKind.Program });
        var job = await Run(s, DesktopApp());
        Assert.Equal(JobState.Failed, job.State);
        Assert.StartsWith("The installer closed, but Visual Studio Code isn't in Installed apps yet.", job.Error);
    }

    // ── 5. Codes stay out of the message ───────────────────────────────

    [Fact]
    public async Task An_installer_code_nobody_explained_stays_out_of_the_message_and_the_publishers_website_is_offered()
    {
        var s = Create();
        s.Platform.ExitCode = 87;
        var job = await Run(s, DesktopApp());
        Assert.Equal(JobState.Failed, job.State);
        Assert.Equal("Visual Studio Code's installer stopped without saying why. Try again, or get it from the publisher's website.", job.Error);
        Assert.DoesNotContain("87", job.Error);
        Assert.Equal("Exit code 87", job.ErrorDetails);
        Assert.True(job.HasErrorDetails);
        Assert.Equal(VsCodeSite, job.Website);
        Assert.True(job.CanVisitWebsite);
        Assert.Contains("exited with code 87", ReadLog(s.Log));

        // Retry starts clean.
        s.Platform.ExitCode = 0;
        var again = await Run(s, DesktopApp());
        Assert.Equal(JobState.Completed, again.State);
        Assert.Null(again.ErrorDetails);
        Assert.False(again.CanVisitWebsite);
    }

    [Theory]
    [InlineData(0x80073CF9, "Windows couldn't install Contoso App. Try again. If it fails again, use Check this PC in Settings to look for the cause.")]
    [InlineData(0x80073D99, "Windows couldn't install Contoso App. Try again. If it fails again, use Check this PC in Settings to look for the cause.")]
    [InlineData(0x80073CF1, "Windows couldn't find a package that Contoso App needs. Try again.")]
    [InlineData(0x80073D0C, "Windows can't use the drive it installs apps to. It says the drive isn't empty. If you changed where new apps are saved, set it back in Windows Settings > System > Storage, then try again.")]
    [InlineData(0x80073D1D, "This version of Windows can't install Contoso App this way. Update Windows, then try again.")]
    [InlineData(0x80070057, "Windows didn't accept Contoso App's package. It says part of it isn't valid. Try again. If it fails again, only the app's publisher can fix it.")]
    public void A_Windows_error_is_said_in_words_for_the_app_without_its_code(uint hresult, string expected)
    {
        var said = DeploymentErrors.ForApp(unchecked((int)hresult), "Contoso App", forEveryone: false);
        Assert.Equal(expected, said);
        Assert.DoesNotContain("0x", said);
    }

    [Fact]
    public void An_app_with_a_Windows_service_says_how_an_administrator_installs_it()
    {
        var code = unchecked((int)0x80073D28);
        Assert.Equal("Contoso App needs an administrator to install it. It includes a Windows service. Turn on \"Make Store apps available to everyone on this PC\" in Settings, then try again.",
            DeploymentErrors.ForApp(code, "Contoso App", forEveryone: false));
        Assert.Equal("Contoso App needs an administrator to install it. It includes a Windows service. Try again, then select Yes when Windows asks for administrator permission.",
            DeploymentErrors.ForApp(code, "Contoso App", forEveryone: true));
    }

    [Fact]
    public async Task What_Windows_said_goes_to_the_log_and_its_code_to_the_details()
    {
        var s = Create();
        s.Platform.InstallFailures.Enqueue(InstallFailedException.FromDeployment(unchecked((int)0x80073CF9),
            "Deployment of package failed. See http://go.microsoft.com/fwlink/?LinkId=235160 for help."));
        var job = await Run(s, _contoso);
        Assert.Equal(JobState.Failed, job.State);
        Assert.Equal("Windows couldn't install Contoso App. Try again. If it fails again, use Check this PC in Settings to look for the cause.", job.Error);
        Assert.Equal("Error code 0x80073CF9", job.ErrorDetails);
        Assert.False(job.CanVisitWebsite);
        Assert.Contains("Windows said: Deployment of package failed.", ReadLog(s.Log));

        s.Platform.InstallFailures.Enqueue(InstallFailedException.FromDeployment(unchecked((int)0x80073D28), "The package requires a service."));
        job = await Run(s, _contoso);
        Assert.Equal("Contoso App needs an administrator to install it. It includes a Windows service. Turn on \"Make Store apps available to everyone on this PC\" in Settings, then try again.", job.Error);
        Assert.Equal("Error code 0x80073D28", job.ErrorDetails);
    }

    // ── 6. A server's "no" ─────────────────────────────────────────────

    [Fact]
    public async Task Busy_servers_are_said_by_whose_they_are_without_the_code()
    {
        var s = Create(cdnStatus: _ => HttpStatusCode.ServiceUnavailable);
        var job = await Run(s, _contoso);
        Assert.Equal(JobState.Failed, job.State);
        Assert.Equal("Microsoft's servers are busy. Try again in a few minutes.", job.Error);
        Assert.Equal("HTTP 503", job.ErrorDetails);

        job = await Run(s, DesktopApp());
        Assert.Equal("The publisher's download server is busy. Try again in a few minutes.", job.Error);
        Assert.Equal("HTTP 503", job.ErrorDetails);
    }

    [Fact]
    public async Task A_desktop_installer_that_moved_is_looked_up_once_more_then_the_publishers_website_is_offered()
    {
        var s = Create(cdnStatus: _ => HttpStatusCode.NotFound);
        var job = await Run(s, DesktopApp());
        Assert.Equal(1, s.Store.ManifestRequests);
        Assert.Equal(JobState.Failed, job.State);
        Assert.Equal("The publisher has moved or removed this installer. You can get Visual Studio Code from their website for now.", job.Error);
        Assert.Equal("HTTP 404", job.ErrorDetails);
        Assert.Equal(VsCodeSite, job.Website);
        Assert.True(job.CanVisitWebsite);
    }

    [Fact]
    public async Task A_refused_download_link_says_Retry_gets_a_fresh_one()
    {
        var s = Create(cdnStatus: _ => HttpStatusCode.Forbidden);
        var job = await Run(s, DesktopApp());
        Assert.Equal(JobState.Failed, job.State);
        Assert.Equal("The download link was refused. Try again to get a fresh one.", job.Error);
        Assert.Equal("HTTP 403", job.ErrorDetails);
    }

    // ── 7. "For everyone" with the prompt declined ─────────────────────

    [Fact]
    public async Task Declining_the_administrator_prompt_for_everyone_still_leaves_it_installed_for_you()
    {
        var s = Create(settings: new AppSettings { InstallForAllUsers = true });
        s.Platform.InstallFailures.Enqueue(new InstallFailedException(OutcomeText.NotForOthersDeclined, 1223) { InstalledForYou = true });
        var job = await Run(s, _contoso);
        Assert.Equal(JobState.Completed, job.State);
        Assert.Equal("Installed for you. It wasn't added for other accounts because the administrator prompt was declined.", job.StatusText);
        Assert.Equal(ContosoFamily, s.Library.Find(Contoso)?.PackageFamilyName);
    }

    // ── Exit codes, read the way each installer means them ─────────────

    private static readonly string[] InnoCodes = ["{EA457B21-F73E-494C-ACAB-524FDE069978}_is1"];

    [Theory]
    [InlineData(1, "Code's installer couldn't start. Try again, or get it from the publisher's website.", true)]
    [InlineData(2, InstallManager.StoppedWithoutInstalling, false)]
    [InlineData(3, "Code's installer stopped without saying why. Try again, or get it from the publisher's website.", true)]
    [InlineData(4, "Code's installer stopped without saying why. Try again, or get it from the publisher's website.", true)]
    [InlineData(5, InstallManager.StoppedWithoutInstalling, false)]
    [InlineData(6, "Another program stopped Code's installer before it finished. Try again.", false)]
    [InlineData(7, "Close Code, then try again. Its installer couldn't go ahead and stopped before installing anything.", false)]
    [InlineData(8, "Code needs a restart before it can install. Restart your PC, then try again.", false)]
    public void Inno_Setup_exit_codes_are_read_the_way_Inno_means_them(int code, string expected, bool website)
    {
        // Store manifests call Inno's 8 "rebootRequiredToFinish" and its 3 "diskFull"; neither is so.
        var installer = Installer(codes: new() { [3] = "diskFull", [8] = "rebootRequiredToFinish" }, productCodes: InnoCodes);
        var outcome = InstallManager.InterpretExit(code, installer, "Code", silent: false, () => 200L << 30);
        Assert.Equal(InstallerEnding.Failed, outcome.Ending);
        Assert.Equal(expected, outcome.Message);
        Assert.Equal(website, outcome.OffersWebsite);
        Assert.DoesNotContain("space", outcome.Message!, StringComparison.OrdinalIgnoreCase);
        // Said by the manifest's installer type too.
        Assert.Equal(expected, InstallManager.InterpretExit(code, Installer(type: "inno"), "Code", silent: false).Message);
    }

    [Fact]
    public void A_silent_installer_that_says_cancelled_had_a_problem_nobody_could_have_cancelled()
    {
        const string unexplained = "Code's installer stopped without saying why. Try again, or get it from the publisher's website.";
        // Visual Studio Code's 2 when run with its silent switches.
        Assert.Equal(unexplained, InstallManager.InterpretExit(2, Installer(silent: "/VERYSILENT"), "Code", silent: true).Message);
        // Foxit's 1603, and the Windows Installer's own "cancelled".
        Assert.Equal(unexplained, InstallManager.InterpretExit(1603, Installer(silent: "/quiet"), "Code", silent: true).Message);
        Assert.Equal(unexplained, InstallManager.InterpretExit(1602, Installer(silent: "/quiet"), "Code", silent: true).Message);
        // With a window someone could close, it's said both ways.
        Assert.Equal(InstallManager.StoppedWithoutInstalling, InstallManager.InterpretExit(1602, Installer(), "Code", silent: false).Message);
        Assert.Equal(InstallManager.StoppedWithoutInstalling, InstallManager.InterpretExit(2, Installer(), "Code", silent: false).Message);
    }

    [Fact]
    public void Disk_full_is_only_believed_when_the_system_drive_is_nearly_full()
    {
        var installer = Installer(codes: new() { [2] = "diskFull" });
        Assert.Equal("There isn't enough free space to install Code. Free up some space on the system drive, then try again.",
            InstallManager.InterpretExit(2, installer, "Code", silent: true, () => 300L << 20).Message);
        Assert.Equal("Code's installer stopped without saying why. Try again, or get it from the publisher's website.",
            InstallManager.InterpretExit(2, installer, "Code", silent: true, () => 80L << 30).Message);
        Assert.Equal("Code's installer stopped without saying why. Try again, or get it from the publisher's website.",
            InstallManager.InterpretExit(2, installer, "Code", silent: true, () => null).Message);
    }

    [Fact]
    public void Restart_codes_are_successes_that_say_what_is_left()
    {
        Assert.Equal(InstallerEnding.RestartToFinish, InstallManager.InterpretExit(3010, Installer(), "Code", silent: true).Ending);
        Assert.Equal(InstallerEnding.Restarting, InstallManager.InterpretExit(1641, Installer(), "Code", silent: true).Ending);
        Assert.Equal(InstallerEnding.Restarting, InstallManager.InterpretExit(4, Installer(codes: new() { [4] = "rebootInitiated" }), "Code", silent: true).Ending);
        var first = InstallManager.InterpretExit(4, Installer(codes: new() { [4] = "rebootRequiredForInstall" }), "Code", silent: true);
        Assert.False(first.Succeeded);
        Assert.Equal("Code needs a restart before it can install. Restart your PC, then try again.", first.Message);
    }
}
