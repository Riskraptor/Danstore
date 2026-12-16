using System.Net;
using DanStore.Core.Sources;
using DanStore.Core.Sources.Managers.DotnetTool;
using DanStore.Core.Sources.Process;

namespace DanStore.Tests.Sources;

/// <summary>
/// .NET tools: "dotnet tool search" (captured, plain and --detail) and NuGet's
/// version list (captured, trimmed); "dotnet tool list -g" written by hand in
/// its layout; and the commands DanStore gives dotnet.
/// </summary>
public sealed class DotnetToolSourceTests
{
    private static string Fixture(string name) => DevToolsHttp.Fixture("dotnettool", name);

    private static (DotnetToolSource Source, FakeProcessRunner Runner, DevToolsHttp Http) Dotnet(Action<FakeProcessRunner>? answers = null, Action<DevToolsHttp>? web = null)
    {
        var runner = new FakeProcessRunner().On("--version", "10.0.405");
        answers?.Invoke(runner);
        var http = new DevToolsHttp();
        web?.Invoke(http);
        return (new DotnetToolSource(runner, FakeProcessRunner.FinderWith(OsKind.Windows, "dotnet.exe"), http.Client), runner, http);
    }

    [Fact]
    public async Task Search_reads_the_table_by_words_so_authors_with_spaces_dont_matter()
    {
        var (dotnet, runner, _) = Dotnet(r => r.On("tool search", Fixture("search-dotnet-ef.txt")));
        var results = await dotnet.SearchAsync("dotnet-ef", default);

        Assert.Equal(["dotnet-ef", "microsoft.dotnet-openapi", "dotnet-sql-cache", "dotnet-mgfxc", "dotnet-encrypt"], results.Select(r => r.Id));
        Assert.Equal(new PackageRef("dotnet-tool", "dotnet-ef"), results[0].Ref);
        Assert.Equal(("11.0.1", "Microsoft"), (results[0].Version, results[0].Publisher));
        Assert.Equal(("3.8.6.1", "MonoGame Team"), (results[3].Version, results[3].Publisher));
        Assert.Equal("tool search dotnet-ef --take 20", runner.Commands[^1]);
    }

    [Fact]
    public async Task Search_keeps_its_columns_right_when_names_are_in_other_scripts_and_versions_carry_build_info()
    {
        const string output = """
            Package ID                       Latest Version      Authors                     Downloads      Verified
            --------------------------------------------------------------------------------------------------------
            volo.abp.cli                     11.0.1              Volo.Abp.Cli                1695353        x       
            abpvue                           0.2.3               赵坤                          4756                   
            passingwind.abpprojecttools      1.0.1+4118394f      Passingwind                 8113                   
            """;
        var (dotnet, _, _) = Dotnet(r => r.On("tool search", output));
        var results = await dotnet.SearchAsync("abp", default);

        Assert.Equal([("volo.abp.cli", "11.0.1", "Volo.Abp.Cli"), ("abpvue", "0.2.3", "赵坤"), ("passingwind.abpprojecttools", "1.0.1+4118394f", "Passingwind")],
            results.Select(r => (r.Id, r.Version!, r.Publisher!)));
    }

    [Fact]
    public async Task Search_with_no_results_or_only_option_like_words_is_an_empty_list()
    {
        var (dotnet, runner, _) = Dotnet(r => r.On("tool search", "Could not find any results."));
        Assert.Empty(await dotnet.SearchAsync("zzqqxxnothingxx", default));
        Assert.Empty(await dotnet.SearchAsync("--", default));
        await dotnet.SearchAsync("--take 5", default);
        Assert.Equal("tool search take 5 --take 20", runner.Commands[^1]);
    }

    [Fact]
    public async Task Installed_comes_from_dotnet_tool_list()
    {
        var (dotnet, runner, _) = Dotnet(r => r.On("tool list", Fixture("tool-list-global.txt")));
        var installed = await dotnet.ListInstalledAsync(default);

        Assert.Equal([("dotnet-ef", "10.0.1"), ("dotnetsay", "2.1.7"), ("example.tool-demo", "1.4.0-beta")], installed.Select(p => (p.Id, p.Version!)));
        Assert.Equal("tool list -g", runner.Commands[^1]);
    }

    [Fact]
    public async Task Updates_compare_each_tool_with_the_newest_version_on_nuget()
    {
        var (dotnet, _, http) = Dotnet(
            r => r.On("tool list", Fixture("tool-list-global.txt")),
            h => h.On("flatcontainer/dotnet-ef/index.json", Fixture("nuget-index-dotnet-ef.json"))
                  .On("flatcontainer/example.tool-demo/index.json", """{"versions":["1.3.0","1.4.0","1.5.0-beta"]}"""));
        var updates = await dotnet.ListUpdatesAsync(default);

        // The pre-releases of 11.0.0 are passed over; a stable 1.4.0 is newer than the installed 1.4.0-beta; dotnetsay isn't on nuget.org's list, so it's left alone.
        Assert.Equal([("dotnet-ef", "10.0.1", "11.0.1"), ("example.tool-demo", "1.4.0-beta", "1.4.0")], updates.Select(u => (u.Package.Id, u.InstalledVersion, u.NewVersion)));
        Assert.Equal(3, http.Requests.Count);
        Assert.Equal("DanStore", http.UserAgents.Distinct().Single());
    }

    [Fact]
    public async Task When_nuget_cant_be_reached_there_are_no_updates_rather_than_an_error()
    {
        var (dotnet, _, _) = Dotnet(r => r.On("tool list", Fixture("tool-list-global.txt")), h => h.On("nuget.org", "", HttpStatusCode.ServiceUnavailable));
        Assert.Empty(await dotnet.ListUpdatesAsync(default));
    }

    [Fact]
    public async Task Details_come_from_the_detail_search_of_exactly_that_tool()
    {
        var (dotnet, runner, _) = Dotnet(r => r.On("tool search", Fixture("search-detail-dotnet-ef.txt")));
        var details = await dotnet.GetDetailsAsync("dotnet-ef", default);

        Assert.NotNull(details);
        Assert.Equal(("dotnet-ef", "11.0.1", "Microsoft"), (details.Package.Id, details.Package.Version, details.Package.Publisher));
        Assert.Equal("Entity Framework Core Tools for the .NET Command-Line Interface.", details.Package.Summary);
        Assert.StartsWith("Entity Framework Core Tools for the .NET Command-Line Interface.\n\nEnables these commonly used dotnet-ef commands:\ndotnet ef migrations add", details.Description);
        Assert.EndsWith("dotnet ef database update", details.Description);
        Assert.Equal(["Entity", "Framework", "Core", "entity-framework-core", "EF", "Data", "O/RM", "EntityFramework", "EntityFrameworkCore", "EFCore"], details.Tags);
        Assert.Equal("nuget.org", details.DownloadsFrom);
        Assert.Equal("tool search dotnet-ef --detail --take 10", runner.Commands[^1]);
        Assert.Null(await dotnet.GetDetailsAsync("some-other-tool", default));
        Assert.Null(await dotnet.GetDetailsAsync("--help", default));
    }

    [Theory]
    [InlineData(OperationKind.Install, null, "tool install -g dotnet-ef")]
    [InlineData(OperationKind.Install, "9.0.0", "tool install -g dotnet-ef --version 9.0.0")]
    [InlineData(OperationKind.Update, null, "tool update -g dotnet-ef")]
    [InlineData(OperationKind.Update, "11.0.1", "tool update -g dotnet-ef --version 11.0.1")]
    [InlineData(OperationKind.Uninstall, null, "tool uninstall -g dotnet-ef")]
    public async Task Each_operation_runs_exactly_these_arguments(OperationKind kind, string? version, string expected)
    {
        var (dotnet, runner, _) = Dotnet(r => r.On("tool", "You can invoke the tool using the following command: dotnet-ef"));
        var result = await dotnet.RunAsync(new PackageOperation(kind, new("dotnet-tool", "dotnet-ef")) { Version = version, Title = "dotnet-ef" }, null, default);

        Assert.True(result.Succeeded);
        Assert.Equal(expected, runner.Commands[^1]);
        Assert.Equal("en", runner.Ran.Last().Environment!["DOTNET_CLI_UI_LANGUAGE"]);
    }

    [Theory]
    [InlineData("error NU1101: Unable to find package zzqq. No packages exist with this id in source(s): nuget.org", "nuget.org doesn't have dotnet-ef. Check the name and try again.")]
    [InlineData("error NU1102: Unable to find package dotnet-ef with version (>= 99.0.0)", "nuget.org doesn't have that version of dotnet-ef. Pick another version and try again.")]
    [InlineData("Tool 'dotnet-ef' is already installed.", "dotnet-ef is already installed. Use update to get the newest version.")]
    [InlineData("Tool 'dotnet-ef' is not currently installed.", "dotnet-ef isn't installed as a .NET tool.")]
    [InlineData("error NU1301: Unable to load the service index for source https://api.nuget.org/v3/index.json.", "The .NET tool couldn't reach the internet to get dotnet-ef. Check your connection and try again.")]
    [InlineData("The process cannot access the file because it is being used by another process.", "dotnet-ef is open or in use. Close it and try again.")]
    [InlineData("something unexpected", "dotnet tool couldn't install dotnet-ef (it stopped with code 1). Details has what it said.")]
    public async Task A_failure_says_what_went_wrong_in_plain_words(string said, string message)
    {
        var (dotnet, _, _) = Dotnet(r => r.On("tool", "", exitCode: 1, error: said));
        var result = await dotnet.RunAsync(new PackageOperation(OperationKind.Install, new("dotnet-tool", "dotnet-ef")) { Title = "dotnet-ef" }, null, default);
        Assert.False(result.Succeeded);
        Assert.Equal(message, result.Message);
    }

    [Fact]
    public async Task An_unsafe_name_or_version_is_refused_before_anything_runs()
    {
        var (dotnet, runner, _) = Dotnet();
        var name = await dotnet.RunAsync(new PackageOperation(OperationKind.Install, new("dotnet-tool", "x --add-source evil")), null, default);
        var version = await dotnet.RunAsync(new PackageOperation(OperationKind.Install, new("dotnet-tool", "x")) { Version = "1 --add-source" }, null, default);
        Assert.False(name.Succeeded);
        Assert.False(version.Succeeded);
        Assert.DoesNotContain(runner.Commands, c => c.StartsWith("tool install", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(@"C:\Users\me\AppData\Local\Microsoft\dotnet\dotnet.exe")]
    [InlineData(@"C:\Program Files\dotnet\dotnet.exe")]
    public async Task Dotnet_is_found_in_its_own_folders_even_when_PATH_misses_it(string path)
    {
        var finder = new ExecutableFinder(OsKind.Windows,
            n => n switch { "PATH" => @"C:\tools", "LOCALAPPDATA" => @"C:\Users\me\AppData\Local", "ProgramFiles" => @"C:\Program Files", _ => null },
            p => p == path);
        var dotnet = new DotnetToolSource(new FakeProcessRunner().On("--version", "10.0.405"), finder, new DevToolsHttp().Client);
        var status = await dotnet.DetectAsync(default);
        Assert.True(status.Found);
        Assert.Equal(path, status.Path);
    }

    [Theory]
    [InlineData("/home/me/.dotnet/dotnet")]
    [InlineData("/usr/local/share/dotnet/dotnet")]
    public async Task On_Linux_and_macOS_dotnet_is_found_in_the_home_and_shared_folders(string path)
    {
        var finder = new ExecutableFinder(OsKind.MacOS, n => n switch { "PATH" => "/usr/bin", "HOME" => "/home/me", _ => null }, p => p == path);
        var dotnet = new DotnetToolSource(new FakeProcessRunner().On("--version", "10.0.405"), finder, new DevToolsHttp().Client);
        Assert.True((await dotnet.DetectAsync(default)).Found);
    }

    [Fact]
    public async Task Without_dotnet_the_source_says_so_and_how_to_get_it()
    {
        var dotnet = new DotnetToolSource(new FakeProcessRunner(), FakeProcessRunner.FinderWith(OsKind.Linux), new DevToolsHttp().Client);
        var status = await dotnet.DetectAsync(default);

        Assert.False(status.Found);
        Assert.Equal("dotnet tool isn't installed on this computer.", status.Problem);
        Assert.Equal("https://dotnet.microsoft.com/download", status.GetItUrl);
        Assert.Empty(await dotnet.SearchAsync("ef", default));
        Assert.Empty(await dotnet.ListUpdatesAsync(default));
    }

    [Theory]
    [InlineData(OsKind.Windows)]
    [InlineData(OsKind.Linux)]
    [InlineData(OsKind.MacOS)]
    public void Dotnet_tools_run_everywhere(OsKind os) => Assert.True(Dotnet().Source.RunsOn(os));
}
