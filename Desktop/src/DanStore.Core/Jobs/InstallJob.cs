using CommunityToolkit.Mvvm.ComponentModel;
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
    public DateTime QueuedAt { get; } = DateTime.Now;

    internal CancellationTokenSource? Cancellation { get; set; }
    internal bool PauseRequested { get; set; }
    internal InstallSource? Source { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsActive), nameof(IsFinished), nameof(CanPause), nameof(CanResume), nameof(CanCancel), nameof(IsIndeterminate))]
    private JobState _state;

    /// <summary>0..1 over the whole job.</summary>
    [ObservableProperty] private double _progress;
    [ObservableProperty] private string _statusText = "Waiting…";
    [ObservableProperty] private long _received;
    [ObservableProperty] private long _total;
    [ObservableProperty] private double _bytesPerSecond;
    [ObservableProperty] private string? _version;
    [ObservableProperty] private string? _error;
    [ObservableProperty] private DateTime? _finishedAt;
    /// <summary>Where a Download job saved its files.</summary>
    [ObservableProperty] private string? _outputFolder;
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
}
