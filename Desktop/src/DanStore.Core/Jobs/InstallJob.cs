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
    }

    public JobRequest Request { get; }
    public string Id { get; } = Guid.NewGuid().ToString("N");
    public string Title => Request.Title;
    public string? Publisher => Request.Publisher;
    public string? IconUrl => Request.IconUrl;
    public string? ProductId => Request.ProductId;
    public JobKind Kind => Request.Kind;
    public DateTime QueuedAt { get; internal set; } = DateTime.Now;

    internal CancellationTokenSource? Cancellation { get; set; }
    /// <summary>The app was open, so its new version takes over when it closes.</summary>
    internal bool FinishesOnClose { get; set; }

    internal Task? RunTask { get; set; }
    internal bool PauseRequested { get; set; }
    internal InstallSource? Source { get; set; }
    /// <summary>When <see cref="Source"/> was found: its download links are trusted for <see cref="ResolvedPlanCache.Lifetime"/>.</summary>
    internal DateTime SourceResolvedUtc { get; set; }
    /// <summary>The plan saved with the queue last time, until this job has one again.</summary>
    internal SavedPlan? SavedPlan { get; set; }
    /// <summary>When Install (or Resume) was clicked, as a <see cref="System.Diagnostics.Stopwatch"/> timestamp.</summary>
    internal long StartedTimestamp { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsActive), nameof(IsFinished), nameof(CanPause), nameof(CanResume), nameof(CanCancel), nameof(IsIndeterminate),
        nameof(IsCompleted), nameof(IsFailed), nameof(CanOpen), nameof(CanRemove), nameof(ShowProgress), nameof(TransferText), nameof(CanFix))]
    private JobState _state;

    /// <summary>0..1 over the whole job.</summary>
    [ObservableProperty] private double _progress;
    [ObservableProperty] private string _statusText = "Waiting…";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(TransferText))] private long _received;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(TransferText))] private long _total;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(TransferText))] private double _bytesPerSecond;
    /// <summary>How long the download should still take, once that is known well enough to show.</summary>
    [ObservableProperty] private TimeSpan? _timeLeft;
    [ObservableProperty] private string? _version;
    [ObservableProperty] private string? _error;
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
    public bool CanPause => State is JobState.Queued or JobState.Preparing or JobState.Downloading;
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

    /// <summary>
    /// "12.4 MB of 80 MB" kept while paused. While downloading, <see cref="StatusText"/>
    /// already says "Downloading 12.4 MB of 80 MB · 5.1 MB/s · 13 s left".
    /// </summary>
    public string TransferText => State == JobState.Paused ? ProgressText.Kept(Received, Total) : "";
}
