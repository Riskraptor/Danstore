using DanStore.Core.Platform;

namespace DanStore.Tests;

/// <summary>
/// An uninstall that didn't finish says so in its own words: never an
/// installer's ("nothing was installed", "Select Retry"), never a bare code.
/// </summary>
public sealed class UninstallTextTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(3010)]
    [InlineData(1641)]
    public void An_uninstaller_that_worked_says_nothing(int code) =>
        Assert.Null(UninstallText.FromExit("Zoom", code));

    [Fact]
    public void A_cancelled_uninstall_says_the_app_is_still_there() =>
        Assert.Equal("The uninstall was cancelled, so Zoom is still installed.", UninstallText.FromExit("Zoom", 1602));

    [Theory]
    [InlineData(1)]
    [InlineData(1603)]
    [InlineData(-1)]
    public void A_failed_uninstall_points_to_windows_settings_without_its_code(int code)
    {
        var text = UninstallText.FromExit("Zoom", code)!;
        Assert.Equal("Zoom's uninstaller stopped before it finished. Try again, or remove Zoom in Windows Settings > Apps > Installed apps.", text);
        Assert.DoesNotContain(code.ToString(System.Globalization.CultureInfo.InvariantCulture), text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1223, "The administrator prompt was declined, so Zoom wasn't uninstalled.")]
    [InlineData(225, "Windows Security blocked Zoom's uninstaller as unsafe. DanStore didn't run it.")]
    [InlineData(2, "Zoom's uninstaller is missing. You can remove Zoom in Windows Settings > Apps > Installed apps.")]
    [InlineData(5, "Windows wouldn't start Zoom's uninstaller. Try again, or remove Zoom in Windows Settings > Apps > Installed apps.")]
    [InlineData(null, "Windows wouldn't start Zoom's uninstaller. Try again, or remove Zoom in Windows Settings > Apps > Installed apps.")]
    public void An_uninstaller_windows_wont_start_says_why_in_uninstall_words(int? error, string expected)
    {
        var text = UninstallText.WontStart("Zoom", error);
        Assert.Equal(expected, text);
        Assert.DoesNotContain("Retry", text, StringComparison.Ordinal);
        Assert.DoesNotContain("nothing was installed", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_program_without_an_uninstaller_is_sent_to_windows_settings() =>
        Assert.Equal("Zoom has no uninstaller DanStore can run. You can remove it in Windows Settings > Apps > Installed apps.", UninstallText.NoUninstaller("Zoom"));
}

public sealed class UninstallCheckTests
{
    private static InstalledApp Program(string id, string name = "PawnIO", string version = "2.0.1") =>
        new() { Id = id, Name = name, Version = version, Kind = InstalledKind.Program };

    [Fact]
    public void A_program_whose_uninstaller_returned_an_error_but_is_gone_was_uninstalled()
    {
        // Reported from a real PC: PawnIO's uninstall.exe exited with code 32,
        // and PawnIO was no longer in Installed apps afterwards.
        var pawnIo = Program(@"HKLM\PawnIO");
        Assert.False(UninstallCheck.StillListed(pawnIo, [Program(@"HKLM\{AC76BA86-1033-FFFF-7760-BC15014EA700}", "Adobe Acrobat (64-bit)", "26.003.22210")]));
        Assert.False(UninstallCheck.StillListed(pawnIo, []));
    }

    [Fact]
    public void A_program_still_in_Installed_apps_wasnt_uninstalled()
    {
        var pawnIo = Program(@"HKLM\PawnIO");
        Assert.True(UninstallCheck.StillListed(pawnIo, [Program(@"hklm\pawnio")]));
        // Listed once from the 32-bit view and once from the 64-bit one: still there.
        Assert.True(UninstallCheck.StillListed(pawnIo, [Program(@"HKLM32\PawnIO")]));
        // Another version of it under another key is another program.
        Assert.False(UninstallCheck.StillListed(pawnIo, [Program(@"HKLM\PawnIO 3", version: "3.0")]));
    }
}
