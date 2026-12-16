using DanStore.Core.Sources;
using DanStore.Core.Sources.Process;

namespace DanStore.Tests.Sources;

/// <summary>
/// The pieces every source shares: how a package is named, how versions
/// compare, what may reach a command line, and how tools are found.
/// </summary>
public sealed class SourceBasicsTests
{
    [Theory]
    [InlineData("winget:Microsoft.PowerToys", "winget", "Microsoft.PowerToys")]
    [InlineData("npm:@angular/cli", "npm", "@angular/cli")]
    [InlineData(" Kavangi : dannify ", "kavangi", "dannify")]
    [InlineData("scoop:extras/vlc", "scoop", "extras/vlc")]
    public void A_package_is_its_source_and_its_id(string text, string source, string id)
    {
        Assert.True(PackageRef.TryParse(text, out var parsed));
        Assert.Equal(new PackageRef(source, id), parsed);
        Assert.Equal($"{source}:{id}", parsed.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("winget")]
    [InlineData(":id")]
    [InlineData("winget:")]
    [InlineData("win get:id")]
    public void Text_that_isnt_source_colon_id_is_not_a_package(string text) => Assert.False(PackageRef.TryParse(text, out _));

    [Fact]
    public void The_same_package_matches_whatever_its_capitals() =>
        Assert.Equal(new PackageRef("WinGet", "microsoft.powertoys"), new PackageRef("winget", "Microsoft.PowerToys"));

    [Theory]
    [InlineData("1.2.10", "1.2.9")]
    [InlineData("v2.0.0", "1.99")]
    [InlineData("2.0", "2.0-beta")]
    [InlineData("2.0.0rc2", "2.0.0rc1")]
    [InlineData("1.0", "1.0b2")]
    [InlineData("1:1.0", "9.9")]
    [InlineData("10.0.19041", "10.0.1904")]
    [InlineData("1.30.320", "1.30.3")]
    [InlineData("2026.12.1", "2026.11.30")]
    public void Newer_versions_compare_as_newer(string newer, string older)
    {
        Assert.True(PackageVersion.Compare(newer, older) > 0);
        Assert.True(PackageVersion.Compare(older, newer) < 0);
        Assert.True(PackageVersion.IsNewer(newer, older));
    }

    [Theory]
    [InlineData("1.2", "1.2.0")]
    [InlineData("v3.1", "3.1")]
    [InlineData("1.0.0+build5", "1.0.0")]
    public void The_same_version_written_differently_is_equal(string a, string b) => Assert.Equal(0, PackageVersion.Compare(a, b));

    [Fact]
    public void Nothing_is_newer_than_an_unknown_installed_version() => Assert.False(PackageVersion.IsNewer("2.0", null));

    [Theory]
    [InlineData("Microsoft.PowerToys", true)]
    [InlineData("@angular/cli", true)]
    [InlineData("extras/vlc", true)]
    [InlineData("python-dateutil", true)]
    [InlineData("a && del /q C:\\", false)]
    [InlineData("pkg;rm -rf ~", false)]
    [InlineData("--force", false)]
    [InlineData("../../etc/passwd", false)]
    [InlineData("name with space", false)]
    [InlineData("$(whoami)", false)]
    public void Only_plain_package_ids_reach_a_command_line(string id, bool allowed) => Assert.Equal(allowed, SafeText.IsPackageId(id));

    [Theory]
    [InlineData("vs code", "vs code")]
    [InlineData("  power   toys ", "power toys")]
    [InlineData("vlc & calc", "vlc calc")]
    [InlineData("\"quoted\" | more", "quoted more")]
    [InlineData("C++", "C++")]
    [InlineData("-rf --force vlc", "rf force vlc")]
    [InlineData("--", "")]
    [InlineData("vs-code", "vs-code")]
    public void Search_words_keep_only_letters_digits_and_a_few_marks(string typed, string sent) => Assert.Equal(sent, SafeText.Query(typed));

    [Fact]
    public void A_cmd_tool_is_never_handed_text_cmd_would_run()
    {
        if (!OperatingSystem.IsWindows()) return;
        Assert.Null(ProcessRunner.StartInfo(new CommandSpec(@"C:\node\npm.cmd", ["install", "-g", "x&calc"])));
        var info = ProcessRunner.StartInfo(new CommandSpec(@"C:\node\npm.cmd", ["install", "-g", "typescript"]))!;
        Assert.EndsWith("cmd.exe", info.FileName, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("/d /s /c \"\"C:\\node\\npm.cmd\" install -g typescript\"", info.Arguments);
    }

    [Fact]
    public void A_program_gets_its_arguments_one_by_one()
    {
        var info = ProcessRunner.StartInfo(new CommandSpec("/usr/bin/brew", ["install", "--cask", "visual studio code"]))!;
        Assert.Equal(["install", "--cask", "visual studio code"], info.ArgumentList);
    }

    [Fact]
    public void A_tool_is_found_on_PATH_with_the_extensions_Windows_runs()
    {
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { @"C:\a\npm.ps1", @"C:\b\npm.cmd", @"C:\b\winget.exe" };
        var finder = new ExecutableFinder(OsKind.Windows, name => name == "PATH" ? @"C:\a;C:\b" : null, files.Contains);
        Assert.Equal(@"C:\b\npm.cmd", finder.Find("npm"));
        Assert.Equal(@"C:\b\winget.exe", finder.Find("winget"));
        Assert.Null(finder.Find("choco"));
    }

    [Fact]
    public void A_tool_PATH_misses_is_found_where_it_installs_itself()
    {
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { @"C:\Users\dan\scoop\shims\scoop.cmd" };
        var finder = new ExecutableFinder(OsKind.Windows, name => name switch { "PATH" => @"C:\Windows", "USERPROFILE" => @"C:\Users\dan", _ => null }, files.Contains);
        Assert.Equal(@"C:\Users\dan\scoop\shims\scoop.cmd", finder.Find(["scoop"], [@"%USERPROFILE%\scoop\shims"]));
    }

    [Fact]
    public void On_Linux_and_macOS_a_tool_has_no_extension()
    {
        var finder = new ExecutableFinder(OsKind.Linux, name => name switch { "PATH" => "/usr/bin:/bin", "HOME" => "/home/dan", _ => null }, p => p == "/home/dan/.cargo/bin/cargo");
        Assert.Equal("/home/dan/.cargo/bin/cargo", finder.Find(["cargo"], ["~/.cargo/bin"]));
    }

    [Theory]
    [InlineData("Downloading 42%", 0.42)]
    [InlineData("  ██████████  100 %", 1.0)]
    [InlineData("Progress: 12.5%", 0.125)]
    public void A_percentage_in_a_line_is_progress(string line, double fraction) => Assert.Equal(fraction, ProgressParsing.Percent(line)!.Value, 3);

    [Fact]
    public void A_line_without_a_percentage_has_no_progress() => Assert.Null(ProgressParsing.Percent("Resolving dependencies"));
}
