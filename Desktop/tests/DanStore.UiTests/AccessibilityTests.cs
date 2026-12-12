using System.Globalization;
using Avalonia.Automation;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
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

    /// <summary>
    /// Holds app installs halfway until released (or disposed). A pretend
    /// install takes under two seconds, so one slow frame on a busy test
    /// machine can hide "Installing" from a test that waits to see it.
    /// </summary>
    internal static InstallHold HoldInstalls(AppServices services)
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ((SimulatedPlatform)services.Platform).PackageGate = gate;
        return new InstallHold(gate);
    }

    internal static InstallHold HoldInstalls(Session s) => HoldInstalls(s.Services);

    internal sealed class InstallHold(TaskCompletionSource gate) : IDisposable
    {
        public void Release() => gate.TrySetResult();
        public void Dispose() => Release();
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
        using var hold = HoldInstalls(s);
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

    /// <summary>
    /// Every control a keyboard or screen reader user can reach on screen,
    /// with what Narrator would call it when that is missing or a class name.
    /// </summary>
    internal static List<string> Unnamed(Visual root)
    {
        var problems = new List<string>();
        foreach (var control in root.GetVisualDescendants().OfType<Control>())
        {
            if (!control.IsEffectivelyVisible || control.Bounds.Width <= 0) continue;
            if (control is not (Button or ToggleButton or Slider or ComboBox or TextBox or ListBoxItem or ToggleSwitch)) continue;
            // Parts inside another control's template (a combo box's button, a text box's clear button) belong to it.
            if (control.TemplatedParent is not null) continue;
            var name = NameOf(control);
            if (string.IsNullOrWhiteSpace(name) || name.Contains("Avalonia.") || name.Contains("DanStore.") || name.Contains("ViewModel"))
            {
                var near = control.GetVisualAncestors().OfType<Control>().FirstOrDefault(a => !string.IsNullOrEmpty(a.Name))?.Name;
                problems.Add($"{control.GetType().Name} [{string.Join(' ', control.Classes)}] tip='{ToolTip.GetTip(control)}' near '{near}' is read as '{name}'");
            }
        }
        return problems;
    }

    [AvaloniaFact]
    public async Task Every_button_switch_slider_list_and_box_has_a_plain_name()
    {
        using var s = Open();
        var problems = new List<string>();
        async Task Check(string page, Func<bool> ready)
        {
            await Until(ready);
            await Settle(300);
            problems.AddRange(Unnamed(s.Window).Select(p => $"{page}: {p}"));
        }

        s.Vm.Home.OnActivated();
        await Check("Home", () => s.Window.GetVisualDescendants().OfType<Button>().Any(b => b.Classes.Contains("tile") && b.IsEffectivelyVisible));
        s.Vm.Navigate(NavItem.Apps);
        await Check("Apps", () => s.Vm.Apps.Items.Count > 0);
        s.Vm.Navigate(NavItem.Library);
        await Check("Library", () => !s.Vm.Library.IsLoading);
        s.Vm.Navigate(NavItem.Updates);
        await Check("Updates", () => !s.Vm.Updates.IsChecking);
        s.Vm.Navigate(NavItem.Downloads);
        var job = s.Services.Installs.Enqueue(LocalPackage(s, "Sample app"));
        await Check("Downloads", () => job.State == JobState.Installing);
        s.Vm.Navigate(NavItem.Settings);
        await Check("Settings", () => s.Window.GetVisualDescendants().OfType<Button>().Count(b => b.Classes.Contains("category") && b.IsEffectivelyVisible) == 6);
        // Each of Settings' pages, with its switches, sliders, lists and buttons.
        foreach (var section in Enum.GetValues<SettingsSection>())
        {
            s.Vm.OpenSettings(section);
            await Check($"Settings › {SettingsIndex.NameOf(section)}", () => s.Window.GetVisualDescendants().OfType<SettingsSectionView>()
                .Any(v => ReferenceEquals(v.DataContext, s.Vm.CurrentPage) && v.SettingRows.Any(r => r.IsEffectivelyVisible)));
        }
        s.Vm.ShowScreenshots(["https://example.invalid/1.png", "https://example.invalid/2.png", "https://example.invalid/3.png"], 1);
        await Check("Picture viewer", () => s.Vm.Lightbox is not null);
        s.Vm.Lightbox = null;
        var asked = s.Vm.ConfirmAsync("Uninstall Sample app?", "It will be removed from this PC.", "Uninstall", danger: true);
        await Check("Question", () => s.Vm.Dialog is not null);
        s.Vm.Dialog!.SecondaryCommand.Execute(null);
        await asked;

        Assert.True(problems.Count == 0, "Read without a proper name:\n" + string.Join("\n", problems.Distinct()));
    }

    [AvaloniaFact]
    public async Task Buttons_that_count_things_and_lines_in_lists_say_what_they_show()
    {
        using var _ = new UsEnglish();
        using var s = Open();
        var downloads = s.Window.GetVisualDescendants().OfType<Button>().First(b => b.CommandParameter is NavItem.Downloads);
        Assert.Equal("Downloads", NameOf(downloads));
        s.Vm.ActiveDownloads = 2;
        Assert.Equal("Downloads, 2 in progress", NameOf(downloads));
        Assert.Equal("Updates", s.Vm.UpdatesNavName);

        var suggestions = s.Vm.Suggestions;
        Assert.Equal("Spotify, Spotify AB, Music", new SuggestionItem(suggestions, new SuggestedApp("9NCBCSZSJRSB", "Spotify", null, "Spotify AB · Music", ProductKind.App), null).AccessibleName);
        Assert.Equal("Search for spotify premium", new SuggestionItem(suggestions, null, "spotify premium").AccessibleName);

        var row = new InstalledItemViewModel(new InstalledApp
        {
            Id = "SpotifyAB.SpotifyMusic_zpdnekdrzrea0", Name = "Spotify", Publisher = "Spotify AB", Version = "1.2.3",
            Kind = DanStore.Core.Platform.InstalledKind.Package, FromStore = true,
        }, "9NCBCSZSJRSB", null);
        Assert.Equal("Spotify, Spotify AB. Store app. Version 1.2.3", row.AccessibleName);
        row.HasUpdate = true;
        Assert.Equal("Spotify, Spotify AB. Store app. Update available. Version 1.2.3", row.AccessibleName);

        Assert.Equal("Screenshot 2 of 5, show it bigger", new ScreenshotItem("https://example.invalid/2.png", 300, 2, 5).AccessibleName);
        var viewer = new LightboxViewModel(s.Vm, ["a", "b", "c"], 0);
        Assert.Equal("Screenshot 1 of 3", viewer.SpokenPosition);
        viewer.Next();
        Assert.Equal("Screenshot 2 of 3", viewer.SpokenPosition);
        Assert.Equal("Screenshot 2 of 3", s.Vm.PoliteAnnouncement.TrimEnd('​'));
    }

    // ── Headings and the keyboard ──────────────────────────────────────

    /// <summary>The view of the page being shown (the old one can still be fading out).</summary>
    internal static UserControl ViewOf(Session s) =>
        s.Window.GetVisualDescendants().OfType<UserControl>().First(v => ReferenceEquals(v.DataContext, s.Vm.CurrentPage));

    private static List<(int Level, string Text)> Headings(Control view) =>
        view.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.IsEffectivelyVisible)
            .Select(t => (ControlAutomationPeer.CreatePeerForElement(t).GetHeadingLevel(), t.Text ?? ""))
            .Where(h => h.Item1 > 0)
            .ToList();

    internal static Avalonia.Input.IInputElement? Focused(Session s) => s.Window.FocusManager?.GetFocusedElement();

    [AvaloniaFact]
    public async Task In_a_narrow_window_the_Library_filters_wrap_and_Tab_still_reaches_them()
    {
        using var s = Open(width: 780);
        s.Vm.Navigate(NavItem.Library);
        await Until(() => Focused(s) is TextBlock { Text: "Library" } && !s.Vm.Library.IsLoading);
        await Settle(300);
        var view = ViewOf(s);
        var row = view.GetVisualDescendants().OfType<WrapPanel>().First(p => p.Name == "FilterRow");
        var parts = row.Children.ToList();
        Assert.Equal(4, parts.Count);

        // Nothing is cut off at the right edge: what doesn't fit goes on a second line.
        foreach (var part in parts)
        {
            var left = part.TranslatePoint(default, view)!.Value.X;
            Assert.True(left >= 0 && left + part.Bounds.Width <= view.Bounds.Width + 0.5,
                $"{part.GetType().Name} runs from {left:0} to {left + part.Bounds.Width:0} in a view {view.Bounds.Width:0} wide");
        }
        Assert.True(parts[^1].Bounds.Top >= parts[0].Bounds.Bottom, "the filters should take a second line in a narrow window");

        // Every filter is still a Tab stop, in reading order.
        var all = view.GetVisualDescendants().OfType<RadioButton>().First(r => r.IsChecked == true);
        var name = view.GetVisualDescendants().OfType<TextBox>().First(t => NameOf(t) == "Filter by name or publisher");
        var sort = view.GetVisualDescendants().OfType<ComboBox>().First(c => NameOf(c) == "Sort by");
        var frameworks = view.GetVisualDescendants().OfType<ToggleSwitch>().First(t => NameOf(t) == "Show shared components");
        var reached = new List<object>();
        for (var i = 0; i < 12 && !reached.Contains(frameworks); i++)
        {
            await Press(s, Avalonia.Input.Key.Tab);
            if (Focused(s) is { } focused) reached.Add(focused);
        }
        var order = new object[] { all, name, sort, frameworks }.Select(c => reached.IndexOf(c)).ToList();
        Assert.DoesNotContain(-1, order);
        Assert.Equal(order.Order(), order);

        // In a wide window they share one line again.
        s.Window.Width = 1280;
        await Settle(300);
        Assert.True(parts[^1].Bounds.Top < parts[0].Bounds.Bottom, "the filters should fit on one line in a wide window");
    }

    internal static async Task Press(Session s, Avalonia.Input.Key key)
    {
        var physical = key switch
        {
            Avalonia.Input.Key.Tab => Avalonia.Input.PhysicalKey.Tab,
            Avalonia.Input.Key.Left => Avalonia.Input.PhysicalKey.ArrowLeft,
            Avalonia.Input.Key.Right => Avalonia.Input.PhysicalKey.ArrowRight,
            Avalonia.Input.Key.Up => Avalonia.Input.PhysicalKey.ArrowUp,
            Avalonia.Input.Key.Down => Avalonia.Input.PhysicalKey.ArrowDown,
            Avalonia.Input.Key.Home => Avalonia.Input.PhysicalKey.Home,
            Avalonia.Input.Key.End => Avalonia.Input.PhysicalKey.End,
            Avalonia.Input.Key.Escape => Avalonia.Input.PhysicalKey.Escape,
            Avalonia.Input.Key.Enter => Avalonia.Input.PhysicalKey.Enter,
            _ => Avalonia.Input.PhysicalKey.None,
        };
        s.Window.KeyPress(key, Avalonia.Input.RawInputModifiers.None, physical, null);
        s.Window.KeyRelease(key, Avalonia.Input.RawInputModifiers.None, physical, null);
        await Settle(80);
    }

    [AvaloniaFact]
    public async Task Page_titles_are_headings_and_their_sections_one_level_down()
    {
        using var s = Open();
        s.Vm.Home.OnActivated();
        await Until(() => s.Vm.Home.Rows.Count > 0 && Headings(ViewOf(s)).Any(h => h.Text == s.Vm.Home.Rows[0].Title));
        var home = Headings(ViewOf(s));
        Assert.Equal([(1, "Home")], home.Where(h => h.Level == 1));
        Assert.Contains((2, "Set up a PC in one click"), home);
        Assert.Contains((2, s.Vm.Home.Rows[0].Title), home);

        foreach (var (nav, title) in new[] { (NavItem.Apps, "Apps"), (NavItem.Library, "Library"), (NavItem.Updates, "Updates"), (NavItem.Downloads, "Downloads"), (NavItem.Settings, "Settings") })
        {
            s.Vm.Navigate(nav);
            await Until(() => Headings(ViewOf(s)).Any(h => h.Level == 1));
            Assert.Equal([(1, title)], Headings(ViewOf(s)).Where(h => h.Level == 1));
        }
        // Settings' home: a card for each of its pages, one level down.
        var settings = Headings(ViewOf(s));
        Assert.Contains((2, "Appearance and region"), settings);
        Assert.Contains((2, "Updates and notifications"), settings);
        Assert.Contains((2, "About"), settings);
        // One of those pages: its name is its heading, and its groups one level down.
        s.Vm.OpenSettings(SettingsSection.Downloads);
        await Until(() => ViewOf(s) is SettingsSectionView && Headings(ViewOf(s)).Any(h => h.Level == 1));
        var downloads = Headings(ViewOf(s));
        Assert.Equal([(1, "Downloads")], downloads.Where(h => h.Level == 1));
        Assert.Contains((2, "Running in the background"), downloads);
    }

    [AvaloniaFact]
    public async Task After_going_to_a_page_the_focus_is_on_its_heading_and_Tab_carries_on_in_the_page()
    {
        using var s = Open();
        // Opening the window: Tab starts in the page, not in the title bar.
        await Until(() => Focused(s) is TextBlock { Text: "Home" });

        s.Vm.Navigate(NavItem.Library);
        await Until(() => Focused(s) is TextBlock { Text: "Library" });
        await Press(s, Avalonia.Input.Key.Tab);
        var next = Assert.IsAssignableFrom<Control>(Focused(s));
        Assert.True(ViewOf(s).IsVisualAncestorOf(next), $"Tab went to {next.GetType().Name} '{NameOf(next)}', outside the page");

        // With the keyboard on the rail too.
        var settings = s.Window.GetVisualDescendants().OfType<Button>().First(b => b.CommandParameter is NavItem.Settings);
        settings.Focus(Avalonia.Input.NavigationMethod.Tab);
        await Press(s, Avalonia.Input.Key.Enter);
        await Until(() => Focused(s) is TextBlock { Text: "Settings" });

        // A search keeps the focus in the box, to change the words.
        var box = s.Window.FindControl<TextBox>("SearchBox")!;
        box.Focus();
        s.Vm.SearchText = "paint";
        s.Vm.SearchCommand.Execute(null);
        await Until(() => s.Vm.CurrentPage is SearchViewModel);
        await Settle(300);
        Assert.Same(box, Focused(s));
    }

    [AvaloniaFact]
    public async Task A_question_keeps_the_keyboard_until_it_is_answered_then_gives_the_focus_back()
    {
        using var s = Open();
        s.Vm.Navigate(NavItem.Library);
        await Until(() => Focused(s) is TextBlock { Text: "Library" });
        var refresh = ViewOf(s).GetVisualDescendants().OfType<Button>().First(b => NameOf(b) == "Refresh the library");
        refresh.Focus(Avalonia.Input.NavigationMethod.Tab);
        var shell = s.Window.FindControl<DanStore.App.Controls.InertGrid>("Shell")!;
        var shellPeer = ControlAutomationPeer.CreatePeerForElement(shell);
        Assert.NotEmpty(shellPeer.GetChildren());

        var asked = s.Vm.ConfirmAsync("Uninstall Sample app?", "It will be removed from this PC.", "Uninstall", danger: true);
        var cancel = s.Window.FindControl<Button>("DialogSecondary")!;
        var uninstall = s.Window.FindControl<Button>("DialogDanger")!;
        // It would delete something, so the focus starts on the safe answer.
        await Until(() => Focused(s) == cancel);
        Assert.StartsWith("Uninstall Sample app?. It will be removed", s.Vm.PoliteAnnouncement);
        // Screen readers see only the question.
        Assert.True(shell.IsInert);
        Assert.Empty(shellPeer.GetChildren());
        // Tab goes round its buttons and never behind it.
        await Press(s, Avalonia.Input.Key.Tab);
        Assert.Same(uninstall, Focused(s));
        await Press(s, Avalonia.Input.Key.Tab);
        Assert.Same(cancel, Focused(s));

        await Press(s, Avalonia.Input.Key.Escape);
        Assert.False(await asked);
        await Until(() => Focused(s) == refresh);
        Assert.False(shell.IsInert);
        Assert.NotEmpty(shellPeer.GetChildren());
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_suggestion_the_arrow_keys_are_on_stands_out_high_contrast_too(bool highContrast)
    {
        var store = BrowsingUiTests.ChartsStore();
        store.Routes["/autosuggest?"] = _ => Task.FromResult(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "sf-autosuggest.json")));
        var root = BrowsingUiTests.TempRoot();
        var services = BrowsingUiTests.Services(root, store);
        services.Settings.Theme = ThemeChoice.Dark;
        DanStore.App.App.ApplyTheme(ThemeChoice.Dark);
        var vm = new MainViewModel(services);
        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 820 };
        window.Show();
        using var s = new Session(window, vm, services, root);
        if (highContrast)
            SystemTheme.Apply(Application.Current!, new Avalonia.Platform.PlatformColorValues { ContrastPreference = Avalonia.Platform.ColorContrastPreference.High }, HighContrastColors.NightSky);
        try
        {
            // Once the window has put the focus on the first page's heading.
            await Until(() => Focused(s) is TextBlock);
            await Settle(200);
            var box = window.FindControl<TextBox>("SearchBox")!;
            box.Focus(Avalonia.Input.NavigationMethod.Tab);
            vm.SearchText = "netflix";
            vm.Suggestions.TextChanged("netflix");
            await Until(() => vm.Suggestions.IsOpen && vm.Suggestions.Items.Count > 0);
            await Settle(100);
            await Press(s, Avalonia.Input.Key.Down);
            var list = (Border)window.FindControl<Avalonia.Controls.Primitives.Popup>("SuggestionsPopup")!.Child!;
            await Until(() => list.GetVisualDescendants().OfType<Button>().Any(b => b.Classes.Contains("highlighted")));
            await Settle(100);

            static Avalonia.Media.Color? ColorOf(Avalonia.Media.IBrush? brush) => (brush as Avalonia.Media.ISolidColorBrush)?.Color;
            var on = list.GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("highlighted"));
            var fill = ColorOf(on.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.ContentPresenter>().First(p => p.Name == "PART_ContentPresenter").Background);
            // It stands out from the list, and its words show on it.
            Assert.NotEqual(ColorOf(list.Background), fill);
            Assert.All(on.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible), t => Assert.NotEqual(fill, ColorOf(t.Foreground)));
            if (highContrast) Assert.Equal(HighContrastColors.NightSky.Highlight, fill);
        }
        finally
        {
            if (highContrast) SystemTheme.Apply(Application.Current!, new Avalonia.Platform.PlatformColorValues());
        }
    }

    [AvaloniaFact]
    public async Task The_picture_viewer_takes_the_arrow_keys_and_Escape_gives_the_focus_back()
    {
        using var s = Open();
        s.Vm.Navigate(NavItem.Library);
        await Until(() => Focused(s) is TextBlock { Text: "Library" });
        var refresh = ViewOf(s).GetVisualDescendants().OfType<Button>().First(b => NameOf(b) == "Refresh the library");
        refresh.Focus(Avalonia.Input.NavigationMethod.Tab);

        s.Vm.ShowScreenshots(["https://example.invalid/1.png", "https://example.invalid/2.png", "https://example.invalid/3.png"], 0);
        var close = s.Window.FindControl<Button>("LightboxClose")!;
        await Until(() => Focused(s) == close);
        Assert.StartsWith("Screenshot 1 of 3. The left and right arrow keys", s.Vm.PoliteAnnouncement);

        await Press(s, Avalonia.Input.Key.Right);
        Assert.Equal(1, s.Vm.Lightbox!.Index);
        Assert.Equal("Screenshot 2 of 3", s.Vm.PoliteAnnouncement.TrimEnd('​'));
        await Press(s, Avalonia.Input.Key.Left);
        Assert.Equal(0, s.Vm.Lightbox!.Index);
        // Tab stays in the viewer.
        var layer = s.Window.FindControl<Panel>("LightboxLayer")!;
        for (var i = 0; i < 4; i++)
        {
            await Press(s, Avalonia.Input.Key.Tab);
            Assert.True(Focused(s) is Visual v && layer.IsVisualAncestorOf(v), $"Tab left the viewer for {Focused(s)}");
        }

        await Press(s, Avalonia.Input.Key.Escape);
        Assert.Null(s.Vm.Lightbox);
        await Until(() => Focused(s) == refresh);
        // With the keyboard's focus ring, as it had before, so it's plain where the focus is.
        Assert.Contains(":focus-visible", refresh.Classes);

        // Focused without the ring (a click), it comes back without one.
        s.Window.FocusManager!.ClearFocus();
        refresh.Focus(Avalonia.Input.NavigationMethod.Pointer);
        Assert.DoesNotContain(":focus-visible", refresh.Classes);
        s.Vm.ShowScreenshots(["https://example.invalid/1.png"], 0);
        await Until(() => Focused(s) == close);
        await Press(s, Avalonia.Input.Key.Escape);
        await Until(() => Focused(s) == refresh);
        Assert.DoesNotContain(":focus-visible", refresh.Classes);
    }

    private static Button TileOf(Control container) =>
        container.GetSelfAndVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("tile"));

    [AvaloniaFact]
    public async Task A_row_of_apps_is_one_tab_stop_and_the_arrow_keys_move_through_it()
    {
        using var s = Open();
        s.Vm.Home.OnActivated();
        await Until(() => s.Vm.Home.Rows.Count >= 2 && s.Window.GetVisualDescendants().OfType<Button>().Count(b => b.Classes.Contains("tile") && b.IsEffectivelyVisible) > 4);
        await Settle(300);
        var rows = ViewOf(s).GetVisualDescendants().OfType<ItemsControl>()
            .Where(i => DanStore.App.Controls.ArrowKeys.GetMode(i) == DanStore.App.Controls.ArrowMode.Row && i.IsEffectivelyVisible).ToList();
        Assert.True(rows.Count >= 2);
        var top = rows[0];
        var apps = s.Vm.Home.Rows[0].Apps;
        Assert.True(apps.Count >= 3);

        Assert.True(TileOf(top.ContainerFromIndex(0)!).Focus(Avalonia.Input.NavigationMethod.Tab));
        Assert.Same(apps[0], (Focused(s) as Control)?.DataContext);
        await Press(s, Avalonia.Input.Key.Right);
        Assert.True(ReferenceEquals(apps[1], (Focused(s) as Control)?.DataContext), $"focused {Focused(s)} '{(Focused(s) is Control fc ? NameOf(fc) : "")}'");
        await Press(s, Avalonia.Input.Key.Right);
        Assert.Same(apps[2], (Focused(s) as Control)?.DataContext);
        await Press(s, Avalonia.Input.Key.Left);
        Assert.Same(apps[1], (Focused(s) as Control)?.DataContext);
        // End goes to the last card, even one that hasn't been made yet.
        await Press(s, Avalonia.Input.Key.End);
        Assert.Same(apps[^1], (Focused(s) as Control)?.DataContext);
        await Press(s, Avalonia.Input.Key.Home);
        Assert.Same(apps[0], (Focused(s) as Control)?.DataContext);

        // Down goes to the row below, Up comes back.
        await Press(s, Avalonia.Input.Key.Down);
        Assert.Contains(s.Vm.Home.Rows[1].Apps, a => ReferenceEquals(a, (Focused(s) as Control)?.DataContext));
        await Press(s, Avalonia.Input.Key.Up);
        Assert.Contains(apps, a => ReferenceEquals(a, (Focused(s) as Control)?.DataContext));

        // Tab leaves the row.
        await Press(s, Avalonia.Input.Key.Tab);
        Assert.False(Focused(s) is Visual v && top.IsVisualAncestorOf(v), "Tab stayed in the row");

        // Round the whole window: a few dozen stops, not about 250.
        var seen = new List<Avalonia.Input.IInputElement>();
        while (Focused(s) is { } f && !seen.Contains(f) && seen.Count < 400)
        {
            seen.Add(f);
            await Press(s, Avalonia.Input.Key.Tab);
        }
        Assert.InRange(seen.Count, 5, 60);
        Assert.Contains(seen, f => f is Button b && b.Classes.Contains("tile"));
    }

    [AvaloniaFact]
    public async Task In_a_grid_of_apps_Up_and_Down_keep_to_the_same_column()
    {
        using var s = Open();
        s.Vm.Navigate(NavItem.Apps);
        await Until(() => s.Vm.Apps.Items.Count > 8 && ViewOf(s).GetVisualDescendants().OfType<Button>().Count(b => b.Classes.Contains("tile") && b.IsEffectivelyVisible) > 8);
        await Settle(300);
        var grid = ViewOf(s).GetVisualDescendants().OfType<ItemsControl>().First(i => DanStore.App.Controls.ArrowKeys.GetMode(i) == DanStore.App.Controls.ArrowMode.Grid && i.IsEffectivelyVisible);
        var first = grid.ContainerFromIndex(0)!;
        var columns = grid.GetRealizedContainers().Count(c => Math.Abs(c.Bounds.Top - first.Bounds.Top) < 1);
        Assert.True(columns > 1);

        TileOf(first).Focus(Avalonia.Input.NavigationMethod.Tab);
        int At() => s.Vm.Apps.Items.IndexOf((AppCardViewModel)((Control)Focused(s)!).DataContext!);
        var trail = new List<int> { At() };
        foreach (var key in new[] { Avalonia.Input.Key.Down, Avalonia.Input.Key.Right, Avalonia.Input.Key.Up, Avalonia.Input.Key.Left })
        {
            await Press(s, key);
            trail.Add(At());
        }
        Assert.Equal([0, columns, columns + 1, 1, 0], trail);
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
