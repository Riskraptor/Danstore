using CommunityToolkit.Mvvm.ComponentModel;
using DanStore.Core.Platform;
using DanStore.Core.Store;

namespace DanStore.Core.Jobs;

public enum JobState { Queued, Preparing, Downloading, Verifying, Installing, Completed, Failed, Cancelled, Paused }

public enum JobKind { Install, Update, Download, LocalPackage }

/// <summary>Where a waiting download moves in the line on the Downloads page.</summary>
public enum QueueMove { ToTop, Up, Down }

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
    /// <summary>
    /// Started while DanStore was closed: an app that is open isn't closed
    /// for its update. Windows switches to the new version when it closes.
    /// </summary>
    public bool KeepAppsOpen { get; init; }
    /// <summary>
    /// A package from another source, "source:id" ("winget:Git.Git",
    /// "kavangi:dannify"): its source installs it. Null for Store apps and
    /// package files. ProductId then holds the same text, so the queue keeps one line per package.
    /// </summary>
    public string? Package { get; init; }

    /// <summary>A job for a package from another source.</summary>
    public static JobRequest ForPackage(Sources.PackageRef package, string title, JobKind kind = JobKind.Install, string? publisher = null, string? iconUrl = null) => new()
    {
        ProductId = package.ToString(),
        Package = package.ToString(),
        Title = title,
        Kind = kind,
        Publisher = publisher,
        IconUrl = iconUrl,
    };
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
    /// <summary>
    /// An update that had nothing to do: the newest version Windows Update has
    /// for this PC was already installed (the Store can list a newer one that
    /// isn't for this PC).
    /// </summary>
    public bool WasUpToDate { get; internal set; }

    internal Task? RunTask { get; set; }
    internal bool PauseRequested { get; set; }
    internal InstallSource? Source { get; set; }
    /// <summary>Paused because DanStore was closing, not by the user: it carries on at the next start.</summary>
    internal bool PausedByQuit { get; set; }
    /// <summary>The user cancelled this attempt; it may still be stopping. Nothing pauses it then, so it can't come back.</summary>
    internal bool CancelRequested { get; set; }
    /// <summary>The user chose to download this one even on a metered connection.</summary>
    public bool AllowMetered { get; internal set; }
    /// <summary>
    /// What's left to do after it finished ("Restart your PC to finish
    /// setting up Zoom."), for the notification; null for nothing.
    /// </summary>
    public string? FollowUp { get; internal set; }
    /// <summary>The words a finished install ends with when they're more than "Installed" ("Installed for you. …").</summary>
    internal string? DoneText { get; set; }
    /// <summary>DanStore stopped waiting for an app's own installer, which may still be using its file.</summary>
    internal bool InstallerMayStillRun { get; set; }

    /// <summary>Forgets how the last attempt ended, for the next one.</summary>
    internal void ClearOutcome()
    {
        ErrorDetails = null;
        Website = null;
        StopHint = null;
        FollowUp = null;
        DoneText = null;
        InstallerMayStillRun = false;
    }

    /// <summary>The app's icon: a web address, or a logo file on this PC.</summary>
    [ObservableProperty] private string? _iconUrl;

    /// <summary>Held back because the connection is metered; "Download anyway" starts it.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanDownloadAnyway))] private bool _waitingForUnmetered;
    /// <summary>The PC has no internet: the job carries on by itself when it's back.</summary>
    [ObservableProperty] private bool _waitingForInternet;
    /// <summary>When <see cref="Source"/> was found: its download links are trusted for <see cref="ResolvedPlanCache.Lifetime"/>.</summary>
    internal DateTime SourceResolvedUtc { get; set; }
    /// <summary>The plan saved with the queue last time, until this job has one again.</summary>
    internal SavedPlan? SavedPlan { get; set; }
    /// <summary>When Install (or Resume) was clicked, as a <see cref="System.Diagnostics.Stopwatch"/> timestamp.</summary>
    internal long StartedTimestamp { get; set; }
    /// <summary>
    /// When the user last clicked this job's own Update, Resume or Try again
    /// button, where its Pause shows up next, as a <see cref="System.Diagnostics.Stopwatch"/>
    /// timestamp; 0 for never. Update all, Resume all and a job carrying on
    /// by itself click nothing there, and leave it be.
    /// </summary>
    internal long LastStartClick { get; set; }
    /// <summary>Which button that was, for the log: "Update", "Resume" or "Try again".</summary>
    internal string? LastStartButton { get; set; }

    /// <summary>
    /// The user clicked this job's own <paramref name="button"/> (Update, Resume
    /// or Try again), in the spot where its Pause shows up next: a Pause there
    /// just after is a second click on it (see <see cref="InstallManager.PauseUnlessDoubleClick"/>).
    /// </summary>
    public void NoteStartClick(string button)
    {
        LastStartClick = System.Diagnostics.Stopwatch.GetTimestamp();
        LastStartButton = button;
    }

    /// <summary>The parts of a bundle this attempt downloads instead of all of it; null for whole files.</summary>
    internal Packages.BundleSlice? Slice { get; set; }
    /// <summary>Downloading parts of the bundle failed once; this job downloads whole bundles from now on.</summary>
    internal bool WholeBundle { get; set; }

    /// <summary>"Only the parts this PC needs: 27.9 MB (the whole app is 86.8 MB)" while that is what downloads.</summary>
    [ObservableProperty] private string? _sizeNote;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsActive), nameof(IsFinished), nameof(CanPause), nameof(CanResume), nameof(CanCancel), nameof(IsIndeterminate),
        nameof(IsCompleted), nameof(IsFailed), nameof(CanOpen), nameof(CanRemove), nameof(ShowProgress), nameof(TransferText), nameof(CanFix), nameof(ShowStatus),
        nameof(SpokenProgress), nameof(ResumeName), nameof(IsWaiting), nameof(IsUnderway), nameof(HasErrorDetails), nameof(CanVisitWebsite))]
    private JobState _state;

    /// <summary>
    /// Its place in the line: of the jobs waiting for a download or install
    /// slot, the lowest starts first. Given when it joins the line (first
    /// come, first served) and swapped by Move to the top, up and down.
    /// </summary>
    [ObservableProperty] private int _queuePosition;

    /// <summary>Another waiting job is ahead of it in the line.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanReorder))] private bool _canMoveUp;
    /// <summary>Another waiting job is behind it in the line.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanReorder))] private bool _canMoveDown;

    /// <summary>Waiting its turn (queued, or paused), so it can move up or down the line.</summary>
    public bool IsWaiting => State is JobState.Queued or JobState.Paused;
    public bool CanReorder => CanMoveUp || CanMoveDown;

    /// <summary>What a failed job says when nothing said why.</summary>
    public const string DidNotFinish = "Didn't finish. You can try again.";

    // A failed or cancelled job says so in its final words, never a step from
    // before: "Finish setup in the installer window…" once stayed beside the error.
    partial void OnStateChanged(JobState value)
    {
        if (value == JobState.Failed && string.IsNullOrWhiteSpace(Error)) Error = DidNotFinish;
        if (value is JobState.Failed or JobState.Cancelled) StatusText = FinalStatusText(value, Kind, StatusText, Error);
        // The next failure starts closed again, as a short line.
        if (value != JobState.Failed) ShowErrorMore = false;
    }

    /// <summary>0..1 over the whole job.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SpokenProgress))] private double _progress;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowStatus))] private string _statusText = "Waiting…";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(TransferText), nameof(SpokenProgress))] private long _received;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(TransferText), nameof(SpokenProgress))] private long _total;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(TransferText))] private double _bytesPerSecond;
    /// <summary>How long the download should still take, once that is known well enough to show.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SpokenProgress))] private TimeSpan? _timeLeft;
    [ObservableProperty] private string? _version;
    /// <summary>
    /// What stopped it, in full: a headline sentence first ("Microsoft's servers are busy."),
    /// then what to do. Saved whole; the line shows <see cref="ErrorHeadline"/> and keeps
    /// the rest, <see cref="ErrorMore"/>, under Details.
    /// </summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowStatus), nameof(ErrorHeadline), nameof(ErrorMore), nameof(HasErrorMore), nameof(ErrorSpoken))]
    private string? _error;
    /// <summary>A failure's code, for whoever looks into it ("Exit code 1603"); never part of <see cref="Error"/>.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasErrorDetails), nameof(ErrorSpoken))] private string? _errorDetails;
    /// <summary>The failed line's Details are open: the rest of the message, the code and "Report this problem".</summary>
    [ObservableProperty] private bool _showErrorMore;
    /// <summary>The publisher's website, offered when only the publisher can help with a failed desktop app.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanVisitWebsite))] private string? _website;
    /// <summary>
    /// Why there's no Cancel: an app's own installer is running, and only it
    /// can stop itself ("The installer is running. Close its window to stop
    /// it."). Null when Cancel works.
    /// </summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanCancel), nameof(HasStopHint))] private string? _stopHint;
    /// <summary>Windows settings that, put back, would let a failed job succeed.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanFix))] private IReadOnlyList<WindowsFix>? _fixes;
    [ObservableProperty] private DateTime? _finishedAt;
    /// <summary>Where a Download job saved its files.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanShowFiles))] private string? _outputFolder;
    /// <summary>Package family name once installed (to launch it).</summary>
    [ObservableProperty] private string? _installedFamilyName;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIndeterminate), nameof(SpokenProgress))]
    private bool _progressKnown;

    /// <summary>The progress in words, for screen readers: "Downloading, 48 percent, 12.1 MB of 25.3 MB".</summary>
    public string SpokenProgress => SpokenText.Progress(this);

    /// <summary>The button that starts it again, by what it does now: "Resume Spotify" or "Try Spotify again".</summary>
    public string ResumeName => State == JobState.Paused ? $"Resume {Title}" : $"Try {Title} again";

    public bool IsActive => State is JobState.Queued or JobState.Preparing or JobState.Downloading or JobState.Verifying or JobState.Installing;
    public bool IsFinished => State is JobState.Completed or JobState.Failed or JobState.Cancelled;
    public bool CanPause => State is JobState.Queued or JobState.Preparing or JobState.Downloading;
    public bool CanResume => State is JobState.Paused or JobState.Failed or JobState.Cancelled;
    /// <summary>Started and not finished: running, waiting its turn, or paused.</summary>
    public bool IsUnderway => IsActive || State == JobState.Paused;
    /// <summary>Under way and DanStore can stop it (not while an app's own installer runs: see <see cref="StopHint"/>).</summary>
    public bool CanCancel => IsUnderway && StopHint is null;
    public bool HasStopHint => StopHint is not null;
    public bool HasErrorDetails => IsFailed && !string.IsNullOrWhiteSpace(ErrorDetails);
    /// <summary>The first sentence of <see cref="Error"/>: all a failed line says until Details is opened.</summary>
    public string ErrorHeadline => ErrorText.HeadlineOf(Error, Title);
    /// <summary>What <see cref="Error"/> says after its headline; null when it's one sentence.</summary>
    public string? ErrorMore => ErrorText.Split(Error, Title).Details;
    public bool HasErrorMore => ErrorMore is not null;
    /// <summary>All of the failure and its code, for screen readers: "Something went wrong. Try again. … Error code 0x80004005".</summary>
    public string? ErrorSpoken => string.IsNullOrWhiteSpace(ErrorDetails) ? Error : $"{Error} {ErrorDetails}";
    public bool CanVisitWebsite => IsFailed && Website is not null;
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
                return !string.IsNullOrWhiteSpace(error) ? error : DidNotFinish;
            default:
                return saved ?? "Waiting…";
        }
    }

    /// <summary>
    /// "12.4 MB of 80 MB" kept while paused. While downloading, <see cref="StatusText"/>
    /// already says "Downloading 12.4 MB of 80 MB · 5.1 MB/s · 13 s left".
    /// </summary>
    public string TransferText => State == JobState.Paused ? ProgressText.Kept(Received, Total) : "";
}
