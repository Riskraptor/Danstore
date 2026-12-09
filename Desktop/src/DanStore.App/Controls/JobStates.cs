using Avalonia.Data.Converters;
using DanStore.Core.Jobs;

namespace DanStore.App.Controls;

/// <summary>
/// The one button that starts a stopped download again looks like what it
/// does: Play to resume a paused one, the circular arrow to try a failed or
/// cancelled one again. The same on Downloads, Updates and the app page.
/// </summary>
public static class JobStates
{
    public static readonly IValueConverter IsPaused = new FuncValueConverter<JobState, bool>(s => s == JobState.Paused);
    public static readonly IValueConverter IsNotPaused = new FuncValueConverter<JobState, bool>(s => s != JobState.Paused);

    /// <summary>The button's tooltip: short, like "Pause" and "Cancel" beside it.</summary>
    public static readonly IValueConverter ResumeTip = new FuncValueConverter<JobState, string>(s => s == JobState.Paused ? "Resume" : "Try again");
}
