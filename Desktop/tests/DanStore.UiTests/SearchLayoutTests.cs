using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using DanStore.App.Controls;
using DanStore.App.ViewModels;
using DanStore.App.Views;
using DanStore.Core.Settings;
using DanStore.Core.Store;
using static DanStore.UiTests.AccessibilityTests;

namespace DanStore.UiTests;

/// <summary>
/// Search results as tiles, like the Apps page and the Microsoft Store (the
/// default), or as a list: the switch, the choice kept as a setting, paging
/// and filters in both, icons fetched once at the size shown, and the
/// narrowest window. Against a pretend Store.
/// </summary>
public sealed class SearchLayoutTests
{
    private const string LongName = "Microsoft Visual C++ 2015-2022 Redistributable (x64) - 14.40.33810";

    private static readonly JsonArray Cards = (JsonArray)JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "sf-topfree.json")))!["Payload"]!["Cards"]!;

    /// <summary>The icon of result <paramref name="i"/>: an address that never answers, unless it is on disk already.</summary>
    private static string IconOf(int i) => $"https://example.invalid/icons/{i}.png";

    /// <summary>
    /// A page of search results <paramref name="first"/> onwards, made from the
    /// chart's apps, with a link to the next page when there is one.
    /// </summary>
    private static string Page(int first, int count, string? next = null, Func<int, string?>? name = null)
    {
        var results = new JsonArray();
        for (var i = first; i < first + count; i++)
        {
            var card = Cards[i % Cards.Count]!.DeepClone().AsObject();
            card["ProductId"] = $"9RESULT{i:D5}";
            card["Title"] = name?.Invoke(i) ?? card["Title"]!.GetValue<string>();
            card["Images"] = new JsonArray(new JsonObject { ["ImageType"] = "logo", ["Url"] = IconOf(i), ["Width"] = 300, ["Height"] = 300 });
            // Every fourth a game, every fifth paid.
            if (i % 4 == 0) card["TypeTag"] = "game";
            if (i % 5 == 0)
            {
                card["Price"] = 4.99;
                card["DisplayPrice"] = "$4.99";
            }
            results.Add(card);
        }
        var payload = new JsonObject { ["SearchResults"] = results };
        if (next is not null) payload["NextUri"] = $"/v9.0/search?market=US&query=chat&cursor={next}&locale=en-US";
        return new JsonObject { ["Payload"] = payload }.ToJsonString();
    }

    private static BrowsingUiTests.FakeStore Store(string first, string? second = null)
    {
        var store = new BrowsingUiTests.FakeStore();
        // Tried in order: the second page first.
        if (second is not null) store.Routes["cursor=page2"] = _ => Task.FromResult(second);
        store.Routes["/search?"] = _ => Task.FromResult(first);
        return store;
    }

    private static Session OpenWith(BrowsingUiTests.FakeStore store, string? root = null)
    {
        root ??= BrowsingUiTests.TempRoot();
        var services = BrowsingUiTests.Services(root, store);
        services.Settings.Theme = ThemeChoice.Light;
        DanStore.App.App.ApplyTheme(ThemeChoice.Light);
        var vm = new MainViewModel(services);
        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 820 };
        window.Show();
        return new Session(window, vm, services, root);
    }

    private static SearchView? ShownSearch(Session s) =>
        s.Window.GetVisualDescendants().OfType<SearchView>().FirstOrDefault(v => ReferenceEquals(v.DataContext, s.Vm.CurrentPage));

    private static async Task<SearchViewModel> Search(Session s, string words)
    {
        s.Vm.SearchText = words;
        s.Vm.SearchCommand.Execute(null);
        var search = Assert.IsType<SearchViewModel>(s.Vm.CurrentPage);
        await Until(() => !search.IsLoading && search.Results.Count > 0 && ShownSearch(s) is { Bounds.Width: > 0 });
        await Settle(300);
        return search;
    }

    private static ItemsControl Tiles(Session s) => ShownSearch(s)!.FindControl<ItemsControl>("ResultTiles")!;
    private static ItemsControl List(Session s) => ShownSearch(s)!.FindControl<ItemsControl>("ResultList")!;
    private static ItemsControl Shown(Session s, ResultsLayout layout) => layout == ResultsLayout.Tiles ? Tiles(s) : List(s);

    private static (RadioButton Tiles, RadioButton List) Switch(Session s)
    {
        var buttons = ShownSearch(s)!.FindControl<StackPanel>("LayoutSwitch")!.Children.OfType<RadioButton>().ToList();
        Assert.Equal(2, buttons.Count);
        return (buttons[0], buttons[1]);
    }

    private static async Task Click(Session s, Control control)
    {
        // Scrolled down the results, the header is out of view.
        control.BringIntoView();
        await Settle(100);
        var point = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), s.Window)!.Value;
        s.Window.MouseMove(point);
        s.Window.MouseDown(point, MouseButton.Left);
        s.Window.MouseUp(point, MouseButton.Left);
        await Settle(200);
    }

    /// <summary>The results shown in <paramref name="items"/> (the cards made so far, in order).</summary>
    private static List<AppCardViewModel> ShownCards(ItemsControl items) =>
        items.GetRealizedContainers().Select(c => c.DataContext).OfType<AppCardViewModel>().ToList();

    // ── Tiles first, and the choice is kept ────────────────────────────

    [AvaloniaFact]
    public async Task Results_show_as_tiles_until_the_list_is_chosen_and_the_choice_is_kept_for_the_next_search_and_the_next_start()
    {
        var root = BrowsingUiTests.TempRoot();
        var store = Store(Page(0, 10));
        using (var s = OpenWith(store, root))
        {
            Assert.Equal(ResultsLayout.Tiles, s.Services.Settings.SearchLayout);
            var chat = await Search(s, "chat");
            Assert.Equal(ResultsLayout.Tiles, chat.Layout);
            Assert.True(Tiles(s).IsEffectivelyVisible);
            Assert.Equal(chat.Results, ShownCards(Tiles(s)));
            Assert.True(Tiles(s).GetRealizedContainers().All(c => c.GetVisualDescendants().OfType<Button>().First().Classes.Contains("tile")));
            // Nothing is made behind the tiles.
            Assert.False(List(s).IsVisible);
            Assert.Equal(0, List(s).ItemCount);
            var (tiles, list) = Switch(s);
            Assert.True(tiles.IsChecked);
            Assert.False(list.IsChecked);

            // The list: the same results, one to a line, and saved at once.
            await Click(s, list);
            Assert.Equal(ResultsLayout.List, chat.Layout);
            Assert.True(list.IsChecked);
            Assert.False(tiles.IsChecked);
            Assert.True(List(s).IsEffectivelyVisible);
            Assert.False(Tiles(s).IsVisible);
            Assert.Equal(0, Tiles(s).ItemCount);
            Assert.Equal(chat.Results.Count, List(s).ItemCount);
            Assert.Equal(chat.Results.Take(ShownCards(List(s)).Count), ShownCards(List(s)));
            Assert.Equal(ResultsLayout.List, JsonFile.LoadSettings(s.Services.Paths).SearchLayout);

            // The next search shows a list too.
            var music = await Search(s, "music");
            Assert.NotSame(chat, music);
            Assert.Equal(ResultsLayout.List, music.Layout);
            Assert.True(List(s).IsEffectivelyVisible);
            Assert.True(Switch(s).List.IsChecked);

            // Tiles again there; going back, the first search follows.
            await Click(s, Switch(s).Tiles);
            Assert.Equal(ResultsLayout.Tiles, JsonFile.LoadSettings(s.Services.Paths).SearchLayout);
            s.Vm.GoBack();
            Assert.Same(chat, s.Vm.CurrentPage);
            await Until(() => ShownSearch(s) is { Bounds.Width: > 0 });
            Assert.Equal(ResultsLayout.Tiles, chat.Layout);
            Assert.True(Tiles(s).IsEffectivelyVisible);
            Assert.True(Switch(s).Tiles.IsChecked);

            await Click(s, Switch(s).List);
            Assert.Equal(ResultsLayout.List, JsonFile.LoadSettings(s.Services.Paths).SearchLayout);
        }

        // The next start remembers the list.
        using (var s = OpenWith(Store(Page(0, 10)), root))
        {
            Assert.Equal(ResultsLayout.List, s.Services.Settings.SearchLayout);
            var search = await Search(s, "chat");
            Assert.Equal(ResultsLayout.List, search.Layout);
            Assert.True(List(s).IsEffectivelyVisible);
            Assert.True(Switch(s).List.IsChecked);
        }
    }

    // ── Paging and filters ─────────────────────────────────────────────

    [AvaloniaTheory]
    [InlineData(ResultsLayout.Tiles)]
    [InlineData(ResultsLayout.List)]
    public async Task Both_views_load_the_next_page_near_the_end_and_follow_the_filters(ResultsLayout layout)
    {
        var store = Store(Page(0, 24, next: "page2"), Page(24, 24));
        using var s = OpenWith(store);
        s.Services.Settings.SearchLayout = layout;
        var search = await Search(s, "chat");
        var items = Shown(s, layout);
        Assert.True(items.IsEffectivelyVisible);

        // Scrolling down to the end brings the next page, once.
        var scroller = ShownSearch(s)!.FindControl<ScrollViewer>("Scroller")!;
        await Until(() =>
        {
            scroller.ScrollToEnd();
            return search.Results.Count == 48;
        });
        await Settle(300);
        Assert.False(search.CanLoadMore);
        Assert.Equal("48 results", search.CountText);
        Assert.Equal(1, store.Requests.Count(r => r.Contains("cursor=page2", StringComparison.Ordinal)));
        Assert.Equal(48, items.ItemCount);
        await Until(() =>
        {
            scroller.ScrollToEnd();
            return items.ContainerFromIndex(47) is { IsEffectivelyVisible: true };
        });

        // Games only: 12 of the 48, and the view shows just those.
        search.Filter = SearchFilter.Games;
        await Settle(200);
        Assert.Equal(12, search.Results.Count);
        Assert.All(search.Results, r => Assert.Equal(ProductKind.Game, r.Card.Kind));
        Assert.Equal("12 results", search.CountText);
        Assert.Equal(12, items.ItemCount);
        Assert.All(ShownCards(items), c => Assert.Contains(c, search.Results));

        // Free games: three of them cost money.
        search.FreeOnly = true;
        await Settle(200);
        Assert.Equal(9, search.Results.Count);
        Assert.Equal("9 results", search.CountText);
        Assert.Equal(9, items.ItemCount);
        Assert.All(ShownCards(items), c => Assert.True(c.Card.IsFree));

        search.Filter = SearchFilter.All;
        search.FreeOnly = false;
        await Settle(200);
        Assert.Equal(48, items.ItemCount);
    }

    // ── Icons ──────────────────────────────────────────────────────────

    [AvaloniaTheory]
    [InlineData(ResultsLayout.Tiles)]
    [InlineData(ResultsLayout.List)]
    public async Task Icons_fetched_while_typing_are_the_size_the_chosen_view_shows_and_no_other(ResultsLayout layout)
    {
        var store = Store(Page(0, 20));
        store.Routes["/autosuggest?"] = _ => Task.FromResult(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "sf-autosuggest.json")));
        var root = BrowsingUiTests.TempRoot();
        using var s = OpenWith(store, root);
        s.Services.Settings.SearchLayout = layout;
        var images = s.Services.Images;
        // The icons are on disk already (from an earlier visit), so no network is needed.
        using (var picture = new WriteableBitmap(new PixelSize(128, 128), new Vector(96, 96)))
        {
            for (var i = 0; i < 20; i++) picture.Save(images.CacheFile(IconOf(i)));
        }
        var width = SearchViewModel.IconWidth(layout);
        var other = SearchViewModel.IconWidth(layout == ResultsLayout.Tiles ? ResultsLayout.List : ResultsLayout.Tiles);
        Assert.NotEqual(width, other);
        var ahead = SearchViewModel.IconsAhead(layout);

        // Typing: the first icons are fetched ahead at the size the view shows them.
        s.Vm.SearchText = "chat";
        s.Vm.Suggestions.TextChanged("chat");
        await Until(() => Enumerable.Range(0, ahead).All(i => images.TryGetCached(IconOf(i), width) is not null));
        await Settle(200);
        Assert.Null(images.TryGetCached(IconOf(ahead), width));

        // Enter: the view asks for the same size, so nothing is fetched twice.
        var search = await Search(s, "chat");
        Assert.Equal(layout, search.Layout);
        var icons = Shown(s, layout).GetVisualDescendants().OfType<AppIcon>().ToList();
        Assert.NotEmpty(icons);
        Assert.All(icons, icon => Assert.Equal(width, icon.DecodeWidth));
        Assert.All(Enumerable.Range(0, 20), i => Assert.Null(images.TryGetCached(IconOf(i), other)));
    }

    // ── The narrowest window ───────────────────────────────────────────

    [AvaloniaFact]
    public async Task In_the_narrowest_window_result_tiles_sit_side_by_side_without_overlapping_and_long_names_end_in_an_ellipsis()
    {
        using var s = OpenWith(Store(Page(0, 12, name: i => i % 3 == 1 ? LongName : null)));
        s.Window.Width = s.Window.MinWidth;
        if (OperatingSystem.IsWindows()) s.Window.FontFamily = new FontFamily("Segoe UI");
        var search = await Search(s, "redistributable");
        var tiles = Tiles(s);
        Assert.True(tiles.IsEffectivelyVisible);
        Assert.Equal(12, tiles.ItemCount);

        // Every tile within the grid, none over another, the rows filled edge to edge
        // (give or take the pixel layout rounding adds to a tile's width).
        var boxes = tiles.GetRealizedContainers().Select(c => new Rect(c.TranslatePoint(default, tiles)!.Value, c.Bounds.Size)).ToList();
        Assert.Equal(12, boxes.Count);
        foreach (var box in boxes)
            Assert.True(box.X >= 0 && box.Right <= tiles.Bounds.Width + 1, $"a tile runs from {box.X:0} to {box.Right:0} in a grid {tiles.Bounds.Width:0} wide");
        for (var i = 0; i < boxes.Count; i++)
        for (var j = i + 1; j < boxes.Count; j++)
            Assert.False(boxes[i].Intersects(boxes[j]), $"tiles {i} and {j} overlap");
        var columns = boxes.Count(b => Math.Abs(b.Y - boxes[0].Y) < 1);
        Assert.InRange(columns, 2, 4);
        Assert.InRange(boxes.Take(columns).Max(b => b.Right), tiles.Bounds.Width - 1, tiles.Bounds.Width + 1);
        // Each tile fills its place in the grid (not the fixed width tiles have in Home's rows).
        foreach (var slot in tiles.GetRealizedContainers())
            Assert.Equal(slot.Bounds.Size, slot.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("tile")).Bounds.Size);

        // A long name fills its two lines and ends in "…", inside its tile (it once
        // stopped silently where the second line broke between words).
        var names = tiles.GetVisualDescendants().OfType<TextBlock>().Where(t => TextFold.GetText(t) == LongName).ToList();
        Assert.Equal(4, names.Count);
        foreach (var name in names)
        {
            var tile = name.GetVisualAncestors().OfType<Button>().First(b => b.Classes.Contains("tile"));
            Assert.EndsWith("…", name.Text);
            Assert.StartsWith(name.Text![..^1], LongName);
            Assert.Equal(2, name.TextLayout.TextLines.Count);
            Assert.False(name.TextLayout.TextLines.Any(l => l.HasCollapsed), $"\"{name.Text}\" doesn't fit in two lines");
            var box = new Rect(name.TranslatePoint(default, tile)!.Value, name.Bounds.Size);
            Assert.True(box.Right <= tile.Bounds.Width + 0.5, $"the name runs to {box.Right:0} in a tile {tile.Bounds.Width:0} wide");
        }
        // A short one is whole.
        var shortName = tiles.GetVisualDescendants().OfType<TextBlock>().First(t => TextFold.GetText(t) is { } n && n != LongName);
        Assert.Equal(TextFold.GetText(shortName), shortName.Text);

        // The filters, Free only and the switch all fit beside each other.
        var view = ShownSearch(s)!;
        var layoutSwitch = view.FindControl<StackPanel>("LayoutSwitch")!;
        var right = layoutSwitch.TranslatePoint(new Point(layoutSwitch.Bounds.Width, 0), tiles)!.Value.X;
        Assert.True(right <= tiles.Bounds.Width + 0.5, $"the switch runs to {right:0}, past the results' edge at {tiles.Bounds.Width:0}");

        // A wider window fits more columns.
        s.Window.Width = 1280;
        await Settle(300);
        var wide = tiles.GetRealizedContainers().Count(c => Math.Abs(c.Bounds.Top - tiles.ContainerFromIndex(0)!.Bounds.Top) < 1);
        Assert.True(wide > columns, $"{wide} columns in a wide window, {columns} in the narrowest");
        Assert.Equal(12, search.Results.Count);
    }

    // ── The switch and the keyboard ────────────────────────────────────

    [AvaloniaFact]
    public async Task The_view_switch_says_what_it_does_is_reached_with_Tab_and_the_arrow_keys_move_through_both_views()
    {
        using var s = OpenWith(Store(Page(0, 14)));
        var search = await Search(s, "chat");
        var (tiles, list) = Switch(s);
        Assert.Equal("Show as tiles", NameOf(tiles));
        Assert.Equal("Show as tiles", ToolTip.GetTip(tiles));
        Assert.Equal("Show as a list", NameOf(list));
        Assert.Equal("Show as a list", ToolTip.GetTip(list));
        Assert.True(Unnamed(ShownSearch(s)!).Count == 0, string.Join("\n", Unnamed(ShownSearch(s)!)));

        // Tab goes from Free only to the switch.
        var freeOnly = ShownSearch(s)!.GetVisualDescendants().OfType<ToggleSwitch>().Single(t => NameOf(t) == "Free only");
        Assert.True(freeOnly.Focus(NavigationMethod.Tab));
        await Press(s, Key.Tab);
        Assert.Same(tiles, Focused(s));
        await Press(s, Key.Tab);
        Assert.Same(list, Focused(s));
        // …and Enter chooses.
        await Press(s, Key.Enter);
        Assert.Equal(ResultsLayout.List, search.Layout);
        Assert.True(list.IsChecked);

        // In the list, Down goes to the next result.
        int At() => search.Results.IndexOf((AppCardViewModel)((Control)Focused(s)!).DataContext!);
        await Until(() => List(s).ContainerFromIndex(0) is { Bounds.Width: > 0 });
        Assert.True(ArrowKeys.FirstFocusable(List(s).ContainerFromIndex(0)!)!.Focus(NavigationMethod.Tab));
        var trail = new List<int> { At() };
        foreach (var key in new[] { Key.Down, Key.Down, Key.Up, Key.End, Key.Home })
        {
            await Press(s, key);
            trail.Add(At());
        }
        Assert.Equal([0, 1, 2, 1, search.Results.Count - 1, 0], trail);

        // In the tiles, Down keeps to the same column.
        await Click(s, tiles);
        Assert.Equal(ResultsLayout.Tiles, search.Layout);
        await Until(() => Tiles(s).ContainerFromIndex(0) is { Bounds.Width: > 0 });
        await Settle(200);
        var first = Tiles(s).ContainerFromIndex(0)!;
        var columns = Tiles(s).GetRealizedContainers().Count(c => Math.Abs(c.Bounds.Top - first.Bounds.Top) < 1);
        Assert.True(columns > 1);
        Assert.True(ArrowKeys.FirstFocusable(first)!.Focus(NavigationMethod.Tab));
        trail = [At()];
        foreach (var key in new[] { Key.Right, Key.Down, Key.Left, Key.Up })
        {
            await Press(s, key);
            trail.Add(At());
        }
        Assert.Equal([0, 1, columns + 1, columns, 0], trail);
    }
}
