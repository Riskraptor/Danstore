using System.Security.Cryptography;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using DanStore.App.Platform;
using DanStore.App.Services;
using DanStore.App.ViewModels;
using DanStore.App.Views;
using DanStore.Core.Jobs;
using DanStore.Core.Library;
using DanStore.Core.Platform;
using DanStore.Core.Settings;
using DanStore.Core.Store;
using static DanStore.UiTests.AccessibilityTests;
using static DanStore.UiTests.LayoutPolishTests;

namespace DanStore.UiTests;

/// <summary>
/// The Downloads page as the owner saw it: one line per app, waiting
/// downloads that change places (from a menu or with Alt+Up and Alt+Down),
/// and a failure said once, never beside a step from before.
/// </summary>
public sealed class DownloadsUiTests
{
    private static List<Border> Rows(Session s) =>
        ViewOf(s).GetVisualDescendants().OfType<Border>()
            .Where(b => b.Classes.Contains("row") && b.DataContext is InstallJob && b.IsEffectivelyVisible)
            .OrderBy(b => b.TranslatePoint(default, s.Window)!.Value.Y)
            .ToList();

    private static string Order(Session s) => string.Join(", ", Rows(s).Select(r => ((InstallJob)r.DataContext!).Title));

    private static Button ButtonFor(Session s, InstallJob job, string name) =>
        ViewOf(s).GetVisualDescendants().OfType<Button>().First(b => b.DataContext == job && b.IsEffectivelyVisible && NameOf(b) == name);

    private static string Said(Session s) => s.Vm.PoliteAnnouncement.TrimEnd('​');

    /// <summary>A finished line at the bottom, and three paused ones above it that stay where they are put.</summary>
    private static async Task<(InstallJob Done, InstallJob B, InstallJob C, InstallJob D)> ThreeWaiting(Session s)
    {
        var installs = s.Services.Installs;
        using var hold = HoldInstalls(s);
        var done = installs.Enqueue(LocalPackage(s, "First app"));
        await Until(() => done.State == JobState.Installing);
        var waiting = new[] { "Second app", "Third app", "Fourth app" }.Select(n => installs.Enqueue(LocalPackage(s, n))).ToList();
        foreach (var job in waiting) installs.Pause(job);
        hold.Release();
        await Until(() => waiting.All(j => j.State == JobState.Paused) && done.IsCompleted);
        await Until(() => Order(s) == "Second app, Third app, Fourth app, First app");
        return (done, waiting[0], waiting[1], waiting[2]);
    }

    [AvaloniaFact]
    public async Task Installing_the_same_file_again_leaves_one_line_for_it()
    {
        using var s = Open();
        s.Vm.Navigate(NavItem.Downloads);
        var first = s.Services.Installs.Enqueue(LocalPackage(s, "Sample app"));
        await Until(() => first.IsCompleted && Rows(s).Count == 1);

        var second = s.Services.Installs.Enqueue(LocalPackage(s, "Sample app"));
        await Until(() => second.IsCompleted);
        await Settle(200);
        Assert.Equal([second], Rows(s).Select(r => r.DataContext));
        Assert.Equal([second], s.Vm.Downloads.Lines);
    }

    [AvaloniaFact]
    public async Task A_waiting_line_changes_places_from_its_menu_and_says_where_it_went()
    {
        using var s = Open();
        s.Vm.Navigate(NavItem.Downloads);
        var (done, b, c, d) = await ThreeWaiting(s);
        await Settle(200);

        // Only waiting lines can move; a finished one has no such button.
        Button OrderOf(InstallJob job) => ViewOf(s).GetVisualDescendants().OfType<Button>().First(x => x.DataContext == job && x.Name == "OrderButton");
        Assert.False(OrderOf(done).IsEffectivelyVisible);
        var order = OrderOf(d);
        Assert.True(order.IsEffectivelyVisible);
        Assert.Equal("Change the order", ToolTip.GetTip(order));
        Assert.Equal("Move Fourth app up or down", NameOf(order));
        Assert.Equal("Alt+Up and Alt+Down move it too. The top one starts first.", HelpOf(order));

        // The last one can go up or to the top, not down.
        var menu = (MenuFlyout)order.Flyout!;
        menu.ShowAt(order);
        await Settle(100);
        var items = menu.Items.OfType<MenuItem>().ToList();
        Assert.Equal(["Move to the top", "Move up", "Move down"], items.Select(i => i.Header as string));
        Assert.Equal([true, true, false], items.Select(i => i.IsEffectivelyEnabled));
        items[0].Command!.Execute(items[0].CommandParameter);
        menu.Hide();
        await Until(() => Order(s) == "Fourth app, Second app, Third app, First app");
        Assert.Equal("Fourth app moved to the top, 1 of 3", Said(s));

        // The first one can only go down.
        menu = (MenuFlyout)OrderOf(d).Flyout!;
        menu.ShowAt(OrderOf(d));
        await Settle(100);
        items = menu.Items.OfType<MenuItem>().ToList();
        Assert.Equal([false, false, true], items.Select(i => i.IsEffectivelyEnabled));
        items[2].Command!.Execute(items[2].CommandParameter);
        menu.Hide();
        await Until(() => Order(s) == "Second app, Fourth app, Third app, First app");
        Assert.Equal("Fourth app moved down, 2 of 3", Said(s));

        // The page's order is the line's: the top one starts first.
        Assert.Equal([b, d, c], s.Services.Installs.Waiting());
    }

    [AvaloniaFact]
    public async Task Alt_Up_and_Alt_Down_move_the_focused_waiting_line_and_the_focus_goes_with_it()
    {
        using var s = Open();
        s.Vm.Navigate(NavItem.Downloads);
        var (done, _, _, d) = await ThreeWaiting(s);
        await Settle(200);

        async Task AltPress(Key key, PhysicalKey physical)
        {
            s.Window.KeyPress(key, RawInputModifiers.Alt, physical, null);
            s.Window.KeyRelease(key, RawInputModifiers.Alt, physical, null);
            await Settle(120);
        }

        ButtonFor(s, d, "Resume Fourth app").Focus(NavigationMethod.Tab);
        await Settle(80);

        await AltPress(Key.Up, PhysicalKey.ArrowUp);
        Assert.Equal("Second app, Fourth app, Third app, First app", Order(s));
        Assert.Equal("Fourth app moved up, 2 of 3", Said(s));
        // Still on the same button of the same line, so the next press moves it again.
        Assert.True(Focused(s) is Button { DataContext: var focused } button && focused == d && NameOf(button) == "Resume Fourth app",
            $"focus is on {Focused(s)}");

        await AltPress(Key.Up, PhysicalKey.ArrowUp);
        Assert.Equal("Fourth app, Second app, Third app, First app", Order(s));
        await AltPress(Key.Up, PhysicalKey.ArrowUp);
        Assert.Equal("Fourth app, Second app, Third app, First app", Order(s));
        Assert.Equal("Fourth app is already first", Said(s));

        await AltPress(Key.Down, PhysicalKey.ArrowDown);
        await AltPress(Key.Down, PhysicalKey.ArrowDown);
        Assert.Equal("Second app, Third app, Fourth app, First app", Order(s));
        Assert.Equal("Fourth app moved down, 3 of 3", Said(s));

        await AltPress(Key.Home, PhysicalKey.Home);
        Assert.Equal("Fourth app, Second app, Third app, First app", Order(s));
        Assert.Equal("Fourth app moved to the top, 1 of 3", Said(s));
        Assert.True(Focused(s) is Button { DataContext: var again } && again == d);

        // A finished line doesn't move.
        ButtonFor(s, done, "Remove First app from the list").Focus(NavigationMethod.Tab);
        await AltPress(Key.Up, PhysicalKey.ArrowUp);
        Assert.Equal("Fourth app, Second app, Third app, First app", Order(s));
    }

    [AvaloniaFact]
    public async Task A_failure_saved_beside_a_step_from_before_shows_once_and_alone()
    {
        // What the owner's jobs.json held: failed, still saying the step before.
        var root = BrowsingUiTests.TempRoot();
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "jobs.json"), """
            {
              "jobs": [
                {
                  "request": { "productId": "XPDCFJDKLZJLP8", "title": "AMD Radeon Software", "kind": "Install" },
                  "state": "Failed",
                  "queuedAt": "2026-12-08T10:00:00",
                  "finishedAt": "2026-12-08T10:04:00",
                  "statusText": "Finish setup in the installer window…",
                  "error": "The installer was cancelled.",
                  "win32": true
                }
              ]
            }
            """);
        var services = BrowsingUiTests.Services(root, BrowsingUiTests.ChartsStore());
        services.Installs.EnablePersistence(services.Paths.QueueFile);
        services.Settings.Theme = ThemeChoice.Light;
        DanStore.App.App.ApplyTheme(ThemeChoice.Light);
        var vm = new MainViewModel(services);
        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 820 };
        window.Show();
        using var s = new Session(window, vm, services, root);
        s.Vm.Navigate(NavItem.Downloads);
        await Until(() => Rows(s).Count == 1);
        await Settle(200);

        var row = Rows(s)[0];
        var shown = row.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();
        Assert.Single(shown, t => t == "The installer was cancelled.");
        Assert.DoesNotContain(shown, t => t?.Contains("installer window", StringComparison.Ordinal) == true);

        // A failure that happens now is said once too.
        var gone = s.Services.Installs.Enqueue(new JobRequest { Title = "Gone", Kind = JobKind.LocalPackage, LocalPath = Path.Combine(root, "missing.msix") });
        await Until(() => gone.IsFailed && Rows(s).Any(r => r.DataContext == gone));
        await Settle(200);
        row = Rows(s).First(r => r.DataContext == gone);
        shown = row.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();
        // Its headline, that is: the rest waits under Details.
        Assert.Single(shown, t => t == gone.ErrorHeadline);
        if (gone.ErrorMore is { } more) Assert.DoesNotContain(shown, t => t?.Contains(more, StringComparison.Ordinal) == true);
    }

    [AvaloniaFact]
    public async Task The_app_page_and_Updates_drop_the_step_they_showed_once_a_job_fails_or_is_cancelled()
    {
        using var s = Open();
        var installs = s.Services.Installs;
        using var hold = HoldInstalls(s);
        var first = installs.Enqueue(LocalPackage(s, "First app"));
        await Until(() => first.State == JobState.Installing);
        var failing = installs.Enqueue(LocalPackage(s, "Sample app"));
        var cancelled = installs.Enqueue(LocalPackage(s, "Other app"));
        installs.Pause(failing);
        installs.Pause(cancelled);
        hold.Release();
        // Nothing else finishes from here on, so only the test's own jobs change the page.
        await Until(() => failing.State == JobState.Paused && cancelled.State == JobState.Paused && first.IsCompleted);

        // The app page. Once the job is over, its line hides, and (if the page
        // still holds the job a moment) says only the final word.
        var view = await OpenPage(s, Details("9NBLGGH5R558", "Microsoft To Do", "Lists."));
        var page = (AppDetailsViewModel)view.DataContext!;
        page.Job = cancelled;
        TextBlock? line = null;
        await Until(() => (line = view.FindControl<TextBlock>("JobStatus")) is { IsEffectivelyVisible: true, Text: "Paused" });
        installs.Cancel(cancelled);
        await Until(() => cancelled.State == JobState.Cancelled);
        await Settle(150);
        Assert.False(page.IsBusy);
        Assert.False(line!.IsEffectivelyVisible);
        Assert.Contains(line.Text, new[] { "", "Cancelled" });

        page.Job = failing;
        await Until(() => line.IsEffectivelyVisible && line.Text == "Paused");
        File.Delete(failing.Request.LocalPath!);
        installs.Resume(failing);
        await Until(() => failing.IsFailed);
        await Settle(150);
        Assert.False(page.IsBusy);
        Assert.False(line.IsEffectivelyVisible);
        Assert.Contains(line.Text?.Replace(' ', ' '), new[] { "", failing.Error });

        // Updates: the row's line goes with the job.
        var installed = new InstalledApp { Id = "Microsoft.WindowsFeedbackHub_8wekyb3d8bbwe", Name = "Feedback Hub", Version = "1.2603.26301.0", Kind = InstalledKind.Package, FromStore = true };
        s.Services.State.Apps = [installed];
        s.Services.State.Updates = [new AppUpdate("9NBLGGH4R32N", "Feedback Hub", "Microsoft Corporation", null, "1.2603.26301.0", "2.2609.102.0", 0, false, installed)];
        s.Services.State.LastChecked = DateTime.Now;
        s.Vm.Navigate(NavItem.Updates);
        await Until(() => s.Vm.Updates.Items.Count == 1);
        var waiting = installs.Enqueue(LocalPackage(s, "Feedback Hub"));
        installs.Pause(waiting);
        await Until(() => waiting.State == JobState.Paused);
        var row = s.Vm.Updates.Items[0];
        row.Job = waiting;
        await Until(() => ViewOf(s).GetVisualDescendants().OfType<TextBlock>().Any(t => t.DataContext == row && t.Text == "Paused" && t.IsEffectivelyVisible));
        installs.Cancel(waiting);
        await Until(() => waiting.State == JobState.Cancelled);
        await Settle(200);
        Assert.All(s.Vm.Updates.Items, i => Assert.False(i.IsBusy));
        Assert.DoesNotContain(ViewOf(s).GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text is "Paused" or "Waiting…");
    }

    /// <summary>
    /// A desktop app's installer, already downloaded (its checksum matches, so
    /// nothing is fetched) and planned, started on the simulated PC.
    /// </summary>
    internal static async Task<InstallJob> StartDesktopApp(Session s, string id, string title, string version, string file)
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
        return s.Services.Installs.Enqueue(new JobRequest { Title = title, ProductId = id, Publisher = "Publisher" });
    }

    private static List<string?> Shown(Border row) =>
        row.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();

    [AvaloniaFact]
    public async Task A_running_desktop_installer_has_no_Cancel_and_says_how_to_stop_it()
    {
        using var s = Open();
        var pc = (SimulatedPlatform)s.Services.Platform;
        pc.InstallerGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        s.Vm.Navigate(NavItem.Downloads);
        var job = await StartDesktopApp(s, "XPDESKTOP0001", "Zoom Workplace", "6.2.5", "ZoomInstallerFull.exe");
        try
        {
            await Until(() => job.State == JobState.Installing && job.StopHint is not null && Rows(s).Any(r => r.DataContext == job));
            await Settle(200);
            var row = Rows(s).Single(r => r.DataContext == job);
            var shown = Shown(row);
            Assert.Contains("Installing… If the installer opens a window, finish setup there.", shown);
            Assert.Contains("The installer is running. Close its window to stop it.", shown);
            Assert.DoesNotContain(row.GetVisualDescendants().OfType<Button>(), b => b.IsEffectivelyVisible && NameOf(b) == "Cancel Zoom Workplace");
            // The app's card says why there's nothing to stop, rather than offering it.
            var card = new AppCardViewModel(new AppCard("XPDESKTOP0001", "Zoom Workplace", "Publisher", null, null, null, null, 0, ProductKind.App, null, null, true)) { Job = job };
            Assert.True(card.IsBusy);
            Assert.False(card.CanStop);
            Assert.Equal("The installer is running. Close its window to stop it.", card.CancelName);
        }
        finally
        {
            pc.InstallerGate.TrySetResult();
        }
        await Until(() => job.IsCompleted);
        await Settle(150);
        Assert.DoesNotContain("The installer is running. Close its window to stop it.", Shown(Rows(s).Single(r => r.DataContext == job)));
    }

    [AvaloniaFact]
    public async Task A_desktop_app_that_needs_a_restart_says_so_on_its_line_and_when_it_finishes()
    {
        using var s = Open();
        ((SimulatedPlatform)s.Services.Platform).InstallerExitCode = 3010;
        s.Vm.Navigate(NavItem.Downloads);
        var job = await StartDesktopApp(s, "XPDESKTOP0002", "Brave", "1.73.97", "BraveBrowserSetup.exe");
        await Until(() => job.IsCompleted && Rows(s).Any(r => r.DataContext == job));
        await Settle(200);

        const string restart = "Restart your PC to finish setting up Brave.";
        Assert.Contains($"Installed. {restart}", Shown(Rows(s).Single(r => r.DataContext == job)));
        Assert.Equal($"Version 1.73.97. {restart}", BackgroundMode.Notification(job)?.Message);
        await Until(() => s.Vm.Toasts.Any(t => t.Title == "Brave is installed"));
        Assert.Equal($"Version 1.73.97. {restart}", s.Vm.Toasts.Last(t => t.Title == "Brave is installed").Message);
    }
}
