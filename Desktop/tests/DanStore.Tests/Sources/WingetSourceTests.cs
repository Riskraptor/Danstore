using DanStore.Core.Sources;
using DanStore.Core.Sources.Managers.Winget;
using DanStore.Core.Sources.Process;

namespace DanStore.Tests.Sources;

/// <summary>
/// winget, read from what the real tool prints (search and show captured
/// from winget 1.30; list and upgrade in the same layout), and the commands
/// DanStore gives it.
/// </summary>
public sealed class WingetSourceTests
{
    private static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Sources", "winget", name));

    private static (WingetSource Source, FakeProcessRunner Runner) Winget(Action<FakeProcessRunner>? answers = null)
    {
        var runner = new FakeProcessRunner().On("--version", "v1.30.320");
        answers?.Invoke(runner);
        return (new WingetSource(runner, FakeProcessRunner.FinderWith(OsKind.Windows, "winget.exe")), runner);
    }

    [Fact]
    public async Task Search_reads_names_ids_and_versions_from_the_table()
    {
        var (winget, runner) = Winget(r => r.On("search", Fixture("search-vlc.txt")));
        var results = await winget.SearchAsync("vlc", default);

        Assert.Equal(8, results.Count);
        Assert.Equal(new PackageRef("winget", "VideoLAN.VLC"), results[0].Ref);
        Assert.Equal("VLC media player", results[0].Name);
        Assert.Equal("3.0.24", results[0].Version);
        // A name that fills its column right up to the next one is still read whole.
        Assert.Contains(results, r => r.Name == "Jellyfin VLC Bridge" && r.Id == "CrySer66.JellyfinVlcBridge" && r.Version == "1.21.0");
        Assert.Equal("search --query vlc --count 40 --source winget --accept-source-agreements --disable-interactivity", runner.Commands[^1]);
    }

    [Fact]
    public async Task A_row_without_a_match_column_value_is_read_too()
    {
        var (winget, _) = Winget(r => r.On("search", Fixture("search-powertoys.txt")));
        var results = await winget.SearchAsync("powertoys", default);
        Assert.Equal(("PowerToys", "Microsoft.PowerToys", "0.102.3290"), (results[0].Name, results[0].Id, results[0].Version));
        Assert.All(results, r => Assert.DoesNotContain(" ", r.Id));
    }

    [Fact]
    public async Task Nothing_found_is_an_empty_list_not_an_error()
    {
        var (winget, _) = Winget(r => r.On("search", Fixture("search-none.txt"), exitCode: unchecked((int)0x8A150014)));
        Assert.Empty(await winget.SearchAsync("zzqqxxnothing", default));
    }

    [Fact]
    public async Task Installed_apps_leave_out_ids_winget_cut_short()
    {
        var (winget, _) = Winget(r => r.On("list", Fixture("list.txt")));
        var installed = await winget.ListInstalledAsync(default);

        Assert.Equal(7, installed.Count);
        Assert.Contains(installed, p => p.Id == "Microsoft.EdgeWebView2Runtime" && p.Name == "Microsoft Edge WebView2 Runtime" && p.Version == "143.0.3650.80");
        Assert.DoesNotContain(installed, p => p.Id.EndsWith('…'));
    }

    [Fact]
    public async Task Updates_have_the_installed_and_new_version_and_skip_unknown_versions()
    {
        var (winget, runner) = Winget(r => r.On("upgrade", Fixture("upgrade.txt")));
        var updates = await winget.ListUpdatesAsync(default);

        Assert.Equal(["Git.Git", "7zip.7zip", "Mozilla.Firefox"], updates.Select(u => u.Package.Id));
        Assert.Equal(("2.55.0", "2.56.1.2"), (updates[0].InstalledVersion, updates[0].NewVersion));
        Assert.Equal("upgrade --source winget --accept-source-agreements --disable-interactivity", runner.Commands[^1]);
    }

    [Fact]
    public async Task Details_come_from_winget_show()
    {
        var (winget, _) = Winget(r => r.On("show", Fixture("show-git.txt")));
        var details = await winget.GetDetailsAsync("Git.Git", default);

        Assert.NotNull(details);
        Assert.Equal(("Git", "Git.Git", "2.56.1.2"), (details.Package.Name, details.Package.Id, details.Package.Version));
        Assert.Equal("The Git Development Community", details.Package.Publisher);
        Assert.Equal("https://gitforwindows.org/", details.Package.Homepage);
        Assert.Equal("GPL-2.0", details.License);
        Assert.StartsWith("Git is a free and open source distributed version control system", details.Description);
        Assert.Contains("Git for Windows focuses on", details.Description);
        Assert.Equal(["git", "vcs"], details.Tags);
        Assert.Equal("github.com", details.DownloadsFrom);
        Assert.Contains("hardware-acceleration", details.ReleaseNotes);
    }

    [Fact]
    public async Task Installing_never_lets_winget_stop_to_ask()
    {
        var (winget, runner) = Winget(r => r.On("install", "Successfully installed"));
        var result = await winget.RunAsync(new PackageOperation(OperationKind.Install, new("winget", "Git.Git")) { Title = "Git", Scope = InstallScope.User }, null, default);

        Assert.True(result.Succeeded);
        Assert.Equal("Git was installed.", result.Message);
        Assert.Equal("install --id Git.Git --exact --silent --source winget --accept-source-agreements --disable-interactivity --accept-package-agreements --scope user", runner.Commands[^1]);
    }

    [Theory]
    [InlineData(OperationKind.Install, "Installing with winget…")]
    [InlineData(OperationKind.Update, "Updating with winget…")]
    [InlineData(OperationKind.Uninstall, "Uninstalling with winget…")]
    public async Task The_first_progress_says_what_is_happening_in_plain_words(OperationKind kind, string first)
    {
        var (winget, _) = Winget(r => r.On(_ => true, new ProcessResult(0, "", "")));
        var said = new List<string>();
        await winget.RunAsync(new PackageOperation(kind, new("winget", "Git.Git")) { Title = "Git" }, new SyncProgress(p => said.Add(p.Status)), default);
        Assert.Equal(first, said[0]);
    }

    private sealed class SyncProgress(Action<OperationProgress> report) : IProgress<OperationProgress>
    {
        public void Report(OperationProgress value) => report(value);
    }

    [Theory]
    [InlineData(0x8A15002B, "winget has no newer version of Git that installs on this PC.")]
    [InlineData(0x8A15004F, "winget has no newer version of Git that installs on this PC.")]
    [InlineData(0x8A150061, "Git was updated.")]
    [InlineData(0x8A150109, "Git was updated. Restart your computer to finish.")]
    public async Task Nothing_left_to_do_counts_as_done(uint code, string message)
    {
        var (winget, _) = Winget(r => r.On("upgrade --id", "", exitCode: unchecked((int)code)));
        var result = await winget.RunAsync(new PackageOperation(OperationKind.Update, new("winget", "Git.Git")) { Title = "Git" }, null, default);
        Assert.True(result.Succeeded);
        Assert.Equal(message, result.Message);
    }

    [Fact]
    public async Task An_update_winget_cant_install_here_changes_nothing_and_says_so()
    {
        var (winget, _) = Winget(r => r.On("upgrade --id", "No applicable upgrade found.", exitCode: unchecked((int)0x8A15002B)));
        var result = await winget.RunAsync(new PackageOperation(OperationKind.Update, new("winget", "Google.Antigravity")) { Title = "Antigravity" }, null, default);
        Assert.True(result.Succeeded);
        Assert.True(result.NothingChanged);
    }

    [Theory]
    [InlineData(OperationKind.Update, "Git isn't installed any more, so there's nothing to update.")]
    [InlineData(OperationKind.Install, "winget doesn't have Git any more.")]
    public async Task Not_found_means_different_things_for_an_install_and_an_update(OperationKind kind, string message)
    {
        var (winget, _) = Winget(r => r.On(_ => true, new ProcessResult(unchecked((int)0x8A150014), "", "")));
        var result = await winget.RunAsync(new PackageOperation(kind, new("winget", "Git.Git")) { Title = "Git" }, null, default);
        Assert.Equal(message, result.Message);
    }

    [Fact]
    public async Task A_search_doesnt_wait_for_an_install_that_is_running()
    {
        var runner = new BlockingInstalls();
        var winget = new WingetSource(runner, FakeProcessRunner.FinderWith(OsKind.Windows, "winget.exe"));
        var install = winget.RunAsync(new PackageOperation(OperationKind.Update, new("winget", "Docker.DockerDesktop")) { Title = "Docker Desktop" }, null, default);
        await runner.InstallStarted.Task;

        var search = winget.SearchAsync("vlc", default);
        Assert.Same(search, await Task.WhenAny(search, Task.Delay(5000)));
        runner.FinishInstall.SetResult();
        await install;
    }

    /// <summary>An install that runs until told to finish; anything else answers at once.</summary>
    private sealed class BlockingInstalls : IProcessRunner
    {
        public TaskCompletionSource InstallStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource FinishInstall { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<ProcessResult> RunAsync(CommandSpec command, Action<string>? onLine, CancellationToken ct)
        {
            if (command.Arguments.FirstOrDefault() is "upgrade" && command.Arguments.Contains("--id"))
            {
                InstallStarted.TrySetResult();
                await FinishInstall.Task.WaitAsync(ct);
                return new ProcessResult(0, "Successfully installed", "");
            }
            return new ProcessResult(0, command.Arguments.FirstOrDefault() == "--version" ? "v1.30.320" : "", "");
        }
    }

    [Theory]
    [InlineData(0x8A150101, "Git is open. Close it and try again.")]
    [InlineData(0x8A150105, "There isn't enough free space for Git. Free some space and try again.")]
    [InlineData(0x8A150107, "Git needs the internet to install. Check your connection and try again.")]
    [InlineData(0x8A150011, "The Git installer winget downloaded isn't the one its publisher listed, so it wasn't run. Try again later.")]
    public async Task A_failure_says_what_went_wrong_in_plain_words(uint code, string message)
    {
        var (winget, _) = Winget(r => r.On("install", "some output", exitCode: unchecked((int)code)));
        var result = await winget.RunAsync(new PackageOperation(OperationKind.Install, new("winget", "Git.Git")) { Title = "Git" }, null, default);
        Assert.False(result.Succeeded);
        Assert.Equal(message, result.Message);
        Assert.Equal("some output", result.Log);
    }

    [Theory]
    // What winget said when RStudio's installer gave up, in English and in Japanese.
    [InlineData(OperationKind.Update, 0x8A150006, "Successfully verified installer hash\r\nStarting package install...\r\nInstaller failed with exit code: 2\r\n",
        "RStudio's own installer stopped with an error (2). If RStudio is open, close it, then try again.")]
    [InlineData(OperationKind.Install, 0x8A150006, "インストーラーは終了コードで失敗しました：1603\nInstaller log is available at: C:\\Logs\\WinGet.log",
        "RStudio's own installer stopped with an error (1603). If RStudio is open, close it, then try again.")]
    [InlineData(OperationKind.Install, 0x8A150006, "Starting package install...", "RStudio's own installer stopped with an error. If RStudio is open, close it, then try again.")]
    [InlineData(OperationKind.Uninstall, 0x8A150030, "Uninstall failed with exit code: 5", "RStudio's own uninstaller stopped with an error (5). If RStudio is open, close it, then try again.")]
    public async Task When_the_apps_own_installer_fails_it_says_so_with_its_error(OperationKind kind, uint code, string said, string message)
    {
        var (winget, _) = Winget(r => r.On(_ => true, new ProcessResult(unchecked((int)code), said, "")));
        var result = await winget.RunAsync(new PackageOperation(kind, new("winget", "Posit.RStudio")) { Title = "RStudio" }, null, default);
        Assert.False(result.Succeeded);
        Assert.Equal(message, result.Message);
    }

    [Fact]
    public async Task An_unsafe_id_is_refused_before_anything_runs()
    {
        var (winget, runner) = Winget();
        var result = await winget.RunAsync(new PackageOperation(OperationKind.Install, new("winget", "Git.Git & calc")), null, default);
        Assert.False(result.Succeeded);
        Assert.DoesNotContain(runner.Commands, c => c.StartsWith("install", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Without_winget_the_source_says_so_and_how_to_get_it()
    {
        var winget = new WingetSource(new FakeProcessRunner(), FakeProcessRunner.FinderWith(OsKind.Windows));
        var status = await winget.DetectAsync(default);
        Assert.False(status.Found);
        Assert.Equal("winget isn't installed on this computer.", status.Problem);
        Assert.NotNull(status.GetItUrl);
        Assert.Empty(await winget.SearchAsync("git", default));
    }

    [Fact]
    public async Task Its_version_is_read_from_winget()
    {
        var (winget, _) = Winget();
        Assert.Equal("1.30.320", (await winget.DetectAsync(default)).Version);
    }

    [Fact]
    public void Winget_is_for_Windows_only()
    {
        var (winget, _) = Winget();
        Assert.True(winget.RunsOn(OsKind.Windows));
        Assert.False(winget.RunsOn(OsKind.Linux));
        Assert.False(winget.RunsOn(OsKind.MacOS));
    }
}
