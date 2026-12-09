using DanStore.Core.Store;

namespace DanStore.Tests;

/// <summary>
/// How a desktop installer from the Store is run. The manifests come from 67
/// real listings: they only ever say "exe" or "msi", 14 of them don't say who
/// the app is installed for, and their own silent switches can leave a quiet
/// install free to restart the PC.
/// </summary>
public class InstallerChoiceTests
{
    private static Win32Installer Installer(
        string url = "https://example.com/setup.exe",
        string type = "exe",
        string? scope = "user",
        string? locale = null,
        string? silent = null,
        string? custom = null,
        string[]? productCodes = null) =>
        new(url, "x64", type, scope, locale, new string('a', 64), silent, null, custom, [], new Dictionary<int, string>(), [], productCodes ?? []);

    private static Win32Manifest Manifest(params Win32Installer[] installers) =>
        new("XP0000000000", "Example", "Example Inc.", "1.0", installers, 0);

    [Theory]
    // Inno Setup, known by the "_is1" it registers under: HWiNFO, PDF24, Audacity.
    [InlineData("/verysilent", "/verysilent /SUPPRESSMSGBOXES /NORESTART")]
    [InlineData("/VERYSILENT /SP-", "/VERYSILENT /SP- /SUPPRESSMSGBOXES /NORESTART")]
    [InlineData("/VERYSILENT /CURRENTUSER /NoAutoStart", "/VERYSILENT /CURRENTUSER /NoAutoStart /SUPPRESSMSGBOXES /NORESTART")]
    [InlineData("/SILENT /norestart", "/SILENT /norestart /SUPPRESSMSGBOXES")]
    [InlineData("/VERYSILENT /SUPPRESSMSGBOXES /NORESTART", "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART")]
    public void A_quiet_Inno_Setup_install_never_restarts_the_PC_or_waits_on_a_message_box(string manifestSwitch, string expected)
    {
        var installer = Installer(silent: manifestSwitch, productCodes: ["{4F4A8A2D-0000-0000-0000-000000000000}_is1"]);

        Assert.True(InstallerTechnology.IsInno(installer));
        Assert.Equal(expected, Win32InstallerPicker.SilentArguments(installer));
    }

    [Theory]
    // Windows Installer packages: Webex, OpenVPN, Elgato.
    [InlineData("/qn", "/qn /norestart")]
    [InlineData("/quiet", "/quiet /norestart")]
    [InlineData("/qn /norestart", "/qn /norestart")]
    [InlineData("/quiet /NORESTART", "/quiet /NORESTART")]
    public void A_quiet_Windows_Installer_package_never_restarts_the_PC_by_itself(string manifestSwitch, string expected) =>
        Assert.Equal(expected, Win32InstallerPicker.SilentArguments(Installer(url: "https://example.com/app.msi", type: "msi", silent: manifestSwitch)));

    [Theory]
    // Other programs' switches are theirs alone: NSIS's /S, Discord's --silent.
    [InlineData("/S")]
    [InlineData("--silent")]
    [InlineData("/S /DRIVERS=NO /MSSTORE")]
    public void Other_installers_switches_are_used_as_the_publisher_wrote_them(string manifestSwitch) =>
        Assert.Equal(manifestSwitch, Win32InstallerPicker.SilentArguments(Installer(silent: manifestSwitch)));

    [Fact]
    public void The_publishers_extra_options_still_come_last()
    {
        var installer = Installer(url: "https://example.com/app.msi", type: "msi", silent: "/qn", custom: "ALLUSERS=1");

        Assert.Equal("/qn /norestart ALLUSERS=1", Win32InstallerPicker.SilentArguments(installer));
    }

    [Fact]
    public void A_setup_without_Inno_Setups_mark_isnt_taken_for_one() =>
        Assert.False(InstallerTechnology.IsInno(Installer(productCodes: ["{217B4C08-948D-4276-BFBB-BEE930AE5A2C}"])));

    [Theory]
    // Program installers ask Windows for rights themselves when they need them.
    [InlineData("exe", "user", false)]
    [InlineData("exe", null, false)]
    [InlineData("exe", "", false)]
    [InlineData("exe", "machine", true)]
    // A silent Windows Installer package can't ask, so it's given them unless it's for the user.
    [InlineData("msi", "user", false)]
    [InlineData("msi", null, true)]
    [InlineData("msi", "machine", true)]
    public void Only_installers_for_the_whole_PC_get_an_administrator_prompt_first(string type, string? scope, bool elevates)
    {
        var url = type == "msi" ? "https://example.com/app.msi" : "https://example.com/setup.exe";
        var choice = Win32InstallerPicker.Pick(Manifest(Installer(url: url, type: type, scope: scope, silent: "/S")), "x64", "en-US", preferUserScope: true);

        Assert.NotNull(choice);
        Assert.Equal(elevates, choice.NeedsElevation);
    }

    [Fact]
    public void An_installer_only_in_other_languages_is_not_chosen_and_the_reason_is_given()
    {
        // OneNote's listing: 20 installers, none in English.
        var manifest = Manifest(
            Installer(url: "https://example.com/de.exe", locale: "de", scope: "machine"),
            Installer(url: "https://example.com/zh.exe", locale: "zh-hans", scope: "machine"),
            Installer(url: "https://example.com/ja.exe", locale: "ja", scope: null));

        Assert.Null(Win32InstallerPicker.Pick(manifest, "x64", "en-US", preferUserScope: true));
        Assert.Equal(
            "This app's installer isn't offered in your language or in English, so DanStore didn't choose one for you. You can get it from the publisher's website.",
            Win32InstallerPicker.WhyNone(manifest, "x64", "en-US"));

        // Someone whose Windows is in German gets the German one.
        Assert.Equal("https://example.com/de.exe", Win32InstallerPicker.Pick(manifest, "x64", "de-DE", preferUserScope: true)?.Installer.Url);
        Assert.Null(Win32InstallerPicker.WhyNone(manifest, "x64", "de-DE"));
    }

    [Theory]
    [InlineData("en-US", "https://example.com/en.exe")]
    [InlineData("fr-FR", "https://example.com/fr.exe")]
    [InlineData("sw-KE", "https://example.com/en.exe")]
    public void The_users_language_comes_first_then_English(string uiLanguage, string expected)
    {
        var manifest = Manifest(
            Installer(url: "https://example.com/de.exe", locale: "de-DE"),
            Installer(url: "https://example.com/en.exe", locale: "en-US"),
            Installer(url: "https://example.com/fr.exe", locale: "fr-FR"));

        Assert.Equal(expected, Win32InstallerPicker.Pick(manifest, "x64", uiLanguage, preferUserScope: true)?.Installer.Url);
    }

    [Fact]
    public void An_installer_with_no_language_is_chosen_over_one_in_another_language()
    {
        var manifest = Manifest(
            Installer(url: "https://example.com/de.exe", locale: "de"),
            Installer(url: "https://example.com/any.exe", locale: null));

        Assert.Equal("https://example.com/any.exe", Win32InstallerPicker.Pick(manifest, "x64", "en-US", preferUserScope: true)?.Installer.Url);
        Assert.Null(Win32InstallerPicker.WhyNone(manifest, "x64", "en-US"));
    }

    [Fact]
    public void An_app_with_no_installer_for_this_PC_isnt_called_a_language_problem()
    {
        var manifest = Manifest(new Win32Installer("https://example.com/arm.exe", "arm64", "exe", "user", "de", new string('a', 64), "/S", null, null, [], new Dictionary<int, string>(), [], []));

        Assert.Null(Win32InstallerPicker.Pick(manifest, "x64", "en-US", preferUserScope: true));
        Assert.Null(Win32InstallerPicker.WhyNone(manifest, "x64", "en-US"));
    }
}
