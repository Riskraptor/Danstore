using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using DanStore.App.Controls;
using DanStore.App.Platform;
using DanStore.App.Services;
using DanStore.App.ViewModels;
using DanStore.App.Views;
using DanStore.Core;
using DanStore.Core.Feedback;
using DanStore.Core.Jobs;
using DanStore.Core.Settings;
using DanStore.Core.Store;
using static DanStore.UiTests.AccessibilityTests;
using static DanStore.UiTests.LayoutPolishTests;

namespace DanStore.UiTests;

/// <summary>
/// Reporting an app or a problem, and suggesting an app or an idea, from
/// where each comes up: an app's page, a failed download, Settings and a
/// search that found nothing. The form goes over the window like a dialog,
/// and a report that can't go now goes later. Set DANSTORE_SHOTS to a folder
/// to keep pictures of the form.
/// </summary>
public sealed class FeedbackUiTests
{
    private static readonly string? ShotsFolder = Environment.GetEnvironmentVariable("DANSTORE_SHOTS");

    private const string Accepted = """{"ok":true,"grouped":false}""";

    private static Session OpenWith(BrowsingUiTests.FakeStore store, ThemeChoice theme = ThemeChoice.Light, TimeProvider? time = null)
    {
        var root = BrowsingUiTests.TempRoot();
        var services = new AppServices(new AppPaths(root), new SimulatedPlatform(), http: new DanStore.Core.Store.StoreHttp(store), time: time);
        services.Settings.Theme = theme;
        DanStore.App.App.ApplyTheme(theme);
        var vm = new MainViewModel(services);
        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 820 };
        window.Show();
        return new Session(window, vm, services, root);
    }

    /// <summary>Opens a failed line's Details, where "Report this problem" is.</summary>
    private static async Task OpenDetails(Session s, InstallJob job)
    {
        Avalonia.Controls.Primitives.ToggleButton? details = null;
        await Until(() => (details = ViewOf(s).GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>()
            .FirstOrDefault(b => b.DataContext == job && b.Name == "ErrorMoreToggle")) is { IsEffectivelyVisible: true });
        await Click(s, details!);
        await Until(() => job.ShowErrorMore);
    }

    /// <summary>
    /// A click where the control is on screen, as a person would: looking first.
    /// Sections that arrive late (an app's reviews and related apps) push what's
    /// under them down, on a slow machine after it was scrolled into view, so the
    /// press waits until the control is the thing under the pointer.
    /// <para>
    /// Avalonia's headless move, press and release each run the UI thread's waiting
    /// work first, so a section can still land between the look and the press, or
    /// between the press and the release, and the click meets nothing. When
    /// <paramref name="worked"/> says what the click does, a click that missed is
    /// tried again, as a person whose click did nothing would.
    /// </para>
    /// </summary>
    private static async Task Click(Session s, Control control, Func<bool>? worked = null)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (true)
        {
            await Settle(150);
            control.BringIntoView();
            s.Window.UpdateLayout();
            if (control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), s.Window) is { } point
                && s.Window.InputHitTest(point) is Visual hit && (hit == control || hit.GetVisualAncestors().Contains(control)))
            {
                s.Window.MouseMove(point);
                s.Window.MouseDown(point, MouseButton.Left);
                s.Window.MouseUp(point, MouseButton.Left);
                if (worked is null) break;
                var looked = DateTime.UtcNow.AddSeconds(2);
                while (!worked() && DateTime.UtcNow < looked) await Settle(50);
                if (worked()) break;
            }
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException($"After 30 s, a click on {control.Name ?? control.GetType().Name} still hadn't landed");
        }
        await Settle(150);
    }

    /// <summary>A click on something that opens the feedback form.</summary>
    private static Task ClickToOpenForm(Session s, Control control) => Click(s, control, () => s.Vm.Feedback is not null);

    /// <summary>The form on screen, once it is laid out.</summary>
    private static async Task<FeedbackView> Form(Session s)
    {
        FeedbackView? view = null;
        await Until(() => (view = s.Window.GetVisualDescendants().OfType<FeedbackView>().FirstOrDefault(v => v.DataContext is not null)) is { IsEffectivelyVisible: true, Bounds.Width: > 0 });
        await Settle(150);
        return view!;
    }

    private static T Named<T>(Control view, string name) where T : Control =>
        view.GetVisualDescendants().OfType<T>().First(c => c.Name == name);

    private static bool Shows(Control view, string text) =>
        view.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible && t.Text == text);

    private static async Task Shot(Session s, string name)
    {
        await Settle(400);
        if (ShotsFolder is null) return;
        Directory.CreateDirectory(ShotsFolder);
        s.Window.CaptureRenderedFrame()?.Save(Path.Combine(ShotsFolder, name + ".png"));
    }

    /// <summary>The reports the pretend site was sent.</summary>
    private static List<JsonElement> Reports(BrowsingUiTests.FakeStore store) =>
        store.Posted.Where(b => b.Contains("\"reportId\"", StringComparison.Ordinal)).Select(b => JsonDocument.Parse(b).RootElement).ToList();

    // ── An app's page ───────────────────────────────────────────────────

    /// <summary>
    /// What a slow machine did to the test below (CI, December 2026): the reviews and
    /// related apps came just after the link was scrolled into view and pushed it out
    /// of sight, so the click met nothing. Here a tall section lands mid-click.
    /// </summary>
    [AvaloniaFact]
    public async Task A_link_pushed_down_while_the_click_waits_is_still_the_one_clicked()
    {
        using var s = OpenWith(BrowsingUiTests.ChartsStore());
        var page = await OpenPage(s, Details("9NBLGGH5R558", "Microsoft To Do", "Lists for every day."));
        var link = Named<Button>(page, "ReportLink");
        var parent = (Panel)link.Parent!;
        _ = Task.Delay(50).ContinueWith(_ => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            parent.Children.Insert(parent.Children.IndexOf(link), new Border { Height = 1500 })));
        await Click(s, link);
        await Until(() => s.Vm.Feedback is not null, 5);
        Assert.Equal(FeedbackKind.AppReport, s.Vm.Feedback!.Kind);
    }

    [AvaloniaTheory]
    [InlineData(ThemeChoice.Light)]
    [InlineData(ThemeChoice.Dark)]
    public async Task Report_this_app_opens_prefilled_dialog_with_reasons(ThemeChoice theme)
    {
        using var s = OpenWith(BrowsingUiTests.ChartsStore(), theme);
        var page = await OpenPage(s, Details("9NBLGGH5R558", "Microsoft To Do", "Lists for every day."));
        var link = Named<Button>(page, "ReportLink");

        await ClickToOpenForm(s, link);
        await Until(() => s.Vm.Feedback is not null);
        var form = s.Vm.Feedback!;
        Assert.Equal(FeedbackKind.AppReport, form.Kind);
        Assert.Equal("Report this app", form.Title);
        Assert.Equal("9NBLGGH5R558", form.ProductId);
        Assert.Equal("Microsoft To Do", form.AppName);
        Assert.Equal(["It won't install", "The information is wrong", "It looks harmful or fake", "Something else"], form.Reasons.Select(r => r.Label));
        Assert.Null(form.SelectedReason);
        Assert.False(form.IncludeLog);

        // Over the window, which screen readers can't reach behind it; the form says which app it's about.
        var view = await Form(s);
        Assert.True(s.Window.FindControl<InertGrid>("Shell")!.IsInert);
        Assert.True(Shows(view, "Report this app"));
        Assert.Contains(view.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text?.Contains("Microsoft To Do", StringComparison.Ordinal) == true);
        var reasons = view.GetVisualDescendants().OfType<RadioButton>().Where(r => r.IsEffectivelyVisible).ToList();
        Assert.Equal(form.Reasons.Select(r => r.Label), reasons.Select(r => NameOf(r)));
        Assert.Equal("Your email (only if you'd like a reply)", NameOf(Named<TextBox>(view, "FeedbackContact")));
        Assert.Empty(Unnamed(view));

        // The focus is in the form, and Tab goes round it.
        await Until(() => Focused(s) is Visual v && v.GetVisualAncestors().Contains(view));
        for (var i = 0; i < 12; i++)
        {
            await Press(s, Key.Tab);
            Assert.True(Focused(s) is Visual v && v.GetVisualAncestors().Contains(view), $"Tab left the form for {Focused(s)}");
        }
        await Shot(s, $"report-this-app-{(theme == ThemeChoice.Dark ? "dark" : "light")}");

        // Escape closes it, and the focus goes back to the link.
        await Press(s, Key.Escape);
        await Until(() => s.Vm.Feedback is null);
        await Until(() => ReferenceEquals(Focused(s), link));
        Assert.False(s.Window.FindControl<InertGrid>("Shell")!.IsInert);
    }

    [AvaloniaFact]
    public async Task Send_is_disabled_until_message_and_reason()
    {
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("en-US");
        try
        {
            await SendIsDisabledUntilMessageAndReason();
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = culture;
        }
    }

    private static async Task SendIsDisabledUntilMessageAndReason()
    {
        var store = BrowsingUiTests.ChartsStore();
        store.Routes["/api/feedback"] = _ => Task.FromResult(Accepted);
        using var s = OpenWith(store);
        s.Vm.OpenFeedback(FeedbackKind.AppReport, new FeedbackPrefill("9NBLGGH5R558", "Microsoft To Do"));
        var form = s.Vm.Feedback!;
        var view = await Form(s);
        var send = Named<Button>(view, "FeedbackSend");
        var message = Named<TextBox>(view, "FeedbackMessage");
        const string atLeast = "Please write at least 10 characters.";
        Assert.False(send.IsEffectivelyEnabled);
        Assert.False(Shows(view, atLeast));

        // Nine letters aren't enough, and it says so next to the count; ten are, with a reason.
        message.Text = "Too short";
        await Settle(50);
        Assert.Equal("9 / 4,000", form.CountText);
        Assert.True(Shows(view, "9 / 4,000"));
        Assert.True(Shows(view, atLeast));
        Assert.False(send.IsEffectivelyEnabled);
        await Shot(s, "message-too-short");
        message.Text = "  It never finishes installing.  ";
        await Settle(50);
        Assert.False(Shows(view, atLeast));
        Assert.False(send.IsEffectivelyEnabled);

        var wontInstall = view.GetVisualDescendants().OfType<RadioButton>().First(r => NameOf(r) == "It won't install");
        await Click(s, wontInstall);
        Assert.Equal(FeedbackReason.WontInstall, form.SelectedReason);
        Assert.True(send.IsEffectivelyEnabled);

        // Spaces don't count.
        message.Text = "             ";
        await Settle(50);
        Assert.False(send.IsEffectivelyEnabled);
        Assert.False(Shows(view, atLeast));

        // A line break counts once, as the site counts it, and nothing typed is cut off.
        var lines = string.Join("\r\n", Enumerable.Repeat("abcdefghi", 400));
        message.Text = "";
        message.Focus();
        s.Window.KeyTextInput(lines);
        await Settle(50);
        Assert.Equal(lines, message.Text);
        Assert.Equal("3,999 / 4,000", form.CountText);
        Assert.True(send.IsEffectivelyEnabled);
        // Past 4,000 it says so, as the site does, and Send waits.
        s.Window.KeyTextInput("\r\nab");
        await Settle(50);
        Assert.Equal(lines + "\r\nab", message.Text);
        Assert.Equal("4,002 / 4,000", form.CountText);
        Assert.True(Shows(view, "Please keep your message under 4,000 characters (you have 4,002)."));
        Assert.False(send.IsEffectivelyEnabled);
        await Shot(s, "message-over-4000");

        message.Text = "It never finishes installing.";
        await Settle(50);
        Assert.False(Shows(view, "Please keep your message under 4,000 characters (you have 4,002)."));

        // Sent: the form closes with thanks, and the site got the report.
        await Click(s, send);
        await Until(() => s.Vm.Feedback is null);
        Assert.Contains(s.Vm.Toasts, t => t.Title == "Thanks, your message is on its way.");
        var report = Assert.Single(Reports(store));
        Assert.Equal("app-report", report.GetProperty("kind").GetString());
        Assert.Equal("wont-install", report.GetProperty("reason").GetString());
        Assert.Equal("9NBLGGH5R558", report.GetProperty("productId").GetString());
        Assert.Equal("Microsoft To Do", report.GetProperty("appName").GetString());
        Assert.Equal("It never finishes installing.", report.GetProperty("message").GetString());
        Assert.False(report.TryGetProperty("log", out _));
        Assert.Equal(0, s.Services.FeedbackOutbox.Pending);

        // A problem needs no reason; a suggested app needs its name.
        s.Vm.OpenFeedback(FeedbackKind.Problem, new FeedbackPrefill());
        s.Vm.Feedback!.Message = "The window went blank.";
        Assert.True(s.Vm.Feedback.SendCommand.CanExecute(null));
        s.Vm.Feedback.CancelCommand.Execute(null);
        Assert.Null(s.Vm.Feedback);

        s.Vm.OpenFeedback(FeedbackKind.AppSuggestion, new FeedbackPrefill());
        s.Vm.Feedback!.Message = "It's the best notes app there is.";
        Assert.False(s.Vm.Feedback.SendCommand.CanExecute(null));
        s.Vm.Feedback.AppName = "Obsidian";
        Assert.True(s.Vm.Feedback.SendCommand.CanExecute(null));
    }

    // ── A failed download ───────────────────────────────────────────────

    [AvaloniaFact]
    public async Task Failed_download_offers_report_with_error_and_log_ticked()
    {
        var store = BrowsingUiTests.ChartsStore();
        store.Routes["/api/feedback"] = _ => Task.FromResult(Accepted);
        using var s = OpenWith(store);
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Directory.CreateDirectory(s.Root);
        File.AppendAllText(s.Services.Paths.LogFile, $"2026-12-10 09:00:00.000 INFO Saved {profile}{Path.DirectorySeparatorChar}Downloads{Path.DirectorySeparatorChar}list.json{Environment.NewLine}");
        s.Vm.Navigate(NavItem.Downloads);
        // In the profile folder, as the error says where it looked.
        var missing = Path.Combine(profile, "danstore-ui-missing-" + Guid.NewGuid().ToString("N")[..8] + ".msix");
        var gone = s.Services.Installs.Enqueue(new JobRequest { Title = "Gone", ProductId = "9NBLGGH5R558", Kind = JobKind.LocalPackage, LocalPath = missing });
        await Until(() => gone.IsFailed);

        // The report is under Details, with the rest of what went wrong.
        await OpenDetails(s, gone);
        Button? report = null;
        await Until(() => (report = ViewOf(s).GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.DataContext == gone && b.Name == "ReportProblem")) is { IsEffectivelyVisible: true });
        Assert.Equal("Report this problem with Gone", NameOf(report!));
        await ClickToOpenForm(s, report!);
        await Until(() => s.Vm.Feedback is not null);

        // A Store app's: reported as that app, as it won't install.
        var form = s.Vm.Feedback!;
        Assert.Equal(FeedbackKind.AppReport, form.Kind);
        Assert.Equal("Report this app", form.Title);
        Assert.Equal(FeedbackReason.WontInstall, form.SelectedReason);
        Assert.Equal("Gone", form.AppName);
        Assert.Equal("9NBLGGH5R558", form.ProductId);
        // The error as the job says it, without this PC's profile folder.
        Assert.Contains(profile, gone.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(FeedbackLog.HideUser(gone.Error), form.ErrorText);
        Assert.DoesNotContain(profile, form.ErrorText, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(FeedbackLog.HideUser(gone.ErrorDetails), form.ErrorCode);
        Assert.True(form.IncludeLog);

        // What goes with it, shown as it will be sent: the error, and the log without this PC's profile folder.
        var view = await Form(s);
        Assert.True(view.GetVisualDescendants().OfType<RadioButton>().Single(r => NameOf(r) == "It won't install").IsChecked);
        var includeLog = Named<CheckBox>(view, "FeedbackIncludeLog");
        Assert.True(includeLog.IsChecked);
        Assert.Equal("Include technical details", includeLog.Content);
        const string about = "A short note of what DanStore did just before the problem. It helps us find the cause. Your Windows user name is removed.";
        Assert.Equal(about, Avalonia.Automation.AutomationProperties.GetHelpText(includeLog));
        Assert.True(Shows(view, about));
        Assert.True(Shows(view, form.ErrorText!));
        Assert.True(Shows(view, "We'll send this error along with your message so we can see what happened."));
        Assert.True(Shows(view, "This goes to the DanStore team, along with which versions of DanStore and Windows you use."));
        var showLog = Named<Button>(view, "FeedbackShowLog");
        Assert.Equal("What will be sent", NameOf(showLog));
        Assert.True(Shows(view, "What will be sent"));
        await Click(s, showLog);
        var preview = Named<TextBox>(view, "FeedbackLogPreview");
        Assert.True(preview.IsEffectivelyVisible);
        Assert.True(preview.IsReadOnly);
        Assert.Equal(form.LogPreview, preview.Text);
        Assert.Contains(@"%USERPROFILE%", form.LogPreview);
        Assert.DoesNotContain(profile, form.LogPreview, StringComparison.OrdinalIgnoreCase);

        // Over the notes, as a dialog is: a note that comes while it's written never covers Send.
        form.Message = "It stopped after the download finished.";
        if (!s.Vm.Toasts.Any(t => t.Title == "Couldn't install Gone")) s.Vm.Toast(ToastKind.Error, "Couldn't install Gone", gone.Error);
        await Settle(300);
        var send = Named<Button>(view, "FeedbackSend");
        Assert.True(send.IsEffectivelyEnabled);
        foreach (var x in new[] { 2.0, send.Bounds.Width / 2, send.Bounds.Width - 2 })
        {
            var at = send.TranslatePoint(new Point(x, send.Bounds.Height / 2), s.Window)!.Value;
            var hit = s.Window.InputHitTest(at) as Visual;
            Assert.True(hit is not null && (hit == send || hit.GetVisualAncestors().Contains(send)), $"{hit?.GetType().Name} covers Send at {at}");
        }
        var layer = s.Window.FindControl<Panel>("FeedbackLayer")!;
        var layers = ((Panel)layer.Parent!).Children;
        Assert.True(layers.IndexOf(layer) > layers.IndexOf(s.Window.FindControl<ItemsControl>("ToastList")!), "The form is under the notes");
        await Shot(s, "report-a-problem-from-a-download");

        form.SendCommand.Execute(null);
        await Until(() => s.Vm.Feedback is null);
        var sent = Assert.Single(Reports(store));
        Assert.Equal("app-report", sent.GetProperty("kind").GetString());
        Assert.Equal("wont-install", sent.GetProperty("reason").GetString());
        Assert.Equal(form.ErrorText, sent.GetProperty("errorText").GetString());
        if (form.ErrorCode is { } code) Assert.Equal(code, sent.GetProperty("errorCode").GetString());
        Assert.Equal(form.LogPreview, sent.GetProperty("log").GetString());
    }

    [AvaloniaFact]
    public async Task A_failed_app_file_from_this_PC_is_reported_as_a_problem()
    {
        using var s = OpenWith(BrowsingUiTests.ChartsStore());
        s.Vm.Navigate(NavItem.Downloads);
        // An app file opened from this PC, with no Store app behind it.
        var missing = Path.Combine(s.Services.Paths.Root, "danstore-ui-missing-" + Guid.NewGuid().ToString("N")[..8] + ".msix");
        var gone = s.Services.Installs.Enqueue(new JobRequest { Title = "Gone", Kind = JobKind.LocalPackage, LocalPath = missing });
        await Until(() => gone.IsFailed);
        Assert.Null(gone.ProductId);

        // The report is under Details, with the rest of what went wrong.
        await OpenDetails(s, gone);
        Button? report = null;
        await Until(() => (report = ViewOf(s).GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.DataContext == gone && b.Name == "ReportProblem")) is { IsEffectivelyVisible: true });
        await ClickToOpenForm(s, report!);
        await Until(() => s.Vm.Feedback is not null);

        var form = s.Vm.Feedback!;
        Assert.Equal(FeedbackKind.Problem, form.Kind);
        Assert.Equal("Report a problem", form.Title);
        Assert.Null(form.SelectedReason);
        Assert.Null(form.ProductId);
        Assert.Equal(FeedbackLog.HideUser(gone.Error), form.ErrorText);
        Assert.True(form.IncludeLog);
    }

    [AvaloniaFact]
    public async Task A_log_that_cant_be_read_is_said_and_the_report_goes_without_it()
    {
        var store = BrowsingUiTests.ChartsStore();
        store.Routes["/api/feedback"] = _ => Task.FromResult(Accepted);
        using var s = OpenWith(store);
        // Something that can't be read stands where the log is.
        var logFile = s.Services.Paths.LogFile;
        if (File.Exists(logFile)) File.Delete(logFile);
        Directory.CreateDirectory(logFile);

        s.Vm.OpenFeedback(FeedbackKind.Problem, new FeedbackPrefill(IncludeLogByDefault: true));
        var form = s.Vm.Feedback!;
        var view = await Form(s);
        await Click(s, Named<Button>(view, "FeedbackShowLog"));
        var preview = Named<TextBox>(view, "FeedbackLogPreview");
        await Until(() => preview.IsEffectivelyVisible);
        Assert.Equal("DanStore's log couldn't be read just now.", preview.Text);

        form.Message = "The window went blank after an update.";
        form.SendCommand.Execute(null);
        await Until(() => s.Vm.Feedback is null);
        var sent = Assert.Single(Reports(store));
        Assert.False(sent.TryGetProperty("log", out _));
    }

    [AvaloniaFact]
    public async Task A_long_error_is_shown_as_it_will_be_sent()
    {
        var store = BrowsingUiTests.ChartsStore();
        store.Routes["/api/feedback"] = _ => Task.FromResult(Accepted);
        using var s = OpenWith(store);
        var error = "Windows couldn't install it: " + string.Concat(Enumerable.Repeat("the package's signature couldn't be checked. ", 40));
        var code = "Error code 0x80073CFD (" + new string('9', 40) + ")";
        s.Vm.OpenFeedback(FeedbackKind.Problem, new FeedbackPrefill("9NBLGGH5R558", "Gone", code, error));

        // The site keeps an error to 1,000 characters and its code to 40: the form shows just that.
        var form = s.Vm.Feedback!;
        Assert.Equal(1000, form.ErrorText!.Length);
        Assert.StartsWith("Windows couldn't install it: ", form.ErrorText);
        Assert.Equal(40, form.ErrorCode!.Length);
        Assert.StartsWith("Error code 0x80073CFD (", form.ErrorCode);
        var view = await Form(s);
        Assert.True(Shows(view, form.ErrorText));
        Assert.True(Shows(view, form.ErrorCode));

        form.Message = "It stopped after the download finished.";
        form.SendCommand.Execute(null);
        await Until(() => s.Vm.Feedback is null);
        var sent = Assert.Single(Reports(store));
        Assert.Equal(form.ErrorText, sent.GetProperty("errorText").GetString());
        Assert.Equal(form.ErrorCode, sent.GetProperty("errorCode").GetString());
    }

    // ── Settings ────────────────────────────────────────────────────────

    [Fact]
    public void The_app_waits_for_the_site_longer_than_the_site_tries_to_file_a_report()
    {
        // As the app builds it: not cut short by the Store connection's own 45 s limit.
        var root = BrowsingUiTests.TempRoot();
        var services = new AppServices(new AppPaths(root), new SimulatedPlatform(), http: new StoreHttp(new BrowsingUiTests.FakeStore()));
        try
        {
            Assert.Equal(TimeSpan.FromSeconds(70), services.FeedbackClient.Wait);
            Assert.True(services.FeedbackClient.Wait > TimeSpan.FromSeconds(55));
        }
        finally
        {
            services.Dispose();
            try { Directory.Delete(root, true); } catch (IOException) { }
        }
    }

    [AvaloniaFact]
    public async Task Settings_has_three_feedback_buttons()
    {
        using var s = OpenWith(BrowsingUiTests.ChartsStore());
        s.Vm.Navigate(NavItem.Settings);
        s.Vm.OpenSettings(SettingsSection.Troubleshooting);
        await Until(() => ViewOf(s) is SettingsSectionView { Bounds.Width: > 0 });
        await Settle(200);
        var view = ViewOf(s);
        Assert.True(Shows(view, "Send feedback"));
        Assert.True(Shows(view, "Report a problem, suggest an app or share an idea. Nothing is sent until you press Send."));

        foreach (var (name, kind, title) in new[]
                 {
                     ("Report a problem", FeedbackKind.Problem, "Report a problem"),
                     ("Suggest an app", FeedbackKind.AppSuggestion, "Suggest an app"),
                     ("Suggest an idea", FeedbackKind.Idea, "Suggest an idea"),
                 })
        {
            var button = view.GetVisualDescendants().OfType<Button>().Single(b => NameOf(b) == name);
            await ClickToOpenForm(s, button);
            await Until(() => s.Vm.Feedback is not null);
            Assert.Equal(kind, s.Vm.Feedback!.Kind);
            Assert.Equal(title, s.Vm.Feedback.Title);
            Assert.False(s.Vm.Feedback.IncludeLog);
            await Form(s);
            if (kind == FeedbackKind.Problem)
            {
                // A section like the others, with its three buttons.
                s.Vm.Feedback.CancelCommand.Execute(null);
                await Settle(200);
                button.BringIntoView();
                await Shot(s, "settings-send-feedback");
                await ClickToOpenForm(s, button);
                await Until(() => s.Vm.Feedback is not null);
            }
            s.Vm.Feedback!.CancelCommand.Execute(null);
            await Until(() => s.Vm.Feedback is null);
        }
    }

    // ── A search that found nothing ─────────────────────────────────────

    [AvaloniaFact]
    public async Task No_search_results_offers_suggest_this_app_with_the_words()
    {
        var store = BrowsingUiTests.ChartsStore();
        store.Routes["/search?"] = _ => Task.FromResult("""{"Payload":{"SearchResults":[]}}""");
        using var s = OpenWith(store);
        s.Vm.SearchText = "notepad deluxe";
        s.Vm.SearchCommand.Execute(null);
        var search = Assert.IsType<SearchViewModel>(s.Vm.CurrentPage);
        await Until(() => !search.IsLoading && search.IsEmpty);

        Button? suggest = null;
        await Until(() => (suggest = ViewOf(s).FindControl<Button>("SuggestApp")) is { IsEffectivelyVisible: true });
        Assert.Equal("Can't find it? Suggest this app", NameOf(suggest!));
        await ClickToOpenForm(s, suggest!);
        await Until(() => s.Vm.Feedback is not null);

        var form = s.Vm.Feedback!;
        Assert.Equal(FeedbackKind.AppSuggestion, form.Kind);
        Assert.Equal("Suggest an app", form.Title);
        Assert.Equal("notepad deluxe", form.AppName);
        Assert.Equal("I'd like DanStore to have: notepad deluxe", form.Message);
        Assert.True(form.SendCommand.CanExecute(null));
        var view = await Form(s);
        Assert.Equal("notepad deluxe", Named<TextBox>(view, "FeedbackAppName").Text);
        await Shot(s, "suggest-an-app-from-search");
    }

    [AvaloniaFact]
    public async Task Results_hidden_by_a_filter_dont_offer_a_suggestion()
    {
        var card = JsonNode(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "sf-topfree.json")));
        var store = BrowsingUiTests.ChartsStore();
        store.Routes["/search?"] = _ => Task.FromResult(card);
        using var s = OpenWith(store);
        s.Vm.SearchText = "whatsapp";
        s.Vm.SearchCommand.Execute(null);
        var search = Assert.IsType<SearchViewModel>(s.Vm.CurrentPage);
        await Until(() => !search.IsLoading && search.Results.Count > 0);
        search.Filter = SearchFilter.Games;
        await Settle(100);
        Assert.True(search.IsEmpty);
        Assert.False(search.CanSuggest);
        Assert.False(ViewOf(s).FindControl<Button>("SuggestApp")!.IsEffectivelyVisible);

        static string JsonNode(string topFree)
        {
            var first = System.Text.Json.Nodes.JsonNode.Parse(topFree)!["Payload"]!["Cards"]![0]!.DeepClone();
            return new System.Text.Json.Nodes.JsonObject { ["Payload"] = new System.Text.Json.Nodes.JsonObject { ["SearchResults"] = new System.Text.Json.Nodes.JsonArray(first) } }.ToJsonString();
        }
    }

    // ── Offline ─────────────────────────────────────────────────────────

    [AvaloniaFact]
    public async Task Offline_send_toasts_well_send_it_later()
    {
        var store = BrowsingUiTests.ChartsStore();
        store.Routes["/api/feedback"] = _ => Task.FromResult(Accepted);
        using var s = OpenWith(store);
        s.Vm.OpenFeedback(FeedbackKind.Idea, new FeedbackPrefill());
        var form = s.Vm.Feedback!;
        Assert.Equal("Suggest an idea", form.Title);
        await Form(s);
        form.Message = "A way to pin apps to the Home page would be great.";

        store.Online = false;
        form.SendCommand.Execute(null);
        await Until(() => s.Vm.Feedback is null);
        Assert.Contains(s.Vm.Toasts, t => t.Title == "We'll send it as soon as we can" && t.Message == "It's saved on this PC and will go on its own as soon as it can.");
        Assert.Equal(1, s.Services.FeedbackOutbox.Pending);
        Assert.Contains(store.Requests, r => r == AppInfo.Website + "/api/feedback");

        // The internet is back: it goes by itself, once.
        store.Online = true;
        var desktop = (SimulatedDesktop)s.Services.Desktop;
        desktop.IsOnline = false;
        desktop.IsOnline = true;
        await Until(() => s.Services.FeedbackOutbox.Pending == 0);
        var sent = Assert.Single(Reports(store));
        Assert.Equal("idea", sent.GetProperty("kind").GetString());
        Assert.Equal("A way to pin apps to the Home page would be great.", sent.GetProperty("message").GetString());
    }

    [AvaloniaFact]
    public async Task The_answer_to_send_is_shown_and_said_even_with_notifications_off()
    {
        var store = BrowsingUiTests.ChartsStore();
        store.Routes["/api/feedback"] = _ => Task.FromResult(Accepted);
        using var s = OpenWith(store);
        s.Services.Settings.ShowNotifications = false;

        // Other notes stay quiet...
        s.Vm.Toast(ToastKind.Success, "Microsoft To Do is installed");
        Assert.DoesNotContain(s.Vm.Toasts, t => t.Title == "Microsoft To Do is installed");

        // ...but what answers the person's own Send shows, and is said: sent,
        await SendIdea("A way to pin apps to the Home page would be great.");
        Assert.Contains(s.Vm.Toasts, t => t.Title == "Thanks, your message is on its way.");
        Assert.Equal("Thanks, your message is on its way.", s.Vm.PoliteAnnouncement);
        await Until(() => Shows(s.Window, "Thanks, your message is on its way."));

        // or kept to send later.
        store.Online = false;
        await SendIdea("Apps for drawing, please, and plenty of them.");
        Assert.Contains(s.Vm.Toasts, t => t.Title == "We'll send it as soon as we can");
        Assert.StartsWith("We'll send it as soon as we can. ", s.Vm.PoliteAnnouncement);
        await Until(() => Shows(s.Window, "We'll send it as soon as we can"));
        Assert.Equal(1, s.Services.FeedbackOutbox.Pending);

        async Task SendIdea(string message)
        {
            s.Vm.OpenFeedback(FeedbackKind.Idea, new FeedbackPrefill());
            await Form(s);
            s.Vm.Feedback!.Message = message;
            s.Vm.Feedback.SendCommand.Execute(null);
            await Until(() => s.Vm.Feedback is null);
        }
    }

    [AvaloniaFact]
    public async Task A_report_the_site_turns_down_keeps_the_form_open_with_its_words()
    {
        var store = BrowsingUiTests.ChartsStore();
        store.Answers["/api/feedback"] = (System.Net.HttpStatusCode.BadRequest, """{"error":"invalid","message":"Please tell us the name of the app."}""");
        using var s = OpenWith(store);
        s.Vm.OpenFeedback(FeedbackKind.Idea, new FeedbackPrefill());
        var form = s.Vm.Feedback!;
        var view = await Form(s);
        form.Message = "Apps for drawing, please.";

        // Said as the site says it, and the form stays for another go; nothing is kept to send later.
        form.SendCommand.Execute(null);
        await Until(() => form.Status == "Please tell us the name of the app.");
        Assert.Same(form, s.Vm.Feedback);
        Assert.False(form.IsSending);
        Assert.True(Shows(view, "Please tell us the name of the app."));
        Assert.Equal(0, s.Services.FeedbackOutbox.Pending);

        // Too many reports: the same, with the wait it says.
        store.Answers["/api/feedback"] = (System.Net.HttpStatusCode.TooManyRequests,
            """{"error":"too-many","retryAfterSeconds":600,"message":"You've sent a lot of reports. Please try again in about 10 minutes."}""");
        form.SendCommand.Execute(null);
        await Until(() => form.Status == "You've sent a lot of reports. Please try again in about 10 minutes.");
        Assert.Same(form, s.Vm.Feedback);
        Assert.Equal(0, s.Services.FeedbackOutbox.Pending);
    }

    private const string FeedbackPage = AppInfo.Website + "/feedback";

    [AvaloniaFact]
    public async Task A_report_turned_away_while_the_site_is_being_updated_is_saved_to_send_later()
    {
        // The site still on its last version has no /api/feedback yet: 404. Not an error to the person.
        var store = BrowsingUiTests.ChartsStore();
        store.Answers["/api/feedback"] = (System.Net.HttpStatusCode.NotFound, "");
        using var s = OpenWith(store);
        s.Vm.OpenFeedback(FeedbackKind.Idea, new FeedbackPrefill());
        var form = s.Vm.Feedback!;
        await Form(s);
        form.Message = "Apps for drawing, please.";

        form.SendCommand.Execute(null);
        await Until(() => s.Vm.Feedback is null);
        Assert.Null(form.Status);
        Assert.False(form.OffersFeedbackPage);
        Assert.Contains(s.Vm.Toasts, t => t.Title == "We'll send it as soon as we can");
        Assert.DoesNotContain(s.Vm.Toasts, t => t.Kind == ToastKind.Error);
        Assert.StartsWith("We'll send it as soon as we can. ", s.Vm.PoliteAnnouncement);
        await Until(() => Shows(s.Window, "It's saved on this PC and will go on its own as soon as it can."));
        Assert.Equal(1, s.Services.FeedbackOutbox.Pending);
    }

    [AvaloniaFact]
    public async Task A_report_the_site_wont_take_from_here_points_to_the_feedback_page()
    {
        // About the report itself (422: the site can't take it as it is): sending it again won't help.
        var store = BrowsingUiTests.ChartsStore();
        store.Answers["/api/feedback"] = (System.Net.HttpStatusCode.UnprocessableEntity, "");
        using var s = OpenWith(store);
        var opened = new List<string>();
        ((SimulatedPlatform)s.Services.Platform).Opening = opened.Add;
        s.Vm.OpenFeedback(FeedbackKind.Idea, new FeedbackPrefill());
        var form = s.Vm.Feedback!;
        var view = await Form(s);
        var link = Named<Button>(view, "FeedbackPageLink");
        Assert.False(link.IsEffectivelyVisible);
        form.Message = "Apps for drawing, please.";

        // Trying again from here won't help: the form stays, says so, and offers the website's page.
        form.SendCommand.Execute(null);
        const string useThePage = "We couldn't send that. Please use the feedback page on the DanStore website.";
        await Until(() => form.Status == useThePage);
        Assert.Same(form, s.Vm.Feedback);
        Assert.Equal(0, s.Services.FeedbackOutbox.Pending);
        await Settle(100);
        Assert.True(Shows(view, useThePage));
        Assert.True(link.IsEffectivelyVisible);
        Assert.Equal("Open the feedback page", NameOf(link));
        await Click(s, link);
        Assert.Equal([FeedbackPage], opened);
        Assert.Same(form, s.Vm.Feedback);

        // Taken on another go: the link goes with the words, and the form closes with thanks.
        store.Answers.Clear();
        store.Routes["/api/feedback"] = _ => Task.FromResult(Accepted);
        form.SendCommand.Execute(null);
        await Until(() => s.Vm.Feedback is null);
        Assert.Contains(s.Vm.Toasts, t => t.Title == "Thanks, your message is on its way.");
    }

    [AvaloniaFact]
    public async Task A_report_that_can_be_neither_sent_nor_saved_keeps_the_form_open()
    {
        var store = BrowsingUiTests.ChartsStore();
        using var s = OpenWith(store);
        var opened = new List<string>();
        ((SimulatedPlatform)s.Services.Platform).Opening = opened.Add;
        // Something stands where the outbox is written.
        Directory.CreateDirectory(Path.Combine(s.Services.Paths.Root, "feedback-outbox.json.tmp"));
        s.Vm.OpenFeedback(FeedbackKind.Idea, new FeedbackPrefill());
        var form = s.Vm.Feedback!;
        var view = await Form(s);
        form.Message = "A way to pin apps to the Home page would be great.";

        store.Online = false;
        form.SendCommand.Execute(null);
        const string couldntSave = "We couldn't save it on this PC. Please try again in a moment, or use the feedback page on the DanStore website.";
        await Until(() => form.Status == couldntSave);

        // Nothing says it's saved, because it isn't: the message is still here to try again.
        Assert.Same(form, s.Vm.Feedback);
        Assert.False(form.IsSending);
        Assert.Equal("A way to pin apps to the Home page would be great.", form.Message);
        Assert.DoesNotContain(s.Vm.Toasts, t => t.Title == "We'll send it as soon as we can");
        Assert.Equal(0, s.Services.FeedbackOutbox.Pending);
        await Settle(100);
        Assert.True(Shows(view, couldntSave));
        var link = Named<Button>(view, "FeedbackPageLink");
        Assert.True(link.IsEffectivelyVisible);
        await Click(s, link);
        Assert.Equal([FeedbackPage], opened);
    }

    [AvaloniaFact]
    public async Task Saved_reports_that_are_let_go_are_told_once_with_the_feedback_page()
    {
        var clock = new PretendClock();
        var store = BrowsingUiTests.ChartsStore();
        using var s = OpenWith(store, time: clock);
        // An error: shown even with notifications off.
        s.Services.Settings.ShowNotifications = false;
        var opened = new List<string>();
        ((SimulatedPlatform)s.Services.Platform).Opening = opened.Add;
        store.Online = false;
        foreach (var idea in new[] { "A way to pin apps to the Home page would be great.", "Apps for drawing, please, and plenty of them." })
            Assert.IsType<FeedbackSendResult.Later>(await s.Services.FeedbackOutbox.SubmitAsync(FeedbackReport.Create(FeedbackKind.Idea, idea)));
        Assert.Equal(2, s.Services.FeedbackOutbox.Pending);

        // Two weeks without the internet: both are let go, and that's said once.
        clock.Now += TimeSpan.FromDays(14);
        await s.Services.FeedbackOutbox.FlushAsync();
        const string title = "A report you saved couldn't be sent.";
        await Until(() => s.Vm.Toasts.Any(t => t.Title == title));
        await Settle(200);
        var toast = Assert.Single(s.Vm.Toasts, t => t.Title == title);
        Assert.Equal(ToastKind.Error, toast.Kind);
        Assert.Equal("You can send it on the feedback page of the DanStore website.", toast.Message);
        Assert.Equal("Open the feedback page", toast.ActionText);
        Assert.Equal(0, s.Services.FeedbackOutbox.Pending);
        Assert.True(Shows(s.Window, title));
        Assert.Empty(opened);

        toast.ActCommand.Execute(null);
        Assert.Equal([FeedbackPage], opened);
    }

    /// <summary>
    /// The keyboard focus ring on the form's radios and its checkbox goes round
    /// the whole label: it used to cover the last letter ("It won't instal").
    /// </summary>
    [AvaloniaTheory]
    [InlineData(ThemeChoice.Light)]
    [InlineData(ThemeChoice.Dark)]
    public async Task The_focus_ring_never_covers_a_radio_or_checkbox_label(ThemeChoice theme)
    {
        var store = BrowsingUiTests.ChartsStore();
        using var s = OpenWith(store, theme);
        try
        {
            s.Vm.OpenFeedback(FeedbackKind.AppReport, new FeedbackPrefill("9NBLGGH5R558", "Microsoft To Do"));
            var view = await Form(s);
            var toggles = view.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>()
                .Where(t => t is RadioButton or CheckBox && t.IsEffectivelyVisible).ToList();
            Assert.Contains(toggles, t => t.Content as string == "It won't install");
            Assert.Contains(toggles, t => t.Name == "FeedbackIncludeLog");
            foreach (var toggle in toggles)
            {
                toggle.Focus(NavigationMethod.Tab);
                await Settle(100);
                var layer = Avalonia.Controls.Primitives.AdornerLayer.GetAdornerLayer(toggle)!;
                var ring = Assert.Single(layer.Children.OfType<Control>(),
                    a => ReferenceEquals(Avalonia.Controls.Primitives.AdornerLayer.GetAdornedElement(a), toggle) && a.IsEffectivelyVisible);
                // The adorner layer lays the ring out over the control's own box (moved there by a render transform),
                // so both are measured from the control's top left.
                var label = toggle.GetVisualDescendants().OfType<TextBlock>().Single(t => !string.IsNullOrEmpty(t.Text));
                var text = new Rect(label.TranslatePoint(default, toggle)!.Value, label.Bounds.Size);
                // The circle or the box, which the ring goes round too rather than across.
                var mark = toggle.GetVisualDescendants().OfType<Control>().Single(c => c.Name is "OuterEllipse" or "NormalRectangle");
                var glyph = new Rect(mark.TranslatePoint(default, toggle)!.Value, mark.Bounds.Size);
                var strokes = ring.GetSelfAndVisualDescendants().OfType<Border>().Where(b => b.BorderThickness != default).ToList();
                Assert.NotEmpty(strokes);
                foreach (var stroke in strokes)
                {
                    Assert.NotNull(stroke.BorderBrush);
                    var inside = new Rect(stroke.TranslatePoint(default, ring)!.Value + ring.Bounds.Position, stroke.Bounds.Size).Deflate(stroke.BorderThickness);
                    Assert.True(inside.Contains(text), $"\"{label.Text}\": the focus ring ({inside}) runs over its label ({text})");
                    Assert.True(inside.Contains(glyph), $"\"{label.Text}\": the focus ring ({inside}) runs over its {mark.Name} ({glyph})");
                }

                // And it is drawn where it was laid out: each side of the outer stroke stands out from the form
                // (3:1, as for any focus indicator), not cut away with whatever lies outside the control.
                var outer = strokes[0];
                var at = toggle.TranslatePoint(default, s.Window)!.Value;
                var box = new Rect(outer.TranslatePoint(default, ring)!.Value + ring.Bounds.Position + at, outer.Bounds.Size);
                var (w, h) = (outer.BorderThickness.Left / 2, outer.BorderThickness.Top / 2);
                using var frame = s.Window.CaptureRenderedFrame()!;
                var surface = PixelAt(frame, box.Left - 3, box.Center.Y);
                foreach (var (side, x, y) in new[]
                {
                    ("left", box.Left + w, box.Center.Y), ("right", box.Right - w, box.Center.Y),
                    ("top", box.Center.X, box.Top + h), ("bottom", box.Center.X, box.Bottom - h),
                })
                {
                    var drawn = PixelAt(frame, x, y);
                    Assert.True(Contrast.Ratio(drawn, surface) >= Contrast.Large,
                        $"\"{label.Text}\": the focus ring's {side} side isn't drawn ({drawn} at {x:0},{y:0} on {surface})");
                }
            }
        }
        finally
        {
            DanStore.App.App.ApplyTheme(ThemeChoice.Light);
        }
    }

    /// <summary>The colour of one pixel of a captured frame, at a point in the window.</summary>
    private static Avalonia.Media.Color PixelAt(Avalonia.Media.Imaging.WriteableBitmap frame, double x, double y)
    {
        using var buffer = frame.Lock();
        var (px, py) = ((int)Math.Floor(x), (int)Math.Floor(y));
        Assert.InRange(px, 0, buffer.Size.Width - 1);
        Assert.InRange(py, 0, buffer.Size.Height - 1);
        var value = System.Runtime.InteropServices.Marshal.ReadInt32(buffer.Address + py * buffer.RowBytes + px * 4);
        var (b0, b1, b2) = ((byte)value, (byte)(value >> 8), (byte)(value >> 16));
        return buffer.Format == Avalonia.Platform.PixelFormat.Rgba8888
            ? Avalonia.Media.Color.FromRgb(b0, b1, b2)
            : Avalonia.Media.Color.FromRgb(b2, b1, b0);
    }
}
