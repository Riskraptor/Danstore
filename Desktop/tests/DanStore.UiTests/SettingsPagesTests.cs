using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DanStore.App.Platform;
using DanStore.App.Services;
using DanStore.App.ViewModels;
using DanStore.App.Views;
using DanStore.Core;
using DanStore.Core.Settings;
using DanStore.Core.Store;
using static DanStore.UiTests.AccessibilityTests;

namespace DanStore.UiTests;

/// <summary>
/// Settings as Windows 11 has it: a home with "Find a setting", DanStore
/// itself and a card for each page, and a short page behind each card with a
/// "Settings › Downloads" header. Against a pretend Store, so no network. Set
/// DANSTORE_SETTINGS_SHOTS to a folder to keep pictures of every page.
/// </summary>
public sealed class SettingsPagesTests
{
    private static readonly string? ShotsFolder = Environment.GetEnvironmentVariable("DANSTORE_SETTINGS_SHOTS");

    private static readonly SettingsSection[] Sections = Enum.GetValues<SettingsSection>();

    private static UserControl? Shown(Session s) =>
        s.Window.GetVisualDescendants().OfType<UserControl>().FirstOrDefault(v => ReferenceEquals(v.DataContext, s.Vm.CurrentPage));

    private static List<Button> Cards(Control home) =>
        home.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("category")).ToList();

    /// <summary>Opens Settings' home and waits for its cards.</summary>
    private static async Task<SettingsView> Home(Session s)
    {
        s.Vm.Navigate(NavItem.Settings);
        await Until(() => Shown(s) is SettingsView { Bounds.Width: > 0 } home && Cards(home).Count == 6);
        await Settle(150);
        return (SettingsView)Shown(s)!;
    }

    /// <summary>Waits for <paramref name="section"/>'s page to be on screen, laid out.</summary>
    private static async Task<SettingsSectionView> PageOf(Session s, SettingsSection section)
    {
        await Until(() => s.Vm.CurrentPage is SettingsSectionViewModel page && page.Section == section
            && Shown(s) is SettingsSectionView { Bounds.Width: > 0 } view && view.SettingRows.Any());
        await Settle(150);
        return (SettingsSectionView)Shown(s)!;
    }

    private static string? KeyOf(Border row) => AutomationProperties.GetAutomationId(row);

    private static bool Shows(Control view, string text) =>
        view.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible && t.Text == text);

    private static List<(int Level, string Text)> Headings(Control view) =>
        view.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.IsEffectivelyVisible)
            .Select(t => (ControlAutomationPeer.CreatePeerForElement(t).GetHeadingLevel(), t.Text ?? ""))
            .Where(h => h.Item1 > 0)
            .ToList();

    private static async Task PressSpace(Session s)
    {
        s.Window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
        s.Window.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
        await Settle(80);
    }

    private static async Task Click(Session s, Control control)
    {
        control.BringIntoView();
        await Settle(100);
        s.Window.UpdateLayout();
        var point = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), s.Window)!.Value;
        s.Window.MouseMove(point);
        s.Window.MouseDown(point, MouseButton.Left);
        s.Window.MouseUp(point, MouseButton.Left);
        await Settle(120);
    }

    private static async Task Shot(Session s, string name, int settleMs = 400)
    {
        await Settle(settleMs);
        if (ShotsFolder is null) return;
        Directory.CreateDirectory(ShotsFolder);
        s.Window.CaptureRenderedFrame()?.Save(Path.Combine(ShotsFolder, name + ".png"));
    }

    // ── The home and its cards ─────────────────────────────────────────

    [AvaloniaFact]
    public async Task Each_card_opens_its_page_with_a_Settings_header()
    {
        using var s = Open();
        var home = await Home(s);
        var cards = Cards(home);
        Assert.Equal(Sections.Select(SettingsIndex.NameOf), cards.Select(c => ((SettingsSectionViewModel)c.DataContext!).Name));

        for (var i = 0; i < Sections.Length; i++)
        {
            await Click(s, Cards((SettingsView)Shown(s)!)[i]);
            var view = await PageOf(s, Sections[i]);
            var page = (SettingsSectionViewModel)s.Vm.CurrentPage;
            Assert.Same(s.Vm.SettingsPage(Sections[i]), page);
            // "Settings › Downloads": a way home, then the page's name as its heading.
            Assert.Equal([(1, SettingsIndex.NameOf(Sections[i]))], Headings(view).Where(h => h.Level == 1));
            var crumb = view.GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("crumb"));
            Assert.Equal("Settings", crumb.Content);
            // The rail still says Settings.
            Assert.True(s.Vm.IsSettings);
            var rail = s.Window.GetVisualDescendants().OfType<Button>().First(b => b.CommandParameter is NavItem.Settings);
            Assert.Contains("selected", rail.Classes);

            s.Vm.GoBack();
            await Until(() => Shown(s) is SettingsView);
        }
    }

    [AvaloniaFact]
    public async Task The_header_Back_and_the_rail_all_lead_home()
    {
        using var s = Open();
        await Home(s);

        // The header's "Settings", having come from the home: as Back, so Forward returns.
        s.Vm.SettingsPage(SettingsSection.Downloads).OpenCommand.Execute(null);
        var view = await PageOf(s, SettingsSection.Downloads);
        await Click(s, view.GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("crumb")));
        Assert.Same(s.Vm.Settings, s.Vm.CurrentPage);
        Assert.Same(s.Vm.SettingsPage(SettingsSection.Downloads), s.Vm.ForwardStack.First());

        // Come from elsewhere (the note after a failed update opens About): the header goes to the home.
        s.Vm.Navigate(NavItem.Library);
        s.Vm.OpenSettings(SettingsSection.About);
        view = await PageOf(s, SettingsSection.About);
        await Click(s, view.GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("crumb")));
        Assert.Same(s.Vm.Settings, s.Vm.CurrentPage);
        Assert.Same(s.Vm.SettingsPage(SettingsSection.About), s.Vm.BackStack.First());

        // Back (Alt+Left) from a page opened on the home.
        s.Vm.SettingsPage(SettingsSection.Updates).OpenCommand.Execute(null);
        await PageOf(s, SettingsSection.Updates);
        s.Window.KeyPress(Key.Left, RawInputModifiers.Alt, PhysicalKey.ArrowLeft, null);
        s.Window.KeyRelease(Key.Left, RawInputModifiers.Alt, PhysicalKey.ArrowLeft, null);
        await Until(() => ReferenceEquals(s.Vm.CurrentPage, s.Vm.Settings));
        // And Forward (Alt+Right) to it again.
        s.Window.KeyPress(Key.Right, RawInputModifiers.Alt, PhysicalKey.ArrowRight, null);
        s.Window.KeyRelease(Key.Right, RawInputModifiers.Alt, PhysicalKey.ArrowRight, null);
        await PageOf(s, SettingsSection.Updates);

        // The rail's Settings, on a page: the home.
        var rail = s.Window.GetVisualDescendants().OfType<Button>().First(b => b.CommandParameter is NavItem.Settings);
        await Click(s, rail);
        Assert.Same(s.Vm.Settings, s.Vm.CurrentPage);
        await Until(() => Shown(s) is SettingsView);
    }

    [AvaloniaFact]
    public async Task A_page_keeps_its_view_and_place_when_you_come_back()
    {
        using var s = Open(width: 780, height: 540);
        await Home(s);
        s.Vm.OpenSettings(SettingsSection.Downloads);
        var view = await PageOf(s, SettingsSection.Downloads);
        var scroller = view.FindControl<ScrollViewer>("PageScroller")!;
        await Until(() => scroller.Extent.Height > scroller.Viewport.Height + 100);
        scroller.Offset = new Vector(0, 100);
        await Settle(150);

        s.Vm.Navigate(NavItem.Library);
        await Until(() => Shown(s) is LibraryView);
        s.Vm.GoBack();
        var back = await PageOf(s, SettingsSection.Downloads);
        Assert.Same(view, back);
        Assert.Equal(100, back.FindControl<ScrollViewer>("PageScroller")!.Offset.Y, 1);
    }

    [AvaloniaFact]
    public async Task A_page_comes_with_its_rows_in_its_first_layout()
    {
        using var s = Open();
        await Home(s);
        s.Vm.OpenSettings(SettingsSection.Installing);
        // One pass of layout: the rows are there already, nothing pops in after.
        Dispatcher.UIThread.RunJobs();
        s.Window.UpdateLayout();
        var view = Assert.IsType<SettingsSectionView>(Shown(s));
        Assert.Equal(5, view.SettingRows.Count(r => r.Bounds.Height > 0));
    }

    [AvaloniaFact]
    public async Task Cards_say_whats_set_and_follow_every_change()
    {
        using var s = Open();
        var home = await Home(s);
        var settings = s.Vm.Settings;
        SettingsSectionViewModel Card(SettingsSection section) => s.Vm.SettingsPage(section);
        string Summary(SettingsSection section) => Cards(home).Single(c => ReferenceEquals(c.DataContext, Card(section)))
            .GetVisualDescendants().OfType<TextBlock>().Single(t => t.Classes.Contains("caption")).Text!;

        settings.ThemeLight = true;
        settings.Market = settings.Markets.Single(m => m.Code == "KE");
        settings.PreferUserScope = true;
        settings.InstallForAllUsers = false;
        settings.LaunchAfterInstall = true;
        settings.KeepInstallers = false;
        settings.Connections = 16;
        settings.ParallelDownloads = 3;
        settings.SpeedIndex = 0;
        settings.CheckUpdatesAutomatically = true;
        settings.InstallUpdatesAutomatically = false;
        settings.ShowNotifications = true;
        await Settle(100);
        var heights = Cards(home).Select(c => c.Bounds.Height).ToList();

        Assert.Equal("Light theme · Kenya", Summary(SettingsSection.Appearance));
        Assert.Equal("Just for me · Opens apps after installing", Summary(SettingsSection.Installing));
        // Each switch said for itself: one doesn't hide the other.
        settings.InstallForAllUsers = true;
        settings.LaunchAfterInstall = false;
        await Settle(100);
        Assert.Equal("Just for me · Store apps for everyone", Summary(SettingsSection.Installing));
        settings.PreferUserScope = false;
        await Settle(100);
        Assert.Equal("Desktop apps for all accounts · Store apps for everyone", Summary(SettingsSection.Installing));
        settings.PreferUserScope = true;
        settings.InstallForAllUsers = false;
        settings.LaunchAfterInstall = true;
        await Settle(100);
        Assert.Equal("16 connections · 3 at once · No speed limit", Summary(SettingsSection.Downloads));
        Assert.Equal("Checks automatically · Notifications on", Summary(SettingsSection.Updates));
        Assert.Equal("Check this PC, clear pictures, send feedback", Summary(SettingsSection.Troubleshooting));
        Assert.Equal($"Version {AppInfo.VersionText}", Summary(SettingsSection.About));

        // Each change shows on its card straight away.
        settings.ThemeDark = true;
        settings.Market = settings.Markets.Single(m => m.Code == "GB");
        settings.InstallForAllUsers = true;
        settings.KeepInstallers = true;
        settings.Connections = 8;
        settings.ParallelDownloads = 2;
        settings.SpeedIndex = 3;
        settings.InstallUpdatesAutomatically = true;
        settings.ShowNotifications = false;
        settings.AppUpdateAvailable = true;
        await Settle(100);
        Assert.Equal("Dark theme · United Kingdom", Summary(SettingsSection.Appearance));
        Assert.Equal("Just for me · Store apps for everyone · Opens apps after installing · Keeps installer files", Summary(SettingsSection.Installing));
        Assert.Equal("8 connections · 2 at once · 2 MB/s limit", Summary(SettingsSection.Downloads));
        Assert.Equal("Updates apps automatically · Notifications off", Summary(SettingsSection.Updates));
        Assert.Equal($"Version {AppInfo.VersionText} · Update available", Summary(SettingsSection.About));

        settings.CheckUpdatesAutomatically = false;
        settings.AppUpdateAvailable = false;
        settings.AppUpdateText = "DanStore is up to date";
        await Settle(100);
        Assert.Equal("Checks when you ask · Notifications off", Summary(SettingsSection.Updates));
        Assert.Equal($"Version {AppInfo.VersionText} · Up to date", Summary(SettingsSection.About));

        // The cards keep their size: nothing jumps about.
        Assert.Equal(heights, Cards(home).Select(c => c.Bounds.Height).ToList());

        // A screen reader hears each card's name and what's set there.
        foreach (var card in Cards(home))
        {
            var page = (SettingsSectionViewModel)card.DataContext!;
            var name = NameOf(card)!;
            Assert.StartsWith(page.Name, name);
            Assert.All(page.Summary, piece => Assert.Contains(piece, name));
        }
        Assert.Equal("Downloads, 8 connections, 2 at once, 2 MB/s limit", NameOf(Cards(home)[2]));
        settings.ThemeLight = true;
    }

    [AvaloniaFact]
    public async Task The_DanStore_card_says_its_version_and_offers_the_update()
    {
        using var s = Open();
        var home = await Home(s);
        var settings = s.Vm.Settings;
        Assert.True(Shows(home, $"DanStore {AppInfo.VersionText}"));
        Assert.True(Shows(home, "Not checked for updates yet"));

        settings.AppUpdateText = "DanStore 9.9.0 is available";
        settings.AppUpdateAvailable = true;
        await Settle(100);
        Assert.True(Shows(home, "DanStore 9.9.0 is available"));
        var update = home.GetVisualDescendants().OfType<Button>().Single(b => NameOf(b) == "Update DanStore now");
        Assert.True(update.IsEffectivelyVisible);
        Assert.DoesNotContain(home.GetVisualDescendants().OfType<Button>(), b => NameOf(b) == "Check for DanStore updates" && b.IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public async Task Tab_reaches_the_find_box_and_every_card_in_order_and_Enter_or_Space_opens_one()
    {
        using var s = Open();
        var home = await Home(s);
        await Until(() => Focused(s) is TextBlock { Text: "Settings" });
        var cards = Cards(home);
        var box = home.FindControl<TextBox>("FindBox")!;

        var reached = new List<object?>();
        for (var i = 0; i < 12 && !ReferenceEquals(Focused(s), cards[^1]); i++)
        {
            await Press(s, Key.Tab);
            reached.Add(Focused(s));
        }
        Assert.Same(box, reached[0]);
        var order = reached.OfType<Button>().Where(cards.Contains).ToList();
        Assert.Equal(cards, order);

        // Enter opens a card…
        cards[1].Focus(NavigationMethod.Tab);
        await Press(s, Key.Enter);
        await PageOf(s, SettingsSection.Installing);
        // …and Back puts the focus back on it.
        s.Vm.GoBack();
        await Until(() => ReferenceEquals(Focused(s), cards[1]));
        await Settle(150);

        // …and so does Space.
        cards[4].Focus(NavigationMethod.Tab);
        await PressSpace(s);
        await PageOf(s, SettingsSection.Troubleshooting);
    }

    [AvaloniaFact]
    public async Task Headings_the_home_its_cards_and_each_page()
    {
        using var s = Open();
        var home = await Home(s);
        var headings = Headings(home);
        Assert.Equal([(1, "Settings")], headings.Where(h => h.Level == 1));
        Assert.Equal(Sections.Select(x => (2, SettingsIndex.NameOf(x))), headings.Where(h => h.Level == 2));

        foreach (var section in Sections)
        {
            s.Vm.OpenSettings(section);
            var view = await PageOf(s, section);
            Assert.Equal([(1, SettingsIndex.NameOf(section))], Headings(view).Where(h => h.Level == 1));
            Assert.All(Headings(view), h => Assert.InRange(h.Level, 1, 2));
        }
        Assert.Contains((2, "Running in the background"), Headings(await OpenAndWait(s, SettingsSection.Downloads)));
    }

    [AvaloniaFact]
    public async Task The_two_search_landmarks_say_which_is_which()
    {
        using var s = Open();
        await Home(s);
        var landmarks = s.Window.GetVisualDescendants().OfType<Control>()
            .Where(c => c.IsEffectivelyVisible && AutomationProperties.GetLandmarkType(c) == AutomationLandmarkType.Search)
            .Select(c => ControlAutomationPeer.CreatePeerForElement(c).GetName())
            .ToList();
        Assert.Equal(["Search the Store", "Find a setting"], landmarks);
    }

    private static async Task<SettingsSectionView> OpenAndWait(Session s, SettingsSection section)
    {
        s.Vm.OpenSettings(section);
        return await PageOf(s, section);
    }

    // ── Every row, once ────────────────────────────────────────────────

    [AvaloniaFact]
    public async Task Every_row_is_on_one_page_and_has_exactly_one_entry_in_the_index()
    {
        using var s = Open();
        Assert.Equal(24, SettingsIndex.Entries.Count);
        Assert.Equal(SettingsIndex.Entries.Count, SettingsIndex.Entries.Select(e => e.Key).Distinct().Count());

        var seen = new List<(string Key, SettingsSection Section)>();
        foreach (var section in Sections)
        {
            var view = await OpenAndWait(s, section);
            // Every row on the page, those without a key too: each must have one.
            var rows = view.FindControl<ContentControl>("Rows")!.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("setting")).ToList();
            Assert.NotEmpty(rows);
            foreach (var row in rows)
            {
                var title = row.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault()?.Text;
                Assert.True(KeyOf(row) is { Length: > 0 }, $"A row on {section} ('{title}') has no AutomationId, so the index can't know it");
            }
            Assert.Equal(rows, view.SettingRows);

            var icons = new List<Geometry?>();
            foreach (var row in rows)
            {
                var key = KeyOf(row)!;
                seen.Add((key, section));
                var entry = SettingsIndex.ByKey(key);
                Assert.True(entry is not null, $"The row '{key}' on {section} has no entry in SettingsIndex");
                Assert.Equal(section, entry.Section);
                // The index says what the row says, and shows the row's icon.
                Assert.True(Shows(row, entry.Title), $"The row '{key}' doesn't show its title '{entry.Title}'");
                Assert.True(Application.Current!.TryFindResource("Icon." + entry.Icon, out var icon), $"No icon {entry.Icon}");
                // (DanStore's own row shows its logo.)
                if (row.GetVisualDescendants().OfType<PathIcon>().FirstOrDefault()?.Data is not { } shown) continue;
                Assert.True(ReferenceEquals(icon, shown), $"The row '{key}' shows another icon than Icon.{entry.Icon}");
                icons.Add(shown);
            }
            // No two rows on a page look alike.
            Assert.Equal(icons.Count, icons.Distinct().Count());
        }
        Assert.Equal(seen.Count, seen.Select(r => r.Key).Distinct().Count());
        Assert.Equal(SettingsIndex.Entries.Select(e => (e.Key, e.Section)).OrderBy(e => e.Key), seen.OrderBy(e => e.Key));
        // In the order the pages show them.
        Assert.Equal(SettingsIndex.Entries.Select(e => e.Key), seen.Select(r => r.Key));
    }

    // ── Find a setting ──────────────────────────────────────────────────

    [Theory]
    [InlineData("dark", "theme")]
    [InlineData("folder", "download-folder")]
    [InlineData("speed", "speed-limit")]
    [InlineData("log", "this-pc")]
    [InlineData("Theme", "theme")]
    [InlineData("notif", "notifications")]
    [InlineData("firewall", "fix-windows")]
    [InlineData("hotspot", "metered")]
    [InlineData("country", "region")]
    [InlineData("tray", "tray")]
    [InlineData("check this", "check-pc")]
    [InlineData("version", "about")]
    [InlineData("  DOWNLOAD   folder ", "download-folder")]
    public void Find_puts_the_row_people_mean_first(string query, string key) =>
        Assert.Equal(key, SettingsIndex.Find(query).First().Key);

    [Fact]
    public void Find_wants_every_word_and_gives_at_most_eight()
    {
        Assert.Empty(SettingsIndex.Find(""));
        Assert.Empty(SettingsIndex.Find("   "));
        Assert.Empty(SettingsIndex.Find("zebra"));
        Assert.Empty(SettingsIndex.Find("dark zebra"));
        Assert.Equal(["theme"], SettingsIndex.Find("dark mode").Select(e => e.Key));
        Assert.InRange(SettingsIndex.Find("s").Count, 1, SettingsFinder.MaxResults);
        Assert.Equal(SettingsFinder.MaxResults, SettingsIndex.Find("s").Count);
    }

    [AvaloniaFact]
    public async Task Find_a_setting_shows_matches_as_you_type_and_the_keys_move_through_them()
    {
        using var s = Open();
        var home = await Home(s);
        var box = home.FindControl<TextBox>("FindBox")!;
        var results = home.FindControl<Border>("FindResults")!;
        Assert.Equal("Find a setting", box.Watermark);
        Assert.False(results.IsVisible);

        box.Focus(NavigationMethod.Tab);
        s.Window.KeyTextInput("speed");
        await Settle(100);
        var finder = s.Vm.Settings.Finder;
        Assert.True(results.IsEffectivelyVisible);
        Assert.Equal("Speed limit", finder.Results[0].Title);
        // Each line: the row's title, and the page it's on.
        var lines = results.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible).ToList();
        Assert.Equal(finder.Results.Count, lines.Count);
        Assert.True(Shows(lines[0], "Speed limit"));
        Assert.True(Shows(lines[0], "Downloads"));
        Assert.Equal("Speed limit, in Downloads", NameOf(lines[0]));
        // Over the cards, not pushing them down.
        Assert.True(results.TranslatePoint(new Point(0, 0), home)!.Value.Y < Cards(home)[0].TranslatePoint(new Point(0, 0), home)!.Value.Y);

        // Down and Up move the highlight; the focus stays in the box, and a screen reader hears the line.
        await Press(s, Key.Down);
        Assert.Equal(0, finder.HighlightedIndex);
        Assert.Contains("highlighted", lines[0].Classes);
        Assert.Contains($"Speed limit, in Downloads, 1 of {finder.Results.Count}", s.Vm.PoliteAnnouncement);
        await Press(s, Key.Down);
        Assert.Equal(1, finder.HighlightedIndex);
        await Press(s, Key.Up);
        Assert.Equal(0, finder.HighlightedIndex);
        Assert.Same(box, Focused(s));

        // Escape empties the box.
        await Press(s, Key.Escape);
        Assert.Equal("", box.Text);
        Assert.False(results.IsVisible);

        // Nothing found says so.
        s.Window.KeyTextInput("zebra");
        await Settle(100);
        Assert.True(Shows(results, "No settings match \"zebra\""));
        await Shot(s, "find-no-match");
        await Press(s, Key.Enter);
        Assert.Same(s.Vm.Settings, s.Vm.CurrentPage);
        await Press(s, Key.Escape);

        // Leaving the box hides the matches; coming back shows them again.
        s.Window.KeyTextInput("dark");
        await Settle(100);
        Assert.True(results.IsVisible);
        Cards(home)[0].Focus(NavigationMethod.Tab);
        await Settle(80);
        Assert.False(results.IsVisible);
        box.Focus(NavigationMethod.Tab);
        await Settle(80);
        Assert.True(results.IsVisible);
        Assert.Equal("Theme", finder.Results[0].Title);
    }

    [AvaloniaFact]
    public async Task The_matches_close_when_the_focus_or_the_page_moves_on_even_under_the_pointer()
    {
        using var s = Open();
        s.Vm.Navigate(NavItem.Home);
        var home = await Home(s);
        var box = home.FindControl<TextBox>("FindBox")!;
        var results = home.FindControl<Border>("FindResults")!;
        var finder = s.Vm.Settings.Finder;
        box.Focus(NavigationMethod.Tab);
        s.Window.KeyTextInput("down");
        await Settle(100);
        Assert.True(results.IsVisible);

        // The pointer resting on the list doesn't keep it open once Tab moves on.
        s.Window.MouseMove(results.TranslatePoint(new Point(60, 24), s.Window)!.Value);
        await Settle(50);
        Assert.True(results.IsPointerOver);
        await Press(s, Key.Tab);
        Assert.NotSame(box, Focused(s));
        Assert.False(results.IsVisible);
        // Back in the box with the keyboard, they show again.
        box.Focus(NavigationMethod.Tab);
        await Settle(50);
        Assert.True(results.IsVisible);

        // Another page closes them…
        s.Vm.GoBack();
        await Until(() => s.Vm.CurrentPage is HomeViewModel);
        Assert.False(finder.IsOpen);
        // …and coming back with the focus in the box doesn't put them over the cards again.
        s.Vm.GoForward();
        await Until(() => Shown(s) is SettingsView);
        await Settle(300);
        box.Focus(NavigationMethod.Tab);
        await Settle(50);
        Assert.Equal("down", box.Text);
        Assert.False(results.IsVisible);
        // Down brings them back, on the first line.
        await Press(s, Key.Down);
        Assert.True(results.IsVisible);
        Assert.Equal(0, finder.HighlightedIndex);
        Assert.StartsWith(finder.Results[0].AccessibleName, s.Vm.PoliteAnnouncement);
        // So does a click in the box.
        s.Vm.GoBack();
        await Until(() => s.Vm.CurrentPage is HomeViewModel);
        s.Vm.GoForward();
        await Until(() => Shown(s) is SettingsView);
        await Settle(300);
        Assert.False(results.IsVisible);
        await Click(s, box);
        Assert.True(results.IsVisible);
    }

    [AvaloniaFact]
    public async Task Enter_with_the_matches_hidden_shows_them_before_it_opens_one()
    {
        using var s = Open();
        var home = await Home(s);
        var box = home.FindControl<TextBox>("FindBox")!;
        var results = home.FindControl<Border>("FindResults")!;
        var finder = s.Vm.Settings.Finder;
        box.Focus(NavigationMethod.Tab);
        s.Window.KeyTextInput("down");
        await Settle(100);
        Assert.True(results.IsVisible);
        var first = finder.Results[0];

        // Away and back: the box keeps its words, but the matches stay hidden…
        s.Vm.Navigate(NavItem.Library);
        await Until(() => s.Vm.CurrentPage is LibraryViewModel);
        s.Vm.GoBack();
        await Until(() => Shown(s) is SettingsView);
        await Settle(300);
        box.Focus(NavigationMethod.Tab);
        await Settle(50);
        Assert.False(results.IsVisible);

        // …so Enter shows them, on the first line, rather than open one nobody can see.
        await Press(s, Key.Enter);
        await Settle(50);
        Assert.Same(s.Vm.Settings, s.Vm.CurrentPage);
        Assert.True(results.IsVisible);
        Assert.Equal(0, finder.HighlightedIndex);
        Assert.StartsWith($"{finder.Results[0].AccessibleName}, 1 of {finder.Results.Count}", s.Vm.PoliteAnnouncement);

        // Now it opens the line it's on.
        await Press(s, Key.Enter);
        var view = await PageOf(s, first.Entry.Section);
        await Until(() => view.RowOf(first.Entry.Key)!.Classes.Contains("found"));
    }

    [AvaloniaFact]
    public async Task A_found_row_that_cant_be_changed_says_why()
    {
        using var s = Open();
        s.Vm.Settings.CheckUpdatesAutomatically = false;
        var home = await Home(s);
        var box = home.FindControl<TextBox>("FindBox")!;
        box.Focus(NavigationMethod.Tab);
        s.Window.KeyTextInput("keep apps up to date");
        await Settle(100);
        Assert.Equal("auto-update", s.Vm.Settings.Finder.Results[0].Entry.Key);
        await Press(s, Key.Enter);

        var view = await PageOf(s, SettingsSection.Updates);
        var row = view.RowOf("auto-update")!;
        await Until(() => s.Vm.PoliteAnnouncement.Contains("unavailable", StringComparison.Ordinal));
        Assert.Equal("Keep apps up to date, even when DanStore is closed, unavailable. Turn on Check for app updates automatically first.",
            s.Vm.PoliteAnnouncement.TrimEnd('\u200B'));
        Assert.Contains("found", row.Classes);
        // Its switch has nothing to give the focus to.
        Assert.False(Focused(s) is Visual v && row.IsVisualAncestorOf(v));
    }

    [AvaloniaFact]
    public async Task A_found_row_that_only_shows_how_things_are_says_that_not_unavailable()
    {
        // DanStore already opens Store links: the row has no button, only its status.
        var desktop = new SimulatedDesktop { OpensStoreLinks = true };
        var root = BrowsingUiTests.TempRoot();
        var services = new AppServices(new AppPaths(root), new SimulatedPlatform(), desktop, new StoreHttp(BrowsingUiTests.ChartsStore()));
        services.Settings.Theme = ThemeChoice.Light;
        DanStore.App.App.ApplyTheme(ThemeChoice.Light);
        var vm = new MainViewModel(services);
        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 820 };
        window.Show();
        using var s = new Session(window, vm, services, root);
        var finder = s.Vm.Settings.Finder;

        async Task<string> Find(string words, string key, SettingsSection section)
        {
            var home = await Home(s);
            home.FindControl<TextBox>("FindBox")!.Focus(NavigationMethod.Tab);
            s.Window.KeyTextInput(words);
            await Settle(100);
            Assert.Equal(key, finder.Results[0].Entry.Key);
            await Press(s, Key.Enter);
            await PageOf(s, section);
            var title = SettingsIndex.ByKey(key)!.Title;
            await Until(() => s.Vm.PoliteAnnouncement.StartsWith(title, StringComparison.Ordinal));
            return s.Vm.PoliteAnnouncement.TrimEnd('\u200B');
        }

        Assert.Equal("Microsoft Store links. DanStore opens Microsoft Store links.", await Find("store links", "store-links", SettingsSection.Appearance));

        // DanStore's own update installing: its row's buttons wait, and that's what it says.
        s.Vm.Settings.AppUpdateAvailable = true;
        s.Vm.Settings.IsInstallingApp = true;
        try
        {
            Assert.Equal("DanStore for Windows. DanStore is updating.", await Find("danstore for windows", "about", SettingsSection.About));
        }
        finally
        {
            s.Vm.Settings.IsInstallingApp = false;
        }
    }

    [AvaloniaFact]
    public void A_found_row_with_no_reason_or_status_says_its_title_and_caption()
    {
        using var s = Open();
        var settings = s.Vm.Settings;
        Assert.Equal("This PC. Checks what installs need.", settings.NothingToChangeSays("this-pc", "Checks what installs need"));
        Assert.Equal("Speed limit. Off…", settings.NothingToChangeSays("speed-limit", "Off…"));
        Assert.Equal("Image cache", settings.NothingToChangeSays("image-cache", null));
        // A reason the row waits on is still said as one.
        settings.CheckUpdatesAutomatically = false;
        Assert.Equal("Keep apps up to date, even when DanStore is closed, unavailable. Turn on Check for app updates automatically first.",
            settings.NothingToChangeSays("auto-update", "Installs updates in the background"));
        settings.CheckUpdatesAutomatically = true;
    }

    [AvaloniaFact]
    public async Task Enter_opens_the_first_match_and_shows_its_row()
    {
        using var s = Open();
        var home = await Home(s);
        var box = home.FindControl<TextBox>("FindBox")!;
        box.Focus(NavigationMethod.Tab);
        s.Window.KeyTextInput("dark");
        await Settle(100);
        await Press(s, Key.Enter);

        var view = await PageOf(s, SettingsSection.Appearance);
        var row = view.RowOf("theme")!;
        // The focus is on the row's control (the theme chosen), and the row is picked out.
        await Until(() => Focused(s) is RadioButton { IsChecked: true } r && row.IsVisualAncestorOf(r));
        Assert.Contains("found", row.Classes);
        Assert.Null(s.Vm.SettingsPage(SettingsSection.Appearance).Reveal);
        // The box is empty for next time.
        Assert.Equal("", s.Vm.Settings.Finder.Text);
        // …and only for a moment.
        await Until(() => !row.Classes.Contains("found"), seconds: 5);
    }

    [AvaloniaFact]
    public async Task A_match_lower_down_its_page_is_brought_into_view()
    {
        using var s = Open(width: 780, height: 540);
        var home = await Home(s);
        var box = home.FindControl<TextBox>("FindBox")!;
        box.Focus(NavigationMethod.Tab);
        s.Window.KeyTextInput("sign in");
        await Settle(100);
        var finder = s.Vm.Settings.Finder;
        Assert.Equal("Finish unfinished downloads when I sign in", finder.Results[0].Title);
        // Chosen with the mouse: the press doesn't hide the list before the click lands.
        var line = home.FindControl<Border>("FindResults")!.GetVisualDescendants().OfType<Button>().First();
        await Click(s, line);

        var view = await PageOf(s, SettingsSection.Downloads);
        var row = view.RowOf("sign-in")!;
        await Until(() => Focused(s) is ToggleSwitch t && row.IsVisualAncestorOf(t));
        await Settle(200);
        var scroller = view.FindControl<ScrollViewer>("PageScroller")!;
        Assert.True(scroller.Offset.Y > 0, "the page should have scrolled to the row");
        var top = row.TranslatePoint(new Point(0, 0), scroller)!.Value.Y;
        Assert.InRange(top, 0, scroller.Viewport.Height - row.Bounds.Height);
        await Shot(s, "after-found-row-780x540", 100);
    }

    // ── What assumed one Settings page ─────────────────────────────────

    [AvaloniaFact]
    public async Task A_check_for_updates_that_failed_says_so_on_the_DanStore_card_and_About()
    {
        var store = BrowsingUiTests.ChartsStore();
        // The website turns the check down.
        store.Answers["/downloads/windows/latest.json"] = (System.Net.HttpStatusCode.Forbidden, "");
        var root = BrowsingUiTests.TempRoot();
        var services = BrowsingUiTests.Services(root, store);
        services.Settings.Theme = ThemeChoice.Light;
        DanStore.App.App.ApplyTheme(ThemeChoice.Light);
        var vm = new MainViewModel(services);
        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 820 };
        window.Show();
        using var s = new Session(window, vm, services, root);
        var home = await Home(s);
        var settings = s.Vm.Settings;
        string About() => s.Vm.SettingsPage(SettingsSection.About).SummaryText;

        // The quiet check at startup: nothing pops up, but the card doesn't claim it never looked.
        await settings.CheckAppUpdateAsync(quiet: true);
        await Settle(100);
        Assert.Empty(s.Vm.Toasts);
        Assert.True(Shows(home, "Couldn't check for updates"));
        Assert.Equal($"Version {AppInfo.VersionText} · Couldn't check for updates", About());
        // Nor does the About page, under the version.
        s.Vm.OpenSettings(SettingsSection.About);
        var about = await PageOf(s, SettingsSection.About);
        Assert.True(Shows(about.RowOf("about")!, "Couldn't check for updates"));
        s.Vm.GoBack();
        await Until(() => Shown(s) is SettingsView);

        // Asked for: the same short words on the card.
        await settings.CheckAppUpdateAsync(quiet: false);
        await Settle(100);
        Assert.True(Shows(home, "Couldn't check for updates"));
        Assert.Equal($"Version {AppInfo.VersionText} · Couldn't check for updates", About());

        // Once a check gets through, that's what shows.
        store.Answers.Clear();
        await settings.CheckAppUpdateAsync(quiet: false);
        await Settle(100);
        Assert.True(Shows(home, "DanStore is up to date"));
        Assert.Equal($"Version {AppInfo.VersionText} · Up to date", About());
    }

    [AvaloniaFact]
    public async Task Update_again_opens_About_when_there_is_nothing_to_install()
    {
        using var s = Open();
        s.Vm.Navigate(NavItem.Library);
        await s.Vm.Settings.UpdateAgainAsync();
        Assert.Same(s.Vm.SettingsPage(SettingsSection.About), s.Vm.CurrentPage);
        Assert.True(s.Vm.IsSettings);
    }

    [AvaloniaFact]
    public void A_window_opened_in_high_contrast_draws_for_it_from_the_start()
    {
        SystemTheme.Apply(Application.Current!, new PlatformColorValues { ContrastPreference = ColorContrastPreference.High }, HighContrastColors.NightSky);
        var root = BrowsingUiTests.TempRoot();
        var services = BrowsingUiTests.Services(root, BrowsingUiTests.ChartsStore());
        var vm = new MainViewModel(services);
        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 820 };
        try
        {
            // Before it's shown, and after.
            Assert.Contains("contrast", window.Classes);
            window.Show();
            using var s = new Session(window, vm, services, root);
            Assert.Contains("contrast", window.Classes);
            Assert.True(MainWindow.IsContrast(window.ActualThemeVariant));
        }
        finally
        {
            SystemTheme.Apply(Application.Current!, new PlatformColorValues());
        }
    }

    [AvaloniaFact]
    public void The_update_problem_nobody_foresaw_says_try_again()
    {
        // The note's title says "Couldn't update DanStore"; the words under it don't say it again.
        Assert.Equal("Select Update now to try again.", SettingsViewModel.UpdateProblem(new InvalidOperationException("boom")));
        Assert.Equal("Details are in the log (Settings › About › Open log).", FailureText.SeeLog);
    }

    [AvaloniaFact]
    public void The_store_link_choice_is_read_again_on_the_Appearance_page()
    {
        var desktop = new SimulatedDesktop();
        var root = BrowsingUiTests.TempRoot();
        using var services = new AppServices(new AppPaths(root), new SimulatedPlatform(), desktop, new StoreHttp(BrowsingUiTests.ChartsStore()));
        services.Settings.Theme = ThemeChoice.Light;
        DanStore.App.App.ApplyTheme(ThemeChoice.Light);
        var vm = new MainViewModel(services);
        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 820 };
        window.Show();
        try
        {
            desktop.OpensStoreLinks = true;
            vm.Navigate(NavItem.Settings);
            vm.OpenSettings(SettingsSection.Appearance);
            Assert.True(vm.Settings.OpensStoreLinks);

            // Changed in Windows Settings: read again on coming back to the window…
            desktop.OpensStoreLinks = false;
            vm.SetWindowAway(true);
            vm.SetWindowAway(false);
            Assert.False(vm.Settings.OpensStoreLinks);

            // …but only on the page that shows it.
            desktop.OpensStoreLinks = true;
            vm.GoBack();
            vm.SetWindowAway(true);
            vm.SetWindowAway(false);
            Assert.False(vm.Settings.OpensStoreLinks);

            // And each time the page opens.
            vm.OpenSettings(SettingsSection.Appearance);
            Assert.True(vm.Settings.OpensStoreLinks);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task Opening_Settings_and_its_pages_asks_nothing_of_the_network()
    {
        var store = BrowsingUiTests.ChartsStore();
        var root = BrowsingUiTests.TempRoot();
        using var services = BrowsingUiTests.Services(root, store);
        services.Settings.Theme = ThemeChoice.Light;
        DanStore.App.App.ApplyTheme(ThemeChoice.Light);
        var vm = new MainViewModel(services);
        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 820 };
        window.Show();
        try
        {
            await Settle(500);
            var before = store.Requests.Count;
            vm.Navigate(NavItem.Settings);
            await Settle(200);
            foreach (var section in Sections)
            {
                vm.OpenSettings(section);
                await Settle(150);
            }
            Assert.Equal(before, store.Requests.Count);
        }
        finally
        {
            window.Close();
        }
    }

    // ── Pictures ───────────────────────────────────────────────────────

    [AvaloniaTheory]
    [InlineData("light")]
    [InlineData("dark")]
    [InlineData("high-contrast")]
    public async Task Every_page_in_each_look(string look)
    {
        using var s = Open(look == "light" ? ThemeChoice.Light : ThemeChoice.Dark);
        LayoutPolishTests.UseWindowsFont(s);
        if (look == "high-contrast")
            SystemTheme.Apply(Application.Current!, new PlatformColorValues { ContrastPreference = ColorContrastPreference.High }, HighContrastColors.NightSky);
        try
        {
            s.Vm.Settings.AppUpdateText = "DanStore is up to date";
            var home = await Home(s);
            await Until(() => Focused(s) is TextBlock { Text: "Settings" });
            await Shot(s, $"after-{look}-home", 800);
            Assert.Empty(Unnamed(home));

            foreach (var section in Sections)
            {
                var view = await OpenAndWait(s, section);
                await Shot(s, $"after-{look}-{section.ToString().ToLowerInvariant()}", 600);
                Assert.Empty(Unnamed(view));
                // Nothing is cut off at the side.
                var scroller = view.FindControl<ScrollViewer>("PageScroller")!;
                Assert.True(scroller.Extent.Width <= scroller.Viewport.Width + 1, $"{section} is wider than the window");
            }

            s.Vm.Navigate(NavItem.Settings);
            home = await Home(s);
            var box = home.FindControl<TextBox>("FindBox")!;
            box.Focus(NavigationMethod.Tab);
            s.Window.KeyTextInput("down");
            await Settle(100);
            await Press(s, Key.Down);
            await Shot(s, $"after-{look}-find", 400);
            Assert.True(s.Vm.Settings.Finder.Results.Count > 1);
            // The match the arrow keys are on stands out from the list, high contrast too,
            // and its words show on it.
            var on = home.GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("suggestion") && b.Classes.Contains("highlighted"));
            var fill = ColorOf(on.GetVisualDescendants().OfType<ContentPresenter>().First(p => p.Name == "PART_ContentPresenter").Background);
            Assert.NotEqual(ColorOf(home.FindControl<Border>("FindResults")!.Background), fill);
            Assert.All(on.GetVisualDescendants().OfType<TextBlock>(), t => Assert.NotEqual(fill, ColorOf(t.Foreground)));
        }
        finally
        {
            if (look == "high-contrast") SystemTheme.Apply(Application.Current!, new PlatformColorValues());
        }
    }

    private static Color? ColorOf(IBrush? brush) => (brush as ISolidColorBrush)?.Color;

    [AvaloniaTheory]
    [InlineData("light")]
    [InlineData("dark")]
    public async Task The_home_in_the_smallest_window(string look)
    {
        using var s = Open(look == "light" ? ThemeChoice.Light : ThemeChoice.Dark, width: 780, height: 540);
        LayoutPolishTests.UseWindowsFont(s);
        s.Vm.Settings.AppUpdateText = "DanStore is up to date";
        var home = await Home(s);
        await Shot(s, $"after-{look}-home-780x540", 800);
        // Everything fits across; the cards' lines aren't cut short.
        var scroller = home.FindControl<ScrollViewer>("PageScroller")!;
        Assert.True(scroller.Extent.Width <= scroller.Viewport.Width + 1);
        foreach (var text in Cards(home).SelectMany(c => c.GetVisualDescendants().OfType<TextBlock>()))
        {
            text.Measure(Size.Infinity);
            Assert.True(text.DesiredSize.Width <= text.Bounds.Width + 1, $"'{text.Text}' is cut short");
        }

        foreach (var section in Sections)
        {
            var view = await OpenAndWait(s, section);
            await Shot(s, $"after-{look}-{section.ToString().ToLowerInvariant()}-780x540", 400);
            var pageScroller = view.FindControl<ScrollViewer>("PageScroller")!;
            Assert.True(pageScroller.Extent.Width <= pageScroller.Viewport.Width + 1, $"{section} is wider than the window");
        }
    }
}
