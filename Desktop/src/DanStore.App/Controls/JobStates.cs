using System.Text.RegularExpressions;
using Avalonia.Data.Converters;
using DanStore.Core.Jobs;

namespace DanStore.App.Controls;

/// <summary>
/// The one button that starts a stopped download again looks like what it
/// does: Play to resume a paused one, the circular arrow to try a failed or
/// cancelled one again. The same on Downloads, Updates and the app page.
/// </summary>
public static partial class JobStates
{
    public static readonly IValueConverter IsPaused = new FuncValueConverter<JobState, bool>(s => s == JobState.Paused);
    public static readonly IValueConverter IsNotPaused = new FuncValueConverter<JobState, bool>(s => s != JobState.Paused);

    /// <summary>The button's tooltip: short, like "Pause" and "Cancel" beside it.</summary>
    public static readonly IValueConverter ResumeTip = new FuncValueConverter<JobState, string>(s => s == JobState.Paused ? "Resume" : "Try again");

    /// <summary>
    /// Progress words that may wrap, with each number kept on the same line as
    /// its unit ("27.9 MB", "1.30 MB/s", "10 s left"), not "27.9" / "MB".
    /// </summary>
    public static readonly IValueConverter KeepUnits = new FuncValueConverter<string?, string?>(KeepUnitsWith);

    internal static string? KeepUnitsWith(string? text) => text is null ? null : UnitAfterNumber().Replace(text, "$1\u00A0$2");

    [GeneratedRegex(@"(\d) (B|KB|MB|GB|TB|s|min|h)\b")]
    private static partial Regex UnitAfterNumber();
}
