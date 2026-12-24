using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using DanStore.App.Services;
using DanStore.App.ViewModels;
using DanStore.App.Views;
using DanStore.Core.Feedback;
using DanStore.Core.Sources;
using DanStore.Core.Store;
using static DanStore.UiTests.AccessibilityTests;

namespace DanStore.UiTests;

/// <summary>
/// Every page, and everything that opens over one, in the windows small laptop
/// screens leave room for: each button and box is whole, or can be scrolled to.
/// Set DANSTORE_SMALL_SHOTS to a folder to keep a picture of each.
/// </summary>
public sealed class SmallScreenTests
{
    private static readonly string? Folder = Environment.GetEnvironmentVariable("DANSTORE_SMALL_SHOTS");

    /// <summary>The window on the smallest screens in use: 1366 × 768 at 150% (what's left above the taskbar is 910 × 464).</summary>
    private static readonly Size Smallest = new(878, 432);

    /// <summary>The windows DanStore opens on common small screens, at Windows' sizes for text and apps.</summary>
    public static TheoryData<double, double> Windows => new()
    {
        { 1248, 640 }, // 1920 × 1080 at 150%, and 1280 × 720
        { 1061, 534 }, // 1366 × 768 at 125%
        { Smallest.Width, Smallest.Height },
    };

    private static Session OpenAt(double width, double height)
    {
        var s = Open(width: width, height: height);
        s.Window.MinWidth = s.Window.MinHeight = 0;
        (s.Window.Width, s.Window.Height) = (width, height);
        return s;
    }

    private static async Task Look(Session s, string name, List<string> problems)
    {
        await Settle(500);
        problems.AddRange(CutOff(s.Window).Concat(Covered(s.Window)).Select(p => $"{name}: {p}"));
        if (Folder is null) return;
        Directory.CreateDirectory(Folder);
        s.Window.SavePicture(Path.Combine(Folder, $"{s.Window.Width:0}x{s.Window.Height:0}-{name}.png"));
    }

    /// <summary>
    /// The buttons and boxes part of which can't be seen: past the window's edge, or
    /// clipped by what they're in. What a page scrolls to isn't cut off.
    /// </summary>
    private static IEnumerable<string> CutOff(Window window)
    {
        foreach (var control in window.GetVisualDescendants().OfType<Control>())
        {
            if (control is not (Button or TextBox or ComboBox or ToggleSwitch) || !control.IsEffectivelyVisible || control.Bounds.Width < 1) continue;
            // A box's own parts (its clear button) come with it.
            if (control.GetVisualAncestors().OfType<Control>().Any(a => a is TextBox or ScrollBar or ComboBox)) continue;
            bool across = true, down = true;
            foreach (var around in control.GetVisualAncestors().OfType<Control>())
            {
                if (around is ScrollContentPresenter scroller)
                {
                    across &= !scroller.CanHorizontallyScroll;
                    down &= !scroller.CanVerticallyScroll;
                }
                if (!around.ClipToBounds && around != window) continue;
                if (control.TransformToVisual(around) is not { } to) break;
                var box = new Rect(control.Bounds.Size).TransformToAABB(to);
                var room = new Rect(around.Bounds.Size);
                if ((across && (box.Left < room.Left - 4 || box.Right > room.Right + 4)) || (down && (box.Top < room.Top - 4 || box.Bottom > room.Bottom + 4)))
                {
                    var name = control.Name ?? NameOf(control) ?? (control as ContentControl)?.Content?.ToString();
                    yield return $"{control.GetType().Name} \"{name}\" at {box} is outside {around.GetType().Name} {around.Name} ({room.Width:0} × {room.Height:0})";
                    break;
                }
            }
        }
    }

    /// <summary>The side buttons that sit on another one, and the words of the maker's card that run under its picture or button.</summary>
    private static IEnumerable<string> Covered(Window window)
    {
        Rect? Box(Visual visual) => visual.TransformToVisual(window) is { } to ? new Rect(visual.Bounds.Size).TransformToAABB(to) : null;
        var shown = window.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible && c.Bounds.Width > 0).ToList();
        var side = shown.OfType<Button>().Where(b => b.Classes.Contains("nav")).ToList();
        for (var i = 1; i < side.Count; i++)
            if (Box(side[i - 1]) is { } above && Box(side[i]) is { } below && above.Bottom > below.Top + 1)
                yield return $"the side button \"{NameOf(side[i])}\" at {below} covers \"{NameOf(side[i - 1])}\" at {above}";
        foreach (var words in shown.OfType<TextBlock>().Where(t => t.Name is "SpotlightTitle" or "SpotlightSigned"))
        {
            var card = words.GetVisualAncestors().OfType<Button>().First();
            foreach (var other in card.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible && (c is Button || c.Classes.Contains("shot"))))
                if (Box(words) is { } text && Box(other) is { } box && text.Intersect(box) is { Width: > 1, Height: > 1 })
                    yield return $"\"{words.Text}\" at {text} runs under the {other.GetType().Name} at {box}";
        }
    }

    [AvaloniaTheory, MemberData(nameof(Windows))]
    public async Task Every_page_is_whole_in_a_small_screens_window(double width, double height)
    {
        using var s = OpenAt(width, height);
        var problems = new List<string>();
        s.Vm.Home.OnActivated();
        await Until(() => s.Vm.Home.Rows.Count > 0);
        s.Vm.Home.MakerApps.Add(new MakerSpotlight(new PackageCardViewModel(new PackageInfo
        {
            Ref = new PackageRef("danstore", "dannex"), Name = "Dannex Download Manager", Version = "2.4.5",
            Summary = "A fast download manager with torrents, video downloads and a built-in player.",
        }), "https://example.com/shot.png"));
        s.Vm.Home.HasMakerApps = true;
        await Look(s, "home", problems);
        foreach (var page in new[] { NavItem.Apps, NavItem.Games, NavItem.Library, NavItem.Updates, NavItem.Downloads, NavItem.Settings })
        {
            s.Vm.Navigate(page);
            await Look(s, page.ToString().ToLowerInvariant(), problems);
        }
        foreach (var section in Enum.GetValues<SettingsSection>())
        {
            s.Vm.NavigateTo(new SettingsSectionViewModel(s.Vm, s.Vm.Settings, section));
            await Look(s, $"settings-{section}".ToLowerInvariant(), problems);
        }
        var details = StorefrontClient.ParseProduct(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "sf-product-halo-infinite.json")))!;
        s.Vm.NavigateTo(new AppDetailsViewModel(s.Vm, details.ProductId, null) { Details = details });
        await Look(s, "app", problems);
        s.Vm.NavigateTo(new PackageDetailsViewModel(s.Vm, new PackageInfo { Ref = new PackageRef("winget", "VideoLAN.VLC"), Name = "VLC media player", Version = "3.0.21", Summary = "A media player." }));
        await Look(s, "package", problems);
        s.Vm.NavigateTo(new SearchViewModel(s.Vm, "music"));
        await Look(s, "search", problems);
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [AvaloniaTheory, MemberData(nameof(Windows))]
    public async Task What_opens_over_a_page_fits_a_small_screens_window(double width, double height)
    {
        using var s = OpenAt(width, height);
        var problems = new List<string>();
        // A long list of apps to put back, as "Install all" asks about.
        var names = string.Join(", ", Enumerable.Range(1, 120).Select(i => $"Some longer app name {i}"));
        var answer = s.Vm.ConfirmAsync("Install 120 apps from this list?", names, "Install all");
        await Look(s, "question", problems);
        s.Vm.Dialog = null;
        s.Vm.OpenFeedback(FeedbackKind.Problem, new FeedbackPrefill());
        await Look(s, "feedback", problems);
        s.Vm.Feedback = null;
        s.Vm.ShowScreenshots(["https://example.com/1.png", "https://example.com/2.png", "https://example.com/3.png"], 1);
        await Look(s, "pictures", problems);
        s.Vm.Lightbox = null;
        s.Vm.Toast(ToastKind.Info, "Updating 2 apps", "You can keep using your PC.");
        s.Vm.Toast(ToastKind.Error, "Couldn't update Feedback Hub", "The download server didn't answer in time. Check your connection, then try again.");
        s.Vm.Toast(ToastKind.Success, "Spotify is up to date", "Version 1.2.3 is the newest for this PC.");
        await Look(s, "notes", problems);
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }
}
