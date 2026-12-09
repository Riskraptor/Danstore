using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DanStore.App.Services;
using DanStore.Core;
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
    }

    public override string Title => "Settings";
    public override NavItem Nav => NavItem.Settings;
    private AppSettings S => Services.Settings;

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
    [ObservableProperty] private string _checkSummary = "Looks for anything that stops installs: Windows services and policies, blocked servers, the clock and free space";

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
            CheckSummary = $"Couldn't finish the check: {ex.Message}";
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
            Main.Toast(ToastKind.Error, "Couldn't fix it", ex.Message);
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

    /// <summary>Also adds or removes the daily update check that runs while DanStore is closed.</summary>
    public bool InstallUpdatesAutomatically
    {
        get => S.InstallUpdatesAutomatically;
        set => Save(() =>
        {
            S.InstallUpdatesAutomatically = value;
            SyncUpdateSchedule();
        });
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
        Main.Toast(ToastKind.Info, "Region changed", "Prices and charts follow the new region from your next search.");
    }

    // Microsoft Store links
    [ObservableProperty, NotifyPropertyChangedFor(nameof(StoreLinksText))] private bool _opensStoreLinks;

    public string StoreLinksText => OpensStoreLinks
        ? "DanStore opens Microsoft Store links."
        : "Make links to the Microsoft Store open here. Choose DanStore for them once, in Windows Settings.";

    public override void OnActivated()
    {
        base.OnActivated();
        ReadStoreLinkChoice();
    }

    /// <summary>Reads again whether the user chose DanStore for Store links (they choose in Windows Settings).</summary>
    public void ReadStoreLinkChoice() => OpensStoreLinks = Services.Desktop.OpensStoreLinks;

    [RelayCommand]
    private void ChooseStoreLinkApp()
    {
        if (!Services.Desktop.ChooseStoreLinkApp())
            Main.Toast(ToastKind.Error, "Couldn't open Windows Settings", "Open Settings, then Apps, then Default apps, and choose DanStore for Microsoft Store links.");
    }

    // About
    public string VersionText => $"Version {AppInfo.VersionText}";
    public string SystemText => Services.Platform.OsDescription;
    public string DataFolder => Services.Paths.Root;

    [ObservableProperty] private string _appUpdateText = "";
    [ObservableProperty] private bool _appUpdateAvailable;
    [ObservableProperty] private bool _isCheckingApp;
    [ObservableProperty] private bool _isInstallingApp;
    [ObservableProperty] private double _appUpdateProgress;

    private void Save(Action change, params string[] also)
    {
        change();
        Services.SaveSettings();
        foreach (var name in also) OnPropertyChanged(name);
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
            AppUpdateAvailable = _release is not null;
            AppUpdateText = _release is { } r ? $"DanStore {r.Version.ToString(3)} is available" : "DanStore is up to date";
            if (_release is { } found && quiet)
            {
                Main.Toast(ToastKind.Info, $"DanStore {found.Version.ToString(3)} is available", found.Notes, "Update", () => _ = InstallAppUpdate());
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Self-update check: {ex.Message}");
            if (!quiet) AppUpdateText = "Couldn't check for updates right now";
        }
        finally
        {
            IsCheckingApp = false;
        }
    }

    [RelayCommand]
    private async Task InstallAppUpdate()
    {
        if (_release is null || IsInstallingApp) return;
        IsInstallingApp = true;
        try
        {
            var progress = new Progress<Core.Downloads.DownloadProgress>(p => AppUpdateProgress = p.Fraction);
            if (await _updater.InstallAsync(_release, progress, CancellationToken.None)
                && Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                desktop.Shutdown();
            }
        }
        catch (Exception ex)
        {
            Main.Toast(ToastKind.Error, "Couldn't update DanStore", ex.Message);
        }
        finally
        {
            IsInstallingApp = false;
        }
    }

    public static ThemeVariant VariantFor(ThemeChoice theme) => theme switch
    {
        ThemeChoice.Light => ThemeVariant.Light,
        ThemeChoice.Dark => ThemeVariant.Dark,
        _ => ThemeVariant.Default,
    };
}
