using DanStore.Core.Sources;

namespace DanStore.Tests.Sources;

/// <summary>
/// Names as Windows lists them carry their version ("Antigravity 2.35.2"),
/// which goes stale the moment the app updates; and opening an app from
/// another source means finding its shortcut by name. These are the real
/// names from the owner's PC when "Update all" ran.
/// </summary>
public sealed class OpenAndNamesTests
{
    [Theory]
    [InlineData("Antigravity 2.35.2", "2.35.2", "Antigravity")]
    [InlineData("CodeMeter Runtime Kit v8.30", "8.30.6879.500", "CodeMeter Runtime Kit")]
    [InlineData("Microsoft Visual C++ 2013 Redistributable (x86) - 12.0.30501", "12.0.30501.0", "Microsoft Visual C++ 2013 Redistributable (x86)")]
    [InlineData("WinRAR 7.23 (64-bit)", "7.23.0", "WinRAR (64-bit)")]
    [InlineData("7-Zip 24.09 (x64)", "24.09", "7-Zip (x64)")]
    [InlineData("Python 3.15.2 (64-bit)", "3.15.2", "Python (64-bit)")]
    [InlineData("Docker Desktop", "4.102.0", "Docker Desktop")]
    [InlineData("Microsoft Visual C++ 2013 Redistributable", null, "Microsoft Visual C++ 2013 Redistributable")]
    [InlineData("Antigravity 2.41.1", null, "Antigravity")]
    [InlineData("Dannex Download Manager version 2.4.4", "2.4.4", "Dannex Download Manager")]
    [InlineData("2.0", "2.0", "2.0")]
    public void The_version_is_taken_out_of_the_name(string name, string? version, string clean) =>
        Assert.Equal(clean, AppNames.CleanTitle(name, version));

    [Theory]
    [InlineData("Antigravity 2.41.1", "Antigravity")]
    [InlineData("WinRAR (64-bit)", "WinRAR")]
    [InlineData("Visual Studio Code", "visual-studio-code")]
    public void Two_names_of_one_app_share_a_key(string a, string b) => Assert.Equal(AppNames.Key(a), AppNames.Key(b));

    private static PackageInfo Package(string id, string name) => new() { Ref = new("winget", id), Name = name };

    private static readonly LaunchCandidate[] Shortcuts =
    [
        new("CodeMeter Control Center", @"C:\SM\CodeMeter Control Center.lnk"),
        new("CodeMeter User Help", @"C:\SM\CodeMeter User Help.lnk"),
        new("WinRAR help", @"C:\SM\WinRAR help.lnk"),
        new("WinRAR", @"C:\SM\WinRAR.lnk"),
        new("Docker Desktop Installer", @"C:\SM\Docker Desktop Installer.lnk"),
        new("Docker Desktop", @"C:\Desktop\Docker Desktop.lnk"),
        new("Uninstall Docker Desktop", @"C:\SM\Uninstall Docker Desktop.lnk"),
        new("Dannex Download Manager", @"C:\SM\Dannex Download Manager.lnk"),
        new("Visual Studio Code", @"C:\SM\Visual Studio Code.lnk"),
    ];

    [Theory]
    [InlineData("RARLab.WinRAR", "WinRAR (64-bit)", @"C:\SM\WinRAR.lnk")]
    [InlineData("Docker.DockerDesktop", "Docker Desktop", @"C:\Desktop\Docker Desktop.lnk")]
    [InlineData("Microsoft.VisualStudioCode", "Microsoft Visual Studio Code", @"C:\SM\Visual Studio Code.lnk")]
    [InlineData("dannex", "Dannex Download Manager", @"C:\SM\Dannex Download Manager.lnk")]
    public void An_app_is_opened_by_its_own_shortcut_never_its_help_or_uninstaller(string id, string name, string target) =>
        Assert.Equal(target, LaunchMatch.Best(Shortcuts, Package(id, name))?.Target);

    [Theory]
    [InlineData("Wibu-Systems.CodeMeterRuntimeKit", "CodeMeter Runtime Kit")]
    [InlineData("jqlang.jq", "jq")]
    [InlineData("Git.Git", "Git")]
    public void A_tool_without_its_own_shortcut_has_nothing_to_open(string id, string name) =>
        Assert.Null(LaunchMatch.Best(Shortcuts, Package(id, name)));

    [Theory]
    // Adobe's Acrobat gives Windows no program to open, but it's in the Start menu.
    [InlineData("Adobe Acrobat (64-bit)", "Adobe Acrobat.lnk")]
    [InlineData("NVIDIA App 11.0.9.603", "NVIDIA App.lnk")]
    [InlineData("Adobe Acrobat", "Adobe Acrobat.lnk")]
    // Only its own name will do: not a program that shares a word with it, and never help or an uninstaller.
    [InlineData("NVIDIA Graphics Driver 621.47", null)]
    [InlineData("Adobe Native Client", null)]
    [InlineData("CodeMeter User", null)]
    [InlineData("Docker", null)]
    public void A_listed_program_is_opened_by_the_shortcut_with_its_name(string name, string? shortcut)
    {
        LaunchCandidate[] menu =
        [
            new("Adobe Acrobat Distiller", "Adobe Acrobat Distiller.lnk"), new("Adobe Acrobat", "Adobe Acrobat.lnk"),
            new("NVIDIA App", "NVIDIA App.lnk"), .. Shortcuts,
        ];
        Assert.Equal(shortcut, LaunchMatch.Named(menu, name)?.Target);
    }

    [Fact]
    public void An_installed_program_found_by_its_listed_name_opens_after_an_update()
    {
        // Windows lists Antigravity as "Antigravity 2.41.1" after the update; the package is still "Antigravity".
        var programs = new[] { new LaunchCandidate("Antigravity 2.41.1", "antigravity-program") };
        Assert.Equal("antigravity-program", LaunchMatch.Best(programs, Package("Google.Antigravity", "Antigravity"))?.Target);
    }

    [Theory]
    [InlineData(
        "Name           Id                   Version   Available\n" +
        "-------------------------------------------------------\n" +
        "Docker Desktop Docker.DockerDesktop 4.102.0   4.103.0\n" +
        "WeChat         Tencent.WeChat       3.9.12.54 3.9.12.57\n" +
        "2 upgrades available.\n",
        "Docker Desktop 4.102.0 → 4.103.0, WeChat 3.9.12.54 → 3.9.12.57")]
    [InlineData(
        "Name           Id                   Version Available\n" +
        "-----------------------------------------------------\n" +
        "Docker Desktop Docker.DockerDesktop 4.102.0 4.103.0\n" +
        "1 upgrade available.\n",
        "Docker Desktop 4.102.0 → 4.103.0")]
    [InlineData(
        // A short name squeezes "Name Id" to one space apart.
        "Name Id      Version Available\n" +
        "------------------------------\n" +
        "Git  Git.Git 2.47.0  2.48.1\n" +
        "1 upgrade available.\n",
        "Git 2.47.0 → 2.48.1")]
    public void A_few_updates_with_winget_count_line_under_them_are_all_read(string output, string expected)
    {
        // As winget printed it on a real PC: the count line runs across the Id column.
        var updates = Core.Sources.Managers.Winget.WingetOutput.Updates(output, id => new PackageRef("winget", id));
        Assert.Equal(expected, string.Join(", ", updates.Select(u => $"{u.Package.Name} {u.InstalledVersion} → {u.NewVersion}")));
        Assert.Contains(updates[0].Package.Id, new[] { "Docker.DockerDesktop", "Git.Git" });
    }

    [Fact]
    public void A_table_in_Chinese_lines_up_by_screen_width_as_winget_pads_it()
    {
        // 名称 and 版本 take two screen columns per character, as winget pads them.
        var table = string.Join("\n",
            "名称                   ID                          版本      可用",
            "-------------------------------------------------------------------",
            "微信                   Tencent.WeChat              4.0.5     4.0.6",
            "Microsoft Visual C++   Microsoft.VCRedist.2015+.x64 14.40    14.44",
            "2 个可用升级。");
        var rows = TextTable.Parse(table);
        Assert.Equal(["微信", "Tencent.WeChat", "4.0.5", "4.0.6"], rows[0]);
        Assert.Equal("Microsoft.VCRedist.2015+.x64", rows[1][1]);
    }

    [Theory]
    [InlineData('a', 1)]
    [InlineData('名', 2)]
    [InlineData('가', 2)]
    [InlineData('ア', 2)]
    [InlineData('Ａ', 2)]
    public void Wide_characters_take_two_columns(char c, int width) => Assert.Equal(width, TextTable.Width(c));
}
