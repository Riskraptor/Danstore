using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using DanStore.App.Services;
using DanStore.App.ViewModels;
using DanStore.App.Views;
using DanStore.Core.Store;

namespace DanStore.UiTests;

/// <summary>
/// Hovering over an app shows a short card, like the Microsoft Store's: the
/// name, who makes it and a line or two about it, not the Store's whole
/// description of headings and bullet points.
/// </summary>
public sealed class HoverCardTests
{
    // Shaped like Instagram's real Store description.
    private const string Instagram =
        "Bringing you closer to the people and things you love. – Instagram from Meta.\r\n\r\n" +
        "Connect with friends, share what you're up to or see what's new from others all over the world.\r\n\r\n" +
        "Express yourself and connect with friends\r\n\r\n" +
        "* Post photos and videos to your feed that you want to show on your profile.\r\n" +
        "* Message your friends with Messenger. Share and connect over what you see on feed and Stories.";

    [Fact]
    public void The_summary_is_the_first_paragraph_not_the_whole_description()
    {
        Assert.Equal("Bringing you closer to the people and things you love. – Instagram from Meta.", Fmt.Teaser(Instagram));
        Assert.Null(Fmt.Teaser(null));
        Assert.Null(Fmt.Teaser(" \r\n \n"));
        // Bullets and stray spacing go.
        Assert.Equal("Post photos and videos to your feed", Fmt.Teaser("\n\n* Post photos   and videos\tto your feed\r\n* More"));
    }

    [Fact]
    public void A_long_first_paragraph_is_cut_between_words()
    {
        var text = string.Join(' ', Enumerable.Repeat("together", 40));
        var teaser = Fmt.Teaser(text)!;
        Assert.True(teaser.Length <= 100, teaser);
        Assert.EndsWith("together…", teaser);
        // One endless word is cut anyway.
        Assert.Equal(100, Fmt.Teaser(new string('x', 400))!.Length);
    }

    [AvaloniaFact]
    public async Task Hovering_a_tile_shows_a_short_card_not_the_whole_description()
    {
        var card = new AppCardViewModel(new AppCard("9NBLGGH5L9XT", "Instagram", "Instagram", null, 4.3, "1M", "Free", 0, ProductKind.App, "Social", Instagram, false));
        Assert.True(Application.Current!.TryFindResource("AppTile", out var found));
        var tile = (Button)((IDataTemplate)found!).Build(card)!;
        tile.DataContext = card;
        var window = new Window { Content = tile, Width = 400, Height = 400 };
        window.Show();
        try
        {
            ToolTip.SetIsOpen(tile, true);
            var tip = Assert.IsAssignableFrom<Control>(ToolTip.GetTip(tile));
            List<string?> Shown() => tip.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();
            await AccessibilityTests.Until(() => Shown().Count == 3);

            Assert.Equal(["Instagram", "Instagram · Social", "Bringing you closer to the people and things you love. – Instagram from Meta."], Shown());
            // However long the text, the card stays a few lines long.
            Assert.All(tip.GetVisualDescendants().OfType<TextBlock>(), t => Assert.InRange(t.MaxLines, 1, 3));
        }
        finally
        {
            ToolTip.SetIsOpen(tile, false);
            window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData("Free, lightweight, extensible code editor for building web, desktop, and mobile applications, using any programming language and framework, with debugging built in.")]
    [InlineData("Internationalization, accessibility, documentation, synchronization, administration, visualization, collaboration and troubleshooting.")]
    public async Task A_long_summary_ends_in_an_ellipsis_inside_the_card(string description)
    {
        // The card stopped at "…applications, using any" with no "…": a wrapped
        // line that breaks cleanly between words never gets one, so the summary
        // itself must be short enough to fit the lines the card gives it.
        var card = new AppCardViewModel(new AppCard("XP9KHM4BK9FZ7Q", "Visual Studio Code", "Microsoft Corporation", null, 4.3, "1M", "Free", 0, ProductKind.App, "Developer tools", description, false));
        Assert.True(Application.Current!.TryFindResource("AppHoverCard", out var found));
        var content = ((IDataTemplate)found!).Build(card)!;
        content.DataContext = card;
        // The card's words are no bigger than this; Windows' own font, as in the app.
        var window = new Window { Content = content, Width = 600, Height = 400, FontSize = 14 };
        if (OperatingSystem.IsWindows()) window.FontFamily = new Avalonia.Media.FontFamily("Segoe UI");
        window.Show();
        try
        {
            await AccessibilityTests.Settle(100);
            var summary = content.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == card.Teaser);
            Assert.EndsWith("…", card.Teaser);
            Assert.InRange(AppDetailsView.FullLineCount(summary), 1, summary.MaxLines);
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void A_card_without_a_description_has_no_summary()
    {
        var card = new AppCardViewModel(new AppCard("9NBLGGH5L9XT", "Instagram", null, null, null, null, "Free", 0, ProductKind.App, null, null, false));
        Assert.Null(card.Teaser);
        Assert.Equal("", card.Subtitle);
    }
}
