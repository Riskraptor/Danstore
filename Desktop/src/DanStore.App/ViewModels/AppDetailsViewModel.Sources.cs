using CommunityToolkit.Mvvm.ComponentModel;
using DanStore.Core;
using DanStore.Core.Store;

namespace DanStore.App.ViewModels;

/// <summary>
/// A Store membership whose apps DanStore can install another way: the
/// Microsoft 365 memberships sign you up in the Microsoft Store, but the
/// Microsoft 365 apps themselves come from Microsoft's own installer, offered
/// here as the hand-picked "Microsoft 365 apps". Using them still needs the
/// subscription; the note says so.
/// </summary>
public sealed partial class AppDetailsViewModel
{
    /// <summary>The installable apps for this membership, when there are some on this computer.</summary>
    [ObservableProperty] private PackageCardViewModel? _appsInstead;
    [ObservableProperty] private string? _appsInsteadNote;

    /// <summary>Which pick installs a membership's apps, by the membership's name.</summary>
    internal static string? PickFor(AppDetails details) =>
        details.Title.Contains("Microsoft 365", StringComparison.OrdinalIgnoreCase) && (details.IsSubscription || !details.IsFree)
            ? "microsoft-365"
            : null;

    private async Task FindAppsInsteadAsync(AppDetails details)
    {
        if (PickFor(details) is not { } pickId || Services.Sources is not { } sources) return;
        try
        {
            var picks = await sources.Hub.PicksAsync(CancellationToken.None);
            if (picks.FirstOrDefault(p => p.Pick.Id == pickId) is not { } pick) return;
            AppsInstead = Main.PackageCard(pick.Package);
            AppsInsteadNote = pick.Pick.Note;
        }
        catch (Exception ex)
        {
            Log.Warn($"Couldn't find the apps for {details.Title}: {Log.Causes(ex)}");
        }
    }
}
