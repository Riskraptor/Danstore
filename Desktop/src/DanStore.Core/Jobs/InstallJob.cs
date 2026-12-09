using CommunityToolkit.Mvvm.ComponentModel;
using DanStore.Core.Platform;
using DanStore.Core.Store;

namespace DanStore.Core.Jobs;

public enum JobState { Queued, Preparing, Downloading, Verifying, Installing, Completed, Failed, Cancelled, Paused }

public enum JobKind { Install, Update, Download, LocalPackage }

/// <summary>What to install: a Store product, or a package file from disk.</summary>
public sealed record JobRequest
{
    public string? ProductId { get; init; }
    public required string Title { get; init; }
    public string? Publisher { get; init; }
    public string? IconUrl { get; init; }
    public JobKind Kind { get; init; } = JobKind.Install;
    /// <summary>For LocalPackage jobs: the .msix/.appx/.msixbundle file.</summary>
    public string? LocalPath { get; init; }
    /// <summary>For Download jobs: the folder the files end up in.</summary>
    public string? TargetFolder { get; init; }
}

/// <summary>
/// One install, update or download in the queue. Properties change on the UI
/// thread only, so views can bind to them directly.
/// </summary>
public sealed partial class InstallJob : ObservableObject
{
    internal InstallJob(JobRequest request)
    {
        Request = request;
        _iconUrl = request.IconUrl;
    }

    public JobRequest Request { get; }
    public string Id { get; } = Guid.NewGuid().ToString("N");
    public string Title => Request.Title;
    public string? Publisher => Request.Publisher;
    public string? ProductId => Request.ProductId;
    public JobKind Kind => Request.Kind;
    public DateTime QueuedAt { get; internal set; } = DateTime.Now;

    internal CancellationTokenSource? Cancellation { get; set; }
    /// <summary>The app was open, so its new version takes over when it closes.</summary>
    internal bool FinishesOnClose { get; set; }

    internal Task? RunTask { get; set; }
    internal bool PauseRequested { get; set; }
    internal InstallSource? Source { get; set; }
    /// <summary>Paused because DanStore was closing, not by the user: it carries on at the next start.</summary>
    internal bool PausedByQuit { get; set; }
    /// <summary>The user chose to download this one even on a metered connection.</summary>
    public bool AllowMetered { get; internal set; }

    /// <summary>The app's icon: a web address, or a logo file on this PC.</summary>
    [ObservableProperty] private string? _iconUrl;

    /// <summary>Held back because the connection is metered; "Download anyway" starts it.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanDownloadAnyway))] private bool _waitingForUnmetered;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsActive), nameof(IsFinished), nameof(CanPause), nameof(CanResume), nameof(CanCancel), nameof(IsIndeterminate),
        nameof(IsCompleted), nameof(IsFailed), nameof(CanOpen), nameof(CanRemove), nameof(ShowProgress), nameof(TransferText), nameof(CanFix), nameof(ShowStatus))]
    private JobState _state;

    /// <summary>0..1 over the whole job.</summary>
    [ObservableProperty] private double _progress;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowStatus))] private string _statusText = "Waiting…";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(TransferText))] private long _received;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(TransferText))] private long _total;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(TransferText))] private double _bytesPerSecond;
    [ObservableProperty] private string? _version;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowStatus))] private string? _error;
    /// <summary>Windows settings that, put back, would let a failed job succeed.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanFix))] private IReadOnlyList<WindowsFix>? _fixes;
    [ObservableProperty] private DateTime? _finishedAt;
    /// <summary>Where a Download job saved its files.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanShowFiles))] private string? _outputFolder;
    /// <summary>Package family name once installed (to launch it).</summary>
    [ObservableProperty] private string? _installedFamilyName;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIndeterminate))]
    private bool _progressKnown;

    public bool IsActive => State is JobState.Queued or JobState.Preparing or JobState.Downloading or JobState.Verifying or JobState.Installing;
    public bool IsFinished => State is JobState.Completed or JobState.Failed or JobState.Cancelled;
    public bool CanPause => State is JobState.Downloading;
    public bool CanResume => State is JobState.Paused or JobState.Failed or JobState.Cancelled;
    public bool CanCancel => IsActive || State == JobState.Paused;
    public bool IsIndeterminate => IsActive && !ProgressKnown;
    public bool IsCompleted => State == JobState.Completed;
    public bool IsFailed => State == JobState.Failed;
    public bool CanRemove => IsFinished;
    public bool ShowProgress => IsActive || State == JobState.Paused;
    public bool CanOpen => IsCompleted && ProductId is not null && Kind is JobKind.Install or JobKind.Update;
    public bool CanShowFiles => OutputFolder is not null;
    public bool CanFix => IsFailed && Fixes is { Count: > 0 };
    public bool CanDownloadAnyway => WaitingForUnmetered;
    /// <summary>
    /// The status line is worth showing. A failed job's message is shown once,
    /// as its error, so its status line only shows when it says something else.
    /// </summary>
    public bool ShowStatus => !IsFailed || (!string.IsNullOrWhiteSpace(StatusText) && StatusText != Error);

    /// <summary>
    /// What a finished job says after a restart. The saved text can be a
    /// step that was under way when the state changed ("Installing… 100%"),
    /// so anything that isn't a final word is replaced.
    /// </summary>
    public static string FinalStatusText(JobState state, JobKind kind, string? saved, string? error)
    {
        switch (state)
        {
            case JobState.Completed:
                if (saved is not null && (saved.StartsWith("Installed", StringComparison.Ordinal) || saved.StartsWith("Updated", StringComparison.Ordinal) || saved.StartsWith("Saved", StringComparison.Ordinal)))
                    return saved;
                return kind switch
                {
                    JobKind.Update => "Updated",
                    JobKind.Download => "Saved",
                    _ => "Installed",
                };
            case JobState.Cancelled:
                return "Cancelled";
            case JobState.Failed:
                return !string.IsNullOrWhiteSpace(error) ? error : "Didn't finish. Select Retry to try again.";
            default:
                return saved ?? "Waiting…";
        }
    }

    /// <summary>"12.4 MB of 80 MB · 5.1 MB/s · 13 s left" while downloading.</summary>
    public string TransferText
    {
        get
        {
            if (Total <= 0 || State is not (JobState.Downloading or JobState.Paused)) return "";
            var text = $"{Store.PackageNames.FormatSize(Received)} of {Store.PackageNames.FormatSize(Total)}";
            if (State == JobState.Downloading && BytesPerSecond > 1)
            {
                text += $"  ·  {Store.PackageNames.FormatSize((long)BytesPerSecond)}/s";
                var seconds = (Total - Received) / BytesPerSecond;
                if (seconds >= 1) text += seconds < 60 ? $"  ·  {(int)seconds} s left" : seconds < 3600 ? $"  ·  {(int)(seconds / 60)} min left" : $"  ·  {seconds / 3600:0.#} h left";
            }
            return text;
        }
    }
}
