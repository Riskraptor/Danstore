using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DanStore.Core;
using DanStore.Core.Feedback;
using DanStore.Core.Jobs;
using DanStore.Core.Store;

namespace DanStore.App.ViewModels;

/// <summary>The install queue: progress, pause/resume, history, and installing by link or file.</summary>
public sealed partial class DownloadsViewModel : PageViewModel
{
    public DownloadsViewModel(MainViewModel main) : base(main)
    {
        main.Services.Installs.Jobs.CollectionChanged += OnJobsChanged;
        foreach (var job in Jobs) job.PropertyChanged += OnJobChanged;
        Arrange();
    }

    public override string Title => "Downloads";
    public override NavItem Nav => NavItem.Downloads;

    public ObservableCollection<InstallJob> Jobs => Services.Installs.Jobs;

    /// <summary>
    /// The jobs as the page lists them: the line first (running and waiting,
    /// the next to start at the top), then the finished ones, the latest first.
    /// </summary>
    public ObservableCollection<InstallJob> Lines { get; } = [];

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
            foreach (InstallJob job in e.NewItems) job.PropertyChanged += OnJobChanged;
        if (e.OldItems is not null)
            foreach (InstallJob job in e.OldItems) job.PropertyChanged -= OnJobChanged;
        Arrange();
    }

    private void OnJobChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(InstallJob.State)) OnPropertyChanged(nameof(HasFinished));
        if (e.PropertyName is nameof(InstallJob.State) or nameof(InstallJob.QueuePosition) or nameof(InstallJob.FinishedAt)) Arrange();
    }

    /// <summary>Puts the list in order with as few moves as it takes (a move shows at once; rows that stay aren't rebuilt).</summary>
    private void Arrange() => Lines.SyncTo(InstallManager.ListOrder(Jobs), ReferenceEquals, j => j);

    [RelayCommand] private void MoveToTop(InstallJob job) => Move(job, QueueMove.ToTop);
    [RelayCommand] private void MoveUp(InstallJob job) => Move(job, QueueMove.Up);
    [RelayCommand] private void MoveDown(InstallJob job) => Move(job, QueueMove.Down);

    /// <summary>
    /// Moves a waiting download in the line, and tells screen readers where it
    /// is now ("Spotify moved up, 2 of 4"), or that it can't go further.
    /// </summary>
    public bool Move(InstallJob job, QueueMove move)
    {
        if (!Services.Installs.Move(job, move))
        {
            if (job.IsWaiting) Main.Announce(move == QueueMove.Down ? $"{job.Title} is already last" : $"{job.Title} is already first");
            return false;
        }
        var line = Services.Installs.Waiting();
        var place = $"{line.ToList().IndexOf(job) + 1} of {line.Count}";
        Main.Announce(move switch
        {
            QueueMove.ToTop => $"{job.Title} moved to the top, {place}",
            QueueMove.Up => $"{job.Title} moved up, {place}",
            _ => $"{job.Title} moved down, {place}",
        });
        return true;
    }

    [RelayCommand] private void DownloadAnyway(InstallJob job) => Services.Installs.DownloadAnyway(job);
    // Pause and Resume (or Try again) take each other's place on a line: a Pause just after Resume is a double click.
    [RelayCommand] private void Pause(InstallJob job) => Services.Installs.PauseUnlessDoubleClick(job, "Pause on the Downloads page");
    [RelayCommand] private void Resume(InstallJob job) => Services.Installs.ResumeClicked(job);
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
            Main.Toast(ToastKind.Error, "Couldn't fix it", Core.FailureText.For(ex, $"Something unexpected stopped it. {Core.FailureText.SeeLog}"));
        }
    }

    [RelayCommand]
    private async Task Open(InstallJob job)
    {
        if (job.ProductId is { } id) await Main.LaunchProductAsync(id, job.Title);
    }

    /// <summary>The publisher's website, for a desktop app whose installer only they can help with.</summary>
    [RelayCommand]
    private void OpenWebsite(InstallJob job)
    {
        if (job.Website is { } site) Services.Platform.OpenUri(site);
    }

    [RelayCommand]
    private void ShowFiles(InstallJob job)
    {
        if (job.OutputFolder is { } folder) Services.Platform.OpenFolder(folder);
    }

    /// <summary>
    /// Report this problem: the feedback form with the failure and the log already in it. A
    /// Store app's failure is reported as that app, which won't install; an app file from this
    /// PC with no Store app behind it, as a problem.
    /// </summary>
    [RelayCommand]
    private void ReportProblem(InstallJob job)
    {
        if (StoreIds.AsDirectProductId(job.ProductId) is { } id)
            Main.OpenFeedback(FeedbackKind.AppReport, new FeedbackPrefill(id, job.Title, job.ErrorDetails, job.Error, IncludeLogByDefault: true, Reason: FeedbackReason.WontInstall));
        else
            Main.OpenFeedback(FeedbackKind.Problem, new FeedbackPrefill(job.ProductId, job.Title, job.ErrorDetails, job.Error, IncludeLogByDefault: true));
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
            Main.Toast(ToastKind.Error, "That isn't a Store link or Product ID", "Try a link like apps.microsoft.com/detail/9NKSQGP7F2NH, or just the ID.");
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
