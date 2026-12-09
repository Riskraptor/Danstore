using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using DanStore.App.Platform;
using DanStore.App.Services;
using DanStore.App.ViewModels;
using DanStore.App.Views;
using DanStore.Core.Settings;

namespace DanStore.UiTests;

/// <summary>
/// Drives the real window: every page opens, live Store data arrives, and the
/// main flows (search, app page, install queue) work. Set DANSTORE_SHOTS to a
/// folder to also save a screenshot of each page.
/// </summary>
public sealed class WindowTests
{
    private static readonly string? ShotsFolder = Environment.GetEnvironmentVariable("DANSTORE_SHOTS");

    private static (MainWindow Window, MainViewModel Vm, AppServices Services) Open(string theme = "Light")
    {
        var root = Path.Combine(Path.GetTempPath(), "danstore-ui-" + Guid.NewGuid().ToString("N")[..8]);
        var services = new AppServices(new AppPaths(root), new SimulatedPlatform());
        services.Settings.Theme = theme == "Dark" ? ThemeChoice.Dark : ThemeChoice.Light;
        // These pages are about what's shown: updates found for the simulated apps are listed, not downloaded.
        services.Settings.InstallUpdatesAutomatically = false;
        DanStore.App.App.ApplyTheme(services.Settings.Theme);
        var vm = new MainViewModel(services);
        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 820 };
        window.Show();
        return (window, vm, services);
    }

    private static async Task Until(Func<bool> condition, int seconds = 45,
        [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(condition))] string what = "")
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"Still waiting after {seconds} s for: {what}");
            await Task.Delay(100);
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public async Task Check_this_pc_finds_and_fixes_a_turned_off_firewall()
    {
        var root = Path.Combine(Path.GetTempPath(), "danstore-ui-" + Guid.NewGuid().ToString("N")[..8]);
        var platform = new SimulatedPlatform();
        platform.TurnedOff.Add(DanStore.Core.Platform.WindowsFix.Firewall);
        var services = new AppServices(new AppPaths(root), platform);
        var vm = new MainViewModel(services);
        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 820 };
        window.Show();
        vm.Navigate(NavItem.Settings);
        var settings = vm.Settings;

        await settings.RunCheckCommand.ExecuteAsync(null);
        await Until(() => !settings.IsChecking);
        Assert.Contains(settings.CheckItems, r => r.IsProblem && r.Title == "Windows Firewall service");
        Assert.True(settings.CanRepair);
        await Shot(window, "settings-check", 800);

        await settings.RepairCommand.ExecuteAsync(null);
        await Until(() => !settings.IsRepairing && !settings.IsChecking);
        Assert.DoesNotContain(settings.CheckItems, r => r.Title == "Windows Firewall service" && !r.IsOk);
        Assert.Empty(platform.TurnedOff);
        window.Close();
    }

    /// <summary>Lets images arrive and animations settle, then saves a frame.</summary>
    private static async Task Shot(Window window, string name, int settleMs = 2500)
    {
        var end = DateTime.UtcNow.AddMilliseconds(settleMs);
        while (DateTime.UtcNow < end)
        {
            await Task.Delay(100);
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
        if (ShotsFolder is null) return;
        Directory.CreateDirectory(ShotsFolder);
        window.CaptureRenderedFrame()?.Save(Path.Combine(ShotsFolder, name + ".png"));
    }

    [AvaloniaFact]
    public async Task Every_page_opens_with_live_data()
    {
        var (window, vm, services) = Open();
        await vm.StartAsync([]);

        await Until(() => vm.Home.Rows.Count >= 3 && vm.Home.HasHero);
        await Shot(window, "01-home");

        vm.Navigate(NavItem.Apps);
        await Until(() => vm.Apps.Items.Count > 10);
        await Shot(window, "02-apps");

        vm.Navigate(NavItem.Games);
        await Until(() => vm.Games.Items.Count > 10);
        await Shot(window, "03-games");

        vm.SearchText = "whatsapp";
        vm.SearchCommand.Execute(null);
        var search = Assert.IsType<SearchViewModel>(vm.CurrentPage);
        await Until(() => search.Results.Count > 0);
        Assert.Contains(search.Results, r => r.ProductId == "9NKSQGP7F2NH");
        await Shot(window, "04-search");

        vm.OpenApp("9NCBCSZSJRSB");
        var details = Assert.IsType<AppDetailsViewModel>(vm.CurrentPage);
        await Until(() => details.HasDetails);
        Assert.True(details.IsInstalled, "Spotify is on the simulated PC, so the page should say so.");
        await Shot(window, "05-app-installed", 4000);

        vm.OpenApp("9N0DX20HK701");
        var terminal = Assert.IsType<AppDetailsViewModel>(vm.CurrentPage);
        await Until(() => terminal.HasDetails);
        await Shot(window, "06-app-terminal", 4000);

        vm.Navigate(NavItem.Library);
        await Until(() => vm.Library.Items.Count > 5);
        await Shot(window, "07-library");

        vm.Navigate(NavItem.Updates);
        await Until(() => !services.State.IsCheckingUpdates && services.State.LastChecked is not null, 90);
        await Shot(window, "08-updates");

        vm.Navigate(NavItem.Settings);
        await Shot(window, "09-settings", 800);

        vm.NavigateTo(new PackViewModel(vm, HomeViewModel.Packs[0]));
        var pack = Assert.IsType<PackViewModel>(vm.CurrentPage);
        await Until(() => pack.Apps.Count >= 4);
        await Shot(window, "10-pack");

        // Back walks the trail of pages.
        vm.GoBack();
        Assert.Same(vm.Settings, vm.CurrentPage);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Installing_an_app_downloads_verifies_and_records_it()
    {
        var (window, vm, services) = Open("Dark");
        await vm.StartAsync([]);

        // A small, real Store package: VP9 Video Extensions is a couple of MB.
        vm.OpenApp("9N4D0MSMP0PT");
        var details = Assert.IsType<AppDetailsViewModel>(vm.CurrentPage);
        await Until(() => details.HasDetails);
        Assert.False(details.IsInstalled);

        details.PrimaryCommand.Execute(null);
        // Held here: the page lets go of the job once it finishes, which on a
        // fast connection can be before the screenshots below are taken.
        var job = details.Job;
        Assert.NotNull(job);
        await Shot(window, "11-installing-dark", 2500);

        vm.Navigate(NavItem.Downloads);
        await Shot(window, "12-downloads-dark", 1500);

        await Until(() => job.IsFinished, 240);
        Assert.True(job.IsCompleted, job.Error);
        Assert.NotNull(services.Library.Find("9N4D0MSMP0PT"));
        await Until(() => services.State.FindProduct("9N4D0MSMP0PT") is not null);
        await Shot(window, "13-downloads-done-dark", 1200);

        vm.Navigate(NavItem.Home);
        await Until(() => vm.Home.Rows.Count >= 3);
        await Shot(window, "14-home-dark");
        window.Close();
    }
}
