using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using DanStore.Core;

namespace DanStore.App.ViewModels;

/// <summary>A row of hand-picked apps on Home ("Developer tools": Android Studio, VS Code…).</summary>
public sealed class PickRow(string title, IEnumerable<PackageCardViewModel> apps)
{
    public string Title { get; } = title;
    public ObservableCollection<PackageCardViewModel> Apps { get; } = new(apps);
}

/// <summary>
/// Home's rows from beyond the Microsoft Store: the maker's own apps, then
/// the hand-picked apps by kind. Loaded beside the Store's rows; a source
/// that's slow or missing never holds the page up.
/// </summary>
public sealed partial class HomeViewModel
{
    public ObservableCollection<PackageCardViewModel> MakerApps { get; } = [];
    public ObservableCollection<PickRow> PickRows { get; } = [];

    [ObservableProperty] private bool _hasMakerApps;

    private bool _sourceRowsLoaded;

    private async Task LoadSourceRowsAsync()
    {
        if (_sourceRowsLoaded || Services.Sources is not { } sources) return;
        _sourceRowsLoaded = true;
        try
        {
            var mine = await sources.Hub.MakerAppsAsync(CancellationToken.None);
            MakerApps.Clear();
            // DanStore itself is open already: no need to offer it here.
            foreach (var app in mine.Where(a => !string.Equals(a.Id, "danstore", StringComparison.OrdinalIgnoreCase))) MakerApps.Add(Main.PackageCard(app));
            HasMakerApps = MakerApps.Count > 0;

            var picks = await sources.Hub.PicksAsync(CancellationToken.None);
            PickRows.Clear();
            foreach (var (category, apps) in Core.Sources.Catalog.PickedApps.ByCategory(picks))
                PickRows.Add(new PickRow(category, apps.Select(a => Main.PackageCard(a.Package))));
        }
        catch (Exception ex)
        {
            _sourceRowsLoaded = false;
            Log.Warn($"Home's rows from other sources: {ex.Message}");
        }
    }

    private void SyncSourceRows()
    {
        foreach (var app in MakerApps) app.Sync(Services);
        foreach (var row in PickRows)
            foreach (var app in row.Apps) app.Sync(Services);
    }
}
