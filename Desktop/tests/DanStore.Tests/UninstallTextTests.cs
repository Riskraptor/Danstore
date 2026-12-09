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
        Assert.Equal("Zoom's uninstaller stopped before it finished. Try again, or remove Zoom in Windows Settings, under Apps > Installed apps.", text);
        Assert.DoesNotContain(code.ToString(System.Globalization.CultureInfo.InvariantCulture), text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1223, "The administrator prompt was declined, so Zoom wasn't uninstalled.")]
    [InlineData(225, "Windows Security blocked Zoom's uninstaller as unsafe, so DanStore didn't run it.")]
    [InlineData(2, "Zoom's uninstaller is missing. You can remove Zoom in Windows Settings, under Apps > Installed apps.")]
    [InlineData(5, "Windows wouldn't start Zoom's uninstaller. Try again, or remove Zoom in Windows Settings, under Apps > Installed apps.")]
    [InlineData(null, "Windows wouldn't start Zoom's uninstaller. Try again, or remove Zoom in Windows Settings, under Apps > Installed apps.")]
    public void An_uninstaller_windows_wont_start_says_why_in_uninstall_words(int? error, string expected)
    {
        var text = UninstallText.WontStart("Zoom", error);
        Assert.Equal(expected, text);
        Assert.DoesNotContain("Retry", text, StringComparison.Ordinal);
        Assert.DoesNotContain("nothing was installed", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_program_without_an_uninstaller_is_sent_to_windows_settings() =>
        Assert.Equal("Zoom didn't leave an uninstaller DanStore can run. You can remove it in Windows Settings, under Apps > Installed apps.", UninstallText.NoUninstaller("Zoom"));
}
