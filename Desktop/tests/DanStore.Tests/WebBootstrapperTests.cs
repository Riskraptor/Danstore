using System.Net;
using System.Reflection;
using System.Text;
using DanStore.Core.Jobs;
using DanStore.Core.Platform;
using DanStore.Core.Store;

namespace DanStore.Tests;

/// <summary>
/// Visual Studio Code's Store listing installs through a small bootstrapper
/// that downloads the real setup out of sight and gives up at the first slow
/// answer; DanStore downloads the real setup itself.
/// </summary>
public class WebBootstrapperTests
{
    private const string VsCode = "XP9KHM4BK9FZ7Q";
    private const string Stub = "https://github.com/microsoft/vscode-winsta11er/releases/download/v0.0.5/vscode-winsta11er-x64.exe";

    /// <summary>What code.visualstudio.com answered on 9 December 2026.</summary>
    private const string Answer = """
        {"url":"https://vscode.download.prss.microsoft.com/dbazure/download/stable/c1c08d4bc39acf595a956a93846b9cd257d466af/VSCodeUserSetup-x64-1.150.0.exe",
         "name":"1.150.0","version":"c1c08d4bc39acf595a956a93846b9cd257d466af","productVersion":"1.150.0",
         "hash":"54669df5c325fdd3d4ff20b5dcd3203422f14407","timestamp":1796794017510,
         "sha256hash":"1161AB3A843639B8551F28CD0B2C054DBB8DA76EFCB19DC313F01AA6485FC105","supportsFastUpdate":true}
        """;

    /// <summary>The parts of the Store's manifest for Visual Studio Code that matter here.</summary>
    private const string Manifest = """
        {"Data":{"PackageIdentifier":"XP9KHM4BK9FZ7Q","Versions":[{"PackageVersion":"1.113.0",
          "DefaultLocale":{"PackageName":"Visual Studio Code","Publisher":"Microsoft Corporation"},
          "Installers":[
            {"InstallerUrl":"https://github.com/microsoft/vscode-winsta11er/releases/download/v0.0.5/vscode-winsta11er-x64.exe","Architecture":"x64","InstallerType":"exe","Scope":"user",
             "InstallerSha256":"9490453f2d73eb32f365c631bbad3b9d4837af27ce31ad6cb3dad56c50b0a5fa",
             "ExpectedReturnCodes":[{"InstallerReturnCode":2,"ReturnResponse":"cancelledByUser"}],
             "AppsAndFeaturesEntries":[{"DisplayName":"Microsoft Visual Studio Code (User)"}]},
            {"InstallerUrl":"https://github.com/microsoft/vscode-winsta11er/releases/download/v0.0.5/vscode-winsta11er-arm64.exe","Architecture":"arm64","InstallerType":"exe","Scope":"user",
             "ExpectedReturnCodes":[{"InstallerReturnCode":2,"ReturnResponse":"cancelledByUser"}]}
          ]}]}}
        """;

    private static Win32Installer Installer(string url, string architecture = "x64") =>
        new(url, architecture, "exe", "user", null, "9490453f2d73eb32f365c631bbad3b9d4837af27ce31ad6cb3dad56c50b0a5fa", null, null, null,
            [], new Dictionary<int, string> { [2] = "cancelledByUser" }, ["Microsoft Visual Studio Code (User)"], []);

    private static Win32InstallChoice Bootstrapper() => new(Installer(Stub), "vscode-winsta11er-x64.exe", null, false, false);

    [Theory]
    [InlineData(Stub, "x64", "https://update.code.visualstudio.com/api/update/win32-x64-user/stable/latest")]
    [InlineData("https://github.com/microsoft/vscode-winsta11er/releases/download/v0.0.5/vscode-winsta11er-arm64.exe", "arm64", "https://update.code.visualstudio.com/api/update/win32-arm64-user/stable/latest")]
    [InlineData("https://github.com/microsoft/vscode-winsta11er/releases/download/v0.0.6/vscode-winsta11er-x86.exe", "x86", "https://update.code.visualstudio.com/api/update/win32-user/stable/latest")]
    [InlineData("https://github.com/microsoft/vscode-winsta11er/releases/download/v0.0.6/vscode-winsta11er-insiders-x64.exe", "x64", "https://update.code.visualstudio.com/api/update/win32-x64-user/insider/latest")]
    [InlineData("https://github.com/microsoft/vscode-winsta11er/releases/download/v0.0.6/vscode-winsta11er-insiders-arm64.exe", "arm64", "https://update.code.visualstudio.com/api/update/win32-arm64-user/insider/latest")]
    [InlineData("https://github.com/someone-else/installer/releases/download/v1/setup.exe", "x64", null)]
    [InlineData("https://example.com/microsoft/vscode-winsta11er/setup.exe", "x64", null)]
    [InlineData("https://vscode.download.prss.microsoft.com/VSCodeUserSetup-x64-1.150.0.exe", "x64", null)]
    public void Visual_Studio_Codes_store_installer_is_recognised_for_each_processor_and_nothing_else_is(string url, string architecture, string? lookup) =>
        Assert.Equal(lookup, WebBootstrappers.LookupUrl(Installer(url, architecture)));

    [Fact]
    public void The_real_setup_takes_the_bootstrappers_place_with_its_checksum_and_quiet_options()
    {
        var real = WebBootstrappers.RealInstaller(Bootstrapper(), Answer);

        Assert.NotNull(real);
        Assert.Equal("https://vscode.download.prss.microsoft.com/dbazure/download/stable/c1c08d4bc39acf595a956a93846b9cd257d466af/VSCodeUserSetup-x64-1.150.0.exe", real.Installer.Url);
        Assert.Equal("1161ab3a843639b8551f28cd0b2c054dbb8da76efcb19dc313f01aa6485fc105", real.Installer.Sha256);
        Assert.Equal("VSCodeUserSetup-x64-1.150.0.exe", real.FileName);
        // How the bootstrapper runs it, without message boxes or a restart.
        Assert.Equal("/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /MERGETASKS=!runcode", real.SilentArguments);
        Assert.False(real.IsMsi);
        Assert.False(real.NeedsElevation);
        // Still found in Installed apps under the listing's name.
        Assert.Equal(["Microsoft Visual Studio Code (User)"], real.Installer.DisplayNames);
        // The bootstrapper's "2 = cancelled by the user" isn't the setup's: a failure isn't called a cancel.
        Assert.Empty(real.Installer.ReturnCodes);
        var failed = InstallManager.InterpretExit(2, real.Installer, "Visual Studio Code", silent: true);
        Assert.False(failed.Succeeded);
        Assert.DoesNotContain("cancel", failed.Message, StringComparison.OrdinalIgnoreCase);
        Assert.True(InstallManager.InterpretExit(0, real.Installer, "Visual Studio Code", silent: true).Succeeded);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("<html>Sign in to this Wi-Fi</html>")]
    [InlineData("""{"url":"http://vscode.download.prss.microsoft.com/VSCodeUserSetup-x64-1.150.0.exe","sha256hash":"1161ab3a843639b8551f28cd0b2c054dbb8da76efcb19dc313f01aa6485fc105"}""")]
    [InlineData("""{"url":"https://vscode.download.prss.microsoft.com/VSCodeUserSetup-x64-1.150.0.exe"}""")]
    [InlineData("""{"url":"https://vscode.download.prss.microsoft.com/VSCodeUserSetup-x64-1.150.0.exe","sha256hash":"54669df5c325fdd3d4ff20b5dcd3203422f14407"}""")]
    [InlineData("""{"url":"https://vscode.download.prss.microsoft.com/VSCodeUserSetup-x64-1.150.0.exe","sha256hash":"zz61ab3a843639b8551f28cd0b2c054dbb8da76efcb19dc313f01aa6485fc105"}""")]
    [InlineData("""{"sha256hash":"1161ab3a843639b8551f28cd0b2c054dbb8da76efcb19dc313f01aa6485fc105"}""")]
    public void An_answer_DanStore_cant_check_leaves_the_stores_own_installer(string? answer) =>
        Assert.Null(WebBootstrappers.RealInstaller(Bootstrapper(), answer));

    [Fact]
    public async Task Installing_Visual_Studio_Code_downloads_its_real_setup_not_the_bootstrapper()
    {
        var server = new Server();
        server.Routes["/packageManifests/XP9KHM4BK9FZ7Q"] = () => (HttpStatusCode.OK, Manifest);
        server.Routes["update.code.visualstudio.com/api/update/win32-x64-user/stable/latest"] = () => (HttpStatusCode.OK, Answer);

        var source = Assert.IsType<Win32Source>(await Store(server).ResolveAsync(VsCode, preferUserScope: true, CancellationToken.None));

        Assert.EndsWith("/VSCodeUserSetup-x64-1.150.0.exe", source.Choice.Installer.Url);
        Assert.Equal("1161ab3a843639b8551f28cd0b2c054dbb8da76efcb19dc313f01aa6485fc105", source.Choice.Installer.Sha256);
        // The version it really installs, not the listing's 1.113.0.
        Assert.Equal("1.150.0", source.Version);
        Assert.Equal(1, server.Count("update.code.visualstudio.com"));
        Assert.Equal(0, server.Count("github.com"));
    }

    [Theory]
    [InlineData("{\"productVersion\":\"1.150.0\"}", "1.150.0")]
    [InlineData("{\"productVersion\":\"next\"}", null)]
    [InlineData("{\"name\":\"1.150.0\"}", null)]
    [InlineData("not json", null)]
    [InlineData("", null)]
    public void The_version_shown_is_the_setups_own_when_it_reads_as_one(string answer, string? expected) =>
        Assert.Equal(expected, WebBootstrappers.ProductVersion(answer));

    [Fact]
    public async Task When_the_setups_server_cant_be_reached_it_says_so_in_plain_words()
    {
        var server = new Server();
        server.Routes["/packageManifests/XP9KHM4BK9FZ7Q"] = () => (HttpStatusCode.OK, Manifest);
        server.Routes["update.code.visualstudio.com"] = () => (HttpStatusCode.ServiceUnavailable, "");

        var ex = await Assert.ThrowsAsync<StoreServiceException>(() => Store(server).ResolveAsync(VsCode, preferUserScope: true, CancellationToken.None));

        Assert.Equal("Couldn't reach Visual Studio Code's download server. Check your internet connection, then select Retry.", ex.Message);
        // Asked again before giving up, as every Store call is.
        Assert.True(server.Count("update.code.visualstudio.com") > 1);
    }

    [Fact]
    public async Task If_the_setups_server_names_no_setup_the_stores_own_installer_is_used()
    {
        var server = new Server();
        server.Routes["/packageManifests/XP9KHM4BK9FZ7Q"] = () => (HttpStatusCode.OK, Manifest);
        server.Routes["update.code.visualstudio.com"] = () => (HttpStatusCode.NotFound, "");

        var source = Assert.IsType<Win32Source>(await Store(server).ResolveAsync(VsCode, preferUserScope: true, CancellationToken.None));

        Assert.Equal(Stub, source.Choice.Installer.Url);
    }

    private static StoreService Store(Server server) =>
        new(new StoreHttp(server), X64.Create(), () => StoreMarket.UnitedStates);

    /// <summary>Answers by the first route whose text the URL contains; anything else is 404.</summary>
    private sealed class Server : HttpMessageHandler
    {
        private readonly List<string> _requests = [];
        public Dictionary<string, Func<(HttpStatusCode, string)>> Routes { get; } = [];

        public int Count(string part)
        {
            lock (_requests) return _requests.Count(r => r.Contains(part, StringComparison.Ordinal));
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!.ToString();
            lock (_requests) _requests.Add(url);
            var route = Routes.FirstOrDefault(r => url.Contains(r.Key, StringComparison.Ordinal));
            var (status, body) = route.Value?.Invoke() ?? (HttpStatusCode.NotFound, "");
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    /// <summary>A 64-bit PC that is asked nothing else.</summary>
    public class X64 : DispatchProxy
    {
        public static IPlatform Create() => DispatchProxy.Create<IPlatform, X64>();

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => targetMethod?.Name switch
        {
            "get_SystemArchitecture" => "x64",
            _ => throw new NotSupportedException($"Resolving an installer shouldn't call IPlatform.{targetMethod?.Name}."),
        };
    }
}
