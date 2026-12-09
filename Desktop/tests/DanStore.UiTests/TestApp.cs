using Avalonia;
using Avalonia.Headless;

[assembly: AvaloniaTestApplication(typeof(DanStore.UiTests.TestApp))]

namespace DanStore.UiTests;

public static class TestApp
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<DanStore.App.App>()
            .UseSkia()
            .WithInterFont()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}
