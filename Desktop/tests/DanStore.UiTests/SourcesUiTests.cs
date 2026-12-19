using System.Net;
using System.Security.Cryptography;
using System.Text;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using DanStore.App.Platform;
using DanStore.App.Services;
using DanStore.App.ViewModels;
using DanStore.App.Views;
using DanStore.Core.Jobs;
using DanStore.Core.Settings;
using DanStore.Core.Sources;
using DanStore.Core.Sources.Catalog;
using DanStore.Core.Store;
using static DanStore.UiTests.AccessibilityTests;

namespace DanStore.UiTests;

/// <summary>
/// Every source in the app: search finds apps beyond the Store, Home shows
/// the maker's apps and the hand-picked ones, Updates and Update all take
/// other sources' updates, and Settings turns sources on and off.
/// </summary>
public sealed class SourcesUiTests
{
    /// <summary>A package manager that answers from a list and records what it was asked to do.</summary>
    private sealed class ListSource(string id, string name) : PackageSource
    {
        public override string Id => id;
        public override string Name => name;
        public override string About => $"{name} for tests.";
        public override SourceCapabilities Capabilities => SourceCapabilities.Search | SourceCapabilities.ListInstalled | SourceCapabilities.ListUpdates |
            SourceCapabilities.Install | SourceCapabilities.Update | SourceCapabilities.Uninstall | SourceCapabilities.Details;
        public override bool RunsOn(OsKind os) => true;
        public override Task<SourceStatus> DetectAsync(CancellationToken ct) => Task.FromResult(new SourceStatus { Found = true, Version = "1.0" });

        public List<PackageInfo> Catalogue { get; } = [];
        public List<PackageInfo> Installed { get; } = [];
        public List<PackageUpdate> Updates { get; } = [];
        public List<PackageOperation> Ran { get; } = [];

        public override Task<IReadOnlyList<PackageInfo>> SearchAsync(string query, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<PackageInfo>>(Catalogue.Where(p => p.Name.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList());
        public override Task<IReadOnlyList<PackageInfo>> ListInstalledAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<PackageInfo>>(Installed.ToList());
        public override Task<IReadOnlyList<PackageUpdate>> ListUpdatesAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<PackageUpdate>>(Updates.ToList());
        public override Task<PackageDetails?> GetDetailsAsync(string packageId, CancellationToken ct) =>
            Task.FromResult<PackageDetails?>(Catalogue.FirstOrDefault(p => p.Id == packageId) is { } p ? new PackageDetails
            {
                Package = p with { Homepage = "https://www.videolan.org/vlc/" },
                Description = packageId == "VideoLAN.VLC"
                    ? "VLC is a free and open source cross-platform multimedia player and framework that plays most multimedia files, and various streaming protocols.\nIt plays almost anything: files, discs, webcams, devices and streams, with no codec packs needed.\nIt runs on all platforms, has no spyware, no ads and no user tracking.\nIt can convert media, record streams and play 360° video.\nSubtitles, audio filters and a full equalizer are built in.\nHardware decoding keeps it light on battery.\nIt is made by volunteers of the VideoLAN project.\nIt is free and always will be."
                    : $"All about {p.Name}.",
                License = "MIT",
                LicenseUrl = "https://opensource.org/licenses/MIT",
                ReleaseNotes = packageId == "VideoLAN.VLC" ? "Fixes playback of some HEVC files.\nBetter subtitle rendering.\nSecurity fixes." : null,
                ReleaseNotesUrl = "https://www.videolan.org/vlc/releases/3.0.21.html",
                Tags = ["media", "player", "video", "audio"],
                Size = 41_000_000,
                DownloadsFrom = "get.videolan.org",
            } : null);

        public override Task<OperationResult> RunAsync(PackageOperation operation, IProgress<OperationProgress>? progress, CancellationToken ct)
        {
            Ran.Add(operation);
            Updates.RemoveAll(u => u.Package.Ref == operation.Package);
            return Task.FromResult(OperationResult.Done($"{operation.DisplayName} was {(operation.Kind == OperationKind.Update ? "updated" : "installed")}."));
        }

        public PackageInfo Package(string packageId, string packageName, string version = "1.0") =>
            new() { Ref = Ref(packageId), Name = packageName, Version = version, Publisher = "Test publisher" };
    }

    private sealed class Site(byte[] catalogue, string signature) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = request.RequestUri!.AbsolutePath.EndsWith(".sig") ? new StringContent(signature) : new ByteArrayContent(catalogue),
            });
    }

    private const string Hash = "1744c6016ecacfe4ab001c506db12e78f1079edd16a809dbfa75470fb4b8244d";

    private static readonly string CatalogueJson = $$"""
    {
      "kind": "danstore-catalog",
      "apps": [
        { "id": "dannify", "name": "Dannify", "version": "5.3.0", "summary": "A music player.",
          "installers": [ { "os": "windows", "arch": "x64", "type": "exe", "url": "https://github.com/x/Dannify-Setup-5.3.0.exe", "sha256": "{{Hash}}", "size": 10 },
                          { "os": "linux", "arch": "x64", "type": "appimage", "url": "https://github.com/x/Dannify.AppImage", "sha256": "{{Hash}}", "size": 10 },
                          { "os": "macos", "arch": "arm64", "type": "dmg", "url": "https://github.com/x/Dannify.dmg", "sha256": "{{Hash}}", "size": 10 },
                          { "os": "macos", "arch": "x64", "type": "dmg", "url": "https://github.com/x/Dannify-x64.dmg", "sha256": "{{Hash}}", "size": 10 } ] }
      ],
      "picks": [
        { "id": "android-studio", "name": "Android Studio", "publisher": "Google", "category": "Developer tools", "summary": "Build Android apps.",
          "packages": [ { "os": "windows", "ref": "pm:Google.AndroidStudio" }, { "os": "linux", "ref": "pm:Google.AndroidStudio" }, { "os": "macos", "ref": "pm:Google.AndroidStudio" } ] }
      ]
    }
    """;

    private sealed class NoInstaller : IInstallerRunner
    {
        public bool CanInstall(string type) => true;
        public Task<string?> InstallAsync(string file, CatalogInstaller installer, CatalogApp app, CancellationToken ct) => Task.FromResult<string?>(null);
        public Task<string?> InstalledVersionAsync(CatalogApp app, CancellationToken ct) => Task.FromResult<string?>(null);
        public Task<string?> UninstallAsync(CatalogApp app, CancellationToken ct) => Task.FromResult<string?>(null);
    }

    private sealed class NoFetch : IFileFetcher
    {
        public Task FetchAsync(Uri url, string path, string sha256, long size, IProgress<double>? progress, CancellationToken ct) => Task.CompletedTask;
    }

    private static (MainWindow Window, MainViewModel Vm, ListSource Source, AppServices Services) Open(Action<ListSource>? setUp = null, bool store = true)
    {
        var root = BrowsingUiTests.TempRoot();
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var data = Encoding.UTF8.GetBytes(CatalogueJson);
        var signature = Convert.ToBase64String(key.SignData(data, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence));
        var feed = new CatalogFeed(new HttpClient(new Site(data, signature)), Path.Combine(root, "catalog"), [Convert.ToBase64String(key.ExportSubjectPublicKeyInfo())]);
        var kavangi = new KavangiSource(feed, new NoFetch(), new NoInstaller(), HostOs.Current, HostOs.Architecture, root);
        var source = new ListSource("pm", "Package Manager");
        setUp?.Invoke(source);
        var settings = new AppSettings();
        var hub = new SourceHub(new SourceRegistry([kavangi, source], HostOs.Current), kavangi);
        var services = new AppServices(new AppPaths(root), new SimulatedPlatform { SupportsStoreApps = store }, http: new StoreHttp(new BrowsingUiTests.FakeStore()), sources: hub);
        services.Settings.Theme = ThemeChoice.Light;
        DanStore.App.App.ApplyTheme(ThemeChoice.Light);
        var vm = new MainViewModel(services);
        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 820 };
        window.Show();
        return (window, vm, source, services);
    }

    [AvaloniaFact]
    public async Task Search_finds_apps_beyond_the_Store_and_Get_installs_with_their_source()
    {
        var (window, vm, source, services) = Open(s => s.Catalogue.Add(s.Package("Git.Git", "Git")));
        var search = new SearchViewModel(vm, "Git");
        vm.NavigateTo(search);
        await Until(() => search.SourceResults.Count == 1 && !search.IsSearchingSources);

        var card = search.SourceResults[0];
        Assert.Equal("Git", card.Title);
        Assert.Equal("From Package Manager", card.SourcesText);
        Assert.True(search.ShowSources);
        card.ActCommand.Execute(null);
        // Once done, the card lets go of its job (it shows what the source says is installed instead).
        var job = card.Job!;
        await Until(() => job.IsFinished);

        Assert.Equal(JobState.Completed, job.State);
        Assert.Equal("Git was installed.", job.StatusText);
        Assert.Equal(OperationKind.Install, Assert.Single(source.Ran).Kind);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Home_shows_the_maker_s_apps_and_the_hand_picked_ones()
    {
        var (window, vm, _, services) = Open();
        var hub = services.Sources!.Hub;
        Assert.Equal(["dannify"], (await hub.MakerAppsAsync(default)).Select(p => p.Id));
        Assert.Equal(["android-studio"], (await hub.PicksAsync(default)).Select(p => p.Pick.Id));
        var home = Assert.IsType<HomeViewModel>(vm.CurrentPage);
        // At start-up the app does this; tests do it themselves (as HomeRowsTests does).
        home.OnActivated();
        try
        {
            await Until(() => home.HasMakerApps && home.PickRows.Count == 1, seconds: 15);
        }
        catch (TimeoutException ex)
        {
            throw new TimeoutException($"{ex.Message} — maker apps {home.MakerApps.Count}, pick rows {home.PickRows.Count}, loading {home.IsLoading}, error {home.Error}", ex);
        }

        Assert.Equal(["Dannify"], home.MakerApps.Select(a => a.Card.Title));
        Assert.Equal("Developer tools", home.PickRows[0].Title);
        var pick = Assert.Single(home.PickRows[0].Apps);
        Assert.Equal(("Android Studio", "pm:Google.AndroidStudio"), (pick.Title, pick.Key));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Updates_lists_other_sources_and_Update_all_takes_them()
    {
        var (window, vm, source, services) = Open(s =>
        {
            var git = s.Package("Git.Git", "Git", "2.56");
            s.Installed.Add(git with { Version = "2.55" });
            s.Updates.Add(new PackageUpdate(git, "2.55", "2.56"));
        });
        await services.Sources!.RefreshAsync();
        vm.Navigate(NavItem.Updates);
        var updates = Assert.IsType<UpdatesViewModel>(vm.CurrentPage);
        await Until(() => updates.SourceUpdates.Count == 1);

        Assert.Equal(("2.55", "2.56"), (updates.SourceUpdates[0].FromVersion, updates.SourceUpdates[0].ToVersion));
        Assert.Equal("Update", updates.SourceUpdates[0].Card.ActionText);
        Assert.False(updates.IsUpToDate);
        updates.UpdateAll();
        await Until(() => source.Ran.Count == 1);
        Assert.Equal((OperationKind.Update, "Git.Git"), (source.Ran[0].Kind, source.Ran[0].Package.Id));
        await Until(() => updates.SourceUpdates.Count == 0);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Skip_this_version_moves_an_update_aside_and_the_badge_stops_counting_it()
    {
        var (window, vm, _, services) = Open(s =>
        {
            var docker = s.Package("Docker.DockerDesktop", "Docker Desktop", "4.103.0");
            s.Installed.Add(docker with { Version = "4.102.0" });
            s.Updates.Add(new PackageUpdate(docker, "4.102.0", "4.103.0"));
        });
        await services.Sources!.RefreshAsync();
        vm.Navigate(NavItem.Updates);
        var updates = Assert.IsType<UpdatesViewModel>(vm.CurrentPage);
        await Until(() => updates.SourceUpdates.Count == 1);
        Assert.Equal(1, vm.UpdateCount);

        updates.SkipSourceUpdateCommand.Execute(updates.SourceUpdates[0]);
        Assert.Empty(updates.SourceUpdates);
        Assert.Single(updates.SkippedSourceUpdates);
        Assert.Equal(0, vm.UpdateCount);
        Assert.Contains("pm:Docker.DockerDesktop@4.103.0", services.Settings.IgnoredUpdates);

        updates.UnskipSourceUpdateCommand.Execute(updates.SkippedSourceUpdates[0]);
        Assert.Single(updates.SourceUpdates);
        Assert.Equal(1, vm.UpdateCount);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Automatic_updates_leave_other_sources_alone_unless_asked()
    {
        var (window, vm, source, services) = Open(s =>
        {
            var git = s.Package("Git.Git", "Git", "2.56");
            s.Updates.Add(new PackageUpdate(git, "2.55", "2.56"));
        });
        await services.Sources!.RefreshAsync();
        vm.Navigate(NavItem.Updates);
        var updates = Assert.IsType<UpdatesViewModel>(vm.CurrentPage);
        await Until(() => updates.SourceUpdates.Count == 1);

        updates.UpdateAll(includeOtherSources: services.Settings.UpdateOtherSourcesAutomatically);
        await Task.Delay(200);
        Assert.Empty(source.Ran);

        services.Settings.UpdateOtherSourcesAutomatically = true;
        updates.UpdateAll(includeOtherSources: services.Settings.UpdateOtherSourcesAutomatically);
        await Until(() => source.Ran.Count == 1);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_package_page_shows_what_its_source_says()
    {
        var (window, vm, source, services) = Open(s => s.Catalogue.Add(s.Package("Git.Git", "Git", "2.56")));
        var page = new PackageDetailsViewModel(vm, source.Catalogue[0]);
        vm.NavigateTo(page);
        await Until(() => page.Details is not null);

        Assert.Equal("All about Git.", page.Description);
        Assert.Contains(page.Facts, f => f.Label == "Licence" && f.Value == "MIT");
        Assert.Contains(page.Facts, f => f.Label == "Version" && f.Value == "2.56");
        Assert.Equal("Get", page.Card.ActionText);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Copying_the_command_is_said_on_the_button_and_not_in_a_note()
    {
        var (window, vm, source, _) = Open(s => s.Catalogue.Add(s.Package("@openai/codex", "codex", "0.179.0")));
        string? copied = null;
        vm.CopyText = text => { copied = text; return Task.CompletedTask; };
        var page = new PackageDetailsViewModel(vm, source.Catalogue[0]);
        vm.NavigateTo(page);
        await Until(() => page.Details is not null);
        await Settle(200);
        Control Find(string name) => window.GetVisualDescendants().OfType<Control>().Single(c => c.Name == name);
        var width = Find("CopyCommandButton").Bounds.Width;

        // As someone in a hurry does.
        await page.CopyCommandLineCommand.ExecuteAsync(null);
        await page.CopyCommandLineCommand.ExecuteAsync(null);
        await Settle(100);

        Assert.Equal("danstore install pm:@openai/codex", copied);
        Assert.Equal(copied, page.CommandLine);
        Assert.Empty(vm.Toasts);
        Assert.True(Find("CommandCopiedMark").IsEffectivelyVisible);
        Assert.Equal("Copied", vm.PoliteAnnouncement.TrimEnd('\u200B'));
        // Nothing jumps as it changes.
        Assert.Equal(width, Find("CopyCommandButton").Bounds.Width);
        await Shot(window, "3b-command-copied");

        await Until(() => !page.CommandCopied.IsShown);
        Assert.False(Find("CommandCopiedMark").IsEffectivelyVisible);

        // Windows refuses when another app has the clipboard open: that one is a note.
        vm.CopyText = _ => Task.FromException(new InvalidOperationException("clipboard busy (test)"));
        await page.CopyCommandLineCommand.ExecuteAsync(null);
        Assert.False(page.CommandCopied.IsShown);
        Assert.Equal("Couldn't copy the command", Assert.Single(vm.Toasts).Title);
        window.Close();
    }

    [AvaloniaFact]
    public void A_copy_without_the_danstore_command_shows_its_full_path()
    {
        var (window, vm, source, _) = Open(s => s.Catalogue.Add(s.Package("Git.Git", "Git", "2.56")));
        vm.TerminalProgram = @"D:\Tools\DanStore\bin\danstore.exe";
        Assert.Equal(@"D:\Tools\DanStore\bin\danstore.exe install pm:Git.Git", new PackageDetailsViewModel(vm, source.Catalogue[0]).CommandLine);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Settings_turns_a_source_off_and_remembers_only_what_differs()
    {
        var (window, vm, _, services) = Open();
        var sources = new SourcesViewModel(vm);
        vm.NavigateTo(sources);
        await Until(() => sources.Rows.Count == 2);

        var row = sources.Rows.Single(r => r.Id == "pm");
        Assert.True(row.IsFound);
        Assert.Equal("Ready · version 1.0", row.StatusText);
        row.IsOn = false;
        Assert.False(services.Settings.Sources["pm"]);
        row.IsOn = true;
        Assert.False(services.Settings.Sources.ContainsKey("pm"));
        window.Close();
    }

    /// <summary>Set DANSTORE_SOURCES_SHOTS to a folder to keep pictures of every new screen.</summary>
    private static readonly string? ShotsFolder = Environment.GetEnvironmentVariable("DANSTORE_SOURCES_SHOTS");

    private static async Task Shot(MainWindow window, string name)
    {
        await Settle(800);
        if (ShotsFolder is null) return;
        Directory.CreateDirectory(ShotsFolder);
        window.CaptureRenderedFrame()?.Save(Path.Combine(ShotsFolder, name + ".png"));
    }

    [AvaloniaFact]
    public async Task Pictures_of_every_new_screen()
    {
        var (window, vm, source, services) = Open(s =>
        {
            s.Catalogue.Add(s.Package("VideoLAN.VLC", "VLC media player", "3.0.21") with { Summary = "Plays almost any video or music file." });
            s.Catalogue.Add(s.Package("Git.Git", "Git", "2.56.1"));
            var studio = s.Package("Google.AndroidStudio", "Android Studio", "2025.2");
            s.Installed.Add(studio with { Version = "2025.1" });
            s.Updates.Add(new PackageUpdate(studio, "2025.1", "2025.2"));
        });
        window.Width = 1280;
        window.Height = 900;
        await services.Sources!.RefreshAsync();

        vm.Home.OnActivated();
        await Until(() => vm.Home.HasMakerApps && vm.Home.PickRows.Count == 1);
        await Shot(window, "1-home");

        var search = new SearchViewModel(vm, "VLC");
        vm.NavigateTo(search);
        await Until(() => search.SourceResults.Count > 0 && !search.IsSearchingSources);
        await Shot(window, "2-search");

        var vlc = source.Catalogue[0];
        var page = new PackageDetailsViewModel(vm, vlc, [vlc, vlc with { Ref = new("chocolatey", "vlc"), Version = "3.0.20" }]);
        vm.NavigateTo(page);
        await Until(() => page.Details is not null);
        await Shot(window, "3-package-page");

        vm.Navigate(NavItem.Updates);
        var updates = Assert.IsType<UpdatesViewModel>(vm.CurrentPage);
        await Until(() => updates.SourceUpdates.Count == 1);
        await Shot(window, "4-updates");

        var sources = new SourcesViewModel(vm);
        vm.NavigateTo(sources);
        await Until(() => sources.Rows.Count == 2);
        await Shot(window, "5-sources");
        window.Close();
    }

    [AvaloniaFact]
    public async Task Without_the_Microsoft_Store_every_page_shows_the_other_sources()
    {
        // As on Linux and macOS.
        var (window, vm, _, services) = Open(s =>
        {
            s.Catalogue.Add(s.Package("org.videolan.VLC", "VLC media player", "3.0.21") with { Summary = "Plays almost any video or music file." });
            s.Installed.Add(s.Package("org.gimp.GIMP", "GIMP", "3.0.4"));
        }, store: false);
        window.Width = 1280;
        window.Height = 900;
        await services.Sources!.RefreshAsync();
        Assert.False(vm.StoreAvailable);
        Assert.Equal("Search apps", vm.SearchHint);

        // Apps and Games are the Store's: Ctrl+2 lands on Home.
        vm.Navigate(NavItem.Apps);
        Assert.Same(vm.Home, vm.CurrentPage);

        vm.Home.OnActivated();
        await Until(() => vm.Home.HasMakerApps && vm.Home.PickRows.Count == 1);
        Assert.Empty(vm.Home.Rows);
        Assert.Null(vm.Home.Error);
        await Shot(window, "6-home-without-store");

        var search = new SearchViewModel(vm, "VLC");
        vm.NavigateTo(search);
        await Until(() => !search.IsLoading && !search.IsSearchingSources);
        Assert.Equal(["VLC media player"], search.SourceResults.Select(r => r.Title));
        Assert.False(search.IsEmpty);
        Assert.Equal("Apps", search.SourcesHeading);
        await Shot(window, "7-search-without-store");

        vm.Navigate(NavItem.Library);
        Assert.True(vm.Library.IsOtherSources);
        await Until(() => vm.Library.Packages.Count == 1);
        await Shot(window, "8-library-without-store");
        window.Close();
    }
}
