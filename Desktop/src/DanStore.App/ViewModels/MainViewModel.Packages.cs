using DanStore.Core.Jobs;
using DanStore.Core.Sources;

namespace DanStore.App.ViewModels;

/// <summary>Getting, updating and opening packages from the other sources.</summary>
public sealed partial class MainViewModel
{
    /// <summary>How people know a source: "winget", "Scoop", "Kavangi apps".</summary>
    public string SourceName(string sourceId) => Services.Sources?.Hub.Registry.Find(sourceId)?.Name ?? sourceId;

    /// <summary>"From winget" or "From winget · also Scoop and Chocolatey".</summary>
    public string SourcesText(IReadOnlyList<PackageInfo> offers)
    {
        var names = offers.Select(o => SourceName(o.Source)).Distinct().ToList();
        if (names.Count <= 1) return $"From {names.FirstOrDefault()}";
        var others = names.Skip(1).ToList();
        var also = others.Count == 1 ? others[0] : $"{string.Join(", ", others.Take(others.Count - 1))} and {others[^1]}";
        return $"From {names[0]} · also {also}";
    }

    /// <summary>A card for a package, its state read at once.</summary>
    public PackageCardViewModel PackageCard(PackageInfo package, IReadOnlyList<PackageInfo>? offers = null)
    {
        offers ??= [package];
        var card = new PackageCardViewModel(package, offers, SourcesText(offers))
        {
            SourceChips = offers.Select(o => SourceName(o.Source)).Distinct().ToList(),
        };
        card.Sync(Services);
        return card;
    }

    /// <summary>Get or Update: the job joins the Downloads queue like a Store app's.</summary>
    public void GetPackage(PackageCardViewModel card)
    {
        if (card.IsBusy) return;
        var kind = card.HasUpdate ? JobKind.Update : JobKind.Install;
        card.Job = Services.Installs.Enqueue(JobRequest.ForPackage(card.Ref, card.Title, kind, card.Package.Publisher, card.IconUrl));
    }

    public void OpenPackage(PackageCardViewModel card) => NavigateTo(new PackageDetailsViewModel(this, card.Package, card.Offers));

    /// <summary>
    /// Opens an installed package's app. Package managers don't say where an
    /// app went, so a command-line tool (or an app with no shortcut) gets a
    /// plain note on where to find it instead of an error.
    /// </summary>
    public async Task OpenPackageAsync(PackageInfo package)
    {
        if (Services.Sources?.Launcher is not { } launcher) return;
        try
        {
            if (await launcher.OpenAsync(package)) return;
            // Just installed: its shortcut may be newer than the last look.
            await launcher.ReloadAsync();
            if (await launcher.OpenAsync(package)) return;
            Toast(ToastKind.Info, $"{package.Name} is installed", $"It has no app window to open from here. {WhereAppsAre()}", appName: package.Name);
        }
        catch (Exception ex)
        {
            Core.Log.Warn($"Couldn't open {package.Ref}: {Core.Log.Causes(ex)}");
            Toast(ToastKind.Error, $"Couldn't open {package.Name}", $"Try opening it yourself. {WhereAppsAre()}", appName: package.Name);
        }
    }

    private static string WhereAppsAre() =>
        OperatingSystem.IsWindows() ? "Look for it in the Start menu, or run it in a terminal if it's a command-line tool."
        : OperatingSystem.IsMacOS() ? "Look for it in Applications, or run it in Terminal if it's a command-line tool."
        : "Look for it in your apps menu, or run it in a terminal if it's a command-line tool.";

    /// <summary>
    /// The note after a package install or update: "Open" only when there's
    /// an app to open, after looking at the shortcuts the installer just made.
    /// </summary>
    private async Task ToastPackageDoneAsync(InstallJob job)
    {
        var sources = Services.Sources;
        var canOpen = false;
        if (sources?.Launcher is { } launcher && PackageRef.TryParse(job.Request.Package, out var reference))
        {
            await launcher.ReloadAsync();
            canOpen = launcher.CanOpen(sources.Describe(reference, job.Title));
        }
        var verb = job.WasUpToDate ? "up to date" : job.Kind == JobKind.Update ? "updated" : "installed";
        var message = job.FollowUp is { } next ? $"{job.StatusText} {next}" : job.StatusText;
        Toast(ToastKind.Success, $"{job.Title} is {verb}", message,
            canOpen ? "Open" : null,
            canOpen && job.ProductId is { } id ? () => _ = LaunchProductAsync(id, job.Title) : null);
    }
}
