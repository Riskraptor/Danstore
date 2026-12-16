using DanStore.Core.Sources;
using DanStore.Core.Sources.Managers.Cargo;
using DanStore.Core.Sources.Process;

namespace DanStore.Tests.Sources;

/// <summary>
/// Cargo: search, details and the sparse index captured from crates.io for
/// ripgrep; "cargo install --list" written by hand in cargo's layout; and the
/// commands DanStore gives cargo.
/// </summary>
public sealed class CargoSourceTests
{
    private static string Fixture(string name) => DevToolsHttp.Fixture("cargo", name);

    private static (CargoSource Source, FakeProcessRunner Runner, DevToolsHttp Http) Cargo(OsKind os = OsKind.Windows, Action<FakeProcessRunner>? answers = null, Action<DevToolsHttp>? web = null)
    {
        var runner = new FakeProcessRunner().On("--version", "cargo 1.99.1 (5f94df478 2026-08-27)");
        answers?.Invoke(runner);
        var http = new DevToolsHttp();
        web?.Invoke(http);
        return (new CargoSource(runner, FakeProcessRunner.FinderWith(os, os == OsKind.Windows ? "cargo.exe" : "cargo"), http.Client), runner, http);
    }

    [Fact]
    public async Task Search_asks_the_crates_io_api_and_keeps_whole_descriptions()
    {
        var (cargo, runner, http) = Cargo(web: h => h.On("/api/v1/crates?q=", Fixture("api-search-ripgrep.json")));
        var results = await cargo.SearchAsync("ripgrep", default);

        Assert.Equal("ripgrep", results[0].Id);
        Assert.Equal("16.0.0", results[0].Version);
        Assert.StartsWith("ripgrep is a line-oriented search tool that recursively searches the current directory for a regex pattern", results[0].Summary);
        Assert.EndsWith("Windows, macOS and Linux.", results[0].Summary);
        Assert.DoesNotContain('\n', results[0].Summary!);
        Assert.Equal("https://github.com/BurntSushi/ripgrep", results[0].Homepage);
        Assert.Equal("https://crates.io/api/v1/crates?q=ripgrep&per_page=20", http.Requests.Single());
        Assert.Equal("DanStore", http.UserAgents.Single());
        Assert.Equal(["--version"], runner.Commands);
    }

    [Fact]
    public async Task Search_words_are_cleaned_and_a_failed_lookup_finds_nothing()
    {
        var (cargo, _, http) = Cargo(web: h => h.On("crates.io", "oops", System.Net.HttpStatusCode.TooManyRequests));
        Assert.Empty(await cargo.SearchAsync("grep & calc", default));
        Assert.Equal("https://crates.io/api/v1/crates?q=grep%20calc&per_page=20", http.Requests.Single());
        Assert.Empty(await cargo.SearchAsync("   ", default));
    }

    [Fact]
    public async Task Installed_comes_from_cargo_install_list_with_the_source_of_crates_not_from_crates_io()
    {
        var (cargo, runner, _) = Cargo(answers: r => r.On("install --list", Fixture("install-list.txt")));
        var installed = await cargo.ListInstalledAsync(default);

        Assert.Equal(["cargo-edit", "ripgrep", "example-git-tool", "local-tool"], installed.Select(p => p.Id));
        Assert.Equal("14.1.1", installed[1].Version);
        Assert.Null(installed[1].Summary);
        Assert.Equal("Built from https://github.com/example/example-git-tool#1a2b3c4d.", installed[2].Summary);
        Assert.Equal("install --list", runner.Commands[^1]);
    }

    [Fact]
    public async Task Updates_compare_each_crates_io_crate_with_its_newest_version_in_the_index()
    {
        var (cargo, _, http) = Cargo(
            answers: r => r.On("install --list", Fixture("install-list.txt")),
            web: h => h.On("index.crates.io/ri/pg/ripgrep", Fixture("index-ripgrep.txt")));
        var updates = await cargo.ListUpdatesAsync(default);

        var update = Assert.Single(updates);
        Assert.Equal("ripgrep", update.Package.Id);
        Assert.Equal(("14.1.1", "16.0.0"), (update.InstalledVersion, update.NewVersion));
        // Crates from git or a folder have nothing to compare with, and a crate the index lacks is left alone.
        Assert.Equal(["https://index.crates.io/ca/rg/cargo-edit", "https://index.crates.io/ri/pg/ripgrep"], http.Requests.Order());
    }

    [Fact]
    public async Task A_crate_that_is_already_the_newest_has_no_update()
    {
        var (cargo, _, _) = Cargo(
            answers: r => r.On("install --list", "ripgrep v16.0.0:\n    rg\n"),
            web: h => h.On("index.crates.io/ri/pg/ripgrep", Fixture("index-ripgrep.txt")));
        Assert.Empty(await cargo.ListUpdatesAsync(default));
    }

    [Fact]
    public void The_newest_version_skips_withdrawn_versions_and_pre_releases()
    {
        const string index = """
            {"name":"x","vers":"1.2.0","deps":[],"yanked":false}
            {"name":"x","vers":"1.10.0","deps":[],"yanked":false}
            {"name":"x","vers":"1.11.0","deps":[],"yanked":true}
            {"name":"x","vers":"2.0.0-beta.1","deps":[],"yanked":false}
            not json at all
            """;
        Assert.Equal("1.10.0", CargoOutput.NewestVersion(index));
        Assert.Null(CargoOutput.NewestVersion(""));
    }

    [Theory]
    [InlineData("a", "1/a")]
    [InlineData("ab", "2/ab")]
    [InlineData("abc", "3/a/abc")]
    [InlineData("abcd", "ab/cd/abcd")]
    [InlineData("ripgrep", "ri/pg/ripgrep")]
    public void The_index_keeps_each_crate_at_a_path_made_from_its_name(string name, string path) => Assert.Equal(path, CratesClient.IndexPath(name));

    [Fact]
    public async Task Details_come_from_the_crates_io_api()
    {
        var (cargo, _, http) = Cargo(web: h => h.On("/api/v1/crates/ripgrep", Fixture("api-crate-ripgrep.json")));
        var details = await cargo.GetDetailsAsync("ripgrep", default);

        Assert.NotNull(details);
        Assert.Equal(("ripgrep", "16.0.0"), (details.Package.Id, details.Package.Version));
        Assert.Equal("Unlicense OR MIT", details.License);
        Assert.Equal(237067, details.Size);
        Assert.Equal(["search", "regex", "pattern", "grep", "egrep"], details.Tags);
        Assert.Equal("crates.io", details.DownloadsFrom);
        Assert.Equal("https://crates.io/api/v1/crates/ripgrep", http.Requests.Single());
        Assert.Null(await cargo.GetDetailsAsync("no-such-crate-zz", default));
        Assert.Null(await cargo.GetDetailsAsync("bad/../x", default));
    }

    [Theory]
    [InlineData(OperationKind.Install, null, "install ripgrep --locked")]
    [InlineData(OperationKind.Install, "14.1.1", "install ripgrep --version 14.1.1 --locked")]
    [InlineData(OperationKind.Update, "16.0.0", "install ripgrep --version 16.0.0 --locked")]
    [InlineData(OperationKind.Update, null, "install ripgrep --locked")]
    [InlineData(OperationKind.Uninstall, null, "uninstall ripgrep")]
    public async Task Each_operation_runs_exactly_these_arguments(OperationKind kind, string? version, string expected)
    {
        var (cargo, runner, _) = Cargo(answers: r => r.On("install", "Installed package `ripgrep`").On("uninstall", "Removed ripgrep"));
        var result = await cargo.RunAsync(new PackageOperation(kind, new("cargo", "ripgrep")) { Version = version, Title = "ripgrep" }, null, default);

        Assert.True(result.Succeeded);
        Assert.Equal(expected, runner.Commands[^1]);
        Assert.Equal("never", runner.Ran.Last().Environment!["CARGO_TERM_COLOR"]);
    }

    [Theory]
    [InlineData("error: could not find `zzqq` in registry `crates-io` with version `*`", "crates.io doesn't have ripgrep. Check the name and try again.")]
    [InlineData("error: there is nothing to install in `serde v1.0.0`, because it has no binaries", "ripgrep is a library for programmers, not a program, so there is nothing to install.")]
    [InlineData("error: failed to select a version for the requirement `x = \"=99.0.0\"`", "crates.io doesn't have that version of ripgrep. Pick another version and try again.")]
    [InlineData("error: linker `link.exe` not found", "Building ripgrep needs developer tools this computer doesn't have yet (a C linker). Install them, then try again.")]
    [InlineData("error: failed to download from `https://static.crates.io/x`\nspurious network error", "Cargo couldn't reach the internet to get ripgrep. Check your connection and try again.")]
    [InlineData("error: failed to move rg.exe: Access is denied. (os error 5)", "Cargo couldn't change ripgrep's files. Close ripgrep if it's running, then try again.")]
    [InlineData("error: package ID specification `rg` did not match any packages", "ripgrep isn't installed with Cargo.")]
    [InlineData("error: something else entirely", "Cargo couldn't install ripgrep (it stopped with code 101). Details has what it said.")]
    public async Task A_failure_says_what_went_wrong_in_plain_words(string said, string message)
    {
        var (cargo, _, _) = Cargo(answers: r => r.On("install", "", exitCode: 101, error: said));
        var result = await cargo.RunAsync(new PackageOperation(OperationKind.Install, new("cargo", "ripgrep")) { Title = "ripgrep" }, null, default);
        Assert.False(result.Succeeded);
        Assert.Equal(message, result.Message);
    }

    [Fact]
    public async Task An_unsafe_name_or_version_is_refused_before_anything_runs()
    {
        var (cargo, runner, _) = Cargo();
        var name = await cargo.RunAsync(new PackageOperation(OperationKind.Install, new("cargo", "rg --git x")), null, default);
        var version = await cargo.RunAsync(new PackageOperation(OperationKind.Install, new("cargo", "rg")) { Version = "1; calc" }, null, default);
        Assert.False(name.Succeeded);
        Assert.False(version.Succeeded);
        Assert.DoesNotContain(runner.Commands, c => c.StartsWith("install", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Cargo_is_found_in_the_cargo_folder_even_when_PATH_misses_it()
    {
        var finder = new ExecutableFinder(OsKind.Linux, n => n switch { "PATH" => "/usr/bin", "HOME" => "/home/me", _ => null }, p => p == "/home/me/.cargo/bin/cargo");
        var cargo = new CargoSource(new FakeProcessRunner().On("--version", "cargo 1.99.1 (abc 2026-08-27)"), finder, new DevToolsHttp().Client);
        var status = await cargo.DetectAsync(default);
        Assert.True(status.Found);
        Assert.Equal("1.99.1", status.Version);
    }

    [Fact]
    public async Task Without_cargo_the_source_says_so_and_looks_nothing_up()
    {
        var http = new DevToolsHttp();
        var cargo = new CargoSource(new FakeProcessRunner(), FakeProcessRunner.FinderWith(OsKind.Linux), http.Client);
        var status = await cargo.DetectAsync(default);

        Assert.False(status.Found);
        Assert.Equal("Cargo isn't installed on this computer.", status.Problem);
        Assert.Equal("https://rustup.rs/", status.GetItUrl);
        Assert.Empty(await cargo.SearchAsync("ripgrep", default));
        Assert.Empty(await cargo.ListInstalledAsync(default));
        Assert.Empty(http.Requests);
    }

    [Theory]
    [InlineData(OsKind.Windows)]
    [InlineData(OsKind.Linux)]
    [InlineData(OsKind.MacOS)]
    public void Cargo_runs_everywhere(OsKind os) => Assert.True(Cargo().Source.RunsOn(os));
}
