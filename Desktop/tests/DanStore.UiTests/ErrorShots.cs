using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using DanStore.App.ViewModels;
using DanStore.App.Views;
using DanStore.Core.Downloads;
using DanStore.Core.Jobs;
using DanStore.Core.Settings;
using static DanStore.UiTests.AccessibilityTests;

namespace DanStore.UiTests;

/// <summary>
/// Pictures of a failed download on the Downloads page, in light and dark: the
/// line as the owner saw it (an update stopped by something unexpected, with an
/// error code), closed and with Details open. They run with every test; set
/// DANSTORE_ERROR_SHOTS to a folder to keep the PNGs.
/// </summary>
public sealed class ErrorShots
{
    private static readonly string? Folder = Environment.GetEnvironmentVariable("DANSTORE_ERROR_SHOTS");

    private static async Task Save(Session s, string name)
    {
        await Settle(600);
        if (Folder is null) return;
        Directory.CreateDirectory(Folder);
        s.Window.CaptureRenderedFrame()?.Save(Path.Combine(Folder, name + ".png"));
    }

    /// <summary>The Downloads page with a failed update of Claude saved from last time, and a finished one under it.</summary>
    internal static async Task<Session> FailedUpdate(ThemeChoice theme)
    {
        var root = BrowsingUiTests.TempRoot();
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "jobs.json"), $$"""
            {
              "jobs": [
                {
                  "request": { "productId": "9NT1R1C2HH7J", "title": "Claude", "publisher": "Anthropic", "kind": "Update" },
                  "state": "Failed",
                  "queuedAt": "2026-12-11T19:46:19",
                  "finishedAt": "2026-12-11T19:52:39",
                  "version": "1.2.0",
                  "error": {{JsonSerializer.Serialize(LocalFileProblem.Unexpected)}},
                  "errorDetails": "Error code 0x80004005"
                },
                {
                  "request": { "productId": "9NT1R1C2HH7K", "title": "ChatGPT", "publisher": "OpenAI", "kind": "Update" },
                  "state": "Completed",
                  "queuedAt": "2026-12-11T19:46:20",
                  "finishedAt": "2026-12-11T19:48:02",
                  "version": "1.2025.350.0",
                  "statusText": "Updated"
                }
              ]
            }
            """);
        var services = BrowsingUiTests.Services(root, BrowsingUiTests.ChartsStore());
        services.Installs.EnablePersistence(services.Paths.QueueFile);
        services.Settings.Theme = theme;
        DanStore.App.App.ApplyTheme(theme);
        var vm = new MainViewModel(services);
        var window = new MainWindow { DataContext = vm, Width = 1100, Height = 560 };
        window.Show();
        var s = new Session(window, vm, services, root);
        s.Vm.Navigate(NavItem.Downloads);
        await Until(() => ViewOf(s).GetVisualDescendants().OfType<Border>().Count(b => b.Classes.Contains("row") && b.DataContext is InstallJob && b.IsEffectivelyVisible) == 2);
        await Settle(300);
        return s;
    }

    [AvaloniaTheory]
    [InlineData("light")]
    [InlineData("dark")]
    public async Task A_failed_update_on_the_Downloads_page(string look)
    {
        using var s = await FailedUpdate(look == "light" ? ThemeChoice.Light : ThemeChoice.Dark);
        await Save(s, "after-collapsed-" + look);

        // Details open: the rest of the message, the code and the report.
        var job = s.Services.Installs.Jobs.First(j => j.Title == "Claude");
        job.ShowErrorMore = true;
        await Until(() => ViewOf(s).GetVisualDescendants().OfType<Button>().Any(b => b.DataContext == job && b.Name == "ReportProblem" && b.IsEffectivelyVisible));
        await Save(s, "after-expanded-" + look);
    }
}
