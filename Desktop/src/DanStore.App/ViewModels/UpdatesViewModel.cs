using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DanStore.App.Services;
using DanStore.Core.Jobs;
using DanStore.Core.Library;

namespace DanStore.App.ViewModels;

public sealed partial class UpdateItemViewModel(AppUpdate update, string? iconOverride) : ObservableObject
{
    public AppUpdate Update { get; } = update;
    public string Title => Update.Title;
    public string? Publisher => Update.Publisher;
    public string? IconUrl => iconOverride ?? Update.IconUrl;
    public string VersionText => Update.InstalledVersion is { } from ? $"{from}  →  {Update.NewVersion}" : $"Version {Update.NewVersion}";
    public string SizeText => Update.DownloadSize > 0 ? Fmt.Size(Update.DownloadSize) : "";
    public string KindText => Update.IsWin32 ? "Desktop app" : "Store app";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy), nameof(ShowUpdate))]
    private InstallJob? _job;

    public bool IsBusy => Job is { CanCancel: true };
    public bool ShowUpdate => !IsBusy;

    partial void OnJobChanged(InstallJob? oldValue, InstallJob? newValue)
    {
        if (oldValue is not null) oldValue.PropertyChanged -= OnJob;
        if (newValue is not null) newValue.PropertyChanged += OnJob;
    }

    private void OnJob(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(InstallJob.State)) return;
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(ShowUpdate));
    }
}

public sealed partial class UpdatesViewModel : PageViewModel
{
    public UpdatesViewModel(MainViewModel main) : base(main)
    {
        main.Services.State.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(InstalledState.IsCheckingUpdates) or nameof(InstalledState.LastChecked) or nameof(InstalledState.UpdateError))
            {
                OnPropertyChanged(nameof(IsChecking));
                OnPropertyChanged(nameof(StatusText));
                OnPropertyChanged(nameof(CheckError));
            }
        };
    }

    public override string Title => "Updates";
    public override NavItem Nav => NavItem.Updates;

    public ObservableCollection<UpdateItemViewModel> Items { get; } = [];
    public ObservableCollection<UpdateItemViewModel> Ignored { get; } = [];

    [ObservableProperty] private bool _showIgnored;

    public bool IsChecking => Services.State.IsCheckingUpdates;
    public string? CheckError => Services.State.UpdateError;
    public bool HasItems => Items.Count > 0;
    public bool HasIgnored => Ignored.Count > 0;
    public bool IsUpToDate => Items.Count == 0 && Services.State.LastChecked is not null && !IsChecking && CheckError is null;
    public string IgnoredText => $"Ignored ({Ignored.Count})";
    public string UpdateAllText => Items.Count(i => !i.IsBusy) is var n and > 0 ? $"Update all ({n})" : "Update all";
    public bool CanUpdateAll => Items.Any(i => !i.IsBusy);

    public string StatusText => IsChecking ? "Checking for updates…"
        : Services.State.LastChecked is { } at ? $"Last checked {Fmt.Relative(at.ToUniversalTime())}"
        : "Not checked yet";

    public override void OnActivated()
    {
        base.OnActivated();
        Rebuild();
        Services.State.Changed += Rebuild;
        Services.Installs.JobFinished += OnJobFinished;
    }

    public override void OnDeactivated()
    {
        Services.State.Changed -= Rebuild;
        Services.Installs.JobFinished -= OnJobFinished;
    }

    private void OnJobFinished(InstallJob job) => Rebuild();

    protected override async Task LoadAsync()
    {
        if (Services.State.LastChecked is null) await Services.State.CheckUpdatesAsync();
    }

    private void Rebuild()
    {
        Items.Clear();
        Ignored.Clear();
        foreach (var update in Services.State.Updates.OrderBy(u => u.Title, StringComparer.CurrentCultureIgnoreCase))
        {
            var icon = update.Installed.LogoPath;
            var item = new UpdateItemViewModel(update, icon) { Job = Services.Installs.FindActive(update.ProductId) };
            if (Services.State.IsIgnored(update)) Ignored.Add(item);
            else Items.Add(item);
        }
        foreach (var name in new[] { nameof(HasItems), nameof(HasIgnored), nameof(IsUpToDate), nameof(IgnoredText), nameof(UpdateAllText), nameof(CanUpdateAll), nameof(StatusText) })
        {
            OnPropertyChanged(name);
        }
    }

    [RelayCommand]
    private async Task Check()
    {
        await Services.State.CheckUpdatesAsync();
        Rebuild();
    }

    [RelayCommand]
    public void UpdateAll()
    {
        if (Items.Count == 0) Rebuild();
        foreach (var item in Items.Where(i => !i.IsBusy)) Start(item);
        OnPropertyChanged(nameof(UpdateAllText));
        OnPropertyChanged(nameof(CanUpdateAll));
    }

    [RelayCommand]
    private void UpdateOne(UpdateItemViewModel item)
    {
        Start(item);
        OnPropertyChanged(nameof(UpdateAllText));
        OnPropertyChanged(nameof(CanUpdateAll));
    }

    private void Start(UpdateItemViewModel item)
    {
        var u = item.Update;
        item.Job = Main.Install(u.ProductId, u.Title, u.Publisher, item.IconUrl, JobKind.Update);
    }

    [RelayCommand]
    private void Ignore(UpdateItemViewModel item)
    {
        Services.State.Ignore(item.Update);
        Rebuild();
        Main.Toast(ToastKind.Info, $"Ignoring {item.Title} {item.Update.NewVersion}", "You'll hear about the next version.");
    }

    [RelayCommand]
    private void Unignore(UpdateItemViewModel item)
    {
        Services.Settings.IgnoredUpdates.RemoveAll(s => s.Equals($"{item.Update.ProductId}@{item.Update.NewVersion}", StringComparison.OrdinalIgnoreCase));
        Services.SaveSettings();
        Services.State.RecountUpdates();
        Rebuild();
    }

    [RelayCommand]
    private void OpenApp(UpdateItemViewModel item) => Main.OpenApp(item.Update.ProductId);
}
