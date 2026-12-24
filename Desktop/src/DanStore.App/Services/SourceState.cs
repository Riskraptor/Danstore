using DanStore.Core;
using DanStore.Core.Sources;

namespace DanStore.App.Services;

/// <summary>
/// What the other sources say is installed and has an update, for every
/// page at once (like InstalledState for Store apps). Asked in the
/// background, never on a page's way: package managers can take a minute.
///
/// A source busy installing (winget runs one thing at a time) may not
/// answer a check: what it said last time is kept, never wiped. A finished
/// install or update is applied at once, and the sources are asked again
/// only when no package job is waiting, not after every one of them.
/// </summary>
public sealed class SourceState(SourceHub hub, Action<Action> post, Func<bool>? packageJobsWaiting = null, TimeProvider? clock = null)
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private Dictionary<PackageRef, PackageInfo> _installed = [];
    private Dictionary<PackageRef, PackageUpdate> _updates = [];
    private Task? _checking;
    private bool _checkAgain;
    private bool _refreshWhenIdle;
    /// <summary>Updates the source had nothing to install for ("ref@version"): not offered again until DanStore restarts.</summary>
    private readonly HashSet<string> _held = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lock = new();

    public SourceHub Hub => hub;

    /// <summary>Opens installed packages; looks at the computer's shortcuts again with every check.</summary>
    public PackageLauncher? Launcher { get; init; }

    /// <summary>Whether an installed package has something to open (an app, not a command-line tool).</summary>
    public bool CanOpen(PackageInfo package) => IsInstalled(package.Ref) && (Launcher?.CanOpen(package) ?? false);

    /// <summary>The installed package as the source knows it, else just its name.</summary>
    public PackageInfo Describe(PackageRef package, string title) =>
        _installed.GetValueOrDefault(package) ?? new PackageInfo { Ref = package, Name = title };

    /// <summary>Raised on the UI thread when installed packages or updates change.</summary>
    public event Action? Changed;

    public IReadOnlyList<PackageUpdate> Updates { get; private set; } = [];
    /// <summary>Sources that didn't answer the last check, by name.</summary>
    public IReadOnlyList<string> Unanswered { get; private set; } = [];
    public bool IsChecking { get; private set; }
    public DateTimeOffset? CheckedAt { get; private set; }

    /// <summary>Every installed package from the other sources, by name.</summary>
    public IReadOnlyList<PackageInfo> Installed => _installed.Values.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

    public bool IsInstalled(PackageRef package) => _installed.ContainsKey(package);
    public string? InstalledVersion(PackageRef package) => _installed.TryGetValue(package, out var p) ? p.Version : null;
    public PackageUpdate? UpdateFor(PackageRef package) => _updates.GetValueOrDefault(package);

    /// <summary>
    /// Asks every source again. A check already under way may have asked a
    /// source before what changed, so it runs once more when it ends.
    /// </summary>
    public Task RefreshAsync()
    {
        lock (_lock)
        {
            if (_checking is { IsCompleted: false } running)
            {
                _checkAgain = true;
                return running;
            }
            return _checking = Task.Run(CheckUntilSettledAsync);
        }
    }

    private async Task CheckUntilSettledAsync()
    {
        while (true)
        {
            await CheckAsync().ConfigureAwait(false);
            lock (_lock)
            {
                if (!_checkAgain) return;
                _checkAgain = false;
            }
        }
    }

    /// <summary>
    /// A package job finished: what it did shows at once (an update is no
    /// longer offered, an install is installed), and the sources are asked
    /// again once no other package job is waiting (call on the UI thread).
    /// </summary>
    public void Applied(PackageRef package, OperationKind kind, bool succeeded, string? title = null, bool nothingChanged = false)
    {
        // The source had nothing to install for that update here: it isn't offered again and again.
        if (succeeded && nothingChanged && kind == OperationKind.Update)
        {
            if (_updates.TryGetValue(package, out var held)) _held.Add($"{package}@{held.NewVersion}");
            var remaining = new Dictionary<PackageRef, PackageUpdate>(_updates);
            remaining.Remove(package);
            Publish(new Dictionary<PackageRef, PackageInfo>(_installed), remaining);
            Changed?.Invoke();
            return;
        }
        if (succeeded)
        {
            var installed = new Dictionary<PackageRef, PackageInfo>(_installed);
            var updates = new Dictionary<PackageRef, PackageUpdate>(_updates);
            if (kind == OperationKind.Uninstall)
            {
                installed.Remove(package);
                updates.Remove(package);
            }
            else
            {
                var newVersion = updates.TryGetValue(package, out var update) ? update.NewVersion : null;
                var known = installed.GetValueOrDefault(package) ?? update?.Package;
                installed[package] = (known ?? new PackageInfo { Ref = package, Name = title ?? package.Id }) with { Version = newVersion ?? known?.Version };
                updates.Remove(package);
            }
            Publish(installed, updates);
            Changed?.Invoke();
        }
        RefreshWhenIdle();
    }

    /// <summary>Asks the sources again as soon as no package job is waiting, checking every few seconds.</summary>
    public void RefreshWhenIdle()
    {
        lock (_lock)
        {
            if (_refreshWhenIdle) return;
            _refreshWhenIdle = true;
        }
        _ = Task.Run(async () =>
        {
            try
            {
                while (packageJobsWaiting?.Invoke() == true) await Task.Delay(TimeSpan.FromSeconds(5), _clock).ConfigureAwait(false);
            }
            finally
            {
                lock (_lock) _refreshWhenIdle = false;
            }
            await RefreshAsync().ConfigureAwait(false);
        });
    }

    private async Task CheckAsync()
    {
        post(() => { IsChecking = true; Changed?.Invoke(); });
        try
        {
            var installedTask = hub.InstalledAsync(CancellationToken.None);
            var updatesTask = hub.UpdatesAsync(CancellationToken.None);
            var shortcutsTask = Launcher?.ReloadAsync() ?? Task.CompletedTask;
            var installed = await installedTask.ConfigureAwait(false);
            var updates = await updatesTask.ConfigureAwait(false);
            await shortcutsTask.ConfigureAwait(false);
            post(() =>
            {
                Merge(installed, updates);
                CheckedAt = _clock.GetLocalNow();
            });
        }
        catch (Exception ex)
        {
            Log.Warn($"Checking the other sources failed: {Log.Causes(ex)}");
        }
        finally
        {
            post(() => { IsChecking = false; Changed?.Invoke(); });
        }
    }

    /// <summary>
    /// The new answers replace the old ones, source by source; a source that
    /// didn't answer keeps what it said before.
    /// </summary>
    internal void Merge(SourceAnswers<PackageInfo> installed, SourceAnswers<PackageUpdate> updates)
    {
        var silent = installed.Unanswered.Concat(updates.Unanswered).Select(s => s.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var installedMap = _installed.Where(p => silent.Contains(p.Key.Source)).ToDictionary(p => p.Key, p => p.Value);
        foreach (var package in installed.Items) installedMap[package.Ref] = package;
        var updateMap = _updates.Where(p => silent.Contains(p.Key.Source)).ToDictionary(p => p.Key, p => p.Value);
        foreach (var update in updates.Items)
        {
            if (_held.Contains($"{update.Package.Ref}@{update.NewVersion}")) continue;
            updateMap[update.Package.Ref] = update;
            // A source that lists updates but not its installed packages still knows these are installed.
            installedMap.TryAdd(update.Package.Ref, update.Package with { Version = update.InstalledVersion });
        }
        Publish(installedMap, updateMap);
        Unanswered = installed.UnansweredNames.Concat(updates.UnansweredNames).Distinct().ToList();
    }

    private void Publish(Dictionary<PackageRef, PackageInfo> installed, Dictionary<PackageRef, PackageUpdate> updates)
    {
        (_installed, _updates) = (installed, updates);
        Updates = updates.Values.OrderBy(u => u.Package.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }
}
