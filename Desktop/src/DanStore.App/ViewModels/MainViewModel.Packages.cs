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
        var card = new PackageCardViewModel(package, offers, SourcesText(offers));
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
}
