using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using DanStore.App.Services;
using DanStore.App.ViewModels;
using DanStore.Core.Settings;
using DanStore.Core.Store;
using static DanStore.UiTests.AccessibilityTests;
using static DanStore.UiTests.MediaPreviewTests;

namespace DanStore.UiTests;

/// <summary>
/// Pictures of the app page's pictures row and the picture viewer: the viewer in light, dark
/// and a narrow window, while a picture loads, when it can't and offline; the row with its
/// arrows, and a long trailer title. They run with every test; set DANSTORE_MEDIA_SHOTS to a
/// folder to keep the PNGs.
/// </summary>
public sealed class MediaPreviewShots
{
    private static readonly string? Folder = Environment.GetEnvironmentVariable("DANSTORE_MEDIA_SHOTS");

    private static async Task Save(Session s, string name)
    {
        await Settle(500);
        if (Folder is null) return;
        Directory.CreateDirectory(Folder);
        s.Window.CaptureRenderedFrame()?.Save(Path.Combine(Folder, name + ".png"));
    }

    private static AppDetails Listing(Session s) =>
        LocalListing(s, "9NSHOTS000001", (1920, 1080), (1080, 2340), (1920, 1080), (1366, 768), (1920, 1080));

    [AvaloniaTheory]
    [InlineData("light", 1280, 820)]
    [InlineData("dark", 1280, 820)]
    [InlineData("narrow", 780, 600)]
    public async Task The_viewer(string look, double width, double height)
    {
        using var s = Open(look == "dark" ? ThemeChoice.Dark : ThemeChoice.Light, width, height);
        var (page, view) = await OpenPage(s, Listing(s));
        await Until(() => RowPictures(view).All(p => p.State == ImageState.Loaded));
        page.ShowScreenshotCommand.Execute(page.ScreenshotItems[1].Url);
        await Until(() => s.Vm.Lightbox is { IsLoading: false, HeldCount: > 0 });
        Assert.Equal("2 / 5", s.Vm.Lightbox!.Position);
        await Save(s, "viewer-" + look);
    }

    [AvaloniaFact]
    public async Task The_viewer_while_a_picture_loads_when_it_cant_and_offline()
    {
        using var s = Open(ThemeChoice.Dark);
        var server = ServePictures(s, 640, 360);
        server.HoldAbove = 500;
        var listing = WebListing("9NSHOTSWEB001", 4, 1920, 1080);
        var (page, view) = await OpenPage(s, listing);
        await Until(() => RowPictures(view).All(p => p.State == ImageState.Loaded));

        // The row's copy, stretched, with the quiet spinner over it.
        page.ShowScreenshotCommand.Execute(listing.Screenshots[0]);
        await Until(() => s.Window.FindControl<Control>("LightboxSpinner")!.IsEffectivelyVisible);
        await Save(s, "viewer-loading");

        // Can't be had: the row's copy stays, with the reason and Try again over it.
        server.Refused[listing.Screenshots[2]] = 0;
        server.Release.SetResult();
        s.Vm.Lightbox!.MoveTo(2);
        await Until(() => s.Vm.Lightbox!.HasProblem);
        await Save(s, "viewer-failed");

        // Offline, with nothing to show yet.
        s.Vm.ShowScreenshots([new ViewerPicture("https://store-images.s-microsoft.com/image/apps.9NSHOTSOFF01.0.png", 1920, 1080)], 0, "Contoso Paint");
        server.RefuseAll = true;
        s.Services.Internet.IsOnline = false;
        await Until(() => s.Vm.Lightbox!.HasProblem);
        await Save(s, "viewer-offline");
    }

    [AvaloniaFact]
    public async Task The_pictures_row()
    {
        using var s = Open();
        var listing = WithTrailers(s, "9NSHOTSROW001", LongTitle, "Launch trailer");
        listing = listing with { ScreenshotImages = LocalListing(s, "9NSHOTSROW001", Enumerable.Repeat((1920, 1080), 6).ToArray()).ScreenshotImages };
        listing = listing with { Screenshots = listing.ScreenshotImages.Select(i => i.Url).ToList() };
        var (_, view) = await OpenPage(s, listing);
        view.FindControl<StackPanel>("Gallery")!.BringIntoView();
        await Until(() => RowPictures(view).Take(4).All(p => p.State == ImageState.Loaded));
        // The long trailer title reads "Trailer 1"; the left arrow is faint at the start.
        await Save(s, "row-start");

        var forward = view.FindControl<Button>("GalleryForward")!;
        for (var i = 0; i < 10 && forward.IsEnabled; i++)
        {
            forward.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await Settle(100);
        }
        await Until(() => RowPictures(view).TakeLast(3).All(p => p.State == ImageState.Loaded));
        await Save(s, "row-end");

        // One picture: no arrows.
        (_, view) = await OpenPage(s, LocalListing(s, "9NSHOTSONE001", (1920, 1080)));
        view.FindControl<StackPanel>("Gallery")!.BringIntoView();
        await Until(() => RowPictures(view).All(p => p.State == ImageState.Loaded));
        await Save(s, "row-one-picture");
    }
}
