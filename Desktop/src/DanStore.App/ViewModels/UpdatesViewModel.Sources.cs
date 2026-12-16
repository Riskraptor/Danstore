using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;

namespace DanStore.App.ViewModels;

/// <summary>
/// Updates from the other sources (winget, Scoop, Homebrew, npm, the maker's
/// apps…) on the Updates page, under the Store's own, and in Update all.
/// </summary>
public sealed partial class UpdatesViewModel
{
    public ObservableCollection<PackageCardViewModel> SourceUpdates { get; } = [];

    public bool HasSourceUpdates => SourceUpdates.Count > 0;
    public bool ShowSourceUpdates => Services.Sources is not null && (HasSourceUpdates || IsCheckingSources || SourcesNote is not null);
    public bool IsCheckingSources => Services.Sources?.IsChecking ?? false;

    public string? SourcesNote => Services.Sources is { Unanswered.Count: > 0 } sources
        ? $"{string.Join(", ", sources.Unanswered)} didn't answer, so {(sources.Unanswered.Count == 1 ? "its" : "their")} updates may be missing."
        : null;

    private int SourceUpdatesWaiting => SourceUpdates.Count(c => !c.IsBusy);

    private void StartSourceChecks()
    {
        if (Services.Sources is not { } sources) return;
        sources.Changed += RebuildSourceUpdates;
        RebuildSourceUpdates();
        if (sources.CheckedAt is null && !sources.IsChecking) _ = sources.RefreshAsync();
    }

    private void StopSourceChecks()
    {
        if (Services.Sources is { } sources) sources.Changed -= RebuildSourceUpdates;
    }

    private void RebuildSourceUpdates()
    {
        SourceUpdates.Clear();
        if (Services.Sources is { } sources)
        {
            foreach (var update in sources.Updates)
            {
                // The row says what changes: "2.55.0 → 2.56.1.2".
                var package = update.Package with { Summary = $"{update.InstalledVersion} → {update.NewVersion}" };
                SourceUpdates.Add(Main.PackageCard(package));
            }
        }
        foreach (var name in new[] { nameof(HasSourceUpdates), nameof(ShowSourceUpdates), nameof(IsCheckingSources), nameof(SourcesNote), nameof(IsUpToDate), nameof(UpdateAllText), nameof(CanUpdateAll) })
            OnPropertyChanged(name);
    }

    private void UpdateAllFromSources()
    {
        foreach (var card in SourceUpdates.Where(c => !c.IsBusy && c.HasUpdate)) Main.GetPackage(card);
    }

    [RelayCommand]
    private Task CheckSources() => Services.Sources?.RefreshAsync() ?? Task.CompletedTask;
}
