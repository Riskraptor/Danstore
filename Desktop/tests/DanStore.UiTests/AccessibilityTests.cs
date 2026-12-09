using System.Globalization;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DanStore.App.Platform;
using DanStore.App.Services;
using DanStore.App.ViewModels;
using DanStore.App.Views;
using DanStore.Core.Jobs;
using DanStore.Core.Settings;
using DanStore.Core.Store;

namespace DanStore.UiTests;

/// <summary>
/// What a screen reader and a keyboard user get: names for everything,
/// progress in words, announcements, headings, where focus goes, and the
/// arrow keys in rows of apps. Against a pretend Store, so no network.
/// </summary>
public sealed class AccessibilityTests
{
    private static AppCard Spotify(string? price = "Free", decimal? amount = 0) =>
        new("9NCBCSZSJRSB", "Spotify", "Spotify AB", null, 4.4, "1.2M", price, amount, ProductKind.App, "Music", "Music for everyone", false);

    private sealed class UsEnglish : IDisposable
    {
        private readonly CultureInfo _previous = CultureInfo.CurrentCulture;
        public UsEnglish() => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        public void Dispose() => CultureInfo.CurrentCulture = _previous;
    }

    internal static string? NameOf(Control control) => ControlAutomationPeer.CreatePeerForElement(control).GetName();

    internal static string? HelpOf(Control control) => ControlAutomationPeer.CreatePeerForElement(control).GetHelpText();

    internal static async Task Until(Func<bool> condition, int seconds = 30,
        [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(condition))] string what = "")
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"Still waiting after {seconds} s for: {what}");
            await Task.Delay(20);
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    internal static async Task Settle(int ms = 200)
    {
        var end = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < end)
        {
            await Task.Delay(20);
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    internal sealed record Session(MainWindow Window, MainViewModel Vm, AppServices Services, string Root) : IDisposable
    {
        public void Dispose()
        {
            foreach (var job in Services.Installs.Jobs.Where(j => j.CanCancel).ToList()) Services.Installs.Cancel(job);
            Window.Close();
            Services.Dispose();
        }
    }

    internal static Session Open(ThemeChoice theme = ThemeChoice.Light, double width = 1280, double height = 820)
    {
        var root = BrowsingUiTests.TempRoot();
        var services = BrowsingUiTests.Services(root, BrowsingUiTests.ChartsStore());
        services.Settings.Theme = theme;
        DanStore.App.App.ApplyTheme(theme);
        var vm = new MainViewModel(services);
        var window = new MainWindow { DataContext = vm, Width = width, Height = height };
        window.Show();
        return new Session(window, vm, services, root);
    }

    internal static JobRequest LocalPackage(Session s, string name)
    {
        Directory.CreateDirectory(s.Root);
        var path = Path.Combine(s.Root, name + ".msix");
        File.WriteAllText(path, "package");
        return new JobRequest { Title = name, Kind = JobKind.LocalPackage, LocalPath = path };
    }

    [Fact]
    public void A_card_is_named_with_what_it_shows_and_keeps_up_with_its_state()
    {
        using var _ = new UsEnglish();
        var card = new AppCardViewModel(Spotify());
        Assert.Equal("Spotify, Spotify AB. 4.4 stars. Free", card.AccessibleName);
        Assert.Equal("Get Spotify", card.ActionName);

        var changed = new List<string?>();
        card.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        card.IsInstalled = true;
        Assert.Contains(nameof(AppCardViewModel.AccessibleName), changed);
        Assert.Contains(nameof(AppCardViewModel.ActionName), changed);
        Assert.Equal("Spotify, Spotify AB. 4.4 stars. Free. Installed", card.AccessibleName);
        Assert.Equal("Open Spotify", card.ActionName);

        changed.Clear();
        card.HasUpdate = true;
        Assert.Contains(nameof(AppCardViewModel.AccessibleName), changed);
        Assert.Equal("Spotify, Spotify AB. 4.4 stars. Free. Update available", card.AccessibleName);
        Assert.Equal("Update Spotify", card.ActionName);

        var paid = new AppCardViewModel(Spotify("$9.99", 9.99m));
        Assert.Equal("Spotify, Spotify AB. 4.4 stars. $9.99", paid.AccessibleName);
        Assert.Equal("Buy Spotify, $9.99", paid.ActionName);

        var plain = new AppCardViewModel(new AppCard("X", "Notepad", null, null, null, null, null, null, ProductKind.App, null, null, false));
        Assert.Equal("Notepad. Free", plain.AccessibleName);
    }

    [AvaloniaFact]
    public async Task A_card_says_when_it_is_installing_and_its_stop_button_says_how_far_along()
    {
        using var s = Open();
        var card = new AppCardViewModel(new AppCard("LOCAL", "Sample app", "Sample maker", null, null, null, "Free", 0, ProductKind.App, null, null, false));
        var names = new List<string>();
        card.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AppCardViewModel.AccessibleName)) names.Add(card.AccessibleName);
        };

        var job = s.Services.Installs.Enqueue(LocalPackage(s, "Sample app"));
        card.Job = job;
        await Until(() => job.State == JobState.Installing || job.IsFinished);

        Assert.Contains(names, n => n is "Sample app, Sample maker. Free. Installing" or "Sample app, Sample maker. Free. Waiting to install");
        Assert.Equal("Cancel installing Sample app", card.CancelName);
        Assert.DoesNotContain(names, n => n.Contains("percent"));
        Assert.False(string.IsNullOrWhiteSpace(job.SpokenProgress));
        Assert.DoesNotContain("0.", job.SpokenProgress);
    }

    [AvaloniaFact]
    public async Task Progress_bars_count_to_100_and_say_their_progress_in_words()
    {
        using var s = Open();
        s.Vm.Navigate(NavItem.Downloads);
        var job = s.Services.Installs.Enqueue(LocalPackage(s, "Sample app"));

        ProgressBar? bar = null;
        await Until(() => (bar = s.Window.GetVisualDescendants().OfType<ProgressBar>().FirstOrDefault(b => b.IsEffectivelyVisible && b.DataContext == job)) is not null);
        await Until(() => job.State == JobState.Installing && job.Progress is > 0.1 and < 0.9 && HelpOf(bar!) == job.SpokenProgress, 20);

        var peer = ControlAutomationPeer.CreatePeerForElement(bar!);
        var range = Assert.IsAssignableFrom<Avalonia.Automation.Provider.IRangeValueProvider>(peer);
        Assert.Equal(0, range.Minimum);
        Assert.Equal(100, range.Maximum);
        // A percent, not a fraction: "45", not "0.45" (once the bar has glided there).
        await Until(() => range.Value > 5, 10);
        Assert.InRange(range.Value, 5, 100);
        Assert.Equal("Sample app progress", NameOf(bar!));
        Assert.Matches("^Installing, [0-9]+ percent$", HelpOf(bar!));
    }

    [AvaloniaFact]
    public async Task Steps_notes_and_errors_are_announced_through_live_regions()
    {
        using var s = Open();
        var polite = s.Window.FindControl<TextBlock>("PoliteAnnouncer")!;
        var urgent = s.Window.FindControl<TextBlock>("UrgentAnnouncer")!;
        var politePeer = ControlAutomationPeer.CreatePeerForElement(polite);
        var urgentPeer = ControlAutomationPeer.CreatePeerForElement(urgent);
        Assert.Equal(AutomationLiveSetting.Polite, politePeer.GetLiveSetting());
        Assert.Equal(AutomationLiveSetting.Assertive, urgentPeer.GetLiveSetting());
        // Windows reads out a live region when its name changes: collect what would be said.
        var said = new List<string>();
        politePeer.PropertyChanged += (_, e) =>
        {
            if (e.Property == AutomationElementIdentifiers.NameProperty) said.Add(politePeer.GetName());
        };
        var interrupted = new List<string>();
        urgentPeer.PropertyChanged += (_, e) =>
        {
            if (e.Property == AutomationElementIdentifiers.NameProperty) interrupted.Add(urgentPeer.GetName());
        };

        var job = s.Services.Installs.Enqueue(LocalPackage(s, "Sample app"));
        await Until(() => job.IsFinished, 60);
        await Until(() => said.Any(t => t.StartsWith("Sample app is installed", StringComparison.Ordinal)));
        Assert.Contains("Installing Sample app", said);
        Assert.DoesNotContain(said, t => t.Contains("0.") || t.Contains('%'));

        s.Vm.Toast(ToastKind.Error, "Couldn't install Sample app", "There isn't enough space on the drive.");
        Assert.Equal("Couldn't install Sample app. There isn't enough space on the drive.", Assert.Single(interrupted));
        // The same words a second time are said again.
        s.Vm.Toast(ToastKind.Error, "Couldn't install Sample app", "There isn't enough space on the drive.");
        Assert.Equal(2, interrupted.Count);

        // Status lines on the pages are live regions too; errors there interrupt.
        s.Vm.Navigate(NavItem.Updates);
        TextBlock? status = null;
        await Until(() => (status = s.Window.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.Name == "Status")) is not null);
        Assert.Equal(AutomationLiveSetting.Polite, ControlAutomationPeer.CreatePeerForElement(status!).GetLiveSetting());
    }

    [AvaloniaFact]
    public async Task Tiles_on_Home_are_read_by_their_card_name_not_a_class_name()
    {
        using var s = Open();
        s.Vm.Home.OnActivated();
        await Until(() => s.Window.GetVisualDescendants().OfType<Button>().Any(b => b.Classes.Contains("tile") && b.IsEffectivelyVisible));

        var tiles = s.Window.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("tile")).Take(10).ToList();
        Assert.NotEmpty(tiles);
        foreach (var tile in tiles)
        {
            var card = Assert.IsType<AppCardViewModel>(tile.DataContext);
            Assert.Equal(card.AccessibleName, NameOf(tile));
            var action = tile.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("pill"));
            Assert.Equal(card.ActionName, NameOf(action));
        }
        // The icon is skipped: the tile's name already says which app it is.
        var icon = tiles[0].GetVisualDescendants().OfType<DanStore.App.Controls.AppIcon>().First();
        Assert.False(ControlAutomationPeer.CreatePeerForElement(icon).IsControlElement());
    }
}
