using DanStore.Core.Sources;
using DanStore.Core.Sources.Managers.Flatpak;

namespace DanStore.Tests.Sources;

/// <summary>
/// Flatpak, read from the tab-separated columns and "remote-info" text it
/// prints (written by hand in the real layout: flatpak isn't on the PC that
/// builds this), and the commands DanStore gives it.
/// </summary>
public sealed class FlatpakSourceTests
{
    private static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Sources", "flatpak", name));

    private static (FlatpakSource Source, FakeProcessRunner Runner) Flatpak(Action<FakeProcessRunner>? answers = null)
    {
        var runner = new FakeProcessRunner().On("--version", Fixture("version.txt"));
        answers?.Invoke(runner);
        return (new FlatpakSource(runner, FakeProcessRunner.FinderWith(OsKind.Linux, "flatpak")), runner);
    }

    private static PackageOperation Op(OperationKind kind, InstallScope scope = InstallScope.Default) =>
        new(kind, new("flatpak", "org.videolan.VLC")) { Title = "VLC", Scope = scope };

    [Fact]
    public async Task Search_reads_names_ids_and_versions_and_lists_an_app_once()
    {
        var (flatpak, runner) = Flatpak(r => r.On("search", Fixture("search-vlc.txt")));
        var results = await flatpak.SearchAsync("vlc", default);

        Assert.Equal(["org.videolan.VLC", "net.example.VlcRecorder", "io.github.example.vlcremote"], results.Select(r => r.Id));
        Assert.Equal(new PackageRef("flatpak", "org.videolan.VLC"), results[0].Ref);
        Assert.Equal(("VLC", "3.0.21"), (results[0].Name, results[0].Version));
        // An app that publishes no version number has none, not a neighbouring column's text.
        Assert.Null(results[1].Version);
        Assert.Equal("search --columns=name,application,version,remotes vlc", runner.Commands[^1]);
    }

    [Fact]
    public async Task No_matches_is_an_empty_list()
    {
        var (flatpak, _) = Flatpak(r => r.On("search", Fixture("search-none.txt")));
        Assert.Empty(await flatpak.SearchAsync("zzqqxx", default));
    }

    [Fact]
    public async Task Search_words_are_cleaned_before_they_reach_flatpak()
    {
        var (flatpak, runner) = Flatpak(r => r.On("search", ""));
        await flatpak.SearchAsync("vlc; --install rm", default);
        Assert.Equal("search --columns=name,application,version,remotes vlc install rm", runner.Commands[^1]);
        Assert.Empty(await flatpak.SearchAsync("--;", default));
    }

    [Fact]
    public async Task Installed_apps_are_listed_once_even_if_two_installations_have_them()
    {
        var (flatpak, runner) = Flatpak(r => r.On("list", Fixture("list.txt")));
        var installed = await flatpak.ListInstalledAsync(default);

        Assert.Equal(["org.mozilla.firefox", "org.videolan.VLC", "org.gimp.GIMP", "org.blender.Blender"], installed.Select(p => p.Id));
        Assert.Equal(("Mozilla Firefox", "133.0"), (installed[0].Name, installed[0].Version));
        Assert.Null(installed[3].Version);
        Assert.Equal("list --app --columns=name,application,version,origin,installation", runner.Commands[^1]);
    }

    [Fact]
    public async Task Updates_take_the_installed_version_from_the_installed_list_and_skip_apps_not_installed()
    {
        var (flatpak, runner) = Flatpak(r => r.On("list", Fixture("list.txt")).On("remote-ls", Fixture("updates.txt")));
        var updates = await flatpak.ListUpdatesAsync(default);

        Assert.Equal(["org.mozilla.firefox", "org.videolan.VLC", "org.blender.Blender"], updates.Select(u => u.Package.Id));
        Assert.Equal(("133.0", "134.0"), (updates[0].InstalledVersion, updates[0].NewVersion));
        Assert.Equal(("3.0.20", "3.0.21"), (updates[1].InstalledVersion, updates[1].NewVersion));
        // No version number published on either side.
        Assert.Equal(("", ""), (updates[2].InstalledVersion, updates[2].NewVersion));
        Assert.Equal("remote-ls --updates --app --columns=name,application,version,origin", runner.Commands[^1]);
    }

    [Fact]
    public async Task With_nothing_installed_there_is_nothing_to_update()
    {
        var (flatpak, runner) = Flatpak(r => r.On("list", ""));
        Assert.Empty(await flatpak.ListUpdatesAsync(default));
        Assert.DoesNotContain(runner.Commands, c => c.StartsWith("remote-ls", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Details_come_from_remote_info()
    {
        var (flatpak, runner) = Flatpak(r => r.On("remote-info", Fixture("remote-info-vlc.txt")));
        var details = await flatpak.GetDetailsAsync("org.videolan.VLC", default);

        Assert.NotNull(details);
        Assert.Equal(("VLC", "org.videolan.VLC", "3.0.21"), (details.Package.Name, details.Package.Id, details.Package.Version));
        Assert.Equal("VLC media player", details.Description);
        Assert.Equal("LGPL-2.1-or-later", details.License);
        Assert.Equal(73_200_000, details.Size);
        Assert.Equal("Flathub", details.DownloadsFrom);
        Assert.Equal("remote-info flathub org.videolan.VLC", runner.Commands[^1]);
    }

    [Fact]
    public async Task Details_fall_back_to_the_installed_apps_own_record()
    {
        var (flatpak, runner) = Flatpak(r => r.On("remote-info", "", exitCode: 1, error: "error: No remote refs found").On("info", Fixture("remote-info-vlc.txt")));
        Assert.NotNull(await flatpak.GetDetailsAsync("org.videolan.VLC", default));
        Assert.Equal("info org.videolan.VLC", runner.Commands[^1]);
    }

    [Fact]
    public async Task Details_of_an_unknown_or_unsafe_id_are_null()
    {
        var (flatpak, _) = Flatpak(r => r.On("remote-info", "", exitCode: 1).On("info", "", exitCode: 1));
        Assert.Null(await flatpak.GetDetailsAsync("org.nope.Nope", default));
        Assert.Null(await flatpak.GetDetailsAsync("org.x; ls", default));
    }

    [Fact]
    public async Task An_install_adds_flathub_to_the_users_flatpak_then_installs_for_the_user()
    {
        var (flatpak, runner) = Flatpak(r => r.On("remote-add", "").On("install", "Installation complete."));
        var result = await flatpak.RunAsync(Op(OperationKind.Install), null, default);

        Assert.True(result.Succeeded);
        Assert.Equal("VLC was installed.", result.Message);
        Assert.Equal(
            ["remote-add --user --if-not-exists flathub https://dl.flathub.org/repo/flathub.flatpakrepo", "install --user -y --noninteractive flathub org.videolan.VLC"],
            runner.Commands.Skip(1));
    }

    [Fact]
    public async Task Installing_an_app_that_is_already_there_is_done()
    {
        var (flatpak, _) = Flatpak(r => r
            .On("remote-add", "")
            .On("install", "", exitCode: 1, error: "error: org.videolan.VLC/x86_64/stable already installed"));
        var result = await flatpak.RunAsync(Op(OperationKind.Install), null, default);
        Assert.True(result.Succeeded);
        Assert.Equal("VLC was installed.", result.Message);
    }

    [Fact]
    public async Task Installing_for_everyone_uses_the_system_installation()
    {
        var (flatpak, runner) = Flatpak(r => r.On("remote-add", "").On("install", ""));
        await flatpak.RunAsync(Op(OperationKind.Install, InstallScope.Machine), null, default);

        Assert.Equal("remote-add --system --if-not-exists flathub https://dl.flathub.org/repo/flathub.flatpakrepo", runner.Commands[^2]);
        Assert.Equal("install --system -y --noninteractive flathub org.videolan.VLC", runner.Commands[^1]);
    }

    [Fact]
    public async Task An_explicit_user_scope_installs_for_the_user()
    {
        var (flatpak, runner) = Flatpak(r => r.On("remote-add", "").On("install", ""));
        await flatpak.RunAsync(Op(OperationKind.Install, InstallScope.User), null, default);
        Assert.Equal("install --user -y --noninteractive flathub org.videolan.VLC", runner.Commands[^1]);
    }

    [Theory]
    [InlineData(OperationKind.Update, InstallScope.Default, "update -y --noninteractive org.videolan.VLC", "VLC was updated.")]
    [InlineData(OperationKind.Update, InstallScope.User, "update -y --noninteractive --user org.videolan.VLC", "VLC was updated.")]
    [InlineData(OperationKind.Uninstall, InstallScope.Default, "uninstall -y --noninteractive org.videolan.VLC", "VLC was uninstalled.")]
    [InlineData(OperationKind.Uninstall, InstallScope.Machine, "uninstall -y --noninteractive --system org.videolan.VLC", "VLC was uninstalled.")]
    public async Task Updating_and_removing_find_the_app_where_it_already_is(OperationKind kind, InstallScope scope, string arguments, string message)
    {
        var (flatpak, runner) = Flatpak(r => r.On("update", "").On("uninstall", ""));
        var result = await flatpak.RunAsync(Op(kind, scope), null, default);

        Assert.True(result.Succeeded);
        Assert.Equal(message, result.Message);
        Assert.Equal(arguments, runner.Commands[^1]);
        Assert.DoesNotContain(runner.Commands, c => c.StartsWith("remote-add", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Flatpak_runs_in_english_so_its_labels_can_be_read()
    {
        var (flatpak, runner) = Flatpak(r => r.On("remote-info", Fixture("remote-info-vlc.txt")));
        await flatpak.GetDetailsAsync("org.videolan.VLC", default);

        var env = runner.Ran.Last().Environment;
        Assert.NotNull(env);
        Assert.Equal("C", env["LANG"]);
        Assert.Equal("C", env["LC_ALL"]);
    }

    [Theory]
    [InlineData("error: No remote refs found for ‘org.videolan.VLC’", "Flathub doesn't have VLC. It may have been renamed or removed.")]
    [InlineData("error: Unable to connect to dl.flathub.org", "VLC needs the internet to install. Check your connection and try again.")]
    [InlineData("error: No space left on device", "There isn't enough free space for VLC. Free some space and try again.")]
    [InlineData("error: Authorization required", "VLC needs your administrator's permission, which DanStore couldn't get. Try again for just your own user, or install it from a terminal.")]
    [InlineData("error: org.videolan.VLC not installed", "VLC isn't installed with Flatpak.")]
    [InlineData("error: Required runtime for org.videolan.VLC (runtime/org.kde.Platform/x86_64/6.7) not found", "VLC needs a part that Flatpak couldn't get. Try again later.")]
    [InlineData("error: org.videolan.VLC needs a later flatpak version (1.15.0)", "VLC needs a newer Flatpak than this computer has. Update Flatpak and try again.")]
    public async Task A_failure_says_what_went_wrong_in_plain_words(string error, string message)
    {
        var (flatpak, _) = Flatpak(r => r.On("remote-add", "").On("install", "some output", exitCode: 1, error: error));
        var result = await flatpak.RunAsync(Op(OperationKind.Install), null, default);

        Assert.False(result.Succeeded);
        Assert.Equal(message, result.Message);
        Assert.Contains("some output", result.Log);
    }

    [Fact]
    public async Task An_error_flatpak_has_no_words_for_says_its_exit_code()
    {
        var (flatpak, _) = Flatpak(r => r.On("remote-add", "").On("install", "", exitCode: 1, error: "error: something new"));
        var result = await flatpak.RunAsync(Op(OperationKind.Install), null, default);
        Assert.Equal("Flatpak couldn't install VLC (it stopped with code 1). Details has what it said.", result.Message);
    }

    [Fact]
    public async Task An_unsafe_id_is_refused_before_anything_runs()
    {
        var (flatpak, runner) = Flatpak();
        var result = await flatpak.RunAsync(new PackageOperation(OperationKind.Install, new("flatpak", "org.x & calc")), null, default);

        Assert.False(result.Succeeded);
        Assert.DoesNotContain(runner.Commands, c => c.StartsWith("install", StringComparison.Ordinal) || c.StartsWith("remote-add", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Without_flatpak_the_source_says_so_and_how_to_get_it()
    {
        var flatpak = new FlatpakSource(new FakeProcessRunner(), FakeProcessRunner.FinderWith(OsKind.Linux));
        var status = await flatpak.DetectAsync(default);

        Assert.False(status.Found);
        Assert.Equal("Flatpak isn't installed on this computer.", status.Problem);
        Assert.Equal("https://flatpak.org/setup/", status.GetItUrl);
        Assert.Empty(await flatpak.SearchAsync("vlc", default));
        var result = await flatpak.RunAsync(Op(OperationKind.Install), null, default);
        Assert.False(result.Succeeded);
        Assert.Equal("Flatpak isn't installed on this computer, so DanStore can't install VLC with it.", result.Message);
    }

    [Fact]
    public async Task Its_version_is_read_from_flatpak()
    {
        var (flatpak, _) = Flatpak();
        Assert.Equal("1.14.10", (await flatpak.DetectAsync(default)).Version);
    }

    [Fact]
    public void Flatpak_is_for_Linux_only()
    {
        var (flatpak, _) = Flatpak();
        Assert.True(flatpak.RunsOn(OsKind.Linux));
        Assert.False(flatpak.RunsOn(OsKind.MacOS));
        Assert.False(flatpak.RunsOn(OsKind.Windows));
    }

    [Theory]
    [InlineData("73.2 MB", 73_200_000)]
    [InlineData("1.5 kB", 1_500)]
    [InlineData("512 bytes", 512)]
    [InlineData("2.1 GB", 2_100_000_000)]
    public void Sizes_are_read_in_bytes(string text, long bytes) => Assert.Equal(bytes, FlatpakOutput.Bytes(text));
}
