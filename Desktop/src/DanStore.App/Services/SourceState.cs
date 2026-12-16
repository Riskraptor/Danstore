using DanStore.Core;
using DanStore.Core.Sources;

namespace DanStore.App.Services;

/// <summary>
/// What the other sources say is installed and has an update, for every
/// page at once (like InstalledState for Store apps). Asked in the
/// background, never on a page's way: package managers can take a minute.
/// </summary>
public sealed class SourceState(SourceHub hub, Action<Action> post)
{
    private Dictionary<PackageRef, PackageInfo> _installed = [];
    private Dictionary<PackageRef, PackageUpdate> _updates = [];
    private Task? _checking;
    private readonly object _lock = new();

    public SourceHub Hub => hub;

    /// <summary>Raised on the UI thread when installed packages or updates change.</summary>
    public event Action? Changed;

    public IReadOnlyList<PackageUpdate> Updates { get; private set; } = [];
    /// <summary>Sources that didn't answer the last check, by name.</summary>
    public IReadOnlyList<string> Unanswered { get; private set; } = [];
    public bool IsChecking { get; private set; }
    public DateTimeOffset? CheckedAt { get; private set; }

    public bool IsInstalled(PackageRef package) => _installed.ContainsKey(package);
    public string? InstalledVersion(PackageRef package) => _installed.TryGetValue(package, out var p) ? p.Version : null;
    public PackageUpdate? UpdateFor(PackageRef package) => _updates.GetValueOrDefault(package);

    /// <summary>Asks every source again; a check already under way is joined, not repeated.</summary>
    public Task RefreshAsync()
    {
        lock (_lock)
        {
            if (_checking is { IsCompleted: false } running) return running;
            return _checking = Task.Run(CheckAsync);
        }
    }

    private async Task CheckAsync()
    {
        post(() => { IsChecking = true; Changed?.Invoke(); });
        try
        {
            var installedTask = hub.InstalledAsync(CancellationToken.None);
            var updatesTask = hub.UpdatesAsync(CancellationToken.None);
            var (installed, missedInstalled) = await installedTask.ConfigureAwait(false);
            var (updates, missedUpdates) = await updatesTask.ConfigureAwait(false);
            var installedMap = new Dictionary<PackageRef, PackageInfo>();
            foreach (var package in installed) installedMap.TryAdd(package.Ref, package);
            var updateMap = new Dictionary<PackageRef, PackageUpdate>();
            foreach (var update in updates)
            {
                updateMap.TryAdd(update.Package.Ref, update);
                // A source that lists updates but not its installed packages (or not yet) still knows these are installed.
                installedMap.TryAdd(update.Package.Ref, update.Package with { Version = update.InstalledVersion });
            }
            post(() =>
            {
                (_installed, _updates) = (installedMap, updateMap);
                Updates = updateMap.Values.OrderBy(u => u.Package.Name, StringComparer.OrdinalIgnoreCase).ToList();
                Unanswered = missedInstalled.Concat(missedUpdates).Distinct().ToList();
                CheckedAt = DateTimeOffset.Now;
            });
        }
        catch (Exception ex)
        {
            Log.Warn($"Checking the other sources failed: {ex.Message}");
        }
        finally
        {
            post(() => { IsChecking = false; Changed?.Invoke(); });
        }
    }
}
