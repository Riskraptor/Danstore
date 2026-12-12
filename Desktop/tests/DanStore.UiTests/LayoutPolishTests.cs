using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.VisualTree;
using DanStore.App.Controls;
using DanStore.App.ViewModels;
using DanStore.App.Views;
using DanStore.Core.Jobs;
using DanStore.Core.Library;
using DanStore.Core.Platform;
using DanStore.Core.Settings;
using DanStore.Core.Store;
using static DanStore.UiTests.AccessibilityTests;

namespace DanStore.UiTests;

/// <summary>
/// The small things that make the app feel finished: long names end in "…"
/// instead of running under the buttons beside them, Show more only when
/// there is more, a page with nothing to list says why and offers the way
/// out, the same buttons look the same everywhere, plain words, short tips.
/// Against a pretend Store, in the narrowest window where it matters.
/// </summary>
public sealed partial class LayoutPolishTests
{
    private const string LongName = "Microsoft Visual C++ 2015-2022 Redistributable (x64) - 14.40.33810";

    private static readonly string TopFree = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "sf-topfree.json"));

    /// <summary>The same chart, with every app costing money.</summary>
    private static string AllPaid => TopFree.Replace("\"Price\":0.0", "\"Price\":4.99").Replace("\"DisplayPrice\":\"Free\"", "\"DisplayPrice\":\"$4.99\"");

    /// <summary>A search answer with just the chart's first app.</summary>
    private static string OneResult()
    {
        var card = JsonNode.Parse(TopFree)!["Payload"]!["Cards"]![0]!.DeepClone();
        return new JsonObject { ["Payload"] = new JsonObject { ["SearchResults"] = new JsonArray(card) } }.ToJsonString();
    }

    /// <summary>The app uses Windows' own font, whose lines are wider and taller than the tests' Inter.</summary>
    internal static void UseWindowsFont(Session s)
    {
        if (OperatingSystem.IsWindows()) s.Window.FontFamily = new FontFamily("Segoe UI");
    }

    /// <summary>The window as narrow as it goes.</summary>
    private static Session OpenNarrowest()
    {
        var s = Open();
        s.Window.Width = s.Window.MinWidth;
        UseWindowsFont(s);
        return s;
    }

    private static Session OpenWith(BrowsingUiTests.FakeStore store)
    {
        var root = BrowsingUiTests.TempRoot();
        var services = BrowsingUiTests.Services(root, store);
        services.Settings.Theme = ThemeChoice.Light;
        DanStore.App.App.ApplyTheme(ThemeChoice.Light);
        var vm = new MainViewModel(services);
        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 820 };
        window.Show();
        return new Session(window, vm, services, root);
    }

    private static Rect BoundsIn(Visual visual, Visual root) => new(visual.TranslatePoint(default, root)!.Value, visual.Bounds.Size);

    private static bool EndsInEllipsis(TextBlock text) =>
        text.Text?.TrimEnd().EndsWith('…') == true || text.TextLayout.TextLines.Any(l => l.HasCollapsed);

    internal static AppDetails Details(string id, string title, string? description = null, string? publisher = "Contoso",
        IReadOnlyList<string>? categories = null) => new()
    {
        ProductId = id,
        Title = title,
        Publisher = publisher,
        Description = description,
        Categories = categories ?? ["Utilities & tools"],
        DisplayPrice = "Free",
        Price = 0,
        ApproximateSize = 123_456_789,
    };

    /// <summary>An app's page with these details, already known (no Store needed).</summary>
    internal static async Task<AppDetailsView> OpenPage(Session s, AppDetails details)
    {
        var seed = new AppCard(details.ProductId, details.Title, details.Publisher, null, null, null, "Free", 0, ProductKind.App, null, null, false);
        var page = new AppDetailsViewModel(s.Vm, details.ProductId, seed) { Details = details };
        s.Vm.NavigateTo(page);
        AppDetailsView? view = null;
        await Until(() => (view = s.Window.GetVisualDescendants().OfType<AppDetailsView>().FirstOrDefault(v => ReferenceEquals(v.DataContext, page))) is { Bounds.Width: > 0 });
        await Settle(300);
        return view!;
    }

    // ── 1. Show more ───────────────────────────────────────────────────

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Show_more_appears_only_under_a_description_longer_than_its_folded_view(bool windowsFont)
    {
        // The tests' own font and Windows' break lines in different places: the
        // fold must end in "…" wherever its last line falls (it once didn't on Linux,
        // when line 10 ended a paragraph).
        using var s = Open();
        if (windowsFont) UseWindowsFont(s);

        // Short: all of it shows, and there is no link that would do nothing.
        var view = await OpenPage(s, Details("9SHORT000001", "Short app", "A small app that does one thing well."));
        var text = view.FindControl<SelectableTextBlock>("DescriptionText")!;
        var more = view.FindControl<Button>("ShowMore")!;
        Assert.True(text.IsEffectivelyVisible);
        Assert.False(more.IsVisible, "Show more under a one-line description");
        Assert.False(EndsInEllipsis(text));

        // None at all: no Description card, so no empty heading and no link.
        view = await OpenPage(s, Details("9NONE0000001", "Quiet app", description: null));
        Assert.False(view.FindControl<SelectableTextBlock>("DescriptionText")!.IsEffectivelyVisible);
        Assert.False(view.FindControl<Button>("ShowMore")!.IsEffectivelyVisible);

        // Long: folded to its first lines, ending in "…", with Show more…
        var paragraphs = Enumerable.Range(1, 30).Select(i => $"Part {i}. Keep every note, list and picture in one place, find them again in a moment, and share them with the people you work with.");
        view = await OpenPage(s, Details("9LONG0000001", "Long app", string.Join("\n\n", paragraphs)));
        text = view.FindControl<SelectableTextBlock>("DescriptionText")!;
        more = view.FindControl<Button>("ShowMore")!;
        await Until(() => more.IsEffectivelyVisible);
        // Ten lines, or nine when the tenth would have been the gap between two paragraphs.
        Assert.InRange(text.TextLayout.TextLines.Count, AppDetailsView.CollapsedLines - 1, AppDetailsView.CollapsedLines);
        Assert.True(EndsInEllipsis(text), "the folded description should end in …");
        // Only the description's own words, cut short.
        Assert.StartsWith(text.Text!.TrimEnd('…').TrimEnd(), string.Join("\n\n", paragraphs));
        Assert.Equal("Show more of the description", NameOf(more));

        // …which opens it all, and then offers Show less.
        more.Command!.Execute(null);
        await Until(() => text.TextLayout.TextLines.Count > AppDetailsView.CollapsedLines);
        await Settle(100);
        Assert.False(EndsInEllipsis(text));
        Assert.True(more.IsEffectivelyVisible);
        Assert.Equal("Show less of the description", NameOf(more));
    }

    // ── 2. Long names ──────────────────────────────────────────────────

    [AvaloniaFact]
    public async Task In_the_narrowest_window_a_long_name_in_Library_ends_in_an_ellipsis_beside_its_Update_chip()
    {
        using var s = OpenNarrowest();
        var app = new InstalledApp
        {
            Id = @"HKLM\VCRedist", Name = LongName, Publisher = "Microsoft Corporation", Version = "14.40.33810.0",
            Kind = InstalledKind.Program, CanLaunch = true, Size = 25_000_000,
        };
        var notepad = app with { Id = @"HKLM\Notepad", Name = "Notepad" };
        s.Services.State.Apps = [app, notepad];
        s.Services.State.Updates =
        [
            new AppUpdate("9VCREDIST001", LongName, "Microsoft Corporation", null, "14.40.33810.0", "14.42.34433.0", 25_000_000, true, app),
            new AppUpdate("9NOTEPAD0001", "Notepad", "Microsoft Corporation", null, "14.40.33810.0", "14.42.34433.0", 25_000_000, true, notepad),
        ];
        s.Vm.Navigate(NavItem.Library);
        TextBlock? name = null;
        await Until(() => (name = ViewOf(s).GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.Name == "AppName" && t.Text == LongName && t.IsEffectivelyVisible)) is { Bounds.Width: > 0 });
        await Settle(300);
        Assert.NotNull(name);

        var row = name!.GetVisualAncestors().OfType<Border>().First(b => b.Classes.Contains("row"));
        var line = (Grid)name.Parent!;
        var chip = line.Children.OfType<Border>().Single();
        Assert.True(chip.IsEffectivelyVisible);
        Assert.True(EndsInEllipsis(name), $"\"{name.Text}\" should be cut short with …");

        var nameBox = BoundsIn(name, row);
        var chipBox = BoundsIn(chip, row);
        Assert.True(nameBox.Right <= chipBox.Left + 0.5, $"the name ends at {nameBox.Right:0}, under the Update chip at {chipBox.Left:0}");
        // The chip stays in the name's column, clear of the size and the buttons after it.
        var column = (Control)line.Parent!;
        var columnBox = BoundsIn(column, row);
        Assert.True(chipBox.Right <= columnBox.Right + 0.5, $"the chip runs to {chipBox.Right:0}, past its column's edge at {columnBox.Right:0}");
        var next = ((Grid)column.Parent!).Children.Where(c => Grid.GetColumn(c) > 1 && c.IsEffectivelyVisible).Min(c => BoundsIn(c, row).Left);
        Assert.True(chipBox.Right <= next + 0.5, $"the chip runs to {chipBox.Right:0}, under what follows it at {next:0}");

        // A short name keeps its chip right beside it, whole.
        var shortName = ViewOf(s).GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "AppName" && t.Text == "Notepad");
        var shortChip = ((Grid)shortName.Parent!).Children.OfType<Border>().Single();
        Assert.False(EndsInEllipsis(shortName));
        Assert.Equal(8, shortChip.TranslatePoint(default, shortName)!.Value.X - shortName.Bounds.Width, 1);
    }

    [AvaloniaFact]
    public async Task In_the_narrowest_window_a_long_name_in_Downloads_ends_in_an_ellipsis_before_the_buttons()
    {
        using var s = OpenNarrowest();
        s.Vm.Navigate(NavItem.Downloads);
        // Longer still: the row's name column is wider than the Library's.
        var job = s.Services.Installs.Enqueue(LocalPackage(s, LongName + " Additional Runtime Components for Windows 10 and 11"));
        TextBlock? title = null;
        await Until(() => (title = ViewOf(s).GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.Name == "JobTitle" && t.DataContext == job)) is { Bounds.Width: > 0 });
        await Settle(300);

        Assert.True(EndsInEllipsis(title!), $"\"{title!.Text}\" should be cut short with …");
        var row = title.GetVisualAncestors().OfType<Border>().First(b => b.Classes.Contains("row"));
        var grid = (Grid)row.Child!;
        var column = grid.Children.First(c => Grid.GetColumn(c) == 1);
        var buttons = grid.Children.First(c => Grid.GetColumn(c) == 2);
        var titleBox = BoundsIn(title, row);
        Assert.True(titleBox.Right <= BoundsIn(column, row).Right + 0.5, "the name runs out of its column");
        Assert.True(titleBox.Right <= BoundsIn(buttons, row).Left + 0.5, "the name runs under the buttons");
    }

    [AvaloniaFact]
    public async Task In_the_narrowest_window_a_long_name_on_the_Home_banner_ends_in_an_ellipsis()
    {
        using var s = OpenNarrowest();
        var home = s.Vm.Home;
        foreach (var (id, appName) in new[] { ("9HERO0000001", LongName), ("9HERO0000002", "Paint") })
        {
            var card = new AppCardViewModel(new AppCard(id, appName,"Microsoft Corporation", null, null, null, "Free", 0, ProductKind.App, null, null, false));
            home.Heroes.Add(new HeroItem(card, "https://example.invalid/" + id + ".jpg", "Everything you need to run apps built with Visual C++."));
        }
        home.HeroIndex = 1;
        home.HeroIndex = 0;
        TextBlock? title = null;
        await Until(() => (title = ViewOf(s).GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.Name == "HeroTitle" && t.Text == LongName && t.IsEffectivelyVisible)) is { Bounds.Width: > 0 });
        await Settle(300);
        Assert.NotNull(title);

        Assert.True(EndsInEllipsis(title!), "the banner's name should be cut short with …");
        var banner = ViewOf(s).FindControl<Panel>("HeroArea")!;
        var text = title!.GetVisualAncestors().OfType<StackPanel>().First(p => p.MaxWidth == 540);
        Assert.True(BoundsIn(title, text).Right <= text.Bounds.Width + 0.5, "the name runs past the banner's text");
        Assert.True(BoundsIn(title, banner).Right <= banner.Bounds.Width, "the name runs off the banner");
    }

    // ── 3. The app page's header in a narrow window ────────────────────

    [AvaloniaFact]
    public async Task In_the_narrowest_window_the_app_page_puts_its_buttons_under_the_title_and_nothing_runs_off()
    {
        using var s = OpenNarrowest();
        var view = await OpenPage(s, Details("9NARROW00001", LongName, "Runs apps made with Visual C++.",
            publisher: "A Publisher With A Really Quite Remarkably Long Company Name, Incorporated",
            categories: ["Developer tools", "Utilities & tools", "Productivity", "Personal finance", "Photo & video", "Kids & family"]));
        var header = view.FindControl<Grid>("Header")!;
        var title = view.FindControl<StackPanel>("TitleBlock")!;
        var actions = view.FindControl<StackPanel>("Actions")!;
        Assert.Contains("narrow", header.Classes);
        Assert.DoesNotContain("pinned", header.Classes);

        // The buttons sit under the title, as wide as it: the title keeps its room.
        Assert.True(actions.Bounds.Top >= title.Bounds.Bottom, $"buttons at {actions.Bounds.Top:0}, title down to {title.Bounds.Bottom:0}");
        Assert.Equal(title.Bounds.Left, actions.Bounds.Left, 1);
        Assert.True(actions.Bounds.Width >= title.Bounds.Width - 0.5, $"buttons {actions.Bounds.Width:0} wide under a title {title.Bounds.Width:0} wide");
        Assert.True(title.Bounds.Width > 300, $"the title has only {title.Bounds.Width:0} px");

        // Nothing in the title's column runs past its edge; the publisher ends in "…".
        var publisher = view.FindControl<TextBlock>("PublisherText")!;
        Assert.True(EndsInEllipsis(publisher), "the long publisher should end in …");
        Assert.Equal(TextTrimming.CharacterEllipsis, view.FindControl<TextBlock>("InfoLineText")!.TextTrimming);
        foreach (var part in new Control[] { publisher, view.FindControl<TextBlock>("InfoLineText")!, view.FindControl<ItemsControl>("CategoryChips")! })
        {
            var box = BoundsIn(part, title);
            Assert.True(box.Right <= title.Bounds.Width + 0.5, $"{part.Name} runs to {box.Right:0}, past the title's edge at {title.Bounds.Width:0}");
        }
        // The category chips go on to another line.
        var chips = view.FindControl<ItemsControl>("CategoryChips")!.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("chip")).ToList();
        Assert.Equal(6, chips.Count);
        Assert.True(chips.Max(c => BoundsIn(c, title).Top) > chips.Min(c => BoundsIn(c, title).Top), "the chips should wrap");

        // The additional information comes after everything else, as wide as the page, nothing running off.
        var info = view.FindControl<ItemsControl>("AdditionalInfo")!;
        var description = view.FindControl<SelectableTextBlock>("DescriptionText")!;
        Assert.True(BoundsIn(info, view).Top > BoundsIn(description, view).Bottom);
        Assert.InRange(BoundsIn(info, view).Left, BoundsIn(description, view).Left - 30, BoundsIn(description, view).Left + 1);
        foreach (var cell in info.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.ContentPresenter>().Where(c => c.GetVisualParent() is InfoColumns))
            Assert.True(BoundsIn(cell, view).Right <= view.Bounds.Width, $"a cell of the additional information runs to {BoundsIn(cell, view).Right:0}");

        // A wide window pins the panel at the left: icon, title and buttons one above the other, as in the Microsoft Store.
        s.Window.Width = 1400;
        await Settle(300);
        Assert.DoesNotContain("narrow", header.Classes);
        Assert.Contains("pinned", header.Classes);
        var panel = view.FindControl<Border>("InfoPanel")!;
        Assert.True(actions.Bounds.Top >= title.Bounds.Bottom, "the buttons should be under the title");
        Assert.True(BoundsIn(actions, panel).Right <= panel.Bounds.Width, "the buttons run off the panel");
        Assert.True(BoundsIn(title, panel).Right <= panel.Bounds.Width, "the title runs off the panel");
        Assert.True(EndsInEllipsis(publisher), "the long publisher should still end in …");
        Assert.True(BoundsIn(description, view).Left >= BoundsIn(panel, view).Right, "the description should be beside the panel");
    }

    // ── 4. Skipped versions ────────────────────────────────────────────

    private static bool IsClear(IBrush? brush) => brush is null || brush is ISolidColorBrush { Color.A: 0 };

    [AvaloniaFact]
    public async Task The_skipped_versions_heading_stays_plain_when_open_and_its_chevron_turns_over()
    {
        using var s = Open();
        var installed = new InstalledApp { Id = "SpotifyAB.SpotifyMusic_zpdnekdrzrea0", Name = "Spotify", Version = "1.2.3", Kind = InstalledKind.Package, FromStore = true };
        s.Services.State.Apps = [installed];
        s.Services.State.Updates = [new AppUpdate("9NCBCSZSJRSB", "Spotify", "Spotify AB", null, "1.2.3", "1.2.4", 1000, false, installed)];
        s.Services.Settings.IgnoredUpdates.Add("9NCBCSZSJRSB@1.2.4");
        s.Services.State.LastChecked = DateTime.Now;
        s.Vm.Navigate(NavItem.Updates);
        ToggleButton? toggle = null;
        await Until(() => (toggle = ViewOf(s).FindControl<ToggleButton>("SkippedToggle")) is { IsEffectivelyVisible: true, Bounds.Width: > 0 });
        await Settle(200);
        Assert.NotNull(toggle);
        var label = s.Vm.Updates.IgnoredText;
        var presenter = toggle!.GetVisualDescendants().OfType<ContentPresenter>().First(p => p.Name == "PART_ContentPresenter");
        var chevron = toggle.GetVisualDescendants().OfType<PathIcon>().Single();
        Assert.True(IsClear(presenter.Background));
        Assert.Equal(1, chevron.RenderTransform!.Value.M11, 3);

        toggle.IsChecked = true;
        await Settle(400);
        Assert.True(s.Vm.Updates.ShowIgnored);
        // Not a solid accent block with dark text: still a plain heading.
        Assert.True(IsClear(presenter.Background), $"open, the heading is filled with {presenter.Background}");
        Assert.True(Application.Current!.TryGetResource("TextBrush", Application.Current.ActualThemeVariant, out var text));
        Assert.Equal(((ISolidColorBrush)text!).Color, Assert.IsAssignableFrom<ISolidColorBrush>(presenter.Foreground).Color);
        // The chevron points up while the list is open, and down again when closed.
        Assert.Equal(-1, chevron.RenderTransform!.Value.M11, 3);
        Assert.Equal(label, s.Vm.Updates.IgnoredText);

        toggle.IsChecked = false;
        await Settle(400);
        Assert.Equal(1, chevron.RenderTransform!.Value.M11, 3);
    }

    // ── 5. Update check errors ─────────────────────────────────────────

    [AvaloniaFact]
    public async Task A_long_update_check_error_wraps_inside_its_card()
    {
        using var s = OpenNarrowest();
        const string error = "Couldn't check for updates: the Store answered with something DanStore didn't expect, so nothing was changed. " +
                             "Try again in a few minutes, or check your internet connection and the date and time on this PC.";
        s.Services.State.LastChecked = DateTime.Now;
        s.Services.State.UpdateError = error;
        s.Vm.Navigate(NavItem.Updates);
        Border? card = null;
        await Until(() => (card = ViewOf(s).FindControl<Border>("CheckErrorCard")) is { IsEffectivelyVisible: true, Bounds.Width: > 0 });
        await Settle(200);
        Assert.NotNull(card);

        var text = card!.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == error);
        var box = BoundsIn(text, card);
        Assert.True(box.Right <= card.Bounds.Width - card.Padding.Right + 0.5, $"the message runs to {box.Right:0} in a card {card.Bounds.Width:0} wide");
        Assert.True(text.TextLayout.TextLines.Count > 1, "the message should wrap");
        Assert.True(box.Bottom <= card.Bounds.Height - card.Padding.Bottom + 0.5, "the card should grow to fit the message");
    }

    // ── 6. Empty pages, Try again, "1 result" ──────────────────────────

    [AvaloniaFact]
    public async Task Free_only_with_the_Top_paid_chart_says_why_it_is_empty_and_offers_to_turn_Free_only_off()
    {
        var store = new BrowsingUiTests.FakeStore
        {
            // Tried in order: the paid chart first.
            Routes =
            {
                ["/collections/TopPaid?"] = _ => Task.FromResult(AllPaid),
                ["/recommendations/collections/"] = _ => Task.FromResult(TopFree),
            },
        };
        using var s = OpenWith(store);
        s.Vm.Navigate(NavItem.Apps);
        var apps = s.Vm.Apps;
        await Until(() => !apps.IsLoading && apps.Items.Count > 0);
        var empty = ViewOf(s).FindControl<EmptyState>("Empty")!;
        Assert.False(empty.IsVisible);

        apps.FreeOnly = true;
        apps.Select("TopPaid");
        await Until(() => !apps.IsLoading && apps.IsEmpty);
        Assert.Empty(apps.Items);
        await Settle(200);
        Assert.True(empty.IsEffectivelyVisible, "a blank page instead of a note");
        Assert.Equal("Nothing to show here with Free only turned on.", empty.Message);
        var button = empty.GetVisualDescendants().OfType<Button>().Single();
        Assert.True(button.IsEffectivelyVisible);
        Assert.Equal("Turn off Free only", NameOf(button));

        button.Command!.Execute(null);
        await Until(() => !apps.IsLoading && apps.Items.Count > 0);
        Assert.False(apps.FreeOnly);
        Assert.False(apps.IsEmpty);
        await Settle(100);
        Assert.False(empty.IsVisible);
    }

    [AvaloniaTheory]
    [InlineData(ResultsLayout.Tiles)]
    [InlineData(ResultsLayout.List)]
    public async Task A_search_that_failed_can_be_tried_again_and_one_result_is_one_result(ResultsLayout layout)
    {
        var store = new BrowsingUiTests.FakeStore { Online = false, Routes = { ["/search?"] = _ => Task.FromResult(OneResult()) } };
        using var s = OpenWith(store);
        s.Services.Settings.SearchLayout = layout;
        s.Vm.SearchText = "whatsapp";
        s.Vm.SearchCommand.Execute(null);
        var search = Assert.IsType<SearchViewModel>(s.Vm.CurrentPage);
        await Until(() => !search.IsLoading && search.Error is not null);
        Button? again = null;
        await Until(() => (again = ViewOf(s).FindControl<Button>("TryAgain")) is { IsEffectivelyVisible: true });
        Assert.Equal("Try again", NameOf(again!));

        store.Online = true;
        again!.Command!.Execute(again.CommandParameter);
        await Until(() => !search.IsLoading && search.Results.Count == 1);
        Assert.Null(search.Error);
        Assert.Equal("1 result", search.CountText);
        await Settle(100);
        Assert.False(again.IsEffectivelyVisible);
        // Shown in the chosen view, and only there.
        var shown = ViewOf(s).FindControl<ItemsControl>(layout == ResultsLayout.Tiles ? "ResultTiles" : "ResultList")!;
        var hidden = ViewOf(s).FindControl<ItemsControl>(layout == ResultsLayout.Tiles ? "ResultList" : "ResultTiles")!;
        Assert.True(shown.IsEffectivelyVisible);
        Assert.Equal(1, shown.ItemCount);
        Assert.False(hidden.IsVisible);
        Assert.Equal(0, hidden.ItemCount);

        // Results the filters hide all of: the same kind of note, with the way back.
        search.Filter = SearchFilter.Games;
        Assert.True(search.IsEmpty);
        Assert.Equal("No games matched", search.EmptyTitle);
        Assert.Equal("Show all results", search.EmptyActionText);
        await Settle(100);
        Assert.True(ViewOf(s).GetVisualDescendants().OfType<EmptyState>().Single().IsEffectivelyVisible);
        Assert.Equal(0, shown.ItemCount);
        search.EmptyActionCommand.Execute(null);
        Assert.Equal(SearchFilter.All, search.Filter);
        Assert.Single(search.Results);
        Assert.False(search.IsEmpty);
        Assert.Equal(1, shown.ItemCount);
    }

    // ── 7. Rows that aren't clickable don't light up ───────────────────

    [AvaloniaFact]
    public async Task A_row_that_isnt_clickable_doesnt_light_up_under_the_pointer()
    {
        using var s = Open();
        s.Vm.Navigate(NavItem.Downloads);
        var job = s.Services.Installs.Enqueue(LocalPackage(s, "Sample app"));
        Border? row = null;
        await Until(() => (row = ViewOf(s).GetVisualDescendants().OfType<Border>().FirstOrDefault(b => b.Classes.Contains("row") && b.DataContext == job)) is { Bounds.Width: > 0 });
        await Settle(200);
        var before = row!.Background;

        // Over the row's name, away from its buttons.
        var name = row.GetVisualDescendants().OfType<TextBlock>().First(t => t.Name == "JobTitle");
        var point = name.TranslatePoint(new Point(4, name.Bounds.Height / 2), s.Window)!.Value;
        s.Window.MouseMove(point);
        await Settle(200);
        Assert.True(row.IsPointerOver);
        Assert.Same(before, row.Background);
    }

    // ── 8. Tooltips ────────────────────────────────────────────────────

    [AvaloniaFact]
    public void The_Get_button_on_a_card_has_no_tooltip_repeating_its_own_word()
    {
        var card = new AppCardViewModel(new AppCard("9NCBCSZSJRSB", "Spotify", "Spotify AB", null, 4.4, "1.2M", "Free", 0, ProductKind.App, "Music", null, false));
        Assert.True(Application.Current!.TryFindResource("AppTile", out var found));
        var tile = (Button)((Avalonia.Controls.Templates.IDataTemplate)found!).Build(card)!;
        tile.DataContext = card;
        var window = new Window { Content = tile, Width = 400, Height = 400 };
        window.Show();
        try
        {
            var pill = tile.GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("pill"));
            Assert.Null(ToolTip.GetTip(pill));
            Assert.Equal("Get Spotify", NameOf(pill));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task Tooltips_on_Library_and_Downloads_are_a_few_words()
    {
        using var s = Open();
        var tips = new List<string>();
        void Collect() => tips.AddRange(ViewOf(s).GetVisualDescendants().OfType<Control>().Select(ToolTip.GetTip).OfType<string>());

        s.Vm.Navigate(NavItem.Library);
        await Until(() => !s.Vm.Library.IsLoading && ViewOf(s).DataContext is LibraryViewModel);
        await Settle(200);
        Collect();
        s.Vm.Navigate(NavItem.Downloads);
        var job = s.Services.Installs.Enqueue(LocalPackage(s, "Sample app"));
        await Until(() => ViewOf(s).GetVisualDescendants().Any(c => c.DataContext == job));
        await Settle(200);
        Collect();

        Assert.Contains("Save your app list for another PC", tips);
        Assert.Contains("Turns on what Windows needs, then tries again", tips);
        var wordy = tips.Distinct().Where(t => t.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length > 8).ToList();
        Assert.True(wordy.Count == 0, "Tooltips should be a few words, not sentences:\n" + string.Join("\n", wordy));
    }

    // ── 9. Plain words ─────────────────────────────────────────────────

    [GeneratedRegex(@"\b(package|packages|provisions?|admin|per-user|manifest|SKU|HRESULT|deployment|msixbundle|appxbundle)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Jargon();

    [AvaloniaFact]
    public async Task Pages_say_things_in_plain_words()
    {
        using var s = Open();
        var said = new List<string>();
        void Collect(Visual root)
        {
            foreach (var c in root.GetVisualDescendants().OfType<Control>())
            {
                if (c is TextBlock { Text: { } text }) said.Add(text);
                if (c is Button or ToggleSwitch && NameOf(c) is { } name) said.Add(name);
            }
        }

        foreach (var nav in new[] { NavItem.Library, NavItem.Downloads, NavItem.Settings })
        {
            s.Vm.Navigate(nav);
            await Until(() => ViewOf(s).DataContext == s.Vm.CurrentPage && !s.Vm.CurrentPage.IsLoading);
            await Settle(200);
            Collect(ViewOf(s));
        }
        // And every one of Settings' pages.
        foreach (var section in Enum.GetValues<SettingsSection>())
        {
            s.Vm.OpenSettings(section);
            await Until(() => s.Window.GetVisualDescendants().OfType<SettingsSectionView>().Any(v => ReferenceEquals(v.DataContext, s.Vm.CurrentPage) && v.SettingRows.Any()));
            await Settle(100);
            Collect(ViewOf(s));
        }
        Collect(s.Window.FindControl<Border>("DropOverlay")!);

        Assert.Contains("Install from a file", said);
        Assert.Contains("An app file (.msix or .appx) or a DanStore app list", said);
        Assert.Contains("Shared components", said);
        Assert.Contains("Desktop apps", said);
        var jargon = said.Distinct().Where(t => Jargon().IsMatch(t)).ToList();
        Assert.True(jargon.Count == 0, "Jargon on screen:\n" + string.Join("\n", jargon));
    }

    // ── 10. The same buttons look the same ─────────────────────────────

    private static object? Resource(string key) => Application.Current!.TryFindResource(key, out var value) ? value : null;

    [AvaloniaFact]
    public async Task Resume_shows_Play_and_trying_again_shows_the_circular_arrow_at_the_same_size_as_pause_and_cancel()
    {
        using var s = Open();
        using var hold = HoldInstalls(s);
        s.Vm.Navigate(NavItem.Downloads);
        var installing = s.Services.Installs.Enqueue(LocalPackage(s, "First app"));
        await Until(() => installing.State == JobState.Installing);
        // Only now: two apps added together take the one install slot in either order.
        var waiting = s.Services.Installs.Enqueue(LocalPackage(s, "Second app"));
        await Until(() => installing.State == JobState.Installing && waiting.State == JobState.Queued);
        s.Services.Installs.Pause(waiting);
        var failed = s.Services.Installs.Enqueue(new JobRequest { Title = "Gone", Kind = JobKind.LocalPackage, LocalPath = Path.Combine(s.Root, "missing.msix") });
        await Until(() => waiting.State == JobState.Paused && failed.IsFailed);

        Button ButtonFor(InstallJob job, string name) =>
            ViewOf(s).GetVisualDescendants().OfType<Button>().First(b => b.DataContext == job && NameOf(b) == name);
        PathIcon Shown(Button button) => button.GetVisualDescendants().OfType<PathIcon>().Single(i => i.IsVisible);
        await Until(() => ViewOf(s).GetVisualDescendants().OfType<Button>().Any(b => b.DataContext == failed && b.IsEffectivelyVisible));
        await Settle(200);

        var resume = ButtonFor(waiting, "Resume Second app");
        Assert.True(resume.IsEffectivelyVisible);
        Assert.Same(Resource("Icon.Play"), Shown(resume).Data);
        Assert.Equal("Resume", ToolTip.GetTip(resume));

        var retry = ButtonFor(failed, "Try Gone again");
        Assert.True(retry.IsEffectivelyVisible);
        Assert.Same(Resource("Icon.ArrowClockwise"), Shown(retry).Data);
        Assert.Equal("Try again", ToolTip.GetTip(retry));

        // The same size as on Updates and the app page: 12 px, and 11 for the cross.
        Assert.Equal(12, Shown(resume).Width);
        Assert.Equal(12, Shown(retry).Width);
        Assert.Equal(12, ButtonFor(waiting, "Pause Second app").GetVisualDescendants().OfType<PathIcon>().Single().Width);
        Assert.Equal(11, ButtonFor(waiting, "Cancel Second app").GetVisualDescendants().OfType<PathIcon>().Single().Width);
    }

    // ── 11. The paste-a-link hint ──────────────────────────────────────

    [AvaloniaFact]
    public async Task In_the_narrowest_window_the_paste_a_link_hint_fits_on_its_line()
    {
        using var s = OpenNarrowest();
        s.Vm.Navigate(NavItem.Downloads);
        TextBox? box = null;
        await Until(() => (box = ViewOf(s).FindControl<TextBox>("LinkBox")) is { Bounds.Width: > 0 });
        await Settle(300);

        var hint = box!.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == box!.Watermark && t.IsEffectivelyVisible);
        Assert.True(hint.IsEffectivelyVisible);
        // Too long for a narrower box, it would end in "…", never stop mid-word.
        Assert.Equal(TextTrimming.CharacterEllipsis, hint.TextTrimming);
        Assert.Single(hint.TextLayout.TextLines);
        Assert.False(EndsInEllipsis(hint), $"\"{hint.Text}\" doesn't fit in {hint.Bounds.Width:0} px");
        Assert.True(hint.TextLayout.WidthIncludingTrailingWhitespace <= hint.Bounds.Width + 0.5);
    }

    // ── Progress and versions say it all ───────────────────────────────

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_app_pages_progress_line_shows_its_size_speed_and_time_left_in_full(bool narrowest)
    {
        // It once read "Downloading 14.4 MB of 27.…" beside Pause.
        using var s = narrowest ? OpenNarrowest() : Open();
        UseWindowsFont(s);
        var view = await OpenPage(s, Details("9NBLGGH5R558", "Microsoft To Do: Lists, Tasks & Reminders", "Lists."));
        var page = (AppDetailsViewModel)view.DataContext!;
        // A paused job, so nothing moves its words on while the test reads them,
        // paused at once, while it waits behind the first.
        s.Services.Installs.Enqueue(LocalPackage(s, "Something else"));
        var job = s.Services.Installs.Enqueue(LocalPackage(s, "Microsoft To Do"));
        s.Services.Installs.Pause(job);
        await Until(() => job.State == JobState.Paused);
        var status = ProgressText.Downloading(15_099_494, 29_255_270, 1_363_149, TimeSpan.FromSeconds(10));
        page.Job = job;
        job.StatusText = status;

        TextBlock? line = null;
        await Until(() => (line = view.FindControl<TextBlock>("JobStatus")) is { IsEffectivelyVisible: true, Bounds.Width: > 0 } && line.Text?.Replace('\u00A0', ' ') == status);
        await Settle(200);
        Assert.EndsWith("10 s left", status);
        Assert.False(line!.TextLayout.TextLines.Any(l => l.HasCollapsed), $"cut short: {status}");
        Assert.InRange(line.TextLayout.TextLines.Count, 1, line.MaxLines);
        // No line starts with a unit torn from its number.
        var text = line.Text!;
        foreach (var l in line.TextLayout.TextLines.Skip(1))
            Assert.DoesNotMatch(@"^(B|KB|MB|GB|s|min|h)\b", text[l.FirstTextSourceIndex..]);
    }

    [AvaloniaFact]
    public async Task An_update_row_names_the_version_Windows_Update_installs_once_it_is_known()
    {
        using var s = Open();
        var installed = new InstalledApp { Id = "Microsoft.WindowsFeedbackHub_8wekyb3d8bbwe", Name = "Feedback Hub", Version = "1.2603.26301.0", Kind = InstalledKind.Package, FromStore = true };
        s.Services.State.Apps = [installed];
        s.Services.State.Updates = [new AppUpdate("9NBLGGH4R32N", "Feedback Hub", "Microsoft Corporation", null, "1.2603.26301.0", "2.2609.102.0", 0, false, installed)];
        s.Services.State.LastChecked = DateTime.Now;
        s.Vm.Navigate(NavItem.Updates);
        await Until(() => s.Vm.Updates.Items.Count == 1);
        var row = s.Vm.Updates.Items[0];
        // Before its plan is found, only the Store listing's version is known.
        Assert.Equal("1.2603.26301.0 → 2.2609.102.0", row.VersionText);

        var job = s.Services.Installs.Enqueue(LocalPackage(s, "Feedback Hub"));
        row.Job = job;
        job.Version = "1.2608.17301.0"; // what Windows Update offers this PC

        Assert.Equal("1.2603.26301.0 → 1.2608.17301.0", row.VersionText);
        await Until(() => ViewOf(s).GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "1.2603.26301.0 → 1.2608.17301.0" && t.IsEffectivelyVisible));
    }
}
