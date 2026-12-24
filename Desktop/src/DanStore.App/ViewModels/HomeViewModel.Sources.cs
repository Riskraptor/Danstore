using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DanStore.Core;

namespace DanStore.App.ViewModels;

/// <summary>A row of hand-picked apps on Home ("Developer tools": Android Studio, VS Code…).</summary>
public sealed class PickRow(string title, IEnumerable<PackageCardViewModel> apps)
{
    public string Title { get; } = title;
    public ObservableCollection<PackageCardViewModel> Apps { get; } = new(apps);
}

/// <summary>One of the maker's own apps, featured on Home with a screenshot when it has one.</summary>
public sealed class MakerSpotlight(PackageCardViewModel card, string? screenshot)
{
    public PackageCardViewModel Card { get; } = card;
    public string? Screenshot { get; } = screenshot;
    public bool HasScreenshot => Screenshot is not null;
}

/// <summary>
/// Home's rows from beyond the Microsoft Store: the maker's own apps, then
/// the hand-picked apps by kind. Loaded beside the Store's rows; a source
/// that's slow or missing never holds the page up.
/// </summary>
public sealed partial class HomeViewModel
{
    public ObservableCollection<MakerSpotlight> MakerApps { get; } = [];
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
            foreach (var app in mine.Where(a => !string.Equals(a.Id, "danstore", StringComparison.OrdinalIgnoreCase)))
            {
                var details = await sources.Hub.DetailsAsync(app.Ref, CancellationToken.None);
                var shot = details?.Screenshots.FirstOrDefault(s => s.StartsWith("https://", StringComparison.Ordinal));
                MakerApps.Add(new MakerSpotlight(Main.PackageCard(app), shot));
            }
            HasMakerApps = MakerApps.Count > 0;

            var picks = await sources.Hub.PicksAsync(CancellationToken.None);
            PickRows.Clear();
            foreach (var (category, apps) in Core.Sources.Catalog.PickedApps.ByCategory(picks))
                PickRows.Add(new PickRow(category, apps.Select(a => Main.PackageCard(a.Package))));
            // Nothing came (offline at start, the site down): ask again later rather than never.
            if (MakerApps.Count == 0 && PickRows.Count == 0) _sourceRowsLoaded = false;
        }
        catch (Exception ex)
        {
            _sourceRowsLoaded = false;
            Log.Warn($"Home's rows from other sources: {Log.Causes(ex)}");
        }
    }

    private void SyncSourceRows()
    {
        // The other sources answered after Home loaded empty: try the rows again.
        if (!_sourceRowsLoaded) _ = LoadSourceRowsAsync();
        foreach (var app in MakerApps) app.Card.Sync(Services);
        foreach (var row in PickRows)
            foreach (var app in row.Apps) app.Sync(Services);
    }

    /// <summary>"See all" on a row of picks: every app of that kind on a page of its own.</summary>
    [RelayCommand]
    private void OpenPickRow(PickRow? row)
    {
        if (row is not null) Main.NavigateTo(new PickRowViewModel(Main, row));
    }
}

/// <summary>Every hand-picked app of one kind, as tiles.</summary>
public sealed class PickRowViewModel(MainViewModel main, PickRow row) : PageViewModel(main)
{
    public override string Title => row.Title;
    public override NavItem Nav => NavItem.Home;
    public ObservableCollection<PackageCardViewModel> Apps => row.Apps;
    public string CountText => $"{Apps.Count} hand-picked {(Apps.Count == 1 ? "app" : "apps")} · each from its official package, checked at every release";

    public override void OnActivated()
    {
        base.OnActivated();
        Sync();
        if (Services.Sources is { } sources) sources.Changed += Sync;
    }

    public override void OnDeactivated()
    {
        if (Services.Sources is { } sources) sources.Changed -= Sync;
    }

    private void Sync()
    {
        foreach (var app in Apps) app.Sync(Services);
    }
}
