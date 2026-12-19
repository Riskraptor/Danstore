using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DanStore.App;
using DanStore.App.Platform;
using DanStore.App.Services;
using DanStore.App.ViewModels;
using DanStore.App.Views;
using DanStore.Core.Jobs;
using DanStore.Core.Platform;
using DanStore.Core.Settings;
using DanStore.Core.Store;

namespace DanStore.UiTests;

/// <summary>
/// Keeping on in the background: the tray when the window closes mid-install,
/// metered connections, the settings, notifications and links. Everything runs
/// against the simulated PC and desktop, so nothing touches this computer.
/// </summary>
public sealed class BackgroundUiTests
{
    private sealed record Session(MainWindow Window, MainViewModel Vm, AppServices Services, SimulatedDesktop Desktop, BackgroundMode Background, string Root)
    {
        public int Quits;
    }

    /// <param name="settings">The settings file as it was saved before this start (by an older DanStore, say).</param>
    private static Session Open(bool sideBySide = false, string? settings = null)
    {
        var root = Path.Combine(Path.GetTempPath(), "danstore-bg-" + Guid.NewGuid().ToString("N")[..8]);
        if (settings is not null)
        {
            Directory.CreateDirectory(root);
            File.WriteAllText(new AppPaths(root).SettingsFile, settings);
        }
        var desktop = new SimulatedDesktop();
        var services = new AppServices(new AppPaths(root) { SideBySide = sideBySide }, new SimulatedPlatform(), desktop);
        var vm = new MainViewModel(services);
        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 820 };
        Session? session = null;
        var background = new BackgroundMode(vm, window, () => session!.Quits++);
        window.BackgroundMode = background;
        session = new Session(window, vm, services, desktop, background, root);
        window.Show();
        return session;
    }

    private static async Task CloseAsync(Session s)
    {
        foreach (var job in s.Services.Installs.Jobs.Where(j => j.IsActive).ToList()) s.Services.Installs.Cancel(job);
        await Until(() => !s.Services.Installs.Jobs.Any(j => j.IsActive), 20);
        s.Background.Dispose();
        s.Window.Close();
        s.Services.Dispose();
    }

    private static async Task Until(Func<bool> condition, int seconds = 30,
        [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(condition))] string what = "")
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"Still waiting after {seconds} s for: {what}");
            await Task.Delay(50);
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    private static async Task Settle(int ms)
    {
        var end = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < end)
        {
            await Task.Delay(50);
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    private static JobRequest LocalPackage(Session s, string name)
    {
        Directory.CreateDirectory(s.Root);
        var path = Path.Combine(s.Root, name + ".msix");
        File.WriteAllText(path, "package");
        return new JobRequest { Title = name, Kind = JobKind.LocalPackage, LocalPath = path };
    }

    [AvaloniaFact]
    public async Task Closing_mid_install_hides_to_the_tray_and_quits_when_the_work_is_done()
    {
        BackgroundMode.QuitDelay = TimeSpan.FromMilliseconds(200);
        var s = Open();
        try
        {
            using var hold = AccessibilityTests.HoldInstalls(s.Services);
            var first = s.Services.Installs.Enqueue(LocalPackage(s, "First app"));
            var second = s.Services.Installs.Enqueue(LocalPackage(s, "Second app"));
            await Until(() => first.State == JobState.Installing || second.State == JobState.Installing);
            Assert.True(s.Desktop.Awake, "The PC should be kept awake while installing.");

            s.Window.Close();
            Dispatcher.UIThread.RunJobs();

            Assert.False(s.Window.IsVisible);
            Assert.True(s.Background.InTray);
            Assert.True(s.Background.TrayVisible);
            Assert.StartsWith("DanStore — installing", s.Background.TrayText);
            // The first time only: a note that DanStore carries on in the background.
            var note = Assert.Single(s.Desktop.Notifications);
            Assert.Equal("DanStore is still finishing in the background", note.Title);
            Assert.True(s.Services.Settings.ShownTrayNote);
            Assert.Equal(0, s.Quits);

            hold.Release();
            await Until(() => first.IsFinished && second.IsFinished);
            await Until(() => s.Quits > 0, 10);
            Assert.True(first.IsCompleted && second.IsCompleted);
            Assert.Equal(1, s.Quits);
            Assert.False(s.Desktop.Awake, "Nothing left to do: the PC may sleep again.");
            // Nobody was looking at the window, so each finish was a Windows notification.
            Assert.Contains(s.Desktop.Notifications, n => n.Title == "First app is installed");
            Assert.Contains(s.Desktop.Notifications, n => n.Title == "Second app is installed");
        }
        finally
        {
            await CloseAsync(s);
        }
    }

    [AvaloniaFact]
    public async Task The_tray_note_shows_once_and_the_window_comes_back_from_the_tray()
    {
        var s = Open();
        try
        {
            s.Services.Settings.ShownTrayNote = true;
            using var hold = AccessibilityTests.HoldInstalls(s.Services);
            var job = s.Services.Installs.Enqueue(LocalPackage(s, "App"));
            await Until(() => job.State == JobState.Installing);
            s.Services.Installs.Enqueue(LocalPackage(s, "Another"));

            s.Window.Close();
            Dispatcher.UIThread.RunJobs();
            Assert.True(s.Background.InTray);
            Assert.Empty(s.Desktop.Notifications);
            // A note raised while hidden waits for the window to come back.
            s.Vm.Toast(ToastKind.Error, "Couldn't install Something");
            var waitingNote = s.Vm.Toasts.Last();
            Assert.False(waitingNote.IsCountingDown);

            // A link or a second launch brings it back.
            s.Vm.HandleActivation(["danstore://downloads"]);
            Dispatcher.UIThread.RunJobs();
            Assert.True(s.Window.IsVisible);
            Assert.False(s.Background.InTray);
            Assert.False(s.Background.TrayVisible);
            Assert.True(s.Vm.IsDownloads);
            Assert.True(waitingNote.IsCountingDown);

            // Back in the window, the work finishing doesn't close DanStore.
            hold.Release();
            await Until(() => s.Services.Installs.Jobs.All(j => j.IsFinished));
            await Settle(400);
            Assert.Equal(0, s.Quits);
        }
        finally
        {
            await CloseAsync(s);
        }
    }

    [AvaloniaFact]
    public async Task With_the_tray_turned_off_closing_mid_install_asks_first()
    {
        var s = Open();
        try
        {
            s.Vm.Settings.KeepRunningInTray = false;
            using var hold = AccessibilityTests.HoldInstalls(s.Services);
            var job = s.Services.Installs.Enqueue(LocalPackage(s, "App"));
            await Until(() => job.State == JobState.Installing);
            s.Services.Installs.Enqueue(LocalPackage(s, "Another"));

            s.Window.Close();
            Dispatcher.UIThread.RunJobs();
            Assert.True(s.Window.IsVisible);
            Assert.False(s.Background.InTray);
            Assert.NotNull(s.Vm.Dialog);
            Assert.Equal("Quit DanStore?", s.Vm.Dialog!.Title);

            // "Keep going".
            s.Vm.Dialog.SecondaryCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(s.Window.IsVisible);
            hold.Release();
            await Until(() => s.Services.Installs.Jobs.All(j => j.IsFinished));
        }
        finally
        {
            await CloseAsync(s);
        }
    }

    [AvaloniaFact]
    public async Task Pause_all_and_quit_from_the_tray_keeps_waiting_downloads_for_next_time()
    {
        var s = Open();
        try
        {
            using var hold = AccessibilityTests.HoldInstalls(s.Services);
            var installing = s.Services.Installs.Enqueue(LocalPackage(s, "App"));
            await Until(() => installing.State == JobState.Installing);
            // Only now: two apps added together take the one install slot in either order.
            var waiting = s.Services.Installs.Enqueue(LocalPackage(s, "Another"));
            await Until(() => installing.State == JobState.Installing && waiting.State == JobState.Queued);
            s.Window.Close();
            Dispatcher.UIThread.RunJobs();

            s.Background.PauseAllAndQuit();
            await Until(() => waiting.State == JobState.Paused);
            // The install under way finishes first, then DanStore closes.
            Assert.Equal(0, s.Quits);
            Assert.Equal("DanStore — finishing an install, then closing", s.Background.TrayText);
            hold.Release();
            await Until(() => installing.IsFinished);
            await Until(() => s.Quits > 0, 10);
            // Paused by quitting, not by the user: it carries on next start.
            Assert.True(BackgroundWork.ResumesOnStart(waiting));
        }
        finally
        {
            await CloseAsync(s);
        }
    }

    [AvaloniaFact]
    public async Task On_a_metered_connection_downloads_wait_and_download_anyway_lets_one_go()
    {
        var s = Open();
        try
        {
            s.Desktop.IsMetered = true;
            Dispatcher.UIThread.RunJobs();
            Assert.True(s.Services.Installs.OnMeteredConnection);

            var job = s.Services.Installs.Enqueue(new JobRequest { Title = "WhatsApp", ProductId = "9NKSQGP7F2NH" });
            await Until(() => job.WaitingForUnmetered);
            Assert.Equal("Waiting for a non-metered connection", job.StatusText);
            Assert.False(s.Desktop.Awake, "Waiting isn't working: no need to keep the PC awake.");

            s.Vm.Navigate(NavItem.Downloads);
            await Until(() => s.Window.GetVisualDescendants().OfType<Button>().Any(b => b.Content as string == "Download anyway" && b.IsEffectivelyVisible));

            s.Vm.Downloads.DownloadAnywayCommand.Execute(job);
            await Until(() => !job.WaitingForUnmetered);
            Assert.True(job.AllowMetered);
            s.Services.Installs.Cancel(job);
            await Until(() => job.IsFinished);
        }
        finally
        {
            await CloseAsync(s);
        }
    }

    [AvaloniaFact]
    public async Task Turning_off_the_metered_setting_or_leaving_the_connection_lets_downloads_go()
    {
        var s = Open();
        try
        {
            s.Desktop.IsMetered = true;
            Dispatcher.UIThread.RunJobs();
            var job = s.Services.Installs.Enqueue(new JobRequest { Title = "WhatsApp", ProductId = "9NKSQGP7F2NH" });
            await Until(() => job.WaitingForUnmetered);

            s.Vm.Settings.PauseOnMeteredConnections = false;
            await Until(() => !job.WaitingForUnmetered);
            Assert.False(JsonFile.LoadSettings(s.Services.Paths).PauseOnMeteredConnections);
            s.Services.Installs.Cancel(job);
            await Until(() => job.IsFinished);

            s.Vm.Settings.PauseOnMeteredConnections = true;
            var next = s.Services.Installs.Enqueue(new JobRequest { Title = "WhatsApp", ProductId = "9NKSQGP7F2NH" });
            await Until(() => next.WaitingForUnmetered);
            s.Desktop.IsMetered = false;
            await Until(() => !next.WaitingForUnmetered);
            s.Services.Installs.Cancel(next);
            await Until(() => next.IsFinished);
        }
        finally
        {
            await CloseAsync(s);
        }
    }

    [AvaloniaFact]
    public async Task Background_settings_persist_and_apply_straight_away()
    {
        var s = Open();
        try
        {
            var settings = s.Vm.Settings;
            Assert.True(settings.KeepRunningInTray);
            Assert.False(settings.FinishAtSignIn);
            Assert.True(settings.PauseOnMeteredConnections);

            settings.KeepRunningInTray = false;
            settings.ParallelDownloads = 5;
            Assert.Equal(5, s.Services.Installs.ParallelDownloads);
            var saved = JsonFile.LoadSettings(s.Services.Paths);
            Assert.False(saved.KeepRunningInTray);
            Assert.Equal(5, saved.ParallelDownloads);

            // Finish at sign-in: the Run entry exists only while there's unfinished work.
            settings.FinishAtSignIn = true;
            Assert.Null(s.Desktop.Entry.Command);
            s.Desktop.IsMetered = true;
            Dispatcher.UIThread.RunJobs();
            var job = s.Services.Installs.Enqueue(new JobRequest { Title = "WhatsApp", ProductId = "9NKSQGP7F2NH" });
            await Until(() => job.WaitingForUnmetered);
            s.Services.UpdateSignInStart();
            Assert.NotNull(s.Desktop.Entry.Command);
            Assert.EndsWith("\" --background", s.Desktop.Entry.Command);

            // Turning the setting off removes it straight away.
            settings.FinishAtSignIn = false;
            Assert.Null(s.Desktop.Entry.Command);

            settings.FinishAtSignIn = true;
            s.Services.UpdateSignInStart();
            Assert.NotNull(s.Desktop.Entry.Command);
            s.Services.Installs.Cancel(job);
            await Until(() => job.IsFinished);
            s.Services.UpdateSignInStart();
            Assert.Null(s.Desktop.Entry.Command);
            await Settle(100);
        }
        finally
        {
            await CloseAsync(s);
        }
    }

    [AvaloniaFact]
    public async Task Apps_installed_or_removed_elsewhere_refresh_the_library_once_per_burst()
    {
        BackgroundMode.PackagesSettleDelay = TimeSpan.FromMilliseconds(250);
        var s = Open();
        try
        {
            var refreshes = 0;
            s.Services.State.Changed += () => refreshes++;
            s.Desktop.RaisePackagesChanged();
            s.Desktop.RaisePackagesChanged();
            s.Desktop.RaisePackagesChanged();
            await Until(() => refreshes > 0, 10);
            await Settle(600);
            Assert.Equal(1, refreshes);
        }
        finally
        {
            await CloseAsync(s);
        }
    }

    [AvaloniaFact]
    public async Task The_same_note_again_takes_the_first_ones_place()
    {
        var s = Open();
        try
        {
            s.Vm.Toast(ToastKind.Success, "Fixed", "All done.");
            s.Vm.Toast(ToastKind.Info, "Another");
            s.Vm.Toast(ToastKind.Success, "Fixed", "All done.");
            Assert.Equal(["Another", "Fixed"], s.Vm.Toasts.Select(t => t.Title));
            Assert.True(s.Vm.Toasts.Last().IsCountingDown);

            // Not the same: other words, or another kind.
            s.Vm.Toast(ToastKind.Error, "Fixed", "All done.");
            Assert.Equal(3, s.Vm.Toasts.Count);
        }
        finally
        {
            await CloseAsync(s);
        }
    }

    [AvaloniaFact]
    public async Task In_app_notes_wait_while_held_or_while_nobody_is_looking()
    {
        var s = Open();
        try
        {
            s.Vm.Toast(ToastKind.Error, "Couldn't install App", "Something went wrong.");
            var toast = s.Vm.Toasts.Last();
            Assert.True(toast.IsCountingDown);

            toast.SetHeld(true);
            Assert.False(toast.IsCountingDown);
            toast.SetHeld(false);
            Assert.True(toast.IsCountingDown);

            s.Vm.SetWindowAway(true);
            Assert.False(toast.IsCountingDown);
            s.Vm.Toast(ToastKind.Info, "Another");
            Assert.False(s.Vm.Toasts.Last().IsCountingDown);
            s.Vm.SetWindowAway(false);
            Assert.True(toast.IsCountingDown);
            Assert.True(s.Vm.Toasts.Last().IsCountingDown);

            toast.Dismiss();
            Assert.DoesNotContain(toast, s.Vm.Toasts);
        }
        finally
        {
            await CloseAsync(s);
        }
    }

    [AvaloniaFact]
    public async Task The_sign_in_start_is_quiet_and_downloads_links_open_the_downloads_page()
    {
        var s = Open();
        try
        {
            var activations = 0;
            s.Vm.ActivateRequested += () => activations++;
            s.Vm.HandleActivation([SignInStart.BackgroundArgument]);
            Assert.Equal(0, activations);

            s.Vm.HandleActivation(["danstore://downloads"]);
            Assert.Equal(1, activations);
            Assert.True(s.Vm.IsDownloads);
        }
        finally
        {
            await CloseAsync(s);
        }
    }

    [Fact]
    public void Background_start_opens_the_window_engine_not_the_command_line()
    {
        Assert.False(Cli.Handles([SignInStart.BackgroundArgument]));
        Assert.Equal(CloseKind.WindowsShutdown, MainWindow.KindOf(WindowCloseReason.OSShutdown));
        Assert.Equal(CloseKind.AppShutdown, MainWindow.KindOf(WindowCloseReason.ApplicationShutdown));
        Assert.Equal(CloseKind.User, MainWindow.KindOf(WindowCloseReason.WindowClosing));
    }

    // ---- Updating while DanStore is closed ----

    [AvaloniaFact]
    public async Task A_copy_with_its_own_data_folder_leaves_the_everyday_copys_task_and_sign_in_start_alone()
    {
        var s = Open(sideBySide: true);
        try
        {
            // What the everyday copy set up.
            const string everyday = @"C:\Users\Pat\AppData\Local\Programs\DanStore\DanStore.exe";
            s.Desktop.UpdateTask.Add(everyday, UpdateSchedule.Arguments);
            s.Desktop.Entry.Add($"\"{everyday}\" {SignInStart.BackgroundArgument}");
            var task = s.Desktop.UpdateTask.Command;
            var entry = s.Desktop.Entry.Command;

            // Updates on: not pointed at this copy.
            s.Services.SyncUpdateSchedule();
            Assert.Equal(task, s.Desktop.UpdateTask.Command);

            // Updates off: not removed either.
            s.Vm.Settings.InstallUpdatesAutomatically = false;
            await Settle(300);
            s.Services.SyncUpdateSchedule();
            Assert.Equal(task, s.Desktop.UpdateTask.Command);

            // Same for the sign-in start.
            s.Vm.Settings.FinishAtSignIn = false;
            s.Services.UpdateSignInStart();
            Assert.Equal(entry, s.Desktop.Entry.Command);
        }
        finally
        {
            await CloseAsync(s);
        }
    }

    [AvaloniaFact]
    public async Task The_keep_apps_up_to_date_setting_adds_and_removes_the_schedule()
    {
        var s = Open();
        try
        {
            var settings = s.Vm.Settings;
            // On by default; the schedule follows the setting straight away.
            Assert.True(settings.InstallUpdatesAutomatically);
            s.Services.SyncUpdateSchedule();
            Assert.EndsWith("\" --background --update-apps", s.Desktop.UpdateTask.Command);

            settings.InstallUpdatesAutomatically = false;
            await Until(() => s.Desktop.UpdateTask.Command is null, 10);
            Assert.False(JsonFile.LoadSettings(s.Services.Paths).InstallUpdatesAutomatically);

            settings.InstallUpdatesAutomatically = true;
            await Until(() => s.Desktop.UpdateTask.Command is not null, 10);

            // No checking for updates means no installing them either.
            settings.CheckUpdatesAutomatically = false;
            await Until(() => s.Desktop.UpdateTask.Command is null, 10);
            Assert.False(s.Services.UpdatesWhileClosed);
        }
        finally
        {
            await CloseAsync(s);
        }
    }

    /// <summary>What DanStore 1.0.0 always saved, unless turned on: updates installed by hand.</summary>
    private const string SavedBy100 = """{ "checkUpdatesAutomatically": true, "installUpdatesAutomatically": false }""";

    [AvaloniaFact]
    public async Task After_an_update_from_1_0_danstore_asks_once_and_turn_on_adds_the_update_task()
    {
        var s = Open(settings: SavedBy100);
        try
        {
            s.Services.SyncUpdateSchedule();
            Assert.Null(s.Desktop.UpdateTask.Command);

            Assert.True(s.Vm.AskToKeepAppsUpToDate());
            var question = s.Vm.Toasts.Last();
            Assert.Equal("Keep your apps up to date by themselves?", question.Title);
            Assert.Equal("DanStore can install updates even while it's closed.", question.Message);
            Assert.Equal("Turn on", question.ActionText);
            // Asked only once, so it waits for an answer instead of going away by itself.
            await Settle(200);
            Assert.False(question.IsCountingDown);
            Assert.True(JsonFile.LoadSettings(s.Services.Paths).AskedToKeepAppsUpToDate);
            Assert.False(s.Vm.AskToKeepAppsUpToDate());
            Assert.Single(s.Vm.Toasts, t => t.UntilAnswered);

            var changed = new List<string?>();
            s.Vm.Settings.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
            question.ActCommand.Execute(null);

            // What the switch in Settings does: on, saved, shown there, and the task added.
            await Until(() => s.Desktop.UpdateTask.Command is not null, 10);
            Assert.EndsWith("\" --background --update-apps", s.Desktop.UpdateTask.Command);
            Assert.True(s.Vm.Settings.InstallUpdatesAutomatically);
            Assert.Contains(nameof(SettingsViewModel.InstallUpdatesAutomatically), changed);
            Assert.True(JsonFile.LoadSettings(s.Services.Paths).InstallUpdatesAutomatically);
            Assert.DoesNotContain(question, s.Vm.Toasts);
            Assert.Equal("Your apps will stay up to date", s.Vm.Toasts.Last().Title);
        }
        finally
        {
            await CloseAsync(s);
        }
    }

    [AvaloniaFact]
    public async Task Closing_the_question_keeps_updates_by_hand_and_it_is_never_asked_again()
    {
        var s = Open(settings: SavedBy100);
        try
        {
            Assert.True(s.Vm.AskToKeepAppsUpToDate());
            s.Vm.Toasts.Last().Dismiss();
            await Settle(300);

            Assert.Null(s.Desktop.UpdateTask.Command);
            Assert.False(s.Vm.Settings.InstallUpdatesAutomatically);
            // What the next start reads.
            var saved = JsonFile.LoadSettings(s.Services.Paths);
            Assert.False(saved.InstallUpdatesAutomatically);
            Assert.False(saved.ShouldAskToKeepAppsUpToDate(s.Services.Paths.SideBySide));
        }
        finally
        {
            await CloseAsync(s);
        }
    }

    [AvaloniaFact]
    public async Task The_question_stays_while_other_notes_come_and_go()
    {
        var s = Open(settings: SavedBy100);
        try
        {
            Assert.True(s.Vm.AskToKeepAppsUpToDate());
            var question = s.Vm.Toasts.Last();
            for (var i = 1; i <= 4; i++) s.Vm.Toast(ToastKind.Info, $"Note {i}");

            Assert.Equal(3, s.Vm.Toasts.Count);
            Assert.Contains(question, s.Vm.Toasts);
            Assert.Equal("Note 4", s.Vm.Toasts.Last().Title);
        }
        finally
        {
            await CloseAsync(s);
        }
    }

    [AvaloniaFact]
    public async Task New_installs_test_copies_and_no_update_checks_are_not_asked()
    {
        // A new install has it on already.
        var s = Open();
        try
        {
            Assert.False(s.Vm.AskToKeepAppsUpToDate());
            // Turned off in Settings later: that's the answer, so it isn't asked at the next start.
            s.Vm.Settings.InstallUpdatesAutomatically = false;
            await Settle(300);
            Assert.False(s.Vm.AskToKeepAppsUpToDate());
            Assert.True(JsonFile.LoadSettings(s.Services.Paths).AskedToKeepAppsUpToDate);
            Assert.DoesNotContain(s.Vm.Toasts, t => t.UntilAnswered);
        }
        finally
        {
            await CloseAsync(s);
        }

        // A copy with its own data folder leaves the update task to the everyday copy.
        s = Open(sideBySide: true, settings: SavedBy100);
        try
        {
            Assert.False(s.Vm.AskToKeepAppsUpToDate());
            Assert.Empty(s.Vm.Toasts);
        }
        finally
        {
            await CloseAsync(s);
        }

        // Not looking for updates at all.
        s = Open(settings: """{ "checkUpdatesAutomatically": false, "installUpdatesAutomatically": false }""");
        try
        {
            Assert.False(s.Vm.AskToKeepAppsUpToDate());
            Assert.Empty(s.Vm.Toasts);
        }
        finally
        {
            await CloseAsync(s);
        }
    }

    [AvaloniaFact]
    public async Task A_hidden_update_run_keeps_danstore_open_until_it_is_done_then_closes()
    {
        BackgroundMode.QuitDelay = TimeSpan.FromMilliseconds(200);
        var s = Open();
        try
        {
            var check = new TaskCompletionSource();
            _ = s.Background.HoldOpenWhile(check.Task);
            s.Background.StartHidden("to keep apps up to date");
            // Nothing in the queue yet, but the check is still going.
            await Settle(600);
            Assert.Equal(0, s.Quits);

            check.SetResult();
            await Until(() => s.Quits > 0, 10);
        }
        finally
        {
            await CloseAsync(s);
        }
    }

    [AvaloniaFact]
    public async Task Updates_of_a_hidden_run_give_way_to_its_summary_but_failures_of_others_still_show()
    {
        var s = Open();
        try
        {
            s.Window.Hide();
            var quiet = s.Services.Installs.Enqueue(LocalPackage(s, "Quiet app"));
            s.Background.Summarized = j => j == quiet;
            await Until(() => quiet.IsFinished);
            await Settle(100);
            Assert.Empty(s.Desktop.Notifications);

            var other = s.Services.Installs.Enqueue(new JobRequest { Title = "Gone", Kind = JobKind.LocalPackage, LocalPath = Path.Combine(s.Root, "missing.msix") });
            await Until(() => other.IsFinished);
            Assert.Equal("Couldn't install Gone", Assert.Single(s.Desktop.Notifications).Title);
        }
        finally
        {
            await CloseAsync(s);
        }
    }

    [AvaloniaFact]
    public async Task A_hidden_update_run_does_nothing_on_battery_saver_or_with_the_setting_off()
    {
        var s = Open();
        try
        {
            var quits = 0;
            s.Desktop.BatterySaverOn = true;
            await new QuietUpdateRun(s.Services, () => quits++).RunAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Null(s.Services.State.LastChecked);

            s.Desktop.BatterySaverOn = false;
            s.Services.Settings.InstallUpdatesAutomatically = false;
            await new QuietUpdateRun(s.Services, () => quits++).RunAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Null(s.Services.State.LastChecked);
            Assert.Empty(s.Services.Installs.Jobs);
            Assert.Empty(s.Desktop.Notifications);
            Assert.Equal(0, quits);
        }
        finally
        {
            await CloseAsync(s);
        }
    }

    [AvaloniaFact]
    public async Task A_hidden_update_run_that_cant_reach_the_store_ends_quietly()
    {
        var store = new BrowsingUiTests.FakeStore { Online = false };
        var root = BrowsingUiTests.TempRoot();
        var desktop = new SimulatedDesktop();
        using var services = new AppServices(new AppPaths(root), new SimulatedPlatform(), desktop, new StoreHttp(store));
        QuietUpdateRun.InternetWait = TimeSpan.FromMilliseconds(200);
        desktop.IsOnline = false;
        services.Internet.IsOnline = false;

        var run = new QuietUpdateRun(services, () => { }).RunAsync();
        while (!run.IsCompleted)
        {
            await Task.Delay(50);
            Dispatcher.UIThread.RunJobs();
        }
        await run;
        // It waited for the internet a moment, then looked anyway (and found nothing it could install).
        Assert.NotEmpty(store.Requests);
        Assert.Empty(services.Installs.Jobs);
        // Nothing went wrong with an app, so there's nothing to say.
        Assert.Empty(desktop.Notifications);
    }

    [AvaloniaFact]
    public async Task The_internet_coming_and_going_reaches_the_queue()
    {
        var s = Open();
        try
        {
            Assert.True(s.Services.Internet.IsOnline);
            s.Desktop.IsOnline = false;
            Dispatcher.UIThread.RunJobs();
            Assert.False(s.Services.Internet.IsOnline);
            s.Desktop.IsOnline = true;
            Dispatcher.UIThread.RunJobs();
            Assert.True(s.Services.Internet.IsOnline);
        }
        finally
        {
            await CloseAsync(s);
        }
    }

    [Fact]
    public void The_update_schedule_start_is_quiet_and_opens_the_window_engine()
    {
        Assert.False(Cli.Handles([SignInStart.BackgroundArgument, UpdateSchedule.Argument]));
    }

    [AvaloniaFact]
    public async Task The_update_schedule_start_brings_nothing_to_the_front()
    {
        var s = Open();
        try
        {
            var activations = 0;
            s.Vm.ActivateRequested += () => activations++;
            s.Vm.HandleActivation([SignInStart.BackgroundArgument, UpdateSchedule.Argument]);
            Assert.Equal(0, activations);
        }
        finally
        {
            await CloseAsync(s);
        }
    }

    [AvaloniaFact]
    public async Task A_failure_nobody_saw_is_a_windows_notification_and_marks_the_taskbar_until_downloads_opens()
    {
        var s = Open();
        try
        {
            // Errors always show, even with notifications turned off.
            s.Services.Settings.ShowNotifications = false;
            s.Window.Hide();
            var job = s.Services.Installs.Enqueue(new JobRequest { Title = "Gone", Kind = JobKind.LocalPackage, LocalPath = Path.Combine(s.Root, "missing.msix") });
            await Until(() => job.IsFinished);
            Assert.True(job.IsFailed);
            var note = Assert.Single(s.Desktop.Notifications);
            Assert.Equal("Couldn't install Gone", note.Title);
            Assert.Equal(job.Error, note.Message);
            Assert.Equal("danstore://downloads", note.Link);
            Assert.True(s.Background.HasUnseenError);

            // Opening Downloads is seeing it.
            s.Background.ShowWindow();
            s.Vm.Navigate(NavItem.Downloads);
            Dispatcher.UIThread.RunJobs();
            Assert.False(s.Background.HasUnseenError);
        }
        finally
        {
            await CloseAsync(s);
        }
    }
}
