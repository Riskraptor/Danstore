using DanStore.Core.Sources;
using DanStore.Core.Sources.Managers.Homebrew;
using DanStore.Core.Sources.Process;

namespace DanStore.Tests.Sources;

/// <summary>
/// Homebrew, read from the JSON and text brew 4.4 prints (written by hand
/// in the real layout: neither brew nor a Mac is on the PC that builds this),
/// and the commands DanStore gives it.
/// </summary>
public sealed class HomebrewSourceTests
{
    private static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Sources", "homebrew", name));

    private static (HomebrewSource Source, FakeProcessRunner Runner) Brew(OsKind os = OsKind.MacOS, Action<FakeProcessRunner>? answers = null)
    {
        var runner = new FakeProcessRunner().On("--version", Fixture("version.txt"));
        answers?.Invoke(runner);
        return (new HomebrewSource(runner, FakeProcessRunner.FinderWith(os, "brew"), os), runner);
    }

    private static PackageOperation Op(OperationKind kind, string id, string title) => new(kind, new("homebrew", id)) { Title = title };

    [Fact]
    public async Task Search_on_a_Mac_finds_formulae_and_casks_and_marks_casks_in_the_id()
    {
        var (brew, runner) = Brew(answers: r => r.On("search --formula", Fixture("search-formula.txt")).On("search --cask", Fixture("search-cask.txt")));
        var results = await brew.SearchAsync("wget", default);

        Assert.Equal(["wget", "wget2", "wgetpaste", "cask/visual-studio-code", "cask/visual-studio-code@insiders"], results.Select(r => r.Id));
        Assert.Equal(new PackageRef("homebrew", "cask/visual-studio-code"), results[3].Ref);
        Assert.Equal("visual-studio-code", results[3].Name);
        Assert.Equal(["search --formula wget", "search --cask wget"], runner.Commands.Skip(1));
    }

    [Fact]
    public async Task Search_on_Linux_asks_for_formulae_only()
    {
        var (brew, runner) = Brew(OsKind.Linux, r => r.On("search --formula", Fixture("search-formula.txt")));
        var results = await brew.SearchAsync("wget", default);

        Assert.Equal(3, results.Count);
        Assert.DoesNotContain(runner.Commands, c => c.Contains("--cask"));
    }

    [Fact]
    public async Task Search_headings_switch_between_formulae_and_casks()
    {
        var (brew, _) = Brew(OsKind.Linux, r => r.On("search --formula", Fixture("search-both.txt")));
        var results = await brew.SearchAsync("git", default);

        Assert.Equal(["git", "git-absorb", "git-lfs", "cask/git-credential-manager", "cask/gitkraken"], results.Select(r => r.Id));
    }

    [Fact]
    public async Task Search_that_finds_nothing_is_an_empty_list()
    {
        var (brew, _) = Brew(answers: r => r.On("search", "", exitCode: 1, error: "Error: No formulae or casks found for \"zzqqxx\"."));
        Assert.Empty(await brew.SearchAsync("zzqqxx", default));
    }

    [Fact]
    public async Task Search_words_are_cleaned_before_they_reach_brew()
    {
        var (brew, runner) = Brew(OsKind.Linux, r => r.On("search", "wget"));
        await brew.SearchAsync("wget; rm -rf /", default);
        // A word that starts with "-" would be read by brew as an option, so the dash is dropped.
        Assert.Equal("search --formula wget rm rf", runner.Commands[^1]);
        Assert.Empty(await brew.SearchAsync(";;;", default));
    }

    [Fact]
    public async Task Installed_lists_formulae_and_casks_with_the_version_in_use()
    {
        var (brew, runner) = Brew(answers: r => r.On("info --json=v2 --installed", Fixture("info-installed.json")));
        var installed = await brew.ListInstalledAsync(default);

        Assert.Equal(["wget", "git", "python@3.12", "someone/tap/fancy-tool", "cask/visual-studio-code", "cask/firefox"], installed.Select(p => p.Id));
        Assert.Equal("1.25.0", installed[0].Version);
        Assert.Equal("Internet file retriever", installed[0].Summary);
        Assert.Equal("https://www.gnu.org/software/wget/", installed[0].Homepage);
        // The linked keg is the one in use; with none linked, the newest keg.
        Assert.Equal("2.46.0", installed[1].Version);
        Assert.Equal("3.12.8", installed[2].Version);
        Assert.Equal(("Microsoft Visual Studio Code", "1.95.3"), (installed[4].Name, installed[4].Version));
        Assert.Equal("info --json=v2 --installed", runner.Commands[^1]);
    }

    [Fact]
    public async Task A_warning_before_the_json_does_not_break_the_list()
    {
        var (brew, _) = Brew(answers: r => r.On("info --json=v2 --installed", "Warning: Treating wget as a formula.\n" + Fixture("info-installed.json")));
        Assert.Equal(6, (await brew.ListInstalledAsync(default)).Count);
    }

    [Fact]
    public async Task Output_that_is_not_json_is_an_empty_list_not_a_crash()
    {
        var (brew, _) = Brew(answers: r => r.On("info --json=v2 --installed", "Error: something odd"));
        Assert.Empty(await brew.ListInstalledAsync(default));
    }

    [Fact]
    public async Task Updates_have_installed_and_new_versions_and_skip_pinned_formulae()
    {
        var (brew, runner) = Brew(answers: r => r.On("update", "Already up-to-date.").On("outdated", Fixture("outdated.json")));
        var updates = await brew.ListUpdatesAsync(default);

        Assert.Equal(["git", "python@3.12", "cask/visual-studio-code", "cask/firefox"], updates.Select(u => u.Package.Id));
        Assert.Equal(("2.46.0", "2.47.1"), (updates[0].InstalledVersion, updates[0].NewVersion));
        // Several versions installed: the newest is the one being replaced.
        Assert.Equal(("3.12.8", "3.12.9"), (updates[1].InstalledVersion, updates[1].NewVersion));
        // Casks write their installed version as text, not a list.
        Assert.Equal(("1.95.3", "1.96.0"), (updates[2].InstalledVersion, updates[2].NewVersion));
        Assert.Equal(["update --quiet", "outdated --json=v2"], runner.Commands.Skip(1));
    }

    [Fact]
    public async Task The_package_list_is_refreshed_at_most_once_an_hour()
    {
        var (brew, runner) = Brew(answers: r => r.On("update", "").On("outdated", Fixture("outdated.json")));
        await brew.ListUpdatesAsync(default);
        await brew.ListUpdatesAsync(default);
        Assert.Single(runner.Commands, c => c.StartsWith("update", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_failed_refresh_still_lists_updates_from_what_brew_knows()
    {
        var (brew, _) = Brew(answers: r => r.On("update", "", exitCode: 1, error: "Error: could not resolve host").On("outdated", Fixture("outdated.json")));
        Assert.Equal(4, (await brew.ListUpdatesAsync(default)).Count);
    }

    [Fact]
    public async Task Formula_details_come_from_brew_info()
    {
        var (brew, runner) = Brew(answers: r => r.On("info --json=v2 --formula wget", Fixture("info-wget.json")));
        var details = await brew.GetDetailsAsync("wget", default);

        Assert.NotNull(details);
        Assert.Equal(("wget", "wget", "1.25.0_1"), (details.Package.Name, details.Package.Id, details.Package.Version));
        Assert.Equal("Internet file retriever", details.Description);
        Assert.Equal("GPL-3.0-or-later", details.License);
        Assert.Equal("https://www.gnu.org/software/wget/", details.Package.Homepage);
        Assert.Equal("ftp.gnu.org", details.DownloadsFrom);
        Assert.Equal(["libidn2", "openssl@3"], details.Tags);
        Assert.Equal("info --json=v2 --formula wget", runner.Commands[^1]);
    }

    [Fact]
    public async Task Cask_details_ask_brew_for_the_cask_by_its_own_name()
    {
        var (brew, runner) = Brew(answers: r => r.On("info --json=v2 --cask visual-studio-code", Fixture("info-cask-vscode.json")));
        var details = await brew.GetDetailsAsync("cask/visual-studio-code", default);

        Assert.NotNull(details);
        Assert.Equal(("Microsoft Visual Studio Code", "cask/visual-studio-code", "1.96.0"), (details.Package.Name, details.Package.Id, details.Package.Version));
        Assert.Equal("https://code.visualstudio.com/", details.Package.Homepage);
        Assert.Equal("update.code.visualstudio.com", details.DownloadsFrom);
        Assert.Equal("info --json=v2 --cask visual-studio-code", runner.Commands[^1]);
    }

    [Fact]
    public async Task Details_of_an_unknown_package_are_null()
    {
        var (brew, _) = Brew(answers: r => r.On("info", "", exitCode: 1, error: "Error: No available formula with the name \"nope\"."));
        Assert.Null(await brew.GetDetailsAsync("nope", default));
        Assert.Null(await brew.GetDetailsAsync("wget; ls", default));
    }

    [Theory]
    [InlineData(OperationKind.Install, "wget", "install --formula wget", "wget was installed.")]
    [InlineData(OperationKind.Update, "wget", "upgrade --formula wget", "wget was updated.")]
    [InlineData(OperationKind.Uninstall, "wget", "uninstall --formula wget", "wget was uninstalled.")]
    [InlineData(OperationKind.Install, "cask/visual-studio-code", "install --cask visual-studio-code", "visual-studio-code was installed.")]
    [InlineData(OperationKind.Update, "cask/visual-studio-code", "upgrade --cask visual-studio-code", "visual-studio-code was updated.")]
    [InlineData(OperationKind.Uninstall, "cask/visual-studio-code", "uninstall --cask visual-studio-code", "visual-studio-code was uninstalled.")]
    [InlineData(OperationKind.Install, "someone/tap/fancy-tool", "install --formula someone/tap/fancy-tool", "fancy-tool was installed.")]
    public async Task Each_operation_gives_brew_the_right_words(OperationKind kind, string id, string arguments, string message)
    {
        var (brew, runner) = Brew(answers: r => r.On("install", "==> Pouring").On("upgrade", "").On("uninstall", ""));
        var title = HomebrewIds.BrewName(id).Split('/')[^1];
        var result = await brew.RunAsync(Op(kind, id, title), null, default);

        Assert.True(result.Succeeded);
        Assert.Equal(message, result.Message);
        Assert.Equal(arguments, runner.Commands[^1]);
    }

    [Fact]
    public async Task Brew_runs_without_updating_itself_or_asking_questions()
    {
        var (brew, runner) = Brew(answers: r => r.On("install", ""));
        await brew.RunAsync(Op(OperationKind.Install, "wget", "wget"), null, default);

        var env = runner.Ran.Last().Environment;
        Assert.NotNull(env);
        Assert.Equal("1", env["HOMEBREW_NO_AUTO_UPDATE"]);
        Assert.Equal("1", env["HOMEBREW_NO_ENV_HINTS"]);
        Assert.Equal("1", env["NONINTERACTIVE"]);
    }

    [Fact]
    public async Task Progress_shows_what_brew_prints()
    {
        var (brew, _) = Brew(answers: r => r.On("install", "==> Downloading wget\n######## 42.0%"));
        var lines = new List<OperationProgress>();
        await brew.RunAsync(Op(OperationKind.Install, "wget", "wget"), new SyncProgress(lines), default);
        Assert.Contains(lines, l => l.Fraction is 0.42);
    }

    private sealed class SyncProgress(List<OperationProgress> lines) : IProgress<OperationProgress>
    {
        public void Report(OperationProgress value) => lines.Add(value);
    }

    [Theory]
    [InlineData("Error: No available formula with the name \"wget\".", "Homebrew doesn't have wget. It may have been renamed or removed.")]
    [InlineData("curl: (6) Could not resolve host: ghcr.io", "wget needs the internet to install. Check your connection and try again.")]
    [InlineData("Error: A `brew install` process has already locked /opt/homebrew/Cellar/wget.", "Homebrew is busy with another job. Wait for it to finish, then try again.")]
    [InlineData("sudo: a password is required", "wget needs your administrator password, which DanStore can't ask for. Install it once from a terminal with \"brew install\", then DanStore can manage it.")]
    [InlineData("Error: No space left on device", "There isn't enough free space for wget. Free some space and try again.")]
    [InlineData("Error: Refusing to uninstall /opt/homebrew/Cellar/openssl@3 because it is required by curl", "Other apps need wget, so Homebrew won't remove it.")]
    public async Task A_failure_says_what_went_wrong_in_plain_words(string error, string message)
    {
        var (brew, _) = Brew(answers: r => r.On("install", "some output", exitCode: 1, error: error));
        var result = await brew.RunAsync(Op(OperationKind.Install, "wget", "wget"), null, default);

        Assert.False(result.Succeeded);
        Assert.Equal(message, result.Message);
        Assert.Contains("some output", result.Log);
    }

    [Fact]
    public async Task An_error_brew_has_no_words_for_says_its_exit_code()
    {
        var (brew, _) = Brew(answers: r => r.On("install", "", exitCode: 1, error: "Error: something new"));
        var result = await brew.RunAsync(Op(OperationKind.Install, "wget", "wget"), null, default);
        Assert.False(result.Succeeded);
        Assert.Equal("Homebrew couldn't install wget (it stopped with code 1). Details has what it said.", result.Message);
    }

    [Theory]
    [InlineData("wget & calc")]
    [InlineData("cask/code; ls")]
    [InlineData("--force")]
    public async Task An_unsafe_id_is_refused_before_anything_runs(string id)
    {
        var (brew, runner) = Brew();
        var result = await brew.RunAsync(Op(OperationKind.Install, id, "x"), null, default);
        Assert.False(result.Succeeded);
        Assert.DoesNotContain(runner.Commands, c => c.StartsWith("install", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Without_brew_the_source_says_so_and_how_to_get_it()
    {
        var brew = new HomebrewSource(new FakeProcessRunner(), FakeProcessRunner.FinderWith(OsKind.MacOS), OsKind.MacOS);
        var status = await brew.DetectAsync(default);

        Assert.False(status.Found);
        Assert.Equal("Homebrew isn't installed on this computer.", status.Problem);
        Assert.Equal("https://brew.sh/", status.GetItUrl);
        Assert.Empty(await brew.SearchAsync("git", default));
        var result = await brew.RunAsync(Op(OperationKind.Install, "wget", "wget"), null, default);
        Assert.False(result.Succeeded);
        Assert.Equal("Homebrew isn't installed on this computer, so DanStore can't install wget with it.", result.Message);
    }

    [Fact]
    public async Task Brew_is_found_in_the_folders_it_installs_itself_to()
    {
        var runner = new FakeProcessRunner().On("--version", Fixture("version.txt"));
        var finder = new ExecutableFinder(OsKind.MacOS, name => name == "PATH" ? "/usr/bin" : name == "HOME" ? "/Users/me" : null, f => f == "/opt/homebrew/bin/brew");
        var status = await new HomebrewSource(runner, finder, OsKind.MacOS).DetectAsync(default);

        Assert.True(status.Found);
        Assert.Equal("/opt/homebrew/bin/brew", status.Path);

        var home = new ExecutableFinder(OsKind.Linux, name => name == "PATH" ? "/usr/bin" : name == "HOME" ? "/home/me" : null, f => f == "/home/me/.linuxbrew/bin/brew");
        Assert.Equal("/home/me/.linuxbrew/bin/brew", (await new HomebrewSource(runner, home, OsKind.Linux).DetectAsync(default)).Path);
    }

    [Fact]
    public async Task Its_version_is_read_from_brew()
    {
        var (brew, _) = Brew();
        Assert.Equal("4.4.9", (await brew.DetectAsync(default)).Version);
    }

    [Fact]
    public void Homebrew_is_for_Mac_and_Linux()
    {
        var (brew, _) = Brew();
        Assert.True(brew.RunsOn(OsKind.MacOS));
        Assert.True(brew.RunsOn(OsKind.Linux));
        Assert.False(brew.RunsOn(OsKind.Windows));
    }

    [Theory]
    [InlineData("cask/visual-studio-code", true, "visual-studio-code")]
    [InlineData("wget", false, "wget")]
    [InlineData("cask/", false, "cask/")]
    [InlineData("someone/tap/tool", false, "someone/tap/tool")]
    public void Ids_say_whether_a_package_is_a_cask(string id, bool isCask, string brewName)
    {
        Assert.Equal(isCask, HomebrewIds.IsCask(id));
        Assert.Equal(brewName, HomebrewIds.BrewName(id));
    }
}
