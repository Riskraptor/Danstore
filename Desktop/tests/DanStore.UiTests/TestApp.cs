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

/// <summary>
/// Pages ask the Store again by themselves after a dropped request (see
/// Connectivity.QuietRetries); the tests that take the pretend Store offline
/// mean a PC that is offline, so they get no such tries unless they ask.
/// </summary>
internal static class TestDefaults
{
#pragma warning disable CA2255 // a test assembly's own set-up
    [System.Runtime.CompilerServices.ModuleInitializer]
#pragma warning restore CA2255
    internal static void Set() => DanStore.App.Services.Connectivity.DefaultQuietRetries = [];
}
