using DanStore.Core.Library;
using DanStore.Core.Platform;

namespace DanStore.Tests;

/// <summary>
/// Which installed copy of an app the update check measures. Windows keeps
/// older versions of a framework next to the newest while apps still use
/// them (on a real PC: Windows App Runtime 2.7.0 and 2.7.2 side by side), so
/// an older copy doesn't make the app out of date.
/// </summary>
public class UpdateCheckTests
{
    private const string Family = "Microsoft.WindowsAppRuntime.2_8wekyb3d8bbwe";

    private static InstalledApp Copy(string version, string? architecture) => new()
    {
        Id = Family,
        Name = "WindowsAppRuntime.2",
        Version = version,
        Architecture = architecture,
        Kind = InstalledKind.Package,
        FromStore = true,
        IsFramework = true,
    };

    [Fact]
    public void An_older_copy_kept_next_to_the_newest_is_not_measured()
    {
        var newest = Copy("2.7.2.0", "x64");
        Assert.Same(newest, UpdateChecker.NewestInstalled([Copy("2.7.0.0", "x64"), Copy("2.7.2.0", "x86"), newest], "x64"));
    }

    [Fact]
    public void This_pcs_own_architecture_counts_over_a_newer_copy_for_another()
    {
        // An out-of-date x64 copy is the one to update, even with a newer x86 copy installed.
        var x64 = Copy("2.7.0.0", "x64");
        Assert.Same(x64, UpdateChecker.NewestInstalled([Copy("2.7.2.0", "x86"), x64], "x64"));
    }

    [Fact]
    public void Neutral_copies_count_as_this_pcs_own()
    {
        var neutral = Copy("1.4.0.0", "neutral");
        Assert.Same(neutral, UpdateChecker.NewestInstalled([Copy("1.5.0.0", "arm64"), Copy("1.3.0.0", "neutral"), neutral], "x64"));
    }

    [Fact]
    public void An_app_only_installed_for_another_architecture_is_measured_by_its_newest_copy()
    {
        var newest = Copy("3.1.0.0", "x86");
        Assert.Same(newest, UpdateChecker.NewestInstalled([Copy("3.0.0.0", "x86"), newest], "x64"));
    }

    [Theory]
    [InlineData("1.2603.26301.0", "2.2609.102.0", "1.2608.17301.0", "1.2608.17301.0")]
    [InlineData("1.2603.26301.0", "2.2609.102.0", null, "2.2609.102.0")]
    [InlineData("1.2603.26301.0", "2.2609.102.0", "1.2603.26301.0", "2.2609.102.0")]
    [InlineData("1.2603.26301.0", "2.2609.102.0", "not a version", "2.2609.102.0")]
    [InlineData(null, "2.2609.102.0", "1.2608.17301.0", "1.2608.17301.0")]
    public void An_update_names_the_version_Windows_Update_gives_this_PC_once_it_is_known(string? installed, string listed, string? planned, string shown)
    {
        // The Store listed Feedback Hub 2.2609.102.0 while Windows Update gave this PC 1.2608.17301.0.
        // No plan yet, or one for what's already installed, leaves the listing's version.
        var app = new InstalledApp { Id = "Microsoft.WindowsFeedbackHub_8wekyb3d8bbwe", Name = "Feedback Hub", Version = installed, Kind = InstalledKind.Package, FromStore = true };
        var update = new AppUpdate("9NBLGGH4R32N", "Feedback Hub", "Microsoft Corporation", null, installed, listed, 0, false, app);
        Assert.Equal(shown, update.VersionWith(planned));
    }
}
