using System.ComponentModel;
using DanStore.Core;
using DanStore.Core.Jobs;
using DanStore.Core.Library;

namespace DanStore.App.Services;

/// <summary>
/// DanStore started by its update schedule, with no window: looks for
/// updates and installs them quietly, the way Settings allows (skipped
/// versions, metered connections, battery saver, apps left open), then says
/// what happened in one notification and lets DanStore close. A new
/// DanStore is installed last, once nothing is downloading.
/// </summary>
/// <param name="quit">Closes DanStore (for its own setup to replace it).</param>
public sealed class QuietUpdateRun(AppServices services, Action quit)
{
    private readonly List<InstallJob> _jobs = [];

    /// <summary>How long to wait for the internet first (the PC may have only just woken or signed in).</summary>
    public static TimeSpan InternetWait { get; set; } = TimeSpan.FromMinutes(2);

    /// <summary>The updates this run started: their own notifications give way to its summary.</summary>
    public bool Started(InstallJob job) => _jobs.Contains(job);

    /// <summary>Runs on the UI thread; done once every update it started has finished.</summary>
    public async Task RunAsync()
    {
        var settings = services.Settings;
        if (!services.UpdatesWhileClosed)
        {
            Log.Info("Updating while closed is turned off: nothing to do.");
            return;
        }
        if (services.Desktop.BatterySaverOn)
        {
            Log.Info("Battery saver is on: updates wait for another time.");
            return;
        }
        if (!services.Internet.IsOnline) await services.Internet.WaitAsync(InternetWait, CancellationToken.None);

        await services.State.RefreshAsync();
        await services.State.CheckUpdatesAsync();
        if (services.State.UpdateError is { } error)
        {
            Log.Warn($"Couldn't look for updates in the background: {error}");
            return;
        }
        if (services.Installs.OnMeteredConnection && settings.PauseOnMeteredConnections)
        {
            Log.Info("On a metered connection: updates wait for another time.");
            return;
        }

        var (install, open) = QuietUpdates.Choose(services.State.Updates, services.State.IsIgnored, services.Platform.GetRunningPrograms());
        if (open.Count > 0) Log.Info($"Left for another time, as they're open: {string.Join(", ", open.Select(u => u.Title))}");
        if (install.Count > 0) await UpdateAppsAsync(install);
        else Log.Info("No app updates to install in the background.");
        await UpdateDanStoreAsync();
    }

    private async Task UpdateAppsAsync(List<AppUpdate> install)
    {
        Log.Info($"Updating {install.Count} app(s) in the background: {string.Join(", ", install.Select(u => u.Title))}");
        foreach (var update in UpdateOrder.Order(install))
        {
            _jobs.Add(services.Installs.Enqueue(new JobRequest
            {
                ProductId = update.ProductId,
                Title = update.Title,
                Publisher = update.Publisher,
                IconUrl = update.Installed.LogoPath ?? update.IconUrl,
                Kind = JobKind.Update,
                KeepAppsOpen = true,
            }));
        }
        await Task.WhenAll(_jobs.Select(Settled));

        foreach (var note in QuietUpdates.Notes(_jobs))
        {
            if (note.IsError || services.Settings.ShowNotifications) services.Desktop.Notify(note.Title, note.Message, note.Link);
        }
    }

    /// <summary>
    /// A new DanStore, checked exactly as Settings' "Update" checks it (the
    /// signed release list, the setup's SHA-256), installed with nothing on
    /// screen. Only an installed copy that needs nobody to type a password
    /// (not the Linux .deb), and only once nothing is downloading: its setup
    /// closes DanStore.
    /// </summary>
    private async Task UpdateDanStoreAsync()
    {
        if (!AppUpdater.UpdatesUnattended || services.Installs.ActiveCount > 0) return;
        try
        {
            var updater = new AppUpdater(services);
            if (await updater.CheckAsync(CancellationToken.None) is not { } release) return;
            // Nobody is there to look at it: only a setup whose checksum the signed list gives.
            if (string.IsNullOrWhiteSpace(release.File.Sha256))
            {
                Log.Warn($"DanStore {release.Version} is out, but its release list has no checksum for the setup: left for Settings.");
                return;
            }
            Log.Info($"Updating DanStore to {release.Version} in the background.");
            if (await updater.InstallAsync(release, null, CancellationToken.None, background: true)) quit();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log.Warn($"Couldn't update DanStore in the background: {Log.Causes(ex)}");
        }
    }

    /// <summary>Done, failed, cancelled or paused: nothing more will happen to it in this run.</summary>
    private static Task Settled(InstallJob job)
    {
        if (job.IsFinished || job.State == JobState.Paused) return Task.CompletedTask;
        var settled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(InstallJob.State) || !(job.IsFinished || job.State == JobState.Paused)) return;
            job.PropertyChanged -= OnChanged;
            settled.TrySetResult();
        }
        job.PropertyChanged += OnChanged;
        return settled.Task;
    }
}
