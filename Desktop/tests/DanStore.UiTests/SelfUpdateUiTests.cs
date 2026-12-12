using System.ComponentModel;
using Avalonia.Headless.XUnit;
using DanStore.App.Services;
using DanStore.App.ViewModels;
using DanStore.Core;
using DanStore.Core.Jobs;
using DanStore.Core.Settings;
using static DanStore.UiTests.AccessibilityTests;

namespace DanStore.UiTests;

/// <summary>
/// DanStore's own update never leaves it gone without a word: it waits for an
/// app being installed, says when Windows won't start its setup, and says
/// at the next start when the setup closed it and then didn't update it.
/// </summary>
public sealed class SelfUpdateUiTests
{
    private static AvailableRelease Next => new(new Version(AppInfo.Version.Major, AppInfo.Version.Minor + 1, 0), null, new ReleaseFile { Url = "https://danstore.test/setup.exe" });

    [AvaloniaFact]
    public async Task Danstores_update_waits_for_an_app_being_installed_and_says_so()
    {
        using var s = Open();
        var settings = s.Vm.Settings;
        using var hold = HoldInstalls(s);
        var job = s.Services.Installs.Enqueue(LocalPackage(s, "Sample app"));
        await Until(() => job.State == JobState.Installing);
        settings.DownloadSetup = (_, _) => Task.FromResult<string?>(Path.Combine(s.Root, "DanStore-setup.exe"));
        bool? installedFirst = null;

        var update = settings.InstallAppUpdateAsync(Next, (_, _) =>
        {
            installedFirst = job.IsCompleted;
            return Task.CompletedTask;
        });

        Assert.Equal("DanStore will update after Sample app finishes installing.", settings.AppUpdateText);
        Assert.Null(installedFirst);
        hold.Release();
        await Until(() => update.IsCompleted);
        Assert.True(installedFirst, "the setup started only once the app was installed");
        Assert.Equal(JobState.Completed, job.State);
    }

    [AvaloniaFact]
    public async Task A_setup_windows_wont_start_points_to_the_download_page_and_danstore_stays()
    {
        using var s = Open();
        var settings = s.Vm.Settings;
        settings.DownloadSetup = (_, _) => Task.FromResult<string?>(Path.Combine(s.Root, "DanStore-setup.exe"));
        // What Windows says when it won't run a program; nothing is started here.
        settings.Updater.StartProcess = _ => throw new Win32Exception(2);

        await settings.InstallAppUpdateAsync(Next, settings.StartSetupAndClose);

        var toast = s.Vm.Toasts.Last();
        Assert.Equal("Couldn't update DanStore", toast.Title);
        Assert.Equal("Windows wouldn't start DanStore's setup. You can download it from danstore.kavangi.co.ke/windows instead.", toast.Message);
        Assert.False(settings.IsInstallingApp);
        // It didn't close, so there's nothing to explain at the next start.
        Assert.False(File.Exists(s.Services.Paths.UpdateAttemptFile));
    }

    [AvaloniaFact]
    public void An_update_that_did_not_happen_is_said_once_when_danstore_opens()
    {
        using var s = Open();
        var next = Next.Version;
        UpdateAttempt.Record(s.Services.Paths.UpdateAttemptFile, AppInfo.Version, next, DateTime.UtcNow.AddMinutes(-2));

        Assert.True(s.Vm.ExplainFailedUpdate());
        var toast = s.Vm.Toasts.Last();
        Assert.Equal($"DanStore couldn't update to {next.ToString(3)}", toast.Title);
        Assert.Equal("Nothing changed. Select Update to try again.", toast.Message);
        Assert.Equal("Update", toast.ActionText);

        Assert.False(s.Vm.ExplainFailedUpdate());
        Assert.Single(s.Vm.Toasts, t => t.Title.StartsWith("DanStore couldn't update", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task While_danstores_setup_is_still_running_nothing_is_said_until_it_is_done()
    {
        using var s = Open();
        var next = Next.Version;
        UpdateAttempt.Record(s.Services.Paths.UpdateAttemptFile, AppInfo.Version, next, DateTime.UtcNow.AddMinutes(-1));
        // What DanStore's setup holds while it runs (SetupMutex in DanStore.iss).
        var setup = new Mutex(false, AppUpdater.SetupMutexName);
        try
        {
            Assert.True(AppUpdater.SetupIsRunning());
            Assert.False(s.Vm.ExplainFailedUpdate());
            Assert.True(File.Exists(s.Services.Paths.UpdateAttemptFile), "the note waits for the setup");

            var later = s.Vm.ExplainFailedUpdateOnceSetupEndsAsync(TimeSpan.FromMilliseconds(20), TimeSpan.FromMinutes(1));
            await Task.Delay(150);
            Assert.False(later.IsCompleted, "still waiting while the setup runs");
            Assert.DoesNotContain(s.Vm.Toasts, t => t.Title.StartsWith("DanStore couldn't update", StringComparison.Ordinal));

            setup.Dispose();
            Assert.True(await later);
        }
        finally
        {
            setup.Dispose();
        }
        Assert.False(AppUpdater.SetupIsRunning());
        Assert.Equal($"DanStore couldn't update to {next.ToString(3)}", s.Vm.Toasts.Last().Title);
    }
}
