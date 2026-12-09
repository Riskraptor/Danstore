using System.Collections.Specialized;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DanStore.Core.Jobs;
using DanStore.Core.Store;

namespace DanStore.App.ViewModels;

/// <summary>The install queue: progress, pause/resume, history, and installing by link or file.</summary>
public sealed partial class DownloadsViewModel : PageViewModel
{
    public DownloadsViewModel(MainViewModel main) : base(main)
    {
        main.Services.Installs.Jobs.CollectionChanged += OnJobsChanged;
    }

    public override string Title => "Downloads";
    public override NavItem Nav => NavItem.Downloads;

    public System.Collections.ObjectModel.ObservableCollection<InstallJob> Jobs => Services.Installs.Jobs;

    [ObservableProperty] private string _linkText = "";

    public bool HasJobs => Jobs.Count > 0;
    public bool IsEmpty => Jobs.Count == 0;
    public bool HasFinished => Jobs.Any(j => j.IsFinished);

    private void OnJobsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        OnPropertyChanged(nameof(HasJobs));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(HasFinished));
        if (e.NewItems is not null)
        {
            foreach (InstallJob job in e.NewItems)
            {
                job.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName == nameof(InstallJob.State)) OnPropertyChanged(nameof(HasFinished));
                };
            }
        }
    }

    [RelayCommand] private void DownloadAnyway(InstallJob job) => Services.Installs.DownloadAnyway(job);
    [RelayCommand] private void Pause(InstallJob job) => Services.Installs.Pause(job);
    [RelayCommand] private void Resume(InstallJob job) => Services.Installs.Resume(job);
    [RelayCommand] private void Cancel(InstallJob job) => Services.Installs.Cancel(job);
    [RelayCommand] private void Remove(InstallJob job) => Services.Installs.Remove(job);
    [RelayCommand] private void ClearFinished() => Services.Installs.ClearFinished();

    /// <summary>Puts back the Windows settings a failed install needs, then runs it again.</summary>
    [RelayCommand]
    private Task FixAndRetry(InstallJob job) => FixAndRetryAsync(job);

    public async Task FixAndRetryAsync(InstallJob job)
    {
        try
        {
            var result = await Services.Installs.RepairAndRetryAsync(job);
            if (!result.Succeeded) Main.Toast(ToastKind.Error, "Couldn't fix it", result.Message);
            else if (result.NeedsRestart) Main.Toast(ToastKind.Info, "Restart your PC to finish", result.Message);
        }
        catch (Exception ex)
        {
            Core.Log.Error($"Fix and retry for {job.Title} failed", ex);
            Main.Toast(ToastKind.Error, "Couldn't fix it", ex.Message);
        }
    }

    [RelayCommand]
    private async Task Open(InstallJob job)
    {
        if (job.ProductId is { } id) await Main.LaunchProductAsync(id, job.Title);
    }

    [RelayCommand]
    private void ShowFiles(InstallJob job)
    {
        if (job.OutputFolder is { } folder) Services.Platform.OpenFolder(folder);
    }

    [RelayCommand]
    private void OpenApp(InstallJob job)
    {
        if (job.ProductId is { } id) Main.OpenApp(id);
    }

    /// <summary>Paste a Store link, a product ID, or a danstore:// link.</summary>
    [RelayCommand]
    private void InstallFromLink()
    {
        var text = LinkText.Trim();
        if (text.Length == 0) return;
        if (StoreIds.FindProductId(text) is { } id)
        {
            LinkText = "";
            Main.NavigateTo(new AppDetailsViewModel(Main, id, null, installWhenLoaded: true));
        }
        else
        {
            Main.Toast(ToastKind.Error, "That isn't a Store link or product ID", "Try a link like apps.microsoft.com/detail/9NKSQGP7F2NH, or just the ID.");
        }
    }

    public void InstallFiles(IEnumerable<string> paths)
    {
        var count = 0;
        foreach (var path in paths.Where(MainViewModel.IsPackageFile))
        {
            Main.InstallPackageFile(path);
            count++;
        }
        if (count == 0) Main.Toast(ToastKind.Error, "Nothing to install", "Drop app files here (.msix, .msixbundle, .appx or .appxbundle).");
    }
}
