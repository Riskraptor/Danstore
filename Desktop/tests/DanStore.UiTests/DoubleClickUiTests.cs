using System.Security.Cryptography;
using System.Text;
using Avalonia.Headless.XUnit;
using DanStore.App.ViewModels;
using DanStore.Core.Jobs;
using DanStore.Core.Library;
using DanStore.Core.Platform;
using DanStore.Core.Store;
using static DanStore.UiTests.AccessibilityTests;
using static DanStore.UiTests.LayoutPolishTests;

namespace DanStore.UiTests;

/// <summary>
/// Pause shows up in the spot of the button that started a job: an Updates
/// row's Update or Resume, and Resume (or Try again) on the Downloads page
/// and on an app's page. A Pause clicked there just after is a double click
/// on that button, and is ignored. After Update all or Resume all, which
/// click nothing there, a Pause pauses at once.
/// </summary>
public sealed class DoubleClickUiTests
{
    /// <summary>A desktop app whose installer is already downloaded and planned: nothing is fetched.</summary>
    private static async Task<InstalledApp> KnownDesktopApp(Session s, string id, string title, string version, string file)
    {
        var bytes = Encoding.UTF8.GetBytes($"{title} {version} installer");
        var sha = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        var installer = new Win32Installer($"https://publisher.test/{file}", "x64", "exe", "user", null, sha, null, null, null, [], new Dictionary<int, string>(), [], []);
        var manifest = new Win32Manifest(id, title, "Publisher", version, [installer], 0, "https://publisher.test/");
        var source = new Win32Source(id, title, manifest, new Win32InstallChoice(installer, file, null, false, false));
        var folder = Path.Combine(s.Services.Paths.DownloadsFor(s.Services.Settings), id);
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, file), bytes);
        var key = ResolvedPlanCache.Key(id, s.Services.Store.Market, s.Services.Platform.SystemArchitecture, s.Services.Settings.PreferUserScope);
        await s.Services.Installs.Plans.GetAsync(key, _ => Task.FromResult<InstallSource>(source), CancellationToken.None);
        return new InstalledApp { Id = title, Name = title, Version = "1.0", Kind = InstalledKind.Program };
    }

    /// <summary>Past the states Pause stops (or stopped by it): Pause was ignored when it isn't paused.</summary>
    private static Task PastPause(InstallJob job) =>
        Until(() => job.State is JobState.Installing or JobState.Paused || job.IsFinished);

    [AvaloniaFact]
    public async Task On_an_Updates_row_a_quick_Pause_after_its_own_Update_or_Resume_is_ignored_and_one_after_Update_all_pauses()
    {
        using var s = Open();
        var zoom = await KnownDesktopApp(s, "XPDOUBLE0001", "Zoom Workplace", "6.2.5", "ZoomInstallerFull.exe");
        var brave = await KnownDesktopApp(s, "XPDOUBLE0002", "Brave", "1.73.97", "BraveBrowserSetup.exe");
        s.Services.State.Apps = [zoom, brave];
        s.Services.State.Updates =
        [
            new AppUpdate("XPDOUBLE0001", "Zoom Workplace", "Publisher", null, "1.0", "6.2.5", 0, true, zoom),
            new AppUpdate("XPDOUBLE0002", "Brave", "Publisher", null, "1.0", "1.73.97", 0, true, brave),
        ];
        s.Services.State.LastChecked = DateTime.Now;
        s.Vm.Navigate(NavItem.Updates);
        var updates = s.Vm.Updates;
        await Until(() => updates.Items.Count == 2);
        var zoomRow = updates.Items.Single(i => i.Update.Title == "Zoom Workplace");
        var braveRow = updates.Items.Single(i => i.Update.Title == "Brave");

        // Zoom's own Update, then the Pause that took its place, at once: a double click.
        updates.UpdateOneCommand.Execute(zoomRow);
        var zoomJob = zoomRow.Job!;
        updates.PauseOneCommand.Execute(zoomRow);
        await PastPause(zoomJob);
        Assert.NotEqual(JobState.Paused, zoomJob.State);

        // Update all starts Brave; Brave's Pause at once pauses it (Update all is elsewhere).
        updates.UpdateAllCommand.Execute(null);
        var braveJob = braveRow.Job!;
        updates.PauseOneCommand.Execute(braveRow);
        await Until(() => braveJob.State == JobState.Paused);

        // Brave's own Resume, then the Pause that took its place, at once: a double click.
        updates.ResumeOneCommand.Execute(braveRow);
        updates.PauseOneCommand.Execute(braveRow);
        await PastPause(braveJob);
        Assert.NotEqual(JobState.Paused, braveJob.State);
    }

    [AvaloniaFact]
    public async Task On_the_Downloads_page_and_an_app_page_a_quick_Pause_after_Resume_is_ignored()
    {
        using var s = Open();
        var installs = s.Services.Installs;
        var onList = installs.Enqueue(LocalPackage(s, "Sample app"));
        var onPage = installs.Enqueue(LocalPackage(s, "Other app"));
        installs.Pause(onList);
        installs.Pause(onPage);
        await Until(() => onList.State == JobState.Paused && onPage.State == JobState.Paused);

        // The Downloads page: a line started from elsewhere pauses at once.
        var other = installs.Enqueue(LocalPackage(s, "Third app"));
        s.Vm.Downloads.PauseCommand.Execute(other);
        await Until(() => other.State == JobState.Paused);

        // Its Resume, then the Pause that took its place, at once: a double click.
        s.Vm.Downloads.ResumeCommand.Execute(onList);
        s.Vm.Downloads.PauseCommand.Execute(onList);
        await PastPause(onList);
        Assert.NotEqual(JobState.Paused, onList.State);

        // An app's page: the same.
        var view = await OpenPage(s, Details("9NBLGGH5R558", "Microsoft To Do", "Lists."));
        var page = (AppDetailsViewModel)view.DataContext!;
        page.Job = onPage;
        page.ResumeCommand.Execute(null);
        page.PauseCommand.Execute(null);
        await PastPause(onPage);
        Assert.NotEqual(JobState.Paused, onPage.State);
    }
}
