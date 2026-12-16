using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using DanStore.Core.Sources;

namespace DanStore.App.ViewModels;

/// <summary>An update from another source on the Updates page, with its own Skip.</summary>
public sealed class SourceUpdateItem(PackageCardViewModel card, PackageUpdate update, string? blocked = null)
{
    public PackageCardViewModel Card { get; } = card;
    /// <summary>Why this can't update now (Chocolatey without administrator rights), shown on the row; Update all leaves it out.</summary>
    public string? Blocked { get; } = blocked;
    public bool IsBlocked => Blocked is not null;
    public bool CanSkip => !Card.IsBusy;
    public PackageUpdate Update { get; } = update;
    public string FromVersion => Update.InstalledVersion;
    public string ToVersion => Update.NewVersion;
    public string SkipName => $"Skip {Card.Title} {ToVersion}";
}

/// <summary>
/// Updates from the other sources (winget, Scoop, Homebrew, npm, the maker's
/// apps…) on the Updates page, under the Store's own, and in Update all.
/// A version can be skipped, as for Store apps.
/// </summary>
public sealed partial class UpdatesViewModel
{
    public ObservableCollection<SourceUpdateItem> SourceUpdates { get; } = [];
    public ObservableCollection<SourceUpdateItem> SkippedSourceUpdates { get; } = [];

    public bool HasSourceUpdates => SourceUpdates.Count > 0;
    public bool HasSkippedSourceUpdates => SkippedSourceUpdates.Count > 0;
    public string SkippedSourcesText => $"Skipped ({SkippedSourceUpdates.Count})";
    public bool ShowSourceUpdates => Services.Sources is not null && (HasSourceUpdates || HasSkippedSourceUpdates || IsCheckingSources || SourcesNote is not null);
    public bool IsCheckingSources => Services.Sources?.IsChecking ?? false;

    public string? SourcesNote => Services.Sources is { Unanswered.Count: > 0 } sources
        ? $"{string.Join(", ", sources.Unanswered)} didn't answer, so {(sources.Unanswered.Count == 1 ? "its" : "their")} newest updates may be missing. Check again in a moment."
        : null;

    private int SourceUpdatesWaiting => SourceUpdates.Count(i => !i.Card.IsBusy && !i.IsBlocked);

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
        SkippedSourceUpdates.Clear();
        if (Services.Sources is { } sources)
        {
            var store = StoreUpdatedNames();
            foreach (var update in sources.Updates)
            {
                // The Store already updates this app (PowerToys from its Store listing): one row, one install.
                if (store.Contains(AppNames.Key(update.Package.Name))) continue;
                var blocked = sources.Hub.Registry.WhyNot(new PackageOperation(OperationKind.Update, update.Package.Ref) { Title = update.Package.Name });
                var item = new SourceUpdateItem(Main.PackageCard(update.Package), update, blocked);
                if (Main.IsSkipped(update)) SkippedSourceUpdates.Add(item);
                else SourceUpdates.Add(item);
            }
        }
        foreach (var name in new[] { nameof(HasSourceUpdates), nameof(HasSkippedSourceUpdates), nameof(SkippedSourcesText), nameof(ShowSourceUpdates),
                     nameof(IsCheckingSources), nameof(SourcesNote), nameof(IsUpToDate), nameof(UpdateAllText), nameof(CanUpdateAll) })
            OnPropertyChanged(name);
    }

    /// <summary>The apps the Store updates, by name: their winget rows would only install them twice.</summary>
    private HashSet<string> StoreUpdatedNames() =>
        Services.State.Updates.Select(u => AppNames.Key(u.Title)).Where(k => k.Length > 0).ToHashSet();

    private void UpdateAllFromSources()
    {
        // From what the sources say now, not what the page showed when it was last open.
        RebuildSourceUpdates();
        foreach (var item in SourceUpdates.Where(i => !i.Card.IsBusy && i.Card.HasUpdate && !i.IsBlocked)) Main.GetPackage(item.Card);
    }

    [RelayCommand]
    private Task CheckSources() => Services.Sources?.RefreshAsync() ?? Task.CompletedTask;

    [RelayCommand]
    private void SkipSourceUpdate(SourceUpdateItem? item)
    {
        if (item is null) return;
        Services.Settings.IgnoredUpdates.Add($"{item.Update.Package.Ref}@{item.ToVersion}");
        Services.SaveSettings();
        RebuildSourceUpdates();
        Main.RefreshUpdateCount();
        Main.Toast(ToastKind.Info, $"Skipping {item.Card.Title} {item.ToVersion}", "You'll hear about the next version.");
    }

    [RelayCommand]
    private void UnskipSourceUpdate(SourceUpdateItem? item)
    {
        if (item is null) return;
        Services.Settings.IgnoredUpdates.RemoveAll(s => s.Equals($"{item.Update.Package.Ref}@{item.ToVersion}", StringComparison.OrdinalIgnoreCase));
        Services.SaveSettings();
        RebuildSourceUpdates();
        Main.RefreshUpdateCount();
    }
}
