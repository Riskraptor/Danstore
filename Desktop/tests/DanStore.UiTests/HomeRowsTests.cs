using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using DanStore.App.ViewModels;
using DanStore.Core.Store;

namespace DanStore.UiTests;

/// <summary>
/// Small things on Home. The Store's lists overlap, so Home doesn't open two
/// rows with the same apps ("Must-have free apps" and "Trending apps" both
/// start with WhatsApp, ChatGPT, Instagram…): apps a row above already shows
/// move to the end. And no text on a starter pack is cut off mid-line.
/// </summary>
public sealed class HomeRowsTests
{
    private static AppCard Card(string id) => new(id, "App " + id, null, null, null, null, "Free", 0, ProductKind.App, null, null, false);

    [Fact]
    public void Apps_a_row_above_already_shows_move_to_the_end_in_order()
    {
        var cards = new[] { Card("A"), Card("B"), Card("C"), Card("D"), Card("E") };
        Assert.Equal(["C", "E", "A", "B", "D"], AppRow.LeadWithNew(cards, new HashSet<string> { "A", "B", "D" }).Select(c => c.ProductId));
        // Nothing above, or nothing new: the Store's order stands.
        Assert.Same(cards, AppRow.LeadWithNew(cards, null));
        Assert.Equal(["A", "B", "C", "D", "E"], AppRow.LeadWithNew(cards, new HashSet<string> { "A", "B", "C", "D", "E" }).Select(c => c.ProductId));
    }

    [AvaloniaFact]
    public async Task Two_rows_from_overlapping_lists_open_with_different_apps()
    {
        // The pretend Store answers every row with the same ten apps.
        using var services = BrowsingUiTests.Services(BrowsingUiTests.TempRoot(), BrowsingUiTests.ChartsStore());
        var vm = new MainViewModel(services);
        vm.Home.OnActivated();
        await AccessibilityTests.Until(() => !vm.Home.IsLoading && vm.Home.Rows.Count == HomeFeed.Rows.Length);

        var first = vm.Home.Rows[0].Apps.Select(a => a.ProductId).ToList();
        var second = vm.Home.Rows[1].Apps.Select(a => a.ProductId).ToList();
        Assert.DoesNotContain(second[0], first.Take(AppRow.Lead));
        // Nothing is dropped: the same apps, in a different order.
        Assert.Equal(first.Order(), second.Order());
        // The first row keeps the Store's order.
        Assert.Equal(vm.Home.Rows[0].Source.Select(c => c.ProductId), first);
    }

    [AvaloniaTheory]
    [InlineData(1280)]
    [InlineData(1000)]
    public async Task Starter_pack_descriptions_are_never_cut_off_mid_line(double width)
    {
        // "Terminal, VS Code, PowerToys, Python and" used to stop there: the card
        // had room for one and a half lines, so the second was clipped, not ended with "…".
        using var s = AccessibilityTests.Open(width: width);
        // The app uses Windows' own font there (the tests otherwise use Inter, whose lines are shorter).
        if (OperatingSystem.IsWindows()) s.Window.FontFamily = new Avalonia.Media.FontFamily("Segoe UI");
        s.Vm.Home.OnActivated();
        TextBlock[] Descriptions() => s.Window.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.DataContext is StarterPack pack && t.Text == pack.Description && t.IsEffectivelyVisible).ToArray();
        await AccessibilityTests.Until(() => Descriptions().Length == HomeViewModel.Packs.Count);
        await AccessibilityTests.Settle(200);

        // Room for every line it may show, whatever the font (the line height is fixed).
        foreach (var text in Descriptions())
        {
            Assert.True(text.LineHeight > 0, "The description's line height should be fixed.");
            Assert.True(text.Bounds.Height + 0.5 >= text.MaxLines * text.LineHeight,
                $"\"{text.Text}\" needs {text.MaxLines * text.LineHeight:0} px for {text.MaxLines} lines but has {text.Bounds.Height:0} px");
        }
    }
}
