using DanStore.Core.Platform;
using DanStore.Core.Sources;

namespace DanStore.Tests;

/// <summary>The line an app's page shows under "From a terminal" has to work when it's pasted into one.</summary>
public class TerminalCommandTests
{
    private const string Installed = @"C:\Users\dan\AppData\Local\Programs\DanStore\DanStore.exe";
    private const string Bin = @"C:\Users\dan\AppData\Local\Programs\DanStore\bin";

    private static string Windows(string processPath, string? path, bool hasCommand = true) =>
        TerminalCommand.Program(OsKind.Windows, null, processPath, f => hasCommand && f.EndsWith(@"\bin\danstore.exe", StringComparison.Ordinal), path);

    private static string Unix(OsKind os, string processPath, string? appImage = null, params string[] files) =>
        TerminalCommand.Program(os, appImage, processPath, f => files.Contains(f), "/usr/bin:/bin");

    [Theory]
    [InlineData(@"C:\Windows;" + Bin)]
    [InlineData(Bin + @"\;C:\Windows")]
    [InlineData(@"C:\Windows; c:\users\dan\appdata\local\programs\danstore\BIN ;")]
    [InlineData("C:\\Windows;\"" + Bin + "\"")]
    public void On_Windows_its_danstore_once_setup_put_it_on_PATH(string path) =>
        Assert.Equal("danstore", Windows(Installed, path));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(@"C:\Windows;C:\Users\dan\AppData\Local\Programs\DanStore")]
    [InlineData(Bin + @"\other")]
    public void On_Windows_off_PATH_its_the_commands_full_path(string? path) =>
        Assert.Equal(Bin + @"\danstore.exe", Windows(Installed, path));

    [Fact]
    public void A_path_with_a_space_is_quoted_the_way_PowerShell_runs_it()
    {
        Assert.Equal(@"& ""D:\My Apps\DanStore\bin\danstore.exe""", Windows(@"D:\My Apps\DanStore\DanStore.exe", path: null));
        Assert.Equal(@"& ""C:\Program Files\DanStore\DanStore.exe""", Windows(@"C:\Program Files\DanStore\DanStore.exe", path: null, hasCommand: false));
    }

    [Fact]
    public void On_Linux_the_deb_has_the_danstore_command() =>
        Assert.Equal("danstore", Unix(OsKind.Linux, "/opt/danstore/DanStore", null, "/var/lib/dpkg/info/danstore.list"));

    [Fact]
    public void Other_Linux_and_Mac_copies_show_the_file_to_run()
    {
        Assert.Equal("/home/dan/Apps/DanStore.AppImage",
            Unix(OsKind.Linux, "/tmp/.mount_Dan/usr/bin/DanStore", "/home/dan/Apps/DanStore.AppImage", "/home/dan/Apps/DanStore.AppImage"));
        Assert.Equal("'/home/dan/My Apps/Dan'\\''s.AppImage'",
            Unix(OsKind.Linux, "/tmp/.mount_Dan/usr/bin/DanStore", "/home/dan/My Apps/Dan's.AppImage", "/home/dan/My Apps/Dan's.AppImage"));
        Assert.Equal("/home/dan/DanStore-1.4.1-linux-x64/DanStore", Unix(OsKind.Linux, "/home/dan/DanStore-1.4.1-linux-x64/DanStore"));
        Assert.Equal("/Applications/DanStore.app/Contents/MacOS/DanStore", Unix(OsKind.MacOS, "/Applications/DanStore.app/Contents/MacOS/DanStore"));
    }

    [Theory]
    [InlineData("npm", "@openai/codex", "danstore install npm:@openai/codex")]
    [InlineData("winget", "Git.Git", "danstore install winget:Git.Git")]
    [InlineData("homebrew", "python@3.12", "danstore install homebrew:python@3.12")]
    // zsh and bash look for files with a bracket's letters; PowerShell splits at a space.
    [InlineData("pip", "httpx[http2]", "danstore install 'pip:httpx[http2]'")]
    public void The_package_is_named_so_a_terminal_takes_it_as_it_is(string source, string id, string expected)
    {
        Assert.Equal(expected, TerminalCommand.Install(OsKind.Linux, "danstore", new PackageRef(source, id)));
        Assert.Equal(expected.Replace('\'', '"'), TerminalCommand.Install(OsKind.Windows, "danstore", new PackageRef(source, id)));
    }

    [Theory]
    [InlineData("install", true)]
    [InlineData("INSTALL", true)]
    [InlineData("search", true)]
    [InlineData("--version", true)]
    [InlineData("/?", true)]
    [InlineData("danstore://app/9NKSQGP7F2NH", false)]
    [InlineData(@"C:\Downloads\app.msixbundle", false)]
    [InlineData("--background", false)]
    public void The_command_waits_for_commands_and_not_for_the_window(string first, bool waits) =>
        Assert.Equal(waits, CommandWords.RunWithoutWindow([first, "x"]));

    [Fact]
    public void Nothing_typed_opens_the_window() => Assert.False(CommandWords.RunWithoutWindow([]));

    [Theory]
    [InlineData("danstore install npm:@openai/codex", "install npm:@openai/codex")]
    [InlineData(@"""C:\Program Files\DanStore\bin\danstore.exe""   install  a  b ", "install  a  b ")]
    [InlineData(@"C:\""Program Files""\danstore.exe check", "check")]
    [InlineData(@"danstore install ""https://apps.microsoft.com/detail/9n4d0msmp0pt?hl=en-US&gl=US""", @"install ""https://apps.microsoft.com/detail/9n4d0msmp0pt?hl=en-US&gl=US""")]
    [InlineData("danstore\tsearch \"visual studio\"", "search \"visual studio\"")]
    [InlineData("danstore", "")]
    [InlineData("\"danstore", "")]
    [InlineData("", "")]
    public void What_was_typed_is_handed_on_as_it_was_typed(string commandLine, string expected) =>
        Assert.Equal(expected, CommandWords.AfterProgramName(commandLine));
}
