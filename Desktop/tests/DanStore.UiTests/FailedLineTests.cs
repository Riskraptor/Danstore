using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using DanStore.App.Services;
using DanStore.App.ViewModels;
using DanStore.App.Views;
using DanStore.Core;
using DanStore.Core.Downloads;
using DanStore.Core.Jobs;
using DanStore.Core.Settings;
using static DanStore.UiTests.AccessibilityTests;

namespace DanStore.UiTests;

/// <summary>
/// A failed download is one short red line, as in the Microsoft Store: the
/// headline, then Details for the rest, the error code and "Report this
/// problem". Notes in the corner and Windows notifications say the headline
/// too; screen readers still hear all of it.
/// </summary>
public sealed class FailedLineTests
{
    private const string Rest = "If it keeps happening, select Report this problem.";

    private const string Headline = "Something went wrong. Try again.";

    private static T Part<T>(Session s, InstallJob job, string name) where T : Control =>
        ViewOf(s).GetVisualDescendants().OfType<T>().First(c => c.DataContext == job && c.Name == name);

    private static InstallJob Claude(Session s) => s.Services.Installs.Jobs.First(j => j.Title == "Claude");

    private static async Task Click(Session s, Control control)
    {
        control.BringIntoView();
        await Settle(150);
        var point = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), s.Window)!.Value;
        s.Window.MouseMove(point);
        s.Window.MouseDown(point, MouseButton.Left);
        s.Window.MouseUp(point, MouseButton.Left);
        await Settle(150);
    }

    private static async Task Space(Session s)
    {
        s.Window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
        s.Window.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
        await Settle(120);
    }

    [AvaloniaFact]
    public async Task A_failure_is_one_red_line_and_Details_opens_and_closes_the_rest()
    {
        using var s = await ErrorShots.FailedUpdate(ThemeChoice.Light);
        var job = Claude(s);

        // Closed: the headline only, on one line, with all of it in the tooltip and for screen readers.
        var headline = Part<TextBlock>(s, job, "ErrorHeadline");
        Assert.True(headline.IsEffectivelyVisible);
        Assert.Equal(Headline, headline.Text);
        Assert.Equal(1, headline.MaxLines);
        Assert.Equal(TextTrimming.CharacterEllipsis, headline.TextTrimming);
        Assert.True(headline.Bounds.Height < 2 * headline.FontSize * 1.2, $"the headline is {headline.Bounds.Height} high");
        Assert.Equal(LocalFileProblem.Unexpected, ToolTip.GetTip(headline));
        Assert.Equal($"{LocalFileProblem.Unexpected} Error code 0x80004005", HelpOf(headline));
        Assert.Equal(AutomationLiveSetting.Assertive, ControlAutomationPeer.CreatePeerForElement(headline).GetLiveSetting());

        var details = Part<ToggleButton>(s, job, "ErrorMoreToggle");
        Assert.True(details.IsEffectivelyVisible);
        Assert.Equal("Details of the problem with Claude", NameOf(details));
        Assert.False(details.IsChecked);
        Assert.False(Part<Border>(s, job, "ErrorMoreBlock").IsEffectivelyVisible);
        Assert.False(Part<Button>(s, job, "ReportProblem").IsEffectivelyVisible);
        // Details sits right after the headline, on its line.
        Assert.True(Math.Abs(details.TranslatePoint(default, s.Window)!.Value.Y + details.Bounds.Height / 2
                             - (headline.TranslatePoint(default, s.Window)!.Value.Y + headline.Bounds.Height / 2)) < 4);

        // Open: the rest of the message, the code, and the report, in a grey block under it.
        await Click(s, details);
        Assert.True(job.ShowErrorMore);
        Assert.True(details.IsChecked);
        Assert.True(Part<Border>(s, job, "ErrorMoreBlock").IsEffectivelyVisible);
        Assert.Equal(Rest, Part<SelectableTextBlock>(s, job, "ErrorMore").Text);
        var code = Part<SelectableTextBlock>(s, job, "ErrorDetails");
        Assert.Equal("Error code 0x80004005", code.Text);
        // Inter would draw "0x8" as "0×8": the code is shown as it's written.
        Assert.Contains(code.FontFeatures!, f => f.Tag == "calt" && f.Value == 0);
        var report = Part<Button>(s, job, "ReportProblem");
        Assert.True(report.IsEffectivelyVisible);
        Assert.Equal("Report this problem with Claude", NameOf(report));
        Assert.True(report.TranslatePoint(default, s.Window)!.Value.Y > headline.TranslatePoint(default, s.Window)!.Value.Y);

        // Try again and Remove stay on the right, open or not.
        var again = ViewOf(s).GetVisualDescendants().OfType<Button>().First(b => b.DataContext == job && NameOf(b) == "Try Claude again");
        Assert.True(again.IsEffectivelyVisible);
        Assert.Equal("Try again", ToolTip.GetTip(again));
        Assert.Contains(ViewOf(s).GetVisualDescendants().OfType<Button>(), b => b.DataContext == job && NameOf(b) == "Remove Claude from the list" && b.IsEffectivelyVisible);
        Assert.True(again.TranslatePoint(default, s.Window)!.Value.X > report.TranslatePoint(default, s.Window)!.Value.X + report.Bounds.Width);

        // Selecting Details again closes it.
        await Click(s, details);
        Assert.False(job.ShowErrorMore);
        Assert.False(Part<Border>(s, job, "ErrorMoreBlock").IsEffectivelyVisible);
        Assert.False(Part<Button>(s, job, "ReportProblem").IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public async Task A_headline_too_long_for_its_line_can_be_read_in_full_with_Details_open()
    {
        using var s = await ErrorShots.FailedUpdate(ThemeChoice.Light);
        var job = Claude(s);
        job.Error = "Windows couldn't install Claude because the package Microsoft's servers sent for this PC's processor, language and version of Windows "
                    + "isn't the one the Store's catalog listed for it, even after DanStore downloaded it again twice to make sure.";
        s.Window.Width = 760;
        await Settle(300);
        var headline = Part<TextBlock>(s, job, "ErrorHeadline");
        var oneLine = headline.Bounds.Height;
        Assert.True(oneLine < 2 * headline.FontSize * 1.2, $"closed, the headline is {oneLine} high");

        // Open, it wraps: all of it is on screen, for keyboard and touch too, with Details still beside it.
        job.ShowErrorMore = true;
        await Settle(300);
        Assert.Equal(0, headline.MaxLines);
        Assert.Equal(TextWrapping.Wrap, headline.TextWrapping);
        Assert.Equal(TextTrimming.None, headline.TextTrimming);
        Assert.True(headline.Bounds.Height > 1.5 * oneLine, $"open, the headline is {headline.Bounds.Height} high");
        var details = Part<ToggleButton>(s, job, "ErrorMoreToggle");
        Assert.True(details.IsEffectivelyVisible);
        Assert.True(details.TranslatePoint(new Point(details.Bounds.Width, 0), s.Window)!.Value.X <= s.Window.Bounds.Width);

        // Closed again: one line.
        job.ShowErrorMore = false;
        await Settle(300);
        Assert.Equal(1, headline.MaxLines);
        Assert.True(headline.Bounds.Height < 1.5 * oneLine);
    }

    [AvaloniaFact]
    public async Task Details_opens_from_the_keyboard_and_Tab_goes_on_into_it()
    {
        using var s = await ErrorShots.FailedUpdate(ThemeChoice.Light);
        var job = Claude(s);
        var details = Part<ToggleButton>(s, job, "ErrorMoreToggle");
        Assert.True(details.Focusable && details.IsTabStop);

        details.Focus(NavigationMethod.Tab);
        await Space(s);
        Assert.True(job.ShowErrorMore);

        // Tab goes on into what it opened, and reaches the report before anything else in the row.
        var block = Part<Border>(s, job, "ErrorMoreBlock");
        var report = Part<Button>(s, job, "ReportProblem");
        for (var i = 0; i < 4 && Focused(s) != report; i++)
        {
            await Press(s, Key.Tab);
            Assert.True(Focused(s) is Visual v && block.IsVisualAncestorOf(v), $"Tab went to {Focused(s)} before the report");
        }
        Assert.Same(report, Focused(s));

        // Back on Details, Space closes it again.
        details.Focus(NavigationMethod.Tab);
        await Space(s);
        Assert.False(job.ShowErrorMore);
        Assert.False(block.IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public async Task Details_left_open_starts_closed_on_the_next_failure()
    {
        using var s = Open();
        s.Vm.Navigate(NavItem.Downloads);
        var missing = Path.Combine(s.Services.Paths.Root, "danstore-ui-missing-" + Guid.NewGuid().ToString("N")[..8] + ".msix");
        var job = s.Services.Installs.Enqueue(new JobRequest { Title = "Gone", Kind = JobKind.LocalPackage, LocalPath = missing });
        await Until(() => job.IsFailed && ViewOf(s).GetVisualDescendants().OfType<ToggleButton>().Any(b => b.DataContext == job && b.Name == "ErrorMoreToggle" && b.IsEffectivelyVisible));
        await Click(s, Part<ToggleButton>(s, job, "ErrorMoreToggle"));
        Assert.True(job.ShowErrorMore);

        // Try again: the file is still missing, so it fails once more.
        var tries = new List<JobState>();
        job.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(InstallJob.State)) tries.Add(job.State); };
        s.Services.Installs.Resume(job);
        await Until(() => tries.Count > 1 && job.IsFailed, 60);
        await Settle(200);
        Assert.False(job.ShowErrorMore);
        Assert.False(Part<Border>(s, job, "ErrorMoreBlock").IsEffectivelyVisible);
        Assert.True(Part<TextBlock>(s, job, "ErrorHeadline").IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public async Task A_failure_saved_by_DanStore_1_2_0_shows_todays_words()
    {
        var root = BrowsingUiTests.TempRoot();
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "jobs.json"), """
            {
              "jobs": [
                {
                  "request": { "productId": "9NT1R1C2HH7J", "title": "Claude", "kind": "Update" },
                  "state": "Failed",
                  "queuedAt": "2026-12-11T19:46:19",
                  "finishedAt": "2026-12-11T19:52:39",
                  "statusText": "Something unexpected stopped this. Select Retry. If it happens again, select Open log in Settings and send the log to us from danstore.kavangi.co.ke/contact.",
                  "error": "Something unexpected stopped this. Select Retry. If it happens again, select Open log in Settings and send the log to us from danstore.kavangi.co.ke/contact.",
                  "errorDetails": "Error code 0x80004005"
                }
              ]
            }
            """);
        var services = BrowsingUiTests.Services(root, BrowsingUiTests.ChartsStore());
        services.Installs.EnablePersistence(services.Paths.QueueFile);
        var vm = new MainViewModel(services);
        var window = new MainWindow { DataContext = vm, Width = 1100, Height = 560 };
        window.Show();
        using var s = new Session(window, vm, services, root);
        s.Vm.Navigate(NavItem.Downloads);
        InstallJob? job = null;
        await Until(() => (job = services.Installs.Jobs.FirstOrDefault()) is not null
                          && ViewOf(s).GetVisualDescendants().OfType<TextBlock>().Any(t => t.DataContext == job && t.Name == "ErrorHeadline" && t.IsEffectivelyVisible));

        Assert.Equal(LocalFileProblem.Unexpected, job!.Error);
        Assert.Equal(LocalFileProblem.Unexpected, job.StatusText);
        Assert.Equal("Error code 0x80004005", job.ErrorDetails);
        Assert.Equal(Headline, Part<TextBlock>(s, job, "ErrorHeadline").Text);
        Assert.DoesNotContain(ViewOf(s).GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text),
            t => t?.Contains("kavangi", StringComparison.Ordinal) == true || t?.Contains("Select Retry", StringComparison.Ordinal) == true);
    }

    [AvaloniaFact]
    public async Task A_note_about_a_failure_says_its_headline_and_screen_readers_hear_all_of_it()
    {
        using var s = Open();
        s.Vm.Toast(ToastKind.Error, "Couldn't update Claude", LocalFileProblem.Unexpected, "Details", () => { });
        var toast = s.Vm.Toasts.Last();
        Assert.Equal(Headline, toast.Message);
        Assert.Contains($"Couldn't update Claude. {LocalFileProblem.Unexpected}", s.Vm.UrgentAnnouncement, StringComparison.Ordinal);

        // Short details fit, so they stay.
        s.Vm.Toast(ToastKind.Error, "Couldn't update Claude", "Microsoft's servers are busy. Try again in a few minutes.", "Details", () => { });
        Assert.Equal("Microsoft's servers are busy. Try again in a few minutes.", s.Vm.Toasts.Last().Message);

        // A note with nowhere to go for the rest keeps all of it.
        s.Vm.Toast(ToastKind.Error, "Something went wrong", "DanStore kept running. If it keeps happening, report it from Settings.");
        Assert.Equal("DanStore kept running. If it keeps happening, report it from Settings.", s.Vm.Toasts.Last().Message);

        // A note about an app keeps the app's name whole, though it has a dot in it.
        const string river = "J. River Media Center";
        s.Vm.Toast(ToastKind.Error, $"Couldn't install {river}", $"Windows couldn't install {river}. Restart your PC, then try again, and if it fails again, get it from the publisher.", "Details", () => { }, river);
        Assert.Equal($"Windows couldn't install {river}.", s.Vm.Toasts.Last().Message);

        // A download that fails now: its note says the headline, as the line does.
        var missing = Path.Combine(s.Services.Paths.Root, "danstore-ui-missing-" + Guid.NewGuid().ToString("N")[..8] + ".msix");
        var gone = s.Services.Installs.Enqueue(new JobRequest { Title = "Gone", Kind = JobKind.LocalPackage, LocalPath = missing });
        await Until(() => gone.IsFailed && s.Vm.Toasts.Any(t => t.Title == "Couldn't install Gone"));
        Assert.Equal(ErrorText.Brief(gone.Error), s.Vm.Toasts.Last(t => t.Title == "Couldn't install Gone").Message);
    }

    [AvaloniaFact]
    public async Task A_Windows_notification_about_a_failure_says_its_headline()
    {
        using var s = await ErrorShots.FailedUpdate(ThemeChoice.Light);
        var note = BackgroundMode.Notification(Claude(s));
        Assert.NotNull(note);
        Assert.True(note.Value.IsError);
        Assert.Equal("Couldn't update Claude", note.Value.Title);
        Assert.Equal(Headline, note.Value.Message);
    }
}
