using DanStore.Core.Sources;
using DanStore.Core.Sources.Managers.Npm;
using DanStore.Core.Sources.Process;

namespace DanStore.Tests.Sources;

/// <summary>
/// npm, read from its real JSON (search and view captured from npm 11; the
/// installed and outdated lists written by hand in the same layout) and the
/// commands DanStore gives it.
/// </summary>
public sealed class NpmSourceTests
{
    private static string Fixture(string name) => DevToolsHttp.Fixture("npm", name);

    private static (NpmSource Source, FakeProcessRunner Runner) Npm(OsKind os = OsKind.Windows, Action<FakeProcessRunner>? answers = null)
    {
        var runner = new FakeProcessRunner().On("--version", "10.9.2");
        answers?.Invoke(runner);
        var tool = os == OsKind.Windows ? "npm.cmd" : "npm";
        return (new NpmSource(runner, FakeProcessRunner.FinderWith(os, tool), os), runner);
    }

    [Fact]
    public async Task Search_reads_names_versions_and_links_from_the_json()
    {
        var (npm, runner) = Npm(answers: r => r.On("search", Fixture("search-typescript.json")));
        var results = await npm.SearchAsync("typescript", default);

        Assert.Equal(["typescript", "@babel/preset-typescript", "@typescript-eslint/scope-manager"], results.Take(3).Select(r => r.Id));
        Assert.Equal(new PackageRef("npm", "typescript"), results[0].Ref);
        Assert.Equal("7.0.2", results[0].Version);
        Assert.Equal("TypeScript is a language for application scale JavaScript development", results[0].Summary);
        Assert.Equal("https://www.typescriptlang.org/", results[0].Homepage);
        Assert.Equal("search typescript --json --searchlimit=25", runner.Commands[^1]);
    }

    [Fact]
    public async Task A_search_word_that_looks_like_an_option_is_never_passed_as_one()
    {
        var (npm, runner) = Npm(answers: r => r.On("search", "[]"));
        await npm.SearchAsync("--prefix -g react", default);
        Assert.Equal("search prefix g react --json --searchlimit=25", runner.Commands[^1]);
        Assert.Empty(await npm.SearchAsync("   ", default));
        Assert.Single(runner.Commands, c => c.StartsWith("search", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Search_that_prints_something_else_is_an_empty_list()
    {
        var (npm, _) = Npm(answers: r => r.On("search", "npm error code ENOTFOUND", exitCode: 1));
        Assert.Empty(await npm.SearchAsync("typescript", default));
    }

    [Fact]
    public async Task Installed_lists_global_packages_and_leaves_out_broken_ones_even_when_npm_exits_with_1()
    {
        var (npm, runner) = Npm(answers: r => r.On("ls", Fixture("ls-global.json"), exitCode: 1));
        var installed = await npm.ListInstalledAsync(default);

        Assert.Equal(["@angular/cli", "corepack", "npm", "typescript"], installed.Select(p => p.Id));
        Assert.Equal("19.2.4", installed[0].Version);
        Assert.Equal("ls -g --json --depth=0", runner.Commands[^1]);
    }

    [Fact]
    public async Task Updates_have_the_installed_and_newest_version_and_npm_exiting_with_1_is_normal()
    {
        var (npm, runner) = Npm(answers: r => r.On("outdated", Fixture("outdated-global.json"), exitCode: 1));
        var updates = await npm.ListUpdatesAsync(default);

        Assert.Equal(["@angular/cli", "typescript"], updates.Select(u => u.Package.Id));
        Assert.Equal(("19.2.4", "22.3.1"), (updates[0].InstalledVersion, updates[0].NewVersion));
        Assert.Equal("outdated -g --json", runner.Commands[^1]);
    }

    [Fact]
    public async Task No_updates_is_an_empty_list()
    {
        var (npm, _) = Npm(answers: r => r.On("outdated", "", exitCode: 0));
        Assert.Empty(await npm.ListUpdatesAsync(default));
    }

    [Fact]
    public async Task Details_come_from_npm_view_for_exactly_the_fields_wanted()
    {
        var (npm, runner) = Npm(answers: r => r.On("view", Fixture("view-angular-cli.json")));
        var details = await npm.GetDetailsAsync("@angular/cli", default);

        Assert.NotNull(details);
        Assert.Equal(("@angular/cli", "22.3.1"), (details.Package.Id, details.Package.Version));
        Assert.Equal("Angular Authors", details.Package.Publisher);
        Assert.Equal("MIT", details.License);
        Assert.Equal("CLI tool for Angular", details.Description);
        Assert.Equal("https://github.com/angular/angular-cli", details.Package.Homepage);
        Assert.Contains("angular-cli", details.Tags);
        Assert.Equal("the npm registry", details.DownloadsFrom);
        Assert.Equal("view @angular/cli name version description license homepage keywords author.name repository.url --json", runner.Commands[^1]);
    }

    [Fact]
    public async Task Details_of_a_package_npm_doesnt_have_are_null()
    {
        var (npm, _) = Npm(answers: r => r.On("view", "npm error code E404", exitCode: 1));
        Assert.Null(await npm.GetDetailsAsync("zzqqxxnothing", default));
        Assert.Null(await npm.GetDetailsAsync("bad name & calc", default));
    }

    [Theory]
    [InlineData(OperationKind.Install, null, "install -g typescript")]
    [InlineData(OperationKind.Install, "5.6.3", "install -g typescript@5.6.3")]
    [InlineData(OperationKind.Update, null, "install -g typescript@latest")]
    [InlineData(OperationKind.Update, "7.0.2", "install -g typescript@7.0.2")]
    [InlineData(OperationKind.Uninstall, null, "uninstall -g typescript")]
    public async Task Each_operation_runs_exactly_these_arguments_all_plain_enough_for_cmd(OperationKind kind, string? version, string expected)
    {
        var (npm, runner) = Npm(answers: r => r.On("install", "added 1 package").On("uninstall", "removed 1 package"));
        var result = await npm.RunAsync(new PackageOperation(kind, new("npm", "typescript")) { Version = version, Title = "TypeScript" }, null, default);

        Assert.True(result.Succeeded);
        Assert.Equal(expected, runner.Commands[^1]);
        Assert.All(runner.Ran.Last().Arguments, a => Assert.True(SafeText.IsPlainForCmd(a), a));
    }

    [Fact]
    public async Task A_scoped_package_installs_and_updates_by_its_full_name()
    {
        var (npm, runner) = Npm(answers: r => r.On("install", "added 1 package"));
        await npm.RunAsync(new PackageOperation(OperationKind.Install, new("npm", "@angular/cli")) { Version = "19.2.4" }, null, default);
        Assert.Equal("install -g @angular/cli@19.2.4", runner.Commands[^1]);
        Assert.All(runner.Ran.Last().Arguments, a => Assert.True(SafeText.IsPlainForCmd(a), a));
    }

    [Fact]
    public async Task The_messages_are_plain_and_npm_is_told_not_to_chatter()
    {
        var (npm, runner) = Npm(answers: r => r.On("install", "added 1 package"));
        var result = await npm.RunAsync(new PackageOperation(OperationKind.Install, new("npm", "typescript")) { Title = "TypeScript" }, null, default);
        Assert.Equal("TypeScript was installed.", result.Message);
        Assert.Equal("false", runner.Ran.Last().Environment!["npm_config_update_notifier"]);
        Assert.Equal("false", runner.Ran.Last().Environment!["npm_config_fund"]);
    }

    [Theory]
    [InlineData("npm error code EACCES\nnpm error syscall mkdir", "npm isn't allowed to change its global folder, so TypeScript wasn't changed. Run DanStore as administrator, or set npm up to use a folder you own, then try again.")]
    [InlineData("npm error code E404\nnpm error 404 Not Found - GET https://registry.npmjs.org/zzqq", "npm doesn't have TypeScript. Check the name and try again.")]
    [InlineData("npm error code ETARGET\nnpm error notarget No matching version found for typescript@99.0.0.", "npm doesn't have that version of TypeScript. Pick another version and try again.")]
    [InlineData("npm error code ENOTFOUND\nnpm error network request failed", "npm couldn't reach the internet to get TypeScript. Check your connection and try again.")]
    [InlineData("npm ERR! code ENOSPC", "There isn't enough free space for TypeScript. Free some space and try again.")]
    [InlineData("something unexpected", "npm couldn't install TypeScript (it stopped with code 1). Details has what it said.")]
    public async Task A_failure_says_what_went_wrong_in_plain_words(string said, string message)
    {
        var (npm, _) = Npm(answers: r => r.On("install", "", exitCode: 1, error: said));
        var result = await npm.RunAsync(new PackageOperation(OperationKind.Install, new("npm", "typescript")) { Title = "TypeScript" }, null, default);

        Assert.False(result.Succeeded);
        Assert.Equal(message, result.Message);
        Assert.Contains(said, result.Log);
    }

    [Theory]
    [InlineData("typescript & calc")]
    [InlineData("typescript;rm")]
    [InlineData("-g")]
    public async Task An_unsafe_name_is_refused_before_anything_runs(string id)
    {
        var (npm, runner) = Npm();
        var result = await npm.RunAsync(new PackageOperation(OperationKind.Install, new("npm", id)), null, default);
        Assert.False(result.Succeeded);
        Assert.DoesNotContain(runner.Commands, c => c.StartsWith("install", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_unsafe_version_is_refused_too()
    {
        var (npm, runner) = Npm();
        var result = await npm.RunAsync(new PackageOperation(OperationKind.Install, new("npm", "typescript")) { Version = "1.0 && calc" }, null, default);
        Assert.False(result.Succeeded);
        Assert.DoesNotContain(runner.Commands, c => c.StartsWith("install", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(OsKind.Windows)]
    [InlineData(OsKind.Linux)]
    [InlineData(OsKind.MacOS)]
    public async Task Npm_is_found_by_the_name_its_system_uses(OsKind os)
    {
        var (npm, _) = Npm(os);
        var status = await npm.DetectAsync(default);
        Assert.True(status.Found);
        Assert.Equal("10.9.2", status.Version);
        Assert.True(npm.RunsOn(os));
    }

    [Fact]
    public async Task On_Windows_a_plain_npm_without_the_cmd_script_is_not_npm()
    {
        var npm = new NpmSource(new FakeProcessRunner(), FakeProcessRunner.FinderWith(OsKind.Windows, "npm"), OsKind.Windows);
        Assert.False((await npm.DetectAsync(default)).Found);
    }

    [Fact]
    public async Task Without_npm_the_source_says_so_and_how_to_get_it()
    {
        var npm = new NpmSource(new FakeProcessRunner(), FakeProcessRunner.FinderWith(OsKind.Linux), OsKind.Linux);
        var status = await npm.DetectAsync(default);

        Assert.False(status.Found);
        Assert.Equal("npm isn't installed on this computer.", status.Problem);
        Assert.NotNull(status.GetItUrl);
        Assert.Empty(await npm.SearchAsync("react", default));
        Assert.Empty(await npm.ListInstalledAsync(default));
        var result = await npm.RunAsync(new PackageOperation(OperationKind.Install, new("npm", "react")) { Title = "React" }, null, default);
        Assert.False(result.Succeeded);
        Assert.Equal("npm isn't installed on this computer, so DanStore can't install React with it.", result.Message);
    }
}
