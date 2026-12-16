using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DanStore.App.Services;
using DanStore.Core.Jobs;
using DanStore.Core.Sources;

namespace DanStore.App.ViewModels;

/// <summary>
/// A package from another source in a list or row: its name, where it comes
/// from (every source that has it), and Get / Update / Installed with the
/// install's progress, like a Store app's card.
/// </summary>
public sealed partial class PackageCardViewModel : ObservableObject
{
    public PackageCardViewModel(PackageInfo package, IReadOnlyList<PackageInfo>? offers = null, string? sourceNames = null)
    {
        Package = package;
        Offers = offers ?? [package];
        SourcesText = sourceNames ?? package.Source;
    }

    internal static MainViewModel? Host { get; set; }

    public PackageInfo Package { get; }
    /// <summary>Every source that has this app, the one used first.</summary>
    public IReadOnlyList<PackageInfo> Offers { get; }
    public PackageRef Ref => Package.Ref;
    /// <summary>The queue's key for it ("winget:Git.Git").</summary>
    public string Key => Package.Ref.ToString();
    public string Title => Package.Name;
    public string? IconUrl => Package.IconUrl;
    public string? Summary => Package.Summary;
    /// <summary>"From winget · also Scoop, Chocolatey".</summary>
    public string SourcesText { get; }
    public string Subtitle => string.Join(" · ", new[] { Package.Publisher, Package.Version is { } v ? $"Version {v}" : null }.Where(s => !string.IsNullOrWhiteSpace(s)));

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy), nameof(ShowAction), nameof(ActionName), nameof(AccessibleName))]
    private InstallJob? _job;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActionText), nameof(IsActionAccent), nameof(CanAct), nameof(ActionName), nameof(AccessibleName))]
    private bool _isInstalled;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActionText), nameof(IsActionAccent), nameof(CanAct), nameof(ActionName), nameof(AccessibleName))]
    private bool _hasUpdate;

    /// <summary>Installed, and there's an app to open (not a command-line tool).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActionText), nameof(CanAct), nameof(ActionName))]
    private bool _canOpen;

    public bool IsBusy => Job is { IsUnderway: true };
    public bool ShowAction => !IsBusy;
    public bool CanAct => !IsInstalled || HasUpdate || CanOpen;
    public bool IsActionAccent => !IsInstalled || HasUpdate;
    public string ActionText => HasUpdate ? "Update" : IsInstalled ? CanOpen ? "Open" : "Installed" : "Get";
    public string ActionName => HasUpdate ? $"Update {Title}" : IsInstalled ? CanOpen ? $"Open {Title}" : $"{Title} is installed" : $"Get {Title}";
    public string CancelName => $"Cancel installing {Title}";

    public string AccessibleName
    {
        get
        {
            var state = IsBusy ? "Installing" : HasUpdate ? "Update available" : IsInstalled ? "Installed" : null;
            return string.Join(". ", new[] { Title, Package.Publisher, SourcesText, state }.Where(s => !string.IsNullOrWhiteSpace(s)));
        }
    }

    [RelayCommand]
    private void Act()
    {
        if (!CanAct) return;
        if (IsInstalled && !HasUpdate) _ = Host?.OpenPackageAsync(Package);
        else Host?.GetPackage(this);
    }

    [RelayCommand]
    private void Open() => Host?.OpenPackage(this);

    [RelayCommand]
    private void Cancel()
    {
        if (Job is { } job) Host?.Services.Installs.Cancel(job);
    }

    public void Sync(AppServices services)
    {
        Job = services.Installs.FindActive(Key);
        IsInstalled = services.Sources?.IsInstalled(Ref) ?? false;
        HasUpdate = services.Sources?.UpdateFor(Ref) is not null;
        CanOpen = services.Sources?.CanOpen(Package) ?? false;
    }

    partial void OnJobChanged(InstallJob? oldValue, InstallJob? newValue)
    {
        if (oldValue is not null) oldValue.PropertyChanged -= OnJobPropertyChanged;
        if (newValue is not null) newValue.PropertyChanged += OnJobPropertyChanged;
    }

    private void OnJobPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(InstallJob.State)) return;
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(ShowAction));
        OnPropertyChanged(nameof(AccessibleName));
    }
}
