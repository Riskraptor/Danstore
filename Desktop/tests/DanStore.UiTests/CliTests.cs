using DanStore.App;
using DanStore.App.Platform;
using DanStore.Core.Library;
using DanStore.Core.Settings;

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

    [Theory]
    [InlineData("install")]
    [InlineData("install", "not-an-id")]
    public void Bad_input_fails_without_installing(params string[] args) =>
        Assert.NotEqual(0, Cli.Run(args, new SimulatedPlatform(), TempPaths()));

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
