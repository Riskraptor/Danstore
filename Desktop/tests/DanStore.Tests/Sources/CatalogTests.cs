using System.Net;
using System.Security.Cryptography;
using System.Text;
using DanStore.Core.Sources;
using DanStore.Core.Sources.Catalog;

namespace DanStore.Tests.Sources;

/// <summary>
/// The maker's own apps come from one signed catalogue. Nothing in it is
/// trusted unless the signature checks out, and nothing it lists is run
/// unless the file is exactly the one it names.
/// </summary>
public sealed class CatalogTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "danstore-catalog-" + Guid.NewGuid().ToString("N"));
    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private string PublicKey => Convert.ToBase64String(_key.ExportSubjectPublicKeyInfo());

    public void Dispose()
    {
        _key.Dispose();
        try { Directory.Delete(_dir, true); } catch (DirectoryNotFoundException) { }
    }

    private const string Hash = "1744c6016ecacfe4ab001c506db12e78f1079edd16a809dbfa75470fb4b8244d";

    private static string CatalogJson(string kind = "danstore-catalog", string dannifyVersion = "5.3.0") => $$"""
    {
      "kind": "{{kind}}",
      "version": 1,
      "apps": [
        {
          "id": "dannify", "name": "Dannify", "publisher": "Daniel Kavangi", "version": "{{dannifyVersion}}",
          "summary": "Music player: search and play anything.", "categories": ["Music"],
          "installers": [
            { "os": "windows", "arch": "x64", "type": "exe", "url": "https://github.com/Riskraptor/Dannify/releases/download/v5.3.0/Dannify-Setup-5.3.0.exe", "sha256": "{{Hash}}", "size": 25114725, "silentArgs": ["--quiet", "--no-launch"], "detect": { "displayName": "Dannify" } },
            { "os": "linux", "arch": "x64", "type": "deb", "url": "https://github.com/Riskraptor/Dannify/releases/download/v5.3.0/linux-dannify_5.3.0_amd64.deb", "sha256": "{{Hash}}", "size": 18924812, "detect": { "packageName": "dannify" } },
            { "os": "macos", "arch": "arm64", "type": "dmg", "url": "https://github.com/Riskraptor/Dannify/releases/download/v5.3.0/macos-Dannify-5.3.0-arm64.dmg", "sha256": "{{Hash}}", "size": 31914558, "detect": { "appBundle": "Dannify.app" } }
          ]
        },
        {
          "id": "dannex", "name": "Dannex Download Manager", "version": "2.4.4", "summary": "A fast, free download manager.", "categories": ["Downloads"],
          "installers": [
            { "os": "windows", "arch": "x64", "type": "exe", "url": "https://github.com/Riskraptor/dannexdownloadmanager/releases/download/v2.4.4/DannexDownloadManager-2.4.4-setup.exe", "sha256": "{{Hash}}", "size": 110781512, "silentArgs": ["/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART"], "detect": { "displayName": "Dannex Download Manager" } },
            { "os": "linux", "arch": "x64", "type": "appimage", "url": "https://github.com/Riskraptor/dannexdownloadmanager/releases/download/v2.4.4/DannexDownloadManager-2.4.4-linux-x86_64.AppImage", "sha256": "{{Hash}}", "size": 32750072 }
          ]
        },
        {
          "id": "danstore", "name": "DanStore", "version": "1.2.2",
          "installers": [ { "os": "windows", "arch": "x64", "type": "exe", "url": "https://danstore.kavangi.co.ke/downloads/windows/DanStore-1.2.2-x64-setup.exe", "sha256": "{{Hash}}", "size": 16403038, "silentArgs": ["/VERYSILENT"], "detect": { "displayName": "DanStore" } } ]
        }
      ]
    }
    """;

    private string Sign(byte[] data) => Convert.ToBase64String(_key.SignData(data, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence));

    private sealed class Site(Func<string, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public int Requests { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests++;
            return Task.FromResult(answer(request.RequestUri!.AbsolutePath));
        }
    }

    private (CatalogFeed Feed, Site Site) FeedServing(string json, string? signature = null, bool online = true)
    {
        var data = Encoding.UTF8.GetBytes(json);
        var sig = signature ?? Sign(data);
        var site = new Site(path => !online ? throw new HttpRequestException("offline")
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = path.EndsWith(".sig") ? new StringContent(sig) : new ByteArrayContent(data) });
        return (new CatalogFeed(new HttpClient(site), _dir, [PublicKey]) { FreshFor = TimeSpan.Zero }, site);
    }

    [Fact]
    public async Task A_signed_catalogue_is_read()
    {
        var (feed, _) = FeedServing(CatalogJson());
        var catalogue = await feed.GetAsync(default);
        Assert.Equal(["dannify", "dannex", "danstore"], catalogue.Apps.Select(a => a.Id));
        Assert.Equal(["--quiet", "--no-launch"], catalogue.Apps[0].Installers[0].SilentArgs);
    }

    [Fact]
    public async Task A_catalogue_changed_after_signing_is_refused()
    {
        var json = CatalogJson();
        var (feed, _) = FeedServing(json.Replace("5.3.0\"", "9.9.9\""), signature: Sign(Encoding.UTF8.GetBytes(json)));
        Assert.Empty((await feed.GetAsync(default)).Apps);
    }

    [Fact]
    public async Task A_catalogue_signed_by_another_key_is_refused()
    {
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var data = Encoding.UTF8.GetBytes(CatalogJson());
        var (feed, _) = FeedServing(CatalogJson(), Convert.ToBase64String(other.SignData(data, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence)));
        Assert.Empty((await feed.GetAsync(default)).Apps);
    }

    [Fact]
    public void Another_signed_file_is_never_read_as_a_catalogue()
    {
        var data = Encoding.UTF8.GetBytes(CatalogJson(kind: "something-else"));
        Assert.Null(CatalogFeed.Read(data, Sign(data), [PublicKey]));
    }

    [Fact]
    public async Task Offline_the_last_good_copy_is_used_and_checked_again()
    {
        var (online, _) = FeedServing(CatalogJson());
        Assert.Equal(3, (await online.GetAsync(default)).Apps.Count);

        var (offline, _) = FeedServing(CatalogJson(), online: false);
        Assert.Equal(3, (await offline.GetAsync(default)).Apps.Count);

        File.WriteAllText(Path.Combine(_dir, "apps.json"), CatalogJson(dannifyVersion: "9.9.9"));
        var (tampered, _) = FeedServing(CatalogJson(), online: false);
        Assert.Empty((await tampered.GetAsync(default)).Apps);
    }

    [Fact]
    public async Task After_a_failed_fetch_the_site_isnt_asked_again_on_every_look()
    {
        var site = new Site(_ => throw new HttpRequestException("down"));
        var feed = new CatalogFeed(new HttpClient(site), _dir, [PublicKey]) { FreshFor = TimeSpan.Zero, RetryAfter = TimeSpan.FromMinutes(3) };
        Assert.Empty((await feed.GetAsync(default)).Apps);
        Assert.Empty((await feed.GetAsync(default)).Apps);
        Assert.Empty((await feed.GetAsync(default)).Apps);
        Assert.Equal(1, site.Requests);
    }

    [Theory]
    [InlineData(OsKind.Windows, "x64", "exe")]
    [InlineData(OsKind.Windows, "arm64", "exe")]
    [InlineData(OsKind.Linux, "x64", "deb")]
    [InlineData(OsKind.MacOS, "arm64", "dmg")]
    public void The_file_for_this_computer_is_picked(OsKind os, string arch, string type)
    {
        var app = CatalogFeed.Read(Encoding.UTF8.GetBytes(CatalogJson()), Sign(Encoding.UTF8.GetBytes(CatalogJson())), [PublicKey])!.Apps[0];
        Assert.Equal(type, InstallerChoice.Pick(app, os, arch)!.Type);
    }

    [Fact]
    public void Linux_without_apt_gets_the_AppImage_and_an_app_with_no_file_for_this_computer_gets_none()
    {
        var catalogue = CatalogFeed.Read(Encoding.UTF8.GetBytes(CatalogJson()), Sign(Encoding.UTF8.GetBytes(CatalogJson())), [PublicKey])!;
        Assert.Null(InstallerChoice.Pick(catalogue.Apps[0], OsKind.Linux, "x64", type => type == "appimage"));
        Assert.Equal("appimage", InstallerChoice.Pick(catalogue.Apps[1], OsKind.Linux, "x64", type => type == "appimage")!.Type);
        Assert.Null(InstallerChoice.Pick(catalogue.Apps[1], OsKind.MacOS, "arm64"));
        Assert.Null(InstallerChoice.Pick(catalogue.Apps[0], OsKind.Linux, "arm64"));
    }

    [Fact]
    public void A_file_without_https_or_a_proper_SHA256_is_never_picked()
    {
        var app = new CatalogApp
        {
            Id = "x", Name = "X",
            Installers =
            [
                new CatalogInstaller { Os = "windows", Arch = "x64", Type = "exe", Url = "http://example.com/x.exe", Sha256 = Hash },
                new CatalogInstaller { Os = "windows", Arch = "x64", Type = "exe", Url = "https://example.com/x.exe", Sha256 = "abc" },
            ],
        };
        Assert.Null(InstallerChoice.Pick(app, OsKind.Windows, "x64"));
    }

    private sealed class FakeInstaller : IInstallerRunner
    {
        public Dictionary<string, string> Installed { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<(string File, string Args)> Ran { get; } = [];
        public string? Failure { get; set; }
        public bool CanInstall(string type) => type is "exe";
        public Task<string?> InstallAsync(string file, CatalogInstaller installer, CatalogApp app, CancellationToken ct)
        {
            Ran.Add((Path.GetFileName(file), string.Join(' ', installer.SilentArgs)));
            if (Failure is null) Installed[app.Id] = app.Version!;
            return Task.FromResult(Failure);
        }
        public Task<string?> InstalledVersionAsync(CatalogApp app, CancellationToken ct) => Task.FromResult(Installed.GetValueOrDefault(app.Id));
        public Task<string?> UninstallAsync(CatalogApp app, CancellationToken ct) => Task.FromResult(Installed.Remove(app.Id) ? null : $"{app.Name} isn't installed.");
    }

    private sealed class FakeFetcher : IFileFetcher
    {
        public List<(Uri Url, string Sha256)> Fetched { get; } = [];
        public bool Fails { get; set; }
        public Task FetchAsync(Uri url, string path, string sha256, long size, IProgress<double>? progress, CancellationToken ct)
        {
            if (Fails) throw new IOException("The file isn't the one expected.");
            Fetched.Add((url, sha256));
            progress?.Report(1);
            return Task.CompletedTask;
        }
    }

    private KavangiSource Source(FakeInstaller installer, FakeFetcher fetcher, string? json = null) =>
        new(FeedServing(json ?? CatalogJson()).Feed, fetcher, installer, OsKind.Windows, "x64", _dir);

    [Fact]
    public async Task Search_finds_apps_by_name_and_what_they_are_for()
    {
        var source = Source(new FakeInstaller(), new FakeFetcher());
        Assert.Equal(["dannify"], (await source.SearchAsync("music", default)).Select(p => p.Id));
        Assert.Equal(["dannex"], (await source.SearchAsync("download manager", default)).Select(p => p.Id));
        Assert.Equal(new PackageRef("kavangi", "dannify"), (await source.SearchAsync("Dannify", default))[0].Ref);
    }

    [Fact]
    public async Task Installing_downloads_the_listed_file_checks_it_and_runs_it_quietly()
    {
        var (installer, fetcher) = (new FakeInstaller(), new FakeFetcher());
        var result = await Source(installer, fetcher).RunAsync(new PackageOperation(OperationKind.Install, new("kavangi", "dannex")), null, default);

        Assert.True(result.Succeeded);
        Assert.Equal("Dannex Download Manager was installed.", result.Message);
        Assert.Equal(Hash, fetcher.Fetched.Single().Sha256);
        Assert.Equal(("DannexDownloadManager-2.4.4-setup.exe", "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART"), installer.Ran.Single());
    }

    [Fact]
    public async Task A_file_that_isnt_the_listed_one_is_never_run()
    {
        var (installer, fetcher) = (new FakeInstaller(), new FakeFetcher { Fails = true });
        var result = await Source(installer, fetcher).RunAsync(new PackageOperation(OperationKind.Install, new("kavangi", "dannify")), null, default);
        Assert.False(result.Succeeded);
        Assert.Equal("Dannify couldn't be downloaded. Check your connection and try again.", result.Message);
        Assert.Empty(installer.Ran);
    }

    [Fact]
    public async Task An_older_installed_copy_is_an_update_and_DanStore_itself_never_is()
    {
        var installer = new FakeInstaller();
        installer.Installed["dannify"] = "5.2.0.2";
        installer.Installed["dannex"] = "2.4.4";
        installer.Installed["danstore"] = "1.0.0";
        var source = Source(installer, new FakeFetcher());

        var update = Assert.Single(await source.ListUpdatesAsync(default));
        Assert.Equal(("dannify", "5.2.0.2", "5.3.0"), (update.Package.Id, update.InstalledVersion, update.NewVersion));
        Assert.Equal(["dannify", "dannex", "danstore"], (await source.ListInstalledAsync(default)).Select(p => p.Id));
        var refused = await source.RunAsync(new PackageOperation(OperationKind.Update, new("kavangi", "danstore")), null, default);
        Assert.False(refused.Succeeded);
    }

    [Fact]
    public async Task Uninstalling_removes_it()
    {
        var installer = new FakeInstaller();
        installer.Installed["dannify"] = "5.3.0";
        var result = await Source(installer, new FakeFetcher()).RunAsync(new PackageOperation(OperationKind.Uninstall, new("kavangi", "dannify")), null, default);
        Assert.True(result.Succeeded);
        Assert.Empty(installer.Installed);
    }

    [Theory]
    [InlineData("Dannify", "Dannify", true)]
    [InlineData("Dannify 5.3.0", "Dannify", true)]
    [InlineData("Dannex Download Manager version 2.4.4", "Dannex Download Manager", true)]
    [InlineData("Dannex Download Manager (x64)", "Dannex Download Manager", true)]
    [InlineData("Dannify Tools", "Dannify", false)]
    [InlineData("DanStore Helper", "DanStore", false)]
    public void An_installed_program_matches_by_its_name_with_or_without_a_version(string installed, string name, bool matches) =>
        Assert.Equal(matches, WindowsInstallerRunner.IsNamed(installed, name));
}
