using DanStore.App;
using DanStore.App.Platform;
using DanStore.Core.Jobs;
using DanStore.Core.Library;
using DanStore.Core.Settings;
using DanStore.Core.Store;

namespace DanStore.UiTests;

/// <summary>The command line runs the same engine as the window, against the live Store.</summary>
public sealed class CliTests
{
    private static AppPaths TempPaths() =>
        new(Path.Combine(Path.GetTempPath(), "danstore-cli-" + Guid.NewGuid().ToString("N")[..8]));

    [Fact]
    public void Install_downloads_verifies_and_records_the_app()
    {
        var paths = TempPaths();
        var code = Cli.Run(["install", "https://apps.microsoft.com/detail/9n4d0msmp0pt?hl=en-US"], new SimulatedPlatform(), paths);
        Assert.Equal(0, code);
        Assert.NotNull(new LibraryStore(paths).Find("9N4D0MSMP0PT"));
    }

    [Fact]
    public void Update_lists_what_has_a_newer_version()
    {
        var output = new StringWriter();
        var previous = Console.Out;
        Console.SetOut(output);
        try
        {
            Assert.Equal(0, Cli.Run(["update"], new SimulatedPlatform(), TempPaths()));
        }
        finally
        {
            Console.SetOut(previous);
        }
        // The simulated PC has an old Windows Terminal, among others.
        Assert.Contains("Windows Terminal", output.ToString());
        Assert.Contains("update --all", output.ToString());
    }

    [Fact]
    public void What_went_wrong_is_said_in_plain_words()
    {
        // The shipped app has only the names of the system's texts, so none of them may reach a person.
        Exception[] noAnswer = [new HttpRequestException("No such host is known. (displaycatalog.mp.microsoft.com:443)"), new TaskCanceledException("TaskCanceledException_ctor_DefaultMessage")];
        Assert.All(noAnswer, ex => Assert.Equal("No answer came back. Check your internet connection, then try again.", Cli.Explain(ex)));
        Assert.Equal("Something unexpected went wrong. Try again in a moment. Details are in the log (Settings › About › Open log).", Cli.Explain(new InvalidOperationException("Arg_InvalidOperationException")));
        Assert.Equal("This app isn't in the Store.", Cli.Explain(new StoreServiceException("This app isn't in the Store.")));
    }

    [Fact]
    public void An_update_that_isnt_for_this_pc_is_offered_once()
    {
        var paths = TempPaths();
        string Run()
        {
            var output = new StringWriter();
            var previous = Console.Out;
            Console.SetOut(output);
            try
            {
                Assert.Equal(0, Cli.Run(["update"], new SimulatedPlatform(), paths));
            }
            finally
            {
                Console.SetOut(previous);
            }
            return output.ToString();
        }

        Assert.Contains("Windows Terminal", Run());
        // An update gave this PC an older version than listed (or the new
        // version waits for the app to close): the listed one is held back...
        new LibraryStore(paths).HoldUpdate("9N0DX20HK701", new Version(9999, 0));
        Assert.DoesNotContain("Windows Terminal", Run());

        // ...until the Store lists something newer than what was held.
        var fresh = TempPaths();
        new LibraryStore(fresh).HoldUpdate("9N0DX20HK701", new Version(1, 0));
        paths = fresh;
        Assert.Contains("Windows Terminal", Run());
    }

    [Theory]
    [InlineData("install")]
    [InlineData("install", "not-an-id")]
    public void Bad_input_fails_without_installing(params string[] args) =>
        Assert.NotEqual(0, Cli.Run(args, new SimulatedPlatform(), TempPaths()));

    [Fact]
    public void A_failure_in_a_console_says_all_of_it_without_a_button_it_doesnt_have()
    {
        var said = Cli.ForConsole(DanStore.Core.Downloads.LocalFileProblem.Unexpected);
        Assert.Equal("Something went wrong. Try again. If it keeps happening, open DanStore and use Report a problem in Settings.", said);
        Assert.DoesNotContain("select", said, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Details", said, StringComparison.Ordinal);
        Assert.Equal("The installer was cancelled.", Cli.ForConsole("The installer was cancelled."));
        Assert.Null(Cli.ForConsole(null));
    }

    [Fact]
    public void CtrlC_cancels_what_waits_and_never_an_installer_that_runs()
    {
        static InstallJob Job(string title, JobState state, string? stopHint = null) =>
            new(new JobRequest { Title = title }) { State = state, StopHint = stopHint };
        var cancelled = new List<string>();
        var said = new List<string>();

        Cli.Stop(
            [
                Job("Done already", JobState.Completed),
                Job("Git", JobState.Installing, InstallManager.PackageRunningHint),
                Job("VLC", JobState.Downloading),
                Job("codex", JobState.Queued),
            ],
            job => cancelled.Add(job.Title), said.Add);

        Assert.Equal(["VLC", "codex"], cancelled);
        Assert.Equal("Git: The installer is running and stops by itself when it's done. Press Ctrl+C again to leave without waiting for it.", Assert.Single(said));
    }

    [Fact]
    public void Only_known_commands_skip_the_window()
    {
        Assert.True(Cli.Handles(["install", "9NKSQGP7F2NH"]));
        Assert.True(Cli.Handles(["--version"]));
        Assert.False(Cli.Handles([]));
        Assert.False(Cli.Handles(["danstore://app/9NKSQGP7F2NH"]));
        Assert.False(Cli.Handles([@"C:\Downloads\app.msixbundle"]));
    }
}
