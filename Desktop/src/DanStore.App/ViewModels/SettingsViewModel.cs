using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DanStore.App.Services;
using DanStore.Core;
using DanStore.Core.Settings;
using DanStore.Core.Store;

namespace DanStore.App.ViewModels;

public sealed record MarketChoice(string Code, string Name)
{
    public override string ToString() => Name;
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
        set => Save(() => S.ParallelDownloads = (int)Math.Round(value), nameof(ParallelText));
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
    public bool CheckUpdatesAutomatically { get => S.CheckUpdatesAutomatically; set => Save(() => S.CheckUpdatesAutomatically = value); }
    public bool InstallUpdatesAutomatically { get => S.InstallUpdatesAutomatically; set => Save(() => S.InstallUpdatesAutomatically = value); }
    public bool ShowNotifications { get => S.ShowNotifications; set => Save(() => S.ShowNotifications = value); }

    // Region
    public IReadOnlyList<MarketChoice> Markets { get; }

    [ObservableProperty] private MarketChoice _market;

    partial void OnMarketChanged(MarketChoice value)
    {
        S.Market = string.IsNullOrEmpty(value.Code) ? null : value.Code;
        Services.SaveSettings();
        Main.Toast(ToastKind.Info, "Region changed", "Prices and charts follow the new region from your next search.");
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
        Main.Toast(ToastKind.Success, "Ignored updates cleared");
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
