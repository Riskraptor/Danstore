using DanStore.Core.Sources;
using DanStore.Core.Sources.Managers.Scoop;

namespace DanStore.Tests.Sources;

/// <summary>
/// Scoop, read from its tables and manifests laid out as the real tool
/// prints them (written by hand: Scoop isn't installed on the machines that
/// run these tests), and the commands DanStore gives it.
/// </summary>
public sealed class ScoopSourceTests
{
    private static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Sources", "scoop", name));

    private static (ScoopSource Source, FakeProcessRunner Runner) Scoop(Action<FakeProcessRunner>? answers = null)
    {
        var runner = new FakeProcessRunner().On("--version", "Current Scoop version:\nv0.5.2 - Released at 2024-05-14");
        answers?.Invoke(runner);
        return (new ScoopSource(runner, FakeProcessRunner.FinderWith(OsKind.Windows, "scoop.cmd")), runner);
    }

    private static PackageOperation Op(OperationKind kind, string id = "main/git") => new(kind, new("scoop", id)) { Title = "Git" };

    [Fact]
    public async Task Search_gives_bucket_slash_name_ids()
    {
        var (scoop, runner) = Scoop(r => r.On("search", Fixture("search-git.txt")));
        var results = await scoop.SearchAsync("git", default);

        Assert.Equal(["main/git", "main/git-lfs", "main/gitui", "extras/git-with-openssh"], results.Select(r => r.Id));
        Assert.Equal(("git", "2.45.2.windows.1"), (results[0].Name, results[0].Version));
        Assert.Equal("search git", runner.Commands[^1]);
    }

    [Fact]
    public async Task Older_scoop_search_lists_are_read_too()
    {
        var (scoop, _) = Scoop(r => r.On("search", Fixture("search-old.txt")));
        var results = await scoop.SearchAsync("a", default);
        Assert.Equal(["main/7zip", "main/git", "extras/vlc"], results.Select(r => r.Id));
        Assert.Equal("3.0.21", results[2].Version);
    }

    [Fact]
    public async Task Nothing_found_is_an_empty_list()
    {
        var (scoop, _) = Scoop(r => r.On("search", Fixture("search-none.txt"), exitCode: 1));
        Assert.Empty(await scoop.SearchAsync("zzqq", default));
    }

    [Fact]
    public async Task Search_words_are_cleaned_and_empty_ones_run_nothing()
    {
        var (scoop, runner) = Scoop(r => r.On("search", ""));
        await scoop.SearchAsync("git & calc | del", default);
        Assert.Equal("search git calc del", runner.Commands[^1]);
        runner.Ran.Clear();
        Assert.Empty(await scoop.SearchAsync("&|%", default));
        Assert.DoesNotContain(runner.Commands, c => c.StartsWith("search", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Installed_apps_carry_their_bucket_unless_they_came_from_a_link()
    {
        var (scoop, runner) = Scoop(r => r.On("list", Fixture("list.txt")));
        var installed = await scoop.ListInstalledAsync(default);

        Assert.Equal(["main/7zip", "main/git", "main/nodejs", "extras/vlc", "dantool", "tmp"], installed.Select(i => i.Id));
        Assert.Equal("2.45.1.windows.1", installed[1].Version);
        Assert.Equal("list", runner.Commands[^1]);
    }

    [Fact]
    public async Task Updates_come_from_status_and_leave_out_failed_and_current_rows()
    {
        var (scoop, runner) = Scoop(r => r.On("status", Fixture("status.txt")));
        var updates = await scoop.ListUpdatesAsync(default);

        Assert.Equal(["git", "nodejs", "vlc"], updates.Select(u => u.Package.Id));
        Assert.Equal(("2.45.1.windows.1", "2.45.2.windows.1"), (updates[0].InstalledVersion, updates[0].NewVersion));
        Assert.Equal("status", runner.Commands[^1]);
    }

    [Fact]
    public async Task Everything_up_to_date_has_no_updates()
    {
        var (scoop, _) = Scoop(r => r.On("status", Fixture("status-current.txt")));
        Assert.Empty(await scoop.ListUpdatesAsync(default));
    }

    [Fact]
    public async Task Details_come_from_the_manifest()
    {
        var (scoop, runner) = Scoop(r => r.On("cat", Fixture("cat-git.txt")));
        var details = await scoop.GetDetailsAsync("main/git", default);

        Assert.NotNull(details);
        Assert.Equal(("git", "main/git", "2.45.2.windows.1"), (details.Package.Name, details.Package.Id, details.Package.Version));
        Assert.Equal("https://gitforwindows.org", details.Package.Homepage);
        Assert.Equal("GPL-2.0-only", details.License);
        Assert.StartsWith("https://github.com/git-for-windows", details.LicenseUrl);
        Assert.Contains("Git Bash is installed.\nRun", details.ReleaseNotes);
        Assert.Equal("github.com", details.DownloadsFrom);
        Assert.Equal("cat main/git", runner.Commands[^1]);
    }

    [Fact]
    public async Task Details_of_a_missing_app_or_unsafe_id_are_nothing()
    {
        var (scoop, runner) = Scoop(r => r.On("cat", "ERROR Couldn't find manifest for 'nope'.", exitCode: 1));
        Assert.Null(await scoop.GetDetailsAsync("main/nope", default));
        Assert.Null(await scoop.GetDetailsAsync("main/git & calc", default));
        Assert.Single(runner.Commands, c => c.StartsWith("cat", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Install_names_the_bucket_and_doesnt_wait_for_scoop_to_update_itself()
    {
        var (scoop, runner) = Scoop(r => r.On("install", "'git' (2.45.2) was installed successfully!"));
        var result = await scoop.RunAsync(Op(OperationKind.Install), null, default);

        Assert.True(result.Succeeded);
        Assert.Equal("Git was installed.", result.Message);
        Assert.Equal("install main/git --no-update-scoop", runner.Commands[^1]);
    }

    [Fact]
    public async Task Install_can_pick_a_version_and_install_for_everyone()
    {
        var (scoop, runner) = Scoop(r => r.On("install", ""));
        var op = Op(OperationKind.Install) with { Version = "2.45.1", Scope = InstallScope.Machine };
        await scoop.RunAsync(op, null, default);
        Assert.Equal("install main/git@2.45.1 --no-update-scoop --global", runner.Commands[^1]);
    }

    [Fact]
    public async Task Update_and_uninstall_use_the_app_name_alone()
    {
        var (scoop, runner) = Scoop(r => r.On("update", "").On("uninstall", ""));
        await scoop.RunAsync(Op(OperationKind.Update), null, default);
        Assert.Equal("update git", runner.Commands[^1]);
        await scoop.RunAsync(Op(OperationKind.Uninstall, "extras/vlc"), null, default);
        Assert.Equal("uninstall vlc", runner.Commands[^1]);
    }

    [Fact]
    public async Task An_error_line_is_a_failure_even_when_scoop_exits_with_zero()
    {
        var (scoop, _) = Scoop(r => r.On("install", "Installing 'git'...\nERROR Couldn't find manifest for 'git'.", exitCode: 0));
        var result = await scoop.RunAsync(Op(OperationKind.Install), null, default);
        Assert.False(result.Succeeded);
        Assert.Equal("Scoop doesn't have Git. Check the name, or add the bucket (list of apps) it comes from.", result.Message);
    }

    [Theory]
    [InlineData("ERROR Try again with the --global option instead.", "Scoop needs DanStore to run as administrator to install Git this way. Run DanStore as administrator and try again.")]
    [InlineData("ERROR Download failed: unable to connect", "Git needs the internet to install. Check your connection and try again.")]
    [InlineData("ERROR Hash check failed!", "The Git download isn't the one its publisher listed, so it wasn't installed. Try again later.")]
    [InlineData("ERROR 'git' is still running.", "Git is open. Close it and try again.")]
    [InlineData("something odd", "Scoop couldn't install Git (it stopped with code 1). Details has what it said.")]
    public async Task A_failure_says_what_went_wrong_in_plain_words(string output, string message)
    {
        var (scoop, _) = Scoop(r => r.On("install", output, exitCode: 1));
        var result = await scoop.RunAsync(Op(OperationKind.Install), null, default);
        Assert.False(result.Succeeded);
        Assert.Equal(message, result.Message);
        Assert.Equal(output, result.Log);
    }

    [Theory]
    [InlineData("git & calc")]
    [InlineData("main/git|calc")]
    [InlineData("main/git%PATH%")]
    public async Task An_unsafe_id_is_refused_before_anything_runs(string id)
    {
        var (scoop, runner) = Scoop();
        var result = await scoop.RunAsync(Op(OperationKind.Install, id), null, default);
        Assert.False(result.Succeeded);
        Assert.Empty(runner.Commands);
    }

    [Fact]
    public async Task An_unsafe_version_is_refused()
    {
        var (scoop, runner) = Scoop();
        var result = await scoop.RunAsync(Op(OperationKind.Install) with { Version = "1.0 & calc" }, null, default);
        Assert.False(result.Succeeded);
        Assert.Empty(runner.Commands);
    }

    [Fact]
    public async Task Without_scoop_the_source_says_so_and_how_to_get_it()
    {
        var scoop = new ScoopSource(new FakeProcessRunner(), FakeProcessRunner.FinderWith(OsKind.Windows));
        var status = await scoop.DetectAsync(default);
        Assert.False(status.Found);
        Assert.Equal("Scoop isn't installed on this computer.", status.Problem);
        Assert.Equal("https://scoop.sh/", status.GetItUrl);
        Assert.Empty(await scoop.SearchAsync("git", default));
        var result = await scoop.RunAsync(Op(OperationKind.Install), null, default);
        Assert.False(result.Succeeded);
        Assert.Equal("Scoop isn't installed on this computer, so DanStore can't install Git with it.", result.Message);
    }

    [Fact]
    public async Task Its_version_is_read_from_scoop()
    {
        var (scoop, _) = Scoop();
        Assert.Equal("0.5.2", (await scoop.DetectAsync(default)).Version);
    }

    [Fact]
    public void Scoop_is_for_Windows_only()
    {
        var (scoop, _) = Scoop();
        Assert.True(scoop.RunsOn(OsKind.Windows));
        Assert.False(scoop.RunsOn(OsKind.Linux));
        Assert.False(scoop.RunsOn(OsKind.MacOS));
    }
}
