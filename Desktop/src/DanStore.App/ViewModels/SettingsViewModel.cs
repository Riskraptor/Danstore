using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DanStore.App.Services;
using DanStore.Core;
using DanStore.Core.Feedback;
using DanStore.Core.Jobs;
using DanStore.Core.Platform;
using DanStore.Core.Settings;
using DanStore.Core.Store;

namespace DanStore.App.ViewModels;

public sealed record MarketChoice(string Code, string Name)
{
    public override string ToString() => Name;
}

/// <summary>One line of "Check this PC".</summary>
public sealed record CheckRow(SystemCheckItem Item)
{
    public string Title => Item.Title;
    public string Detail => Item.Detail;
    public bool IsOk => Item.Status == CheckStatus.Ok;
    public bool IsWarning => Item.Status == CheckStatus.Warning;
    public bool IsProblem => Item.Status == CheckStatus.Problem;
}

public sealed partial class SettingsViewModel : PageViewModel
{
    private readonly AppUpdater _updater;
    private AvailableRelease? _release;

    public SettingsViewModel(MainViewModel main) : base(main)
    {
        _updater = new AppUpdater(main.Services);
        DownloadSetup = (release, progress) => _updater.DownloadAsync(release, progress, CancellationToken.None);
        var s = main.Services.Settings;
        var markets = new List<MarketChoice> { new("", $"Automatic ({StoreMarket.FromSystem().Market})") };
        markets.AddRange(new[]
        {
            ("KE", "Kenya"), ("US", "United States"), ("GB", "United Kingdom"), ("NG", "Nigeria"), ("ZA", "South Africa"),
            ("UG", "Uganda"), ("TZ", "Tanzania"), ("RW", "Rwanda"), ("GH", "Ghana"), ("IN", "India"), ("CA", "Canada"),
            ("AU", "Australia"), ("DE", "Germany"), ("FR", "France"), ("AE", "United Arab Emirates"),
        }.Select(m => new MarketChoice(m.Item1, m.Item2)));
        Markets = markets;
        _market = markets.FirstOrDefault(m => m.Code.Equals(s.Market ?? "", StringComparison.OrdinalIgnoreCase)) ?? markets[0];
        Finder = new SettingsFinder(entry => Main.OpenSettings(entry.Section, entry.Key));
    }

    public override string Title => "Settings";
    public override NavItem Nav => NavItem.Settings;
    private AppSettings S => Services.Settings;

    public override void OnDeactivated()
    {
        base.OnDeactivated();
        // Off the home: "Find a setting"'s matches don't wait over the cards for the way back.
        Finder.Rest();
    }

    /// <summary>
    /// What "Find a setting" says as it opens the row <paramref name="key"/> (a key in SettingsIndex)
    /// when nothing in it can be used just now. "Unavailable" only when the row waits on something,
    /// with why; otherwise how things are: the row's status, else its <paramref name="caption"/>.
    /// </summary>
    public string NothingToChangeSays(string key, string? caption)
    {
        var title = SettingsIndex.ByKey(key)?.Title ?? key;
        if (WhyUnavailable(key) is { } why) return $"{title}, unavailable. {why}";
        var shows = (StatusOf(key) ?? caption)?.Trim();
        return string.IsNullOrEmpty(shows) ? title
            : shows.EndsWith('.') || shows.EndsWith('…') ? $"{title}. {shows}"
            : $"{title}. {shows}.";
    }

    /// <summary>Why the row can't be changed just now, when it waits on another setting or a task.</summary>
    private string? WhyUnavailable(string key) => key switch
    {
        "auto-update" when !CheckUpdatesAutomatically => "Turn on Check for app updates automatically first.",
        "check-pc" when IsChecking => "Check this PC is already running.",
        _ => null,
    };

    /// <summary>What the row shows in place of a control just now: there's nothing to do, nothing to wait for.</summary>
    private string? StatusOf(string key) => key switch
    {
        "store-links" when OpensStoreLinks => StoreLinksText,
        "about" when IsInstallingApp => "DanStore is updating.",
        "about" when IsCheckingApp => "Checking for updates…",
        _ => null,
    };

    // Appearance
    public bool ThemeSystem { get => S.Theme == ThemeChoice.System; set { if (value) SetTheme(ThemeChoice.System); } }
    public bool ThemeLight { get => S.Theme == ThemeChoice.Light; set { if (value) SetTheme(ThemeChoice.Light); } }
    public bool ThemeDark { get => S.Theme == ThemeChoice.Dark; set { if (value) SetTheme(ThemeChoice.Dark); } }

    private void SetTheme(ThemeChoice theme)
    {
        S.Theme = theme;
        Services.SaveSettings();
        App.ApplyTheme(theme);
        OnPropertyChanged(nameof(ThemeSystem));
        OnPropertyChanged(nameof(ThemeLight));
        OnPropertyChanged(nameof(ThemeDark));
        SummariesChanged?.Invoke();
    }

    // Installing
    public bool PreferUserScope { get => S.PreferUserScope; set => Save(() => S.PreferUserScope = value); }
    public bool InstallForAllUsers { get => S.InstallForAllUsers; set => Save(() => S.InstallForAllUsers = value); }
    public bool LaunchAfterInstall { get => S.LaunchAfterInstall; set => Save(() => S.LaunchAfterInstall = value); }
    public bool KeepInstallers { get => S.KeepInstallers; set => Save(() => S.KeepInstallers = value); }
    public bool RepairWindowsAutomatically { get => S.RepairWindowsAutomatically; set => Save(() => S.RepairWindowsAutomatically = value); }

    // Check this PC
    public System.Collections.ObjectModel.ObservableCollection<CheckRow> CheckItems { get; } = [];
    public bool HasCheckItems => CheckItems.Count > 0;
    public bool CanRepair => !IsRepairing && CheckItems.Any(i => i.Item.CanFix);

    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanRepair))] private bool _isChecking;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanRepair))] private bool _isRepairing;
    [ObservableProperty] private string _checkSummary = "Looks for what stops installs: services, policies, blocked servers, the clock and free space";

    [RelayCommand]
    private async Task RunCheck()
    {
        if (IsChecking) return;
        IsChecking = true;
        CheckSummary = "Checking…";
        try
        {
            var items = await PcCheck.RunAsync(Services.Platform, new NetworkCheck(), CancellationToken.None);
            CheckItems.Clear();
            foreach (var item in items) CheckItems.Add(new CheckRow(item));
            var problems = items.Count(i => i.Status == CheckStatus.Problem);
            var warnings = items.Count(i => i.Status == CheckStatus.Warning);
            CheckSummary = problems > 0
                ? $"{Fmt.Plural(problems, "problem")} can stop installs" + (items.Any(i => i.CanFix) ? "; DanStore can fix what's marked" : "")
                : warnings > 0 ? "Nothing stops installs; a few things are worth knowing" : "Nothing on this PC stops installs";
            foreach (var item in items.Where(i => i.Status != CheckStatus.Ok)) Log.Info($"Check: {item.Status} {item.Title}: {item.Detail}");
        }
        catch (Exception ex)
        {
            Log.Error("Check this PC failed", ex);
            CheckSummary = $"Couldn't finish the check. {FailureText.For(ex)}";
        }
        finally
        {
            IsChecking = false;
            OnPropertyChanged(nameof(HasCheckItems));
            OnPropertyChanged(nameof(CanRepair));
        }
    }

    [RelayCommand]
    private async Task Repair()
    {
        var fixes = CheckItems.Where(i => i.Item.CanFix).Select(i => i.Item.Fix!.Value).Distinct().ToList();
        if (fixes.Count == 0 || IsRepairing) return;
        IsRepairing = true;
        try
        {
            var result = await Services.Platform.RepairAsync(fixes, CancellationToken.None);
            if (!result.Succeeded) Main.Toast(ToastKind.Error, "Couldn't fix everything", result.Message);
            else if (result.NeedsRestart) Main.Toast(ToastKind.Info, "Restart your PC to finish", result.Message);
            else Main.Toast(ToastKind.Success, "Fixed", result.Message);
        }
        catch (Exception ex)
        {
            Log.Error("Repair failed", ex);
            Main.Toast(ToastKind.Error, "Couldn't fix it", FailureText.For(ex, $"Something unexpected stopped it. {FailureText.SeeLog}"));
        }
        finally
        {
            IsRepairing = false;
        }
        await RunCheck();
    }
    public string DownloadFolder => Services.Paths.DownloadsFor(S);
    public bool HasCustomFolder => !string.IsNullOrWhiteSpace(S.DownloadFolder);

    // Downloads
    public double Connections
    {
        get => S.ConnectionsPerDownload;
        set => Save(() =>
        {
            S.ConnectionsPerDownload = (int)Math.Round(value);
            Services.ApplyDownloadSettings();
        }, nameof(ConnectionsText));
    }
    public string ConnectionsText => Fmt.Plural(S.ConnectionsPerDownload, "connection");

    public double ParallelDownloads
    {
        get => S.ParallelDownloads;
        set => Save(() =>
        {
            S.ParallelDownloads = (int)Math.Round(value);
            // Straight away: a higher number starts waiting downloads now.
            Services.Installs.ParallelDownloads = S.ParallelDownloads;
        }, nameof(ParallelText));
    }
    public string ParallelText => $"{S.ParallelDownloads} at a time";

    public IReadOnlyList<string> SpeedChoices { get; } = ["No limit", "512 KB/s", "1 MB/s", "2 MB/s", "5 MB/s", "10 MB/s"];
    private static readonly int[] SpeedValues = [0, 512, 1024, 2048, 5120, 10240];

    public int SpeedIndex
    {
        get => Math.Max(0, Array.IndexOf(SpeedValues, S.SpeedLimitKBps));
        set => Save(() =>
        {
            S.SpeedLimitKBps = SpeedValues[Math.Clamp(value, 0, SpeedValues.Length - 1)];
            Services.ApplyDownloadSettings();
        });
    }

    // Updates & notifications
    public bool CheckUpdatesAutomatically
    {
        get => S.CheckUpdatesAutomatically;
        // "Keep apps up to date" needs checking on: its switch follows this one.
        set => Save(() =>
        {
            S.CheckUpdatesAutomatically = value;
            SyncUpdateSchedule();
        }, nameof(CheckUpdatesAutomatically));
    }

    /// <summary>
    /// Also adds or removes the daily update check that runs while DanStore
    /// is closed. A choice made here is an answer: the one-time question at
    /// start-up isn't asked (see <see cref="MainViewModel.AskToKeepAppsUpToDate"/>).
    /// </summary>
    public bool InstallUpdatesAutomatically
    {
        get => S.InstallUpdatesAutomatically;
        // Also turned on from that question's note: the switch shows it.
        set => Save(() =>
        {
            S.InstallUpdatesAutomatically = value;
            S.AskedToKeepAppsUpToDate = true;
            SyncUpdateSchedule();
        }, nameof(InstallUpdatesAutomatically));
    }

    /// <summary>Task Scheduler takes a moment to answer: never on the UI thread.</summary>
    private void SyncUpdateSchedule() => _ = Task.Run(Services.SyncUpdateSchedule);
    public bool ShowNotifications { get => S.ShowNotifications; set => Save(() => S.ShowNotifications = value); }

    // Running in the background
    public bool KeepRunningInTray { get => S.KeepRunningInTray; set => Save(() => S.KeepRunningInTray = value); }

    public bool FinishAtSignIn
    {
        get => S.FinishAtSignIn;
        set => Save(() =>
        {
            S.FinishAtSignIn = value;
            // Turned off: no sign-in start left behind. Turned on: added when DanStore closes with work left.
            if (!value) Services.UpdateSignInStart();
        });
    }

    public bool PauseOnMeteredConnections
    {
        get => S.PauseOnMeteredConnections;
        set => Save(() =>
        {
            S.PauseOnMeteredConnections = value;
            Services.Installs.NetworkRulesChanged();
        });
    }

    // Region
    public IReadOnlyList<MarketChoice> Markets { get; }

    [ObservableProperty] private MarketChoice _market;

    partial void OnMarketChanged(MarketChoice value)
    {
        S.Market = string.IsNullOrEmpty(value.Code) ? null : value.Code;
        Services.SaveSettings();
        SummariesChanged?.Invoke();
        Main.Toast(ToastKind.Info, "Region changed", "Prices and charts follow the new region from your next search.");
    }

    // Microsoft Store links
    [ObservableProperty, NotifyPropertyChangedFor(nameof(StoreLinksText))] private bool _opensStoreLinks;

    public string StoreLinksText => OpensStoreLinks
        ? "DanStore opens Microsoft Store links."
        : "Make links to the Microsoft Store open here. Choose DanStore for them once, in Windows Settings.";

    /// <summary>Reads again whether the user chose DanStore for Store links (they choose in Windows Settings).</summary>
    public void ReadStoreLinkChoice() => OpensStoreLinks = Services.Desktop.OpensStoreLinks;

    [RelayCommand]
    private void ChooseStoreLinkApp()
    {
        if (!Services.Desktop.ChooseStoreLinkApp())
            Main.Toast(ToastKind.Error, "Couldn't open Windows Settings", "Open Windows Settings > Apps > Default apps, and choose DanStore for Microsoft Store links.");
    }

    // About
    public string VersionText => $"Version {AppInfo.VersionText}";
    public string SystemText => Services.Platform.OsDescription;
    public string DataFolder => Services.Paths.Root;

    /// <summary>"DanStore 1.2.0", on the home's DanStore card.</summary>
    public string ProductText => $"DanStore {AppInfo.VersionText}";

    [ObservableProperty, NotifyPropertyChangedFor(nameof(AppStatusText))] private string _appUpdateText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(AppStatusText))] private bool _appUpdateAvailable;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(AppStatusText))] private bool _isCheckingApp;

    /// <summary>The last check for DanStore updates failed, the quiet one at startup too.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(AppStatusText))] private bool _appCheckFailed;
    [ObservableProperty] private bool _isInstallingApp;
    [ObservableProperty] private double _appUpdateProgress;

    private const string UpToDateText = "DanStore is up to date";

    /// <summary>On the DanStore card and About's card when the last check failed.</summary>
    public const string CheckFailedText = "Couldn't check for updates";

    /// <summary>
    /// The DanStore card's line under its version: what the last check for
    /// DanStore updates found, or what's happening now. Never empty, so the card
    /// keeps its height.
    /// </summary>
    public string AppStatusText =>
        AppCheckFailed && !AppUpdateAvailable && !IsCheckingApp ? CheckFailedText
        : AppUpdateText.Length > 0 ? AppUpdateText
        : IsCheckingApp ? "Checking for updates…"
        : "Not checked for updates yet";

    partial void OnAppUpdateTextChanged(string value) => SummariesChanged?.Invoke();
    partial void OnAppUpdateAvailableChanged(bool value) => SummariesChanged?.Invoke();
    partial void OnAppCheckFailedChanged(bool value) => SummariesChanged?.Invoke();

    private void Save(Action change, params string[] also)
    {
        change();
        Services.SaveSettings();
        foreach (var name in also) OnPropertyChanged(name);
        SummariesChanged?.Invoke();
    }

    // ── The home ────────────────────────────────────────────────────────

    /// <summary>"Find a setting", on the home.</summary>
    public SettingsFinder Finder { get; }

    /// <summary>Something a page's card summarises changed (see <see cref="SummaryOf"/>).</summary>
    public event Action? SummariesChanged;

    /// <summary>What's set on <paramref name="section"/>'s page, for its card on the home: a few short phrases.</summary>
    public IReadOnlyList<string> SummaryOf(SettingsSection section) => section switch
    {
        SettingsSection.Appearance => [S.Theme switch { ThemeChoice.Light => "Light theme", ThemeChoice.Dark => "Dark theme", _ => "System theme" }, RegionName],
        // Two switches, each said for itself: desktop apps just for you or for every
        // account, and Store apps for everyone on the PC too.
        SettingsSection.Installing =>
        [
            PreferUserScope ? "Just for me" : "Desktop apps for all accounts",
            .. InstallForAllUsers ? new[] { "Store apps for everyone" } : [],
            .. LaunchAfterInstall ? new[] { "Opens apps after installing" } : [],
            .. KeepInstallers ? new[] { "Keeps installer files" } : [],
        ],
        SettingsSection.Downloads => [ConnectionsText, $"{S.ParallelDownloads} at once", SpeedIndex == 0 ? "No speed limit" : $"{SpeedChoices[SpeedIndex]} limit"],
        SettingsSection.Updates =>
        [
            !CheckUpdatesAutomatically ? "Checks when you ask" : InstallUpdatesAutomatically ? "Updates apps automatically" : "Checks automatically",
            ShowNotifications ? "Notifications on" : "Notifications off",
        ],
        SettingsSection.Troubleshooting => ["Check this PC, clear pictures, send feedback"],
        _ =>
        [
            $"Version {AppInfo.VersionText}",
            .. AppUpdateAvailable ? new[] { "Update available" }
                : AppCheckFailed ? [CheckFailedText]
                : AppUpdateText == UpToDateText ? ["Up to date"]
                : Array.Empty<string>(),
        ],
    };

    /// <summary>The region's name: the one chosen, or Windows' own when it's automatic.</summary>
    private string RegionName
    {
        get
        {
            if (Market.Code.Length > 0) return Market.Name;
            var code = StoreMarket.FromSystem().Market;
            return Markets.FirstOrDefault(m => m.Code.Equals(code, StringComparison.OrdinalIgnoreCase))?.Name ?? Market.Name;
        }
    }

    public void SetDownloadFolder(string? folder)
    {
        S.DownloadFolder = folder;
        Services.SaveSettings();
        OnPropertyChanged(nameof(DownloadFolder));
        OnPropertyChanged(nameof(HasCustomFolder));
    }

    [RelayCommand] private void ResetDownloadFolder() => SetDownloadFolder(null);
    [RelayCommand] private void OpenDownloadFolder() => OpenFolder(DownloadFolder);
    [RelayCommand] private void OpenDataFolder() => OpenFolder(DataFolder);
    [RelayCommand] private void OpenLog() => Services.Platform.OpenUri(Services.Paths.LogFile);
    [RelayCommand] private void OpenWebsite() => Services.Platform.OpenUri(AppInfo.Website);

    /// <summary>Whether this copy uses the other sources (not in most previews and tests).</summary>
    public bool HasSources => Services.Sources is not null;
    /// <summary>This page itself when it shows the sources card, else null (then the card isn't made at all).</summary>
    public SettingsViewModel? SourcesCard => HasSources ? this : null;

    [RelayCommand] private void OpenSources() => Main.NavigateTo(new SourcesViewModel(Main));

    // Send feedback: the form over the window, about DanStore itself.
    [RelayCommand] private void ReportProblem() => Main.OpenFeedback(FeedbackKind.Problem, new FeedbackPrefill());
    [RelayCommand] private void SuggestApp() => Main.OpenFeedback(FeedbackKind.AppSuggestion, new FeedbackPrefill());
    [RelayCommand] private void SuggestIdea() => Main.OpenFeedback(FeedbackKind.Idea, new FeedbackPrefill());

    private void OpenFolder(string path)
    {
        Directory.CreateDirectory(path);
        Services.Platform.OpenFolder(path);
    }

    [RelayCommand]
    private void ClearImageCache()
    {
        var removed = Services.Images.ClearDiskCache();
        Main.Toast(ToastKind.Success, "Image cache cleared", removed > 0 ? $"Freed {Fmt.Size(removed)}." : null);
    }

    [RelayCommand]
    private void ClearIgnored()
    {
        S.IgnoredUpdates.Clear();
        Services.SaveSettings();
        Services.State.RecountUpdates();
        Main.Toast(ToastKind.Success, "Skipped versions cleared");
    }

    [RelayCommand]
    private Task CheckAppUpdate() => CheckAppUpdateAsync(quiet: false);

    public async Task CheckAppUpdateAsync(bool quiet)
    {
        if (IsCheckingApp) return;
        IsCheckingApp = true;
        try
        {
            _release = await _updater.CheckAsync(CancellationToken.None);
            AppCheckFailed = false;
            AppUpdateAvailable = _release is not null;
            AppUpdateText = _release is { } r ? $"DanStore {r.Version.ToString(3)} is available" : UpToDateText;
            if (_release is { } found && quiet)
            {
                Main.Toast(ToastKind.Info, $"DanStore {found.Version.ToString(3)} is available", found.Notes, "Update", () => _ = InstallAppUpdate());
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Self-update check: {Log.Causes(ex)}");
            AppCheckFailed = true;
            // Under the version on About too, unless an update found before still stands.
            if (!quiet) AppUpdateText = "Couldn't check for updates right now";
            else if (!AppUpdateAvailable) AppUpdateText = CheckFailedText;
        }
        finally
        {
            IsCheckingApp = false;
        }
    }

    /// <summary>Said while DanStore's update gets ready with downloads under way: they're saved as waiting when it closes, and start again with it.</summary>
    public const string DownloadsCarryOn = "Downloads will carry on after DanStore restarts.";

    /// <summary>Said while DanStore's update waits for an app Windows is installing.</summary>
    public static string WaitsFor(InstallJob job) => $"DanStore will update after {job.Title} finishes installing.";

    [RelayCommand]
    private Task InstallAppUpdate() => InstallAppUpdateAsync(_release, StartSetupAndClose);

    /// <summary>
    /// Downloads DanStore's update, waits for any app Windows is installing
    /// (closing DanStore halfway would leave it unrecorded), then hands over
    /// to <paramref name="start"/>: the setup, which closes DanStore.
    /// Downloads under way carry on after the restart.
    /// </summary>
    internal async Task InstallAppUpdateAsync(AvailableRelease? release, Func<AvailableRelease, string, Task> start)
    {
        if (release is null || IsInstallingApp) return;
        IsInstallingApp = true;
        try
        {
            SayWhatWaits();
            var progress = new Progress<Core.Downloads.DownloadProgress>(p => AppUpdateProgress = p.Fraction);
            if (await DownloadSetup(release, progress) is not { } setup)
            {
                // Not an installed copy: the download page opened instead, and nothing restarts.
                AppUpdateText = $"DanStore {release.Version.ToString(3)} is available";
                return;
            }
            await Services.Installs.WaitForInstallsAsync(job => AppUpdateText = WaitsFor(job), CancellationToken.None);
            SayWhatWaits();
            await start(release, setup);
        }
        catch (Exception ex)
        {
            Log.Error("Couldn't update DanStore", ex);
            AppUpdateText = $"DanStore {release.Version.ToString(3)} is available";
            Main.Toast(ToastKind.Error, "Couldn't update DanStore", UpdateProblem(ex));
        }
        finally
        {
            IsInstallingApp = false;
        }
    }

    /// <summary>Gets the setup; replaceable in tests, which have no website to download from.</summary>
    internal Func<AvailableRelease, IProgress<Core.Downloads.DownloadProgress>, Task<string?>> DownloadSetup { get; set; }

    private void SayWhatWaits()
    {
        if (Services.Installs.InstallingNow is { } installing) AppUpdateText = WaitsFor(installing);
        else if (Services.Installs.ActiveCount > 0) AppUpdateText = DownloadsCarryOn;
    }

    /// <summary>DanStore's updater, for tests to keep it from starting anything.</summary>
    internal AppUpdater Updater => _updater;

    internal async Task StartSetupAndClose(AvailableRelease release, string setup)
    {
        // Windows' setup, or (Linux, macOS) the new version put in place and started.
        await _updater.StartSetupAsync(release, setup, background: false);
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) desktop.Shutdown();
    }

    /// <summary>What stopped DanStore's update, in plain words (the full error is in the log).</summary>
    internal static string UpdateProblem(Exception ex) =>
        Core.Downloads.LocalFileProblem.Describe(ex, AppUpdater.SetupFolder, Core.Downloads.FolderChoice.None)
        ?? (ex is AppUpdateException or Core.Downloads.DownloadFailedException or StoreServiceException
            ? ex.Message
            : "Select Update now to try again.");

    /// <summary>
    /// The note's "Update" after an update that didn't happen: looks for the
    /// new version again and installs it, or opens Settings › About to say why not.
    /// </summary>
    public async Task UpdateAgainAsync()
    {
        await CheckAppUpdateAsync(quiet: false);
        if (_release is not null) await InstallAppUpdate();
        else Main.OpenSettings(SettingsSection.About);
    }

    public static ThemeVariant VariantFor(ThemeChoice theme) => theme switch
    {
        ThemeChoice.Light => ThemeVariant.Light,
        ThemeChoice.Dark => ThemeVariant.Dark,
        _ => ThemeVariant.Default,
    };
}
