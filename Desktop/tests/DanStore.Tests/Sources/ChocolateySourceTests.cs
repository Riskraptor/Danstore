using DanStore.Core.Sources;
using DanStore.Core.Sources.Managers.Chocolatey;

namespace DanStore.Tests.Sources;

/// <summary>
/// Chocolatey, read from its -r pipe lists and "choco info" laid out as the
/// real tool prints them (written by hand: Chocolatey isn't installed on
/// the machines that run these tests), and the commands DanStore gives it.
/// </summary>
public sealed class ChocolateySourceTests
{
    private static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Sources", "chocolatey", name));

    private static (ChocolateySource Source, FakeProcessRunner Runner) Choco(Action<FakeProcessRunner>? answers = null, bool elevated = true)
    {
        var runner = new FakeProcessRunner().On("--version", "2.2.2");
        answers?.Invoke(runner);
        return (new ChocolateySource(runner, FakeProcessRunner.FinderWith(OsKind.Windows, "choco.exe"), () => elevated), runner);
    }

    private static PackageOperation Op(OperationKind kind, string id = "git") => new(kind, new("chocolatey", id)) { Title = "Git" };

    [Fact]
    public async Task Search_reads_ids_and_versions_from_the_pipe_lines()
    {
        var (choco, runner) = Choco(r => r.On("search", Fixture("search-git.txt")));
        var results = await choco.SearchAsync("git", default);

        Assert.Equal(["git", "git.install", "git-lfs", "gitextensions"], results.Select(r => r.Id));
        Assert.Equal(("git", "2.45.2"), (results[0].Name, results[0].Version));
        Assert.Equal(new PackageRef("chocolatey", "git"), results[0].Ref);
        Assert.Equal("search git --limit-output", runner.Commands[^1]);
    }

    [Fact]
    public async Task Search_words_are_cleaned_and_empty_ones_run_nothing()
    {
        var (choco, runner) = Choco(r => r.On("search", ""));
        await choco.SearchAsync("git; calc", default);
        Assert.Equal("search git calc --limit-output", runner.Commands[^1]);
        runner.Ran.Clear();
        Assert.Empty(await choco.SearchAsync(";&", default));
        Assert.DoesNotContain(runner.Commands, c => c.StartsWith("search", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Installed_apps_skip_lines_that_are_not_packages()
    {
        var (choco, runner) = Choco(r => r.On("list", Fixture("list.txt")));
        var installed = await choco.ListInstalledAsync(default);

        Assert.Equal(["7zip", "chocolatey", "git", "nodejs", "vlc"], installed.Select(i => i.Id));
        Assert.Equal("24.7.0", installed[0].Version);
        Assert.Equal("list --local-only --limit-output", runner.Commands[^1]);
    }

    [Fact]
    public async Task Updates_leave_out_pinned_and_current_packages()
    {
        var (choco, runner) = Choco(r => r.On("outdated", Fixture("outdated.txt"), exitCode: 2));
        var updates = await choco.ListUpdatesAsync(default);

        Assert.Equal(["git", "nodejs"], updates.Select(u => u.Package.Id));
        Assert.Equal(("2.45.1", "2.45.2"), (updates[0].InstalledVersion, updates[0].NewVersion));
        Assert.Equal("outdated --limit-output", runner.Commands[^1]);
    }

    [Fact]
    public async Task Details_come_from_choco_info()
    {
        var (choco, runner) = Choco(r => r.On("info", Fixture("info-git.txt")));
        var details = await choco.GetDetailsAsync("git", default);

        Assert.NotNull(details);
        Assert.Equal(("Git (Install)", "git", "2.45.2"), (details.Package.Name, details.Package.Id, details.Package.Version));
        Assert.Equal("https://git-scm.com/", details.Package.Homepage);
        Assert.Equal("Git (for Windows)", details.Package.Summary);
        Assert.Equal("https://www.gnu.org/licenses/gpl-2.0.html", details.LicenseUrl);
        Assert.Equal(["git", "scm", "vcs"], details.Tags);
        Assert.StartsWith("Git is a free and open source", details.Description);
        Assert.Contains("\nIt is designed to handle", details.Description);
        Assert.Equal("info git", runner.Commands[^1]);
    }

    [Fact]
    public async Task Details_of_an_unsafe_or_unknown_id_are_nothing()
    {
        var (choco, runner) = Choco(r => r.On("info", "0 packages found."));
        Assert.Null(await choco.GetDetailsAsync("git & calc", default));
        Assert.Null(await choco.GetDetailsAsync("nopackage", default));
        Assert.Single(runner.Commands, c => c.StartsWith("info", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Install_never_stops_to_ask()
    {
        var (choco, runner) = Choco(r => r.On("install", "The install of git was successful."));
        var result = await choco.RunAsync(Op(OperationKind.Install), null, default);

        Assert.True(result.Succeeded);
        Assert.Equal("Git was installed.", result.Message);
        Assert.Equal("install git -y --no-progress", runner.Commands[^1]);
    }

    [Fact]
    public async Task Install_can_pick_a_version_and_update_and_uninstall_use_their_own_words()
    {
        var (choco, runner) = Choco(r => r.On("install", "").On("upgrade", "").On("uninstall", ""));
        await choco.RunAsync(Op(OperationKind.Install) with { Version = "2.45.1" }, null, default);
        Assert.Equal("install git -y --no-progress --version=2.45.1", runner.Commands[^1]);
        await choco.RunAsync(Op(OperationKind.Update), null, default);
        Assert.Equal("upgrade git -y --no-progress", runner.Commands[^1]);
        await choco.RunAsync(Op(OperationKind.Uninstall), null, default);
        Assert.Equal("uninstall git -y --no-progress", runner.Commands[^1]);
    }

    [Theory]
    [InlineData(3010, "Git was installed. Restart your computer to finish.", true)]
    [InlineData(1641, "Git was installed. Restart your computer to finish.", true)]
    [InlineData(1605, "Git was installed.", false)]
    [InlineData(1614, "Git was installed.", false)]
    public async Task These_exit_codes_count_as_done(int code, string message, bool restart)
    {
        var (choco, _) = Choco(r => r.On("install", "", exitCode: code));
        var result = await choco.RunAsync(Op(OperationKind.Install), null, default);
        Assert.True(result.Succeeded);
        Assert.Equal(message, result.Message);
        Assert.Equal(restart, result.NeedsRestart);
    }

    [Theory]
    [InlineData(350, "pending reboot", "This computer is waiting for a restart. Restart it, then try to install Git again.")]
    [InlineData(1, "Access to the path 'C:\\ProgramData\\chocolatey\\lib' is denied.", ChocolateyCodes.NeedsAdministrator)]
    [InlineData(1, "git not installed. The package was not found with the source(s) listed.", "Chocolatey doesn't have Git. Check the name and try again.")]
    [InlineData(1, "Unable to connect to the remote server", "Git needs the internet to install. Check your connection and try again.")]
    [InlineData(1, "something odd", "Chocolatey couldn't install Git (it stopped with code 1). Details has what it said.")]
    public async Task A_failure_says_what_went_wrong_in_plain_words(int code, string output, string message)
    {
        var (choco, _) = Choco(r => r.On("install", output, exitCode: code));
        var result = await choco.RunAsync(Op(OperationKind.Install), null, default);
        Assert.False(result.Succeeded);
        Assert.Equal(message, result.Message);
        Assert.Equal(output, result.Log);
    }

    [Theory]
    [InlineData(OperationKind.Install)]
    [InlineData(OperationKind.Update)]
    [InlineData(OperationKind.Uninstall)]
    public async Task Without_administrator_rights_nothing_runs_and_the_words_are_plain(OperationKind kind)
    {
        var (choco, runner) = Choco(elevated: false);
        var result = await choco.RunAsync(Op(kind), null, default);

        Assert.False(result.Succeeded);
        Assert.StartsWith("Chocolatey installs apps for everyone on this computer, so it needs DanStore to run as administrator.", result.Message);
        Assert.Empty(runner.Commands);
    }

    [Fact]
    public async Task Searching_works_without_administrator_rights()
    {
        var (choco, _) = Choco(r => r.On("search", Fixture("search-git.txt")), elevated: false);
        Assert.NotEmpty(await choco.SearchAsync("git", default));
    }

    [Theory]
    [InlineData("git & calc")]
    [InlineData("git|calc")]
    public async Task An_unsafe_id_is_refused_before_anything_runs(string id)
    {
        var (choco, runner) = Choco();
        var result = await choco.RunAsync(Op(OperationKind.Install, id), null, default);
        Assert.False(result.Succeeded);
        Assert.Empty(runner.Commands);
    }

    [Fact]
    public async Task Without_chocolatey_the_source_says_so_and_how_to_get_it()
    {
        var choco = new ChocolateySource(new FakeProcessRunner(), FakeProcessRunner.FinderWith(OsKind.Windows), () => true);
        var status = await choco.DetectAsync(default);
        Assert.False(status.Found);
        Assert.Equal("Chocolatey isn't installed on this computer.", status.Problem);
        Assert.NotNull(status.GetItUrl);
        Assert.Empty(await choco.SearchAsync("git", default));
        var result = await choco.RunAsync(Op(OperationKind.Install), null, default);
        Assert.False(result.Succeeded);
        Assert.Equal("Chocolatey isn't installed on this computer, so DanStore can't install Git with it.", result.Message);
    }

    [Fact]
    public async Task Its_version_is_read_from_chocolatey()
    {
        var (choco, _) = Choco();
        Assert.Equal("2.2.2", (await choco.DetectAsync(default)).Version);
    }

    [Fact]
    public void Chocolatey_is_for_Windows_only()
    {
        var (choco, _) = Choco();
        Assert.True(choco.RunsOn(OsKind.Windows));
        Assert.False(choco.RunsOn(OsKind.Linux));
        Assert.False(choco.RunsOn(OsKind.MacOS));
    }
}
