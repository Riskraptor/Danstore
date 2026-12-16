using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using DanStore.Core.Downloads;
using DanStore.Core.Library;
using DanStore.Core.Platform;
using DanStore.Core.Serialization;
using DanStore.Core.Settings;
using DanStore.Core.Store;

namespace DanStore.Core.Jobs;

/// <summary>
/// Runs the install queue: several downloads at once, one Windows install
/// at a time (Windows serialises them anyway), pause and resume without
/// losing what was downloaded, and clear messages when something fails.
/// </summary>
public sealed partial class InstallManager
{
    private readonly StoreService _store;
    private readonly IPlatform _platform;
    private readonly Downloader _downloader;
    private readonly LibraryStore _library;
    private readonly Func<AppSettings> _settings;
    private readonly AppPaths _paths;
    private readonly Action<Action> _post;
    private readonly SlotGate _downloadSlots;
    /// <summary>One Windows install at a time; the next goes by the order of the line, like downloads.</summary>
    private readonly SlotGate _installSlot = new(1);
    /// <summary>Plans found at the same time for installs (not background ones, which the plan cache limits).</summary>
    private readonly SemaphoreSlim _resolveSlots = new(4, 4);

    /// <summary>
    /// What the last search for each product's files found: null when it found
    /// them, else why not. Kept in memory for the session, so a card or a page
    /// can say "only the Microsoft Store can install it" without asking again.
    /// </summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, InstallBlockedException?> _outcomes = new(StringComparer.OrdinalIgnoreCase);

    public InstallManager(StoreService store, IPlatform platform, Downloader downloader, LibraryStore library, Func<AppSettings> settings, AppPaths paths, Action<Action> post)
    {
        _store = store;
        _platform = platform;
        _downloader = downloader;
        _library = library;
        _settings = settings;
        _paths = paths;
        _post = post;
        _downloadSlots = new SlotGate(Math.Clamp(settings().ParallelDownloads, 1, 8));
        Jobs.CollectionChanged += (_, e) =>
        {
            if (e.NewItems is not null)
                foreach (InstallJob job in e.NewItems) job.PropertyChanged += OnJobChanged;
            if (e.OldItems is not null)
                foreach (InstallJob job in e.OldItems) LeaveBatch(job);
            RefreshOverall();
            RefreshLine();
        };
    }

    /// <summary>How many apps download at once. Changing it takes effect straight away.</summary>
    public int ParallelDownloads
    {
        get => _downloadSlots.Limit;
        set => _downloadSlots.Limit = Math.Clamp(value, 1, 8);
    }

    // ---- Metered connections ----

    private volatile bool _metered;
    private TaskCompletionSource _networkRulesChanged = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// The internet connection is metered (a phone hotspot, a data plan).
    /// With "Pause downloads on metered connections" on, new downloads wait
    /// until it isn't, unless the user picks "Download anyway".
    /// </summary>
    public bool OnMeteredConnection
    {
        get => _metered;
        set
        {
            if (_metered == value) return;
            _metered = value;
            NetworkRulesChanged();
        }
    }

    /// <summary>Starts a job that is waiting for a non-metered connection.</summary>
    public void DownloadAnyway(InstallJob job)
    {
        job.AllowMetered = true;
        NetworkRulesChanged();
    }

    /// <summary>Call when the metered setting changes, so waiting jobs look again.</summary>
    public void NetworkRulesChanged() =>
        Interlocked.Exchange(ref _networkRulesChanged, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult();

    private bool MustWaitForUnmetered(InstallJob job) => _metered && !job.AllowMetered && _settings().PauseOnMeteredConnections;

    private async Task WaitForUnmeteredAsync(InstallJob job, CancellationToken ct)
    {
        var waiting = false;
        while (true)
        {
            var changed = Volatile.Read(ref _networkRulesChanged).Task;
            if (!MustWaitForUnmetered(job)) break;
            if (!waiting)
            {
                waiting = true;
                Log.Info($"{job.Title}: waiting for a non-metered connection.");
                Set(job, j =>
                {
                    j.WaitingForUnmetered = true;
                    j.State = JobState.Queued;
                    j.ProgressKnown = false;
                    j.StatusText = "Waiting for a non-metered connection";
                });
            }
            await changed.WaitAsync(ct).ConfigureAwait(false);
        }
        if (waiting) Set(job, j => j.WaitingForUnmetered = false);
    }

    // ---- No internet ----

    /// <summary>Whether the PC is online: the downloader's, so both agree.</summary>
    public InternetState Internet => _downloader.Internet;

    /// <summary>How long a job waiting for the internet waits before trying anyway (Windows can be wrong about it).</summary>
    internal TimeSpan InternetRecheck { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// A step failed for want of a connection while Windows says there's no
    /// internet (or it has only just come back): wait, don't fail.
    /// </summary>
    private bool WaitsForInternet(Exception ex, CancellationToken ct) =>
        !ct.IsCancellationRequested && Internet.OfflineWithin(JustBack) && IsNetworkFailure(ex);

    /// <summary>How soon after the internet comes back a failure to connect is still put down to it.</summary>
    private static readonly TimeSpan JustBack = TimeSpan.FromSeconds(30);

    /// <summary>No connection could be made, or it dropped or timed out (not a server saying no, nor a full disk).</summary>
    internal static bool IsNetworkFailure(Exception ex) => ex switch
    {
        HttpRequestException h => h.StatusCode is null,
        StoreServiceException { StatusCode: null, InnerException: { } inner } => IsNetworkCause(inner),
        DownloadFailedException { InnerException: { } inner } => IsNetworkCause(inner),
        // A time-out inside the HTTP stack (the user cancelling is handled before this is asked).
        OperationCanceledException => true,
        _ => false,
    };

    private static bool IsNetworkCause(Exception ex) => ex switch
    {
        Fe3CallException f => f.Problem is Fe3Problem.Unreachable or Fe3Problem.TimedOut,
        HttpRequestException h => h.StatusCode is null,
        // A dropped connection or a sign-in page, not a file on this PC (locked, full drive, no access).
        IOException io => !LocalFileProblem.IsLocal(io),
        OperationCanceledException => true,
        _ => false,
    };

    /// <summary>Shows the job waiting for the internet until it's back (or a while has passed), then lets it try again.</summary>
    private async Task WaitForInternetAsync(InstallJob job, Exception ex, CancellationToken ct)
    {
        Log.Info($"{job.Title}: no internet ({ex.Message}); carrying on when it's back.");
        Set(job, j =>
        {
            j.WaitingForInternet = true;
            j.State = JobState.Queued;
            j.BytesPerSecond = 0;
            j.TimeLeft = null;
            j.StatusText = ProgressText.Waiting(offline: true, j.Received, j.Total);
        });
        await Internet.WaitAsync(InternetRecheck, ct).ConfigureAwait(false);
        Set(job, j => j.WaitingForInternet = false);
    }

    /// <summary>Install plans found ahead of time (see <see cref="Prefetch"/>).</summary>
    public ResolvedPlanCache Plans { get; init; } = new();

    /// <summary>The whole queue as one bar, for the taskbar and the top of the Updates page.</summary>
    public OverallProgress Overall { get; } = new();

    /// <summary>The first wait when Windows is busy; each retry waits longer.</summary>
    internal TimeSpan BusyRetryDelay { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Explains network failures (blocked servers). Replaceable for tests.</summary>
    public NetworkCheck Network { get; init; } = new();

    /// <summary>Newest first (the Downloads page shows them in <see cref="ListOrder"/>). Changed on the UI thread only.</summary>
    public ObservableCollection<InstallJob> Jobs { get; } = [];

    /// <summary>Raised on the UI thread when a job completes, fails or is cancelled.</summary>
    public event Action<InstallJob>? JobFinished;

    public int ActiveCount => Jobs.Count(j => j.IsActive);

    /// <summary>The app Windows is installing right now, if any.</summary>
    public InstallJob? InstallingNow => Jobs.ToArray().FirstOrDefault(j => j.State == JobState.Installing);

    /// <summary>
    /// Returns once no app is being installed: DanStore's own update waits for
    /// that, as closing DanStore halfway through an install would leave it
    /// unrecorded (or, for an app's own installer, running unwatched).
    /// <paramref name="waiting"/> is told each app it waits for.
    /// </summary>
    public async Task WaitForInstallsAsync(Action<InstallJob> waiting, CancellationToken ct)
    {
        while (InstallingNow is { } job)
        {
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void OnChanged(object? sender, PropertyChangedEventArgs e)
            {
                if (e.PropertyName == nameof(InstallJob.State) && job.State != JobState.Installing) done.TrySetResult();
            }
            job.PropertyChanged += OnChanged;
            try
            {
                if (job.State != JobState.Installing) continue;
                waiting(job);
                Log.Info($"Waiting for {job.Title} to finish installing.");
                await done.Task.WaitAsync(ct).ConfigureAwait(true);
            }
            finally
            {
                job.PropertyChanged -= OnChanged;
            }
        }
    }

    public InstallJob? FindActive(string productId) =>
        Jobs.FirstOrDefault(j => (j.IsActive || j.State == JobState.Paused) && string.Equals(j.ProductId, productId, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Queues a job (call on the UI thread). An app already in the queue isn't
    /// added twice, and its finished lines from before go: one line per app.
    /// </summary>
    public InstallJob Enqueue(JobRequest request)
    {
        if (request.ProductId is { } id && FindActive(id) is { } existing)
        {
            if (existing.State == JobState.Paused) Resume(existing);
            DropReplacedLines(existing);
            return existing;
        }
        var job = new InstallJob(request);
        Jobs.Insert(0, job);
        DropReplacedLines(job);
        Start(job);
        return job;
    }

    // ---- One line per app ----

    /// <summary>
    /// Two lines are for the same app: the same Store product, else the same
    /// installed package family, else the same file. Saved installer files
    /// (with Show files) are a line of their own, apart from installs; an
    /// update replaces an install's line.
    /// </summary>
    internal static bool SameApp(InstallJob a, InstallJob b)
    {
        if ((a.Kind == JobKind.Download) != (b.Kind == JobKind.Download)) return false;
        if (a.ProductId is { } id && b.ProductId is { } other) return string.Equals(id, other, StringComparison.OrdinalIgnoreCase);
        if (a.InstalledFamilyName is { } family && b.InstalledFamilyName is { } otherFamily) return string.Equals(family, otherFamily, StringComparison.OrdinalIgnoreCase);
        return a.Request.LocalPath is { } path && b.Request.LocalPath is { } otherPath && string.Equals(path, otherPath, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Takes away the finished lines (installed, failed, cancelled) this job
    /// replaces, as the Microsoft Store shows one line per app. Their files
    /// stay: this job uses the same download folder (call on the UI thread).
    /// </summary>
    private void DropReplacedLines(InstallJob job)
    {
        foreach (var old in Jobs.ToArray())
        {
            if (old != job && old.IsFinished && SameApp(old, job)) Jobs.Remove(old);
        }
    }

    // ---- The order of the line ----

    private int _lastPosition;
    private readonly object _lineLock = new();

    /// <summary>The jobs waiting their turn (queued or paused), the next to start first.</summary>
    public IReadOnlyList<InstallJob> Waiting() => Jobs.ToArray().Where(j => j.IsWaiting).OrderBy(j => j.QueuePosition).ToList();

    /// <summary>
    /// The Downloads page's order: the line first (running and waiting, the
    /// next to start at the top), then the finished ones, the latest first.
    /// </summary>
    public static IReadOnlyList<InstallJob> ListOrder(IEnumerable<InstallJob> jobs)
    {
        var all = jobs.ToList();
        return all.Where(j => !j.IsFinished).OrderBy(j => j.QueuePosition)
            .Concat(all.Where(j => j.IsFinished).OrderByDescending(j => j.FinishedAt ?? j.QueuedAt))
            .ToList();
    }

    /// <summary>
    /// Moves a waiting job to the top of the line, or one place up or down
    /// among the waiting jobs (call on the UI thread). Running jobs carry on;
    /// the order decides which waiting job starts next. False when it can't go that way.
    /// </summary>
    public bool Move(InstallJob job, QueueMove move)
    {
        var line = Waiting().ToList();
        var from = line.IndexOf(job);
        var to = move switch
        {
            QueueMove.ToTop => 0,
            QueueMove.Up => from - 1,
            _ => from + 1,
        };
        if (from < 0 || to < 0 || to >= line.Count || to == from) return false;
        // The waiting jobs trade the places they hold, so a running job's place never changes.
        var places = line.Select(j => j.QueuePosition).ToList();
        line.RemoveAt(from);
        line.Insert(to, job);
        for (var i = 0; i < line.Count; i++) line[i].QueuePosition = places[i];
        Log.Info($"{job.Title}: moved {(move == QueueMove.ToTop ? "to the top" : move == QueueMove.Up ? "up" : "down")} the line, {to + 1} of {line.Count} waiting");
        RefreshLine();
        SaveQueue();
        return true;
    }

    /// <summary>Which waiting jobs can move up or down, for their menus.</summary>
    private void RefreshLine()
    {
        lock (_lineLock)
        {
            var all = Jobs.ToArray();
            var line = all.Where(j => j.IsWaiting).OrderBy(j => j.QueuePosition).ToList();
            foreach (var job in all)
            {
                var i = line.IndexOf(job);
                job.CanMoveUp = i > 0;
                job.CanMoveDown = i >= 0 && i < line.Count - 1;
            }
        }
    }

    /// <summary>The user pauses a job: it keeps what it downloaded and waits for Resume.</summary>
    /// <param name="how">Which Pause, for the log: "Pause on the Downloads page".</param>
    public void Pause(InstallJob job, string how = "Pause")
    {
        // A job the user cancelled, still stopping, stays cancelled (a Pause all can come just after).
        if (!job.CanPause || job.CancelRequested) return;
        // A second Pause while the job is still stopping from the first changes nothing, and says nothing.
        if (!job.PauseRequested) Log.Info($"{job.Title}: paused by the user ({how}) {PausedWhile(job)}.");
        job.PauseRequested = true;
        job.Cancellation?.Cancel();
    }

    /// <summary>
    /// How soon after a click on a job's own Update, Resume or Try again
    /// button a Pause in that same spot is taken for a second click on it.
    /// </summary>
    public static readonly TimeSpan SecondClickTime = TimeSpan.FromSeconds(1);

    /// <summary>
    /// The user's Pause from a button that takes the place of the one that
    /// started the job: an Updates row's Pause (where its Update and Resume
    /// were), and the Pause on the Downloads page and on an app's page (where
    /// Resume or Try again was). Within <see cref="SecondClickTime"/> of a
    /// click on that button (<see cref="InstallJob.NoteStartClick"/>) it is
    /// taken for a second click on it, and ignored; the log says so. Update
    /// all, Resume all and a job carrying on by itself click no button there,
    /// so a Pause just after them pauses. Returns whether it paused.
    /// </summary>
    public bool PauseUnlessDoubleClick(InstallJob job, string how)
    {
        if (!job.CanPause || job.CancelRequested) return false;
        if (job.LastStartClick != 0 && Stopwatch.GetElapsedTime(job.LastStartClick) is var since && since < SecondClickTime)
        {
            Log.Info(string.Create(CultureInfo.InvariantCulture,
                $"{job.Title}: ignored {how} {since.TotalMilliseconds:0} ms after {job.LastStartButton} was clicked in the same spot (a double click)."));
            return false;
        }
        Pause(job, how);
        return true;
    }

    /// <summary>
    /// The user clicked a job's own Resume button (Try again, for one that
    /// failed or was cancelled): resumes it, and notes the click, as its Pause
    /// shows up in that spot next (see <see cref="PauseUnlessDoubleClick"/>).
    /// </summary>
    public void ResumeClicked(InstallJob job)
    {
        if (!job.CanResume) return;
        job.NoteStartClick(job.State == JobState.Paused ? "Resume" : "Try again");
        Resume(job);
    }

    /// <summary>For the log: what a job being paused was doing, for how long, and how much it had.</summary>
    private static string PausedWhile(InstallJob job)
    {
        var doing = job.State switch
        {
            JobState.Queued when job.WaitingForUnmetered => "while waiting for a connection that isn't metered",
            JobState.Queued when job.WaitingForInternet => "while waiting for the internet",
            JobState.Queued => "while waiting its turn",
            JobState.Preparing => "while getting ready",
            JobState.Downloading => "while downloading",
            JobState.Verifying => "while checking the download",
            _ => $"while {job.State}",
        };
        // The log is read by us, the same way on every PC: "2.1 s", "1,234".
        var since = job.StartedTimestamp == 0 ? "" : string.Create(CultureInfo.InvariantCulture, $", {Stopwatch.GetElapsedTime(job.StartedTimestamp).TotalSeconds:0.0} s after it started");
        var bytes = job.Total > 0 ? string.Create(CultureInfo.InvariantCulture, $", with {job.Received:N0} of {job.Total:N0} bytes") : "";
        return doing + since + bytes;
    }

    public void Resume(InstallJob job)
    {
        if (!job.CanResume) return;
        Start(job);
    }

    public void Cancel(InstallJob job)
    {
        job.CancelRequested = true;
        job.PauseRequested = false;
        if (job.State == JobState.Paused)
        {
            DiscardFiles(job);
            Finish(job, JobState.Cancelled, "Cancelled");
            return;
        }
        job.Cancellation?.Cancel();
    }

    public void Remove(InstallJob job)
    {
        if (job.IsActive) return;
        // A failed job kept its partial download for Retry; gone from the list, nothing can retry it.
        // (Not an installer DanStore stopped watching: it may still be running from its file.)
        if (job.State == JobState.Failed && !job.InstallerMayStillRun) DiscardFiles(job);
        Jobs.Remove(job);
    }

    public void ClearFinished()
    {
        foreach (var job in Jobs.Where(j => j.IsFinished).ToList()) Remove(job);
    }

    private void Start(InstallJob job)
    {
        // New, or tried again after it finished: to the end of the line. A paused job keeps its place.
        if (job.QueuePosition == 0 || job.IsFinished) job.QueuePosition = Interlocked.Increment(ref _lastPosition);
        var cts = new CancellationTokenSource();
        job.Cancellation = cts;
        job.PauseRequested = false;
        job.PausedByQuit = false;
        job.CancelRequested = false;
        job.WaitingForUnmetered = false;
        job.WaitingForInternet = false;
        job.Error = null;
        job.Fixes = null;
        job.FinishesOnClose = false;
        job.WasUpToDate = false;
        job.ClearOutcome();
        job.StartedTimestamp = Stopwatch.GetTimestamp();
        job.State = JobState.Queued;
        job.StatusText = ProgressText.GettingReady;
        job.BytesPerSecond = 0;
        job.TimeLeft = null;
        // A resumed download keeps its bar where it stopped.
        if (job.Total > 0 && job.Received > 0)
        {
            job.Progress = Math.Clamp((double)job.Received / job.Total, 0, 1);
            job.ProgressKnown = true;
        }
        else
        {
            job.ProgressKnown = false;
        }
        JoinBatch(job);
        RefreshLine();
        job.RunTask = Task.Run(() => RunAsync(job, cts.Token));
    }

    // ---- Finding what to download ahead of time ----

    /// <summary>
    /// Finds what an app needs downloaded on this PC in the background (when
    /// its page opens, or when the update check finds an update for it), so
    /// Install or Update can start downloading at once. A few run at a time,
    /// at a lower priority than installs; cancelling <paramref name="ct"/>
    /// calls it off while it still waits its turn.
    /// </summary>
    public void Prefetch(string productId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(productId)) return;
        var settings = _settings();
        // Opening the Store's connections now gives the search a head start (a no-op if they were opened lately).
        _ = _store.Http.PrewarmAsync(StoreHttp.StoreHosts, CancellationToken.None);
        Plans.Prefetch(PlanKey(productId, settings), c => ResolveLimitedAsync(productId, settings.PreferUserScope, c), ct);
    }

    /// <summary>
    /// The version installing or updating <paramref name="productId"/> gets on
    /// this PC, once the plan being found ahead of time is ready; null when no
    /// plan is ready or on its way. Only for showing: it never starts a search.
    /// </summary>
    public async Task<string?> PlannedVersionAsync(string productId, CancellationToken ct = default)
    {
        if (Plans.WhenFound(PlanKey(productId, _settings())) is not { } found) return null;
        try
        {
            return (await found.WaitAsync(ct).ConfigureAwait(false)).Source.Version;
        }
        catch (Exception)
        {
            // Called off, or not found: Install finds it again and says why if it fails.
            return null;
        }
    }

    /// <summary>
    /// What the last search for <paramref name="productId"/>'s files found this
    /// session: false when none has finished; else true, with why it couldn't
    /// be installed (null when the files were found). Never starts a search.
    /// </summary>
    public bool TryGetPlanOutcome(string productId, out InstallBlockedException? blocked) =>
        _outcomes.TryGetValue(productId, out blocked);

    /// <summary>
    /// Waits for the search found ahead of time (see <see cref="Prefetch"/>) to
    /// finish, like <see cref="PlannedVersionAsync"/>; afterwards
    /// <see cref="TryGetPlanOutcome"/> has its result. Returns at once when no
    /// search is on its way.
    /// </summary>
    public async Task WhenPlanSettledAsync(string productId, CancellationToken ct = default)
    {
        if (Plans.WhenFound(PlanKey(productId, _settings())) is not { } found) return;
        try
        {
            await found.WaitAsync(ct).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Called off or blocked: the outcome (if any) is already noted.
        }
    }

    private string PlanKey(string productId, AppSettings settings) =>
        ResolvedPlanCache.Key(productId, _store.Market, _platform.SystemArchitecture, settings.PreferUserScope);

    private async Task<InstallSource> ResolveLimitedAsync(string productId, bool preferUserScope, CancellationToken ct)
    {
        await _resolveSlots.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            InstallSource source;
            try
            {
                source = await _store.ResolveAsync(productId, preferUserScope, false, ct).ConfigureAwait(false);
                _outcomes[productId] = null;
            }
            catch (InstallBlockedException ex)
            {
                _outcomes[productId] = ex;
                throw;
            }
            if (source is MsixSource msix)
            {
                // The download servers are known now: connect to them, and read the
                // bundle's table of contents, before Install is clicked.
                _ = _downloader.PrewarmAsync(msix.Urls.Values, CancellationToken.None);
                _ = ReadBundleAheadAsync(msix);
            }
            return source;
        }
        finally
        {
            _resolveSlots.Release();
        }
    }

    /// <summary>What a job downloads and installs, and whether it was found before this attempt (so its links may have gone stale).</summary>
    private sealed record PlannedSource(InstallSource Source, bool FromEarlier);

    /// <summary>
    /// The plan for a job, the quickest way there is: the one it had before a
    /// pause, the one saved with the queue, one found ahead of time, or else
    /// one found now. Plans older than <see cref="ResolvedPlanCache.Lifetime"/>
    /// are found again (the bytes already downloaded are kept when the files
    /// haven't changed).
    /// </summary>
    private async Task<PlannedSource> GetSourceAsync(InstallJob job, AppSettings settings, bool allFrameworks, CancellationToken ct)
    {
        var id = job.ProductId!;
        if (allFrameworks)
        {
            Set(job, j =>
            {
                j.State = JobState.Preparing;
                j.StatusText = "Getting every component this app might need…";
                j.ProgressKnown = false;
            });
            var everything = await _store.ResolveAsync(id, settings.PreferUserScope, true, ct).ConfigureAwait(false);
            return Use(job, everything, Plans.UtcNow, "found again with every framework", fromEarlier: false);
        }
        if (job.Source is { } kept && Plans.IsFresh(job.SourceResolvedUtc))
            return Use(job, kept, job.SourceResolvedUtc, "kept from before", fromEarlier: true);
        if (job.SavedPlan is { } saved && Plans.IsFresh(saved.ResolvedUtc) && saved.ToSource() is { } restored)
        {
            // Only installing needs the full catalog entry; it is fetched while the download runs.
            _ = _store.GetCatalogProductAsync(id, CancellationToken.None).ContinueWith(t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
            return Use(job, restored, saved.ResolvedUtc, "saved with the queue", fromEarlier: true);
        }
        var key = PlanKey(id, settings);
        if (Plans.TryGet(key, out var ready)) return Use(job, ready.Source, ready.ResolvedUtc, "found ahead of time", fromEarlier: true);

        Set(job, j =>
        {
            j.State = JobState.Preparing;
            j.StatusText = ProgressText.GettingReady;
        });
        var plan = await Plans.GetAsync(key, c => ResolveLimitedAsync(id, settings.PreferUserScope, c), ct).ConfigureAwait(false);
        return Use(job, plan.Source, plan.ResolvedUtc, "found now", fromEarlier: false);
    }

    private PlannedSource Use(InstallJob job, InstallSource source, DateTime resolvedUtc, string how, bool fromEarlier)
    {
        job.Source = source;
        job.SourceResolvedUtc = resolvedUtc;
        job.SavedPlan = null;
        var age = Plans.UtcNow - resolvedUtc;
        Log.Info($"{job.Title}: plan {how}{(age >= TimeSpan.FromSeconds(1) ? $" {age.TotalMinutes:0.#} min ago" : "")}, " +
                 $"{Stopwatch.GetElapsedTime(job.StartedTimestamp).TotalMilliseconds:0} ms after the click");
        Set(job, j =>
        {
            j.Version = source.Version;
            if (j.Total <= 0 && source.DownloadSize > 0) j.Total = source.DownloadSize;
        });
        // A desktop app's installer link is the publisher's, and can move at any
        // time: one that stopped working has the manifest read once more for a new one.
        return new PlannedSource(source, fromEarlier || source is Win32Source);
    }

    /// <summary>Forgets a job's plan everywhere, so the next step finds it again.</summary>
    private void ForgetPlan(InstallJob job, AppSettings settings)
    {
        job.Source = null;
        job.SavedPlan = null;
        if (job.ProductId is { } id) Plans.Invalidate(PlanKey(id, settings));
    }

    /// <summary>Links that stopped working for good, or a file Windows Update no longer hands out: a newer plan may work.</summary>
    private static bool IsStalePlan(Exception ex) => ex switch
    {
        StoreServiceException => true,
        DownloadFailedException { InnerException: HttpRequestException { StatusCode: HttpStatusCode.Forbidden or HttpStatusCode.NotFound or HttpStatusCode.Gone or HttpStatusCode.Unauthorized } } => true,
        _ => false,
    };

    /// <summary>A plan saved with the queue has a stand-in catalog entry; the real one (fetched meanwhile) is put in before installing.</summary>
    private async Task<InstallSource> WithCatalogAsync(InstallSource source, CancellationToken ct)
    {
        if (source is not MsixSource { Product.Packages.Count: 0 } msix) return source;
        try
        {
            var product = await _store.GetCatalogProductAsync(msix.ProductId, ct).WaitAsync(TimeSpan.FromSeconds(15), ct).ConfigureAwait(false);
            return product is null ? source : msix with { Product = product };
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            Log.Warn($"{msix.Title}: couldn't fetch its catalog entry again ({ex.Message}); installing from the saved plan");
            return source;
        }
    }

    // ---- The whole queue as one bar ----

    private readonly object _overallLock = new();
    private readonly List<InstallJob> _batch = [];
    private bool _batchChanged;

    /// <summary>The jobs the overall bar counts: those started since the queue was last idle.</summary>
    public IReadOnlyList<InstallJob> Batch
    {
        get
        {
            lock (_overallLock) return _batch.ToList();
        }
    }

    private void JoinBatch(InstallJob job)
    {
        lock (_overallLock)
        {
            // Nothing else running or paused: this starts a new batch.
            if (!_batch.Any(j => j != job && (j.IsActive || j.State == JobState.Paused))) _batch.Clear();
            if (!_batch.Contains(job))
            {
                _batch.Add(job);
                _batchChanged = true;
            }
        }
        RefreshOverall();
    }

    private void LeaveBatch(InstallJob job)
    {
        job.PropertyChanged -= OnJobChanged;
        lock (_overallLock) _batchChanged |= _batch.Remove(job);
    }

    private void OnJobChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(InstallJob.State) or nameof(InstallJob.Progress) or nameof(InstallJob.ProgressKnown) or nameof(InstallJob.Received)
            or nameof(InstallJob.Total) or nameof(InstallJob.TimeLeft))
            RefreshOverall();
        if (e.PropertyName == nameof(InstallJob.State)) RefreshLine();
    }

    private void RefreshOverall()
    {
        lock (_overallLock)
        {
            var summary = ProgressSummary.Of(_batch);
            var verb = _batch.Count > 0 && _batch.All(j => j.Kind == JobKind.Update) ? "Updating"
                : _batch.Count > 0 && _batch.All(j => j.Kind == JobKind.Download) ? "Downloading" : "Installing";
            // Within a batch the bar only grows; a job joining or leaving may move it back.
            var fraction = _batchChanged ? summary.Fraction : Math.Max(Overall.Fraction, summary.Fraction);
            _batchChanged = false;
            Overall.Count = summary.Count;
            Overall.IsActive = summary.Active > 0;
            Overall.IsPaused = summary.Active == 0 && summary.Paused > 0;
            Overall.HasFailures = summary.Failed > 0;
            Overall.IsIndeterminate = summary.Active > 0 && !summary.IsKnown;
            Overall.Fraction = fraction;
            Overall.Text = summary.Count == 0 ? "" : summary.Text(verb);
        }
    }

    // ---- Surviving a restart ----

    private string? _queueFile;
    private bool _persistenceStopped;

    /// <summary>
    /// Keeps the queue in a file so it survives closing DanStore (or a crash
    /// or power cut), and brings back what was there: downloads that were
    /// running carry on from the bytes already saved, paused ones stay
    /// paused, and finished ones are history. Call once, on the UI thread.
    /// </summary>
    public void EnablePersistence(string path)
    {
        _queueFile = path;
        var saved = JsonFile.Load(path, CoreJson.Default.SavedQueue, () => new SavedQueue());
        var resume = new List<InstallJob>();
        foreach (var entry in saved.Jobs.OrderBy(j => j.QueuedAt))
        {
            try
            {
                Jobs.Insert(0, Restore(entry, resume));
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                Log.Warn($"Skipped a saved job ({entry.Request?.Title}): {ex.Message}");
            }
        }
        // The line as it was: by the places saved, or (a queue saved before
        // there were places) first come, first served.
        var line = Jobs.Where(j => !j.IsFinished).OrderBy(j => j.QueuePosition == 0).ThenBy(j => j.QueuePosition).ThenBy(j => j.QueuedAt).ToList();
        for (var i = 0; i < line.Count; i++) line[i].QueuePosition = i + 1;
        _lastPosition = line.Count;
        // One line per app, even from a queue an older DanStore saved with
        // every attempt: unfinished jobs win, then the latest finished one.
        foreach (var job in line.Concat(Jobs.Where(j => j.IsFinished)).ToList())
        {
            if (Jobs.Contains(job)) DropReplacedLines(job);
        }
        RefreshLine();
        foreach (var job in Jobs) Watch(job);
        Jobs.CollectionChanged += (_, e) =>
        {
            if (e.NewItems is not null)
                foreach (InstallJob job in e.NewItems) Watch(job);
            SaveQueue();
        };
        if (resume.Count > 0) Log.Info($"Resuming {resume.Count} job(s) from last time: {string.Join(", ", resume.Select(j => j.Title))}");
        // Paused by the user last time (or before): they wait for Resume, and the log says so.
        var keptPaused = ListOrder(Jobs).Where(j => j.State == JobState.Paused).ToList();
        if (keptPaused.Count > 0) Log.Info($"Still paused from last time, until resumed: {string.Join(", ", keptPaused.Select(j => j.Title))}");
        foreach (var job in resume) Start(job);
        SaveQueue();
    }

    private InstallJob Restore(SavedJob saved, List<InstallJob> resume)
    {
        if (saved.Request is null || string.IsNullOrWhiteSpace(saved.Request.Title)) throw new ArgumentException("no request");
        var request = saved.Request;
        if (CurrentIcon(request.IconUrl, request.ProductId) is var icon && icon != request.IconUrl) request = request with { IconUrl = icon };
        var job = new InstallJob(request)
        {
            QueuedAt = saved.QueuedAt == default ? DateTime.Now : saved.QueuedAt,
            Version = saved.Version,
            Received = saved.Received,
            Total = saved.Total,
            OutputFolder = saved.OutputFolder,
            InstalledFamilyName = saved.InstalledFamilyName,
            FinishedAt = saved.FinishedAt,
            Error = ErrorText.FromOlderVersion(saved.Error),
            ErrorDetails = saved.ErrorDetails,
            Website = saved.Website,
            SavedPlan = saved.Plan,
            QueuePosition = saved.Position,
        };
        switch (saved.State)
        {
            case JobState.Completed or JobState.Failed or JobState.Cancelled:
                job.State = saved.State;
                job.StatusText = InstallJob.FinalStatusText(saved.State, request.Kind, saved.StatusText, job.Error);
                job.Progress = saved.State == JobState.Completed ? 1 : 0;
                break;
            case JobState.Paused:
                job.State = JobState.Paused;
                job.StatusText = "Paused";
                job.ProgressKnown = saved.Total > 0;
                job.Progress = saved.Total > 0 ? Math.Clamp((double)saved.Received / saved.Total, 0, 1) : 0;
                break;
            case JobState.Installing when saved.Win32:
                // Its installer runs on its own and may have finished; running
                // it again unasked could start a second copy.
                job.Error = "DanStore closed while the installer was running. If the app isn't installed, try again.";
                job.State = JobState.Failed;
                job.FinishedAt = DateTime.Now;
                break;
            default:
                job.State = JobState.Queued;
                job.StatusText = "Waiting…";
                resume.Add(job);
                break;
        }
        return job;
    }

    /// <summary>
    /// An icon that still works. A logo saved as a file inside an app's
    /// version folder disappears when the app updates; the Store's icon for
    /// the product stands in for it (the window swaps in the new logo when
    /// it can).
    /// </summary>
    private string? CurrentIcon(string? icon, string? productId)
    {
        if (!IsMissingFile(icon)) return icon;
        if (productId is null) return null;
        var saved = _library.Find(productId)?.IconUrl;
        return IsWebAddress(saved) ? saved : _library.StoreIconFor(productId);
    }

    /// <summary>A path to a file on this PC that isn't there anymore.</summary>
    public static bool IsMissingFile(string? icon)
    {
        if (string.IsNullOrWhiteSpace(icon) || IsWebAddress(icon)) return false;
        try
        {
            var path = icon.StartsWith("file:", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(icon, UriKind.Absolute, out var uri) ? uri.LocalPath : icon;
            return Path.IsPathFullyQualified(path) && !File.Exists(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException)
        {
            return false;
        }
    }

    private static bool IsWebAddress(string? url) =>
        url is not null && (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("http://", StringComparison.OrdinalIgnoreCase));

    private void Watch(InstallJob job) => job.PropertyChanged += (_, e) =>
    {
        // A finished job's last words are saved too, so a restart never brings back a step from before.
        if (e.PropertyName is nameof(InstallJob.State) or nameof(InstallJob.Version) or nameof(InstallJob.Error) or nameof(InstallJob.OutputFolder)
            || (e.PropertyName == nameof(InstallJob.StatusText) && job.IsFinished))
            SaveQueue();
    };

    /// <summary>Writes the queue (on the UI thread): everything unfinished, plus the latest 100 finished.</summary>
    private void SaveQueue()
    {
        lock (_saveLock)
        {
            if (_queueFile is null || _persistenceStopped) return;
            WriteQueue(_queueFile);
        }
    }

    private readonly object _saveLock = new();

    private void WriteQueue(string file)
    {
        var all = Jobs.ToList();
        var keep = all.Where(j => !j.IsFinished).Concat(all.Where(j => j.IsFinished).Take(100)).ToList();
        var queue = new SavedQueue
        {
            Jobs = keep.Select(j => new SavedJob
            {
                Request = j.IconUrl == j.Request.IconUrl ? j.Request : j.Request with { IconUrl = j.IconUrl },
                State = SavedState(j),
                QueuedAt = j.QueuedAt,
                Version = j.Version,
                StatusText = j.IsFinished ? j.StatusText : null,
                Error = j.Error,
                ErrorDetails = j.ErrorDetails,
                Website = j.Website,
                FinishedAt = j.FinishedAt,
                Received = j.Received,
                Total = j.Total,
                OutputFolder = j.OutputFolder,
                InstalledFamilyName = j.InstalledFamilyName,
                // A package from another source runs its own installer too: if DanStore closes
                // midway, it isn't run again unasked at the next start.
                Win32 = j.Source is Win32Source || j.Request.Package is not null || (j.Source is null && j.ProductId is { } id && StoreIds.IsWin32ProductId(id)),
                Position = j.IsFinished ? 0 : j.QueuePosition,
                Plan = j.IsFinished ? null : j.Source is MsixSource msix ? SavedPlan.From(msix, j.SourceResolvedUtc) : j.SavedPlan,
            }).ToList(),
        };
        JsonFile.Save(file, queue, CoreJson.Default.SavedQueue);
    }

    /// <summary>
    /// How a job is written down, also while it is still stopping: DanStore
    /// can close before the UI thread shows how it stopped. One the user
    /// cancelled stays cancelled. One paused (or being paused) because
    /// DanStore was closing is saved as waiting, so it carries on by itself
    /// next time; one the user paused (or is pausing) stays paused.
    /// </summary>
    internal static JobState SavedState(InstallJob job)
    {
        if (job.IsFinished) return job.State;
        if (job.CancelRequested) return JobState.Cancelled;
        if (job.State == JobState.Installing) return job.State;
        if (job.PausedByQuit) return JobState.Queued;
        return job.PauseRequested ? JobState.Paused : job.State;
    }

    /// <summary>
    /// DanStore is closing: stops what is downloading or waiting, keeping
    /// every byte received, and marks it to carry on at the next start. A
    /// Windows install already under way is left to finish. Returns the
    /// jobs' tasks, to wait for them.
    /// </summary>
    public IReadOnlyList<Task> PauseForQuit()
    {
        var stopping = new List<Task>();
        foreach (var job in Jobs.Where(j => j.State is JobState.Queued or JobState.Preparing or JobState.Downloading or JobState.Verifying).ToList())
        {
            if (job.RunTask is { } task) stopping.Add(task);
            // Cancelled by the user and still stopping: it stays cancelled, not paused to come back.
            if (job.CancelRequested) continue;
            // Paused by the user and still stopping: it stays paused, not carried on at the next start.
            if (job.PauseRequested && !job.PausedByQuit) continue;
            // Once, though the tray's "Pause all and quit" and then the closing both come here.
            if (!job.PausedByQuit) Log.Info($"{job.Title}: paused because DanStore is closing, {PausedWhile(job)}; it carries on at the next start.");
            job.PausedByQuit = true;
            job.PauseRequested = true;
            try { job.Cancellation?.Cancel(); }
            catch (ObjectDisposedException) { }
        }
        SaveQueue();
        return stopping;
    }

    /// <summary>
    /// DanStore is closing: pause the downloads (they resume next time; a
    /// Windows install already under way is left to finish), wait up to
    /// <paramref name="wait"/> for them to stop, and save the queue.
    /// </summary>
    public void Shutdown(TimeSpan wait)
    {
        var stopping = PauseForQuit();
        try
        {
            Task.WaitAll(stopping.ToArray(), wait);
        }
        catch (AggregateException) { }
        lock (_saveLock)
        {
            if (_queueFile is not null && !_persistenceStopped) WriteQueue(_queueFile);
            _persistenceStopped = true;
        }
    }

    private void Set(InstallJob job, Action<InstallJob> change) => _post(() => change(job));

    private async Task RunAsync(InstallJob job, CancellationToken ct)
    {
        var settings = _settings();
        var files = new List<string>();
        try
        {
            if (job.Kind == JobKind.LocalPackage)
            {
                await InstallLocalAsync(job, settings, ct).ConfigureAwait(false);
                return;
            }
            // A package from another source: its source installs it (InstallManager.Sources.cs).
            if (Sources.PackageRef.TryParse(job.Request.Package, out var package))
            {
                await RunPackageJobAsync(job, package, settings, ct).ConfigureAwait(false);
                return;
            }

            // Windows can ask for more than the plan had (a framework the
            // catalog didn't list) or reject a file; each gets one more round.
            var allFrameworks = false;
            var redownloaded = false;
            while (true)
            {
                InstallSource source;
                try
                {
                    // On a metered connection nothing is fetched until it's allowed.
                    await WaitForUnmeteredAsync(job, ct).ConfigureAwait(false);
                    // Found before taking a download slot, so the next download is ready the moment one frees up.
                    var planned = await GetSourceAsync(job, settings, allFrameworks, ct).ConfigureAwait(false);
                    source = planned.Source;
                    if (job.Kind == JobKind.Update && source is MsixSource offered && NewestAlreadyInstalled(job, offered) is { } current)
                    {
                        Set(job, j =>
                        {
                            j.Version = current;
                            j.WasUpToDate = true;
                        });
                        Finish(job, JobState.Completed, "Already up to date");
                        return;
                    }
                    if (!_downloadSlots.TryTake())
                    {
                        Set(job, j =>
                        {
                            j.State = JobState.Queued;
                            j.StatusText = ProgressText.WaitingForDownloads;
                        });
                        await _downloadSlots.WaitAsync(ct, () => job.QueuePosition).ConfigureAwait(false);
                    }
                    try
                    {
                        var folder = job.Kind == JobKind.Download && job.Request.TargetFolder is { } target
                            ? target
                            : Path.Combine(_paths.DownloadsFor(settings), Safe(job.ProductId!));
                        try
                        {
                            files = await DownloadAsync(job, source, folder, ct).ConfigureAwait(false);
                        }
                        catch (Exception ex) when (planned.FromEarlier && !ct.IsCancellationRequested && IsStalePlan(ex) && !WaitsForInternet(ex, ct))
                        {
                            // Found a while ago and no longer good: find it again, once. Bytes of files that didn't change are kept.
                            Log.Warn($"{job.Title}: the plan found earlier stopped working ({ex.Message}); finding the files again");
                            ForgetPlan(job, settings);
                            source = (await GetSourceAsync(job, settings, allFrameworks, ct).ConfigureAwait(false)).Source;
                            files = await DownloadAsync(job, source, folder, ct).ConfigureAwait(false);
                        }
                    }
                    finally
                    {
                        _downloadSlots.Release();
                    }
                }
                catch (Exception ex) when (WaitsForInternet(ex, ct))
                {
                    // Started offline, or the internet went while finding the files: start again
                    // once it's back. The plan and the bytes downloaded so far are kept.
                    await WaitForInternetAsync(job, ex, ct).ConfigureAwait(false);
                    continue;
                }
                source = await WithCatalogAsync(source, ct).ConfigureAwait(false);
                job.Source = source;

                if (job.Kind == JobKind.Download)
                {
                    var folder = Path.GetDirectoryName(files[^1])!;
                    Set(job, j => j.OutputFolder = folder);
                    Finish(job, JobState.Completed, $"Saved {files.Count} file{(files.Count == 1 ? "" : "s")}");
                    return;
                }

                if (!_installSlot.TryTake())
                {
                    Set(job, j => j.StatusText = ProgressText.WaitingToInstall);
                    await _installSlot.WaitAsync(ct, () => job.QueuePosition).ConfigureAwait(false);
                }
                try
                {
                    Set(job, j =>
                    {
                        j.State = JobState.Installing;
                        j.Progress = 0;
                        j.ProgressKnown = source is MsixSource;
                        j.StatusText = job.Kind == JobKind.Update ? "Updating…" : "Installing…";
                    });
                    var installFiles = files;
                    await WithRemediesAsync(job, settings, () => InstallAsync(job, source, installFiles, settings, ct), ct).ConfigureAwait(false);
                }
                // The parts first: Windows refuses some installs of parts that it takes as
                // the whole bundle, and the whole bundle with the usual frameworks is what
                // installs everywhere. Every framework is only tried after that.
                catch (InstallFailedException ex) when (job.Slice is not null && SliceMayBeTheCause(ex))
                {
                    Log.Warn($"{job.Title}: {ex.Message} Installing from the whole package instead of the parts for this PC.");
                    DeleteFiles(files);
                    job.WholeBundle = true;
                    continue;
                }
                catch (InstallFailedException ex) when (ex.Remedy == Remedy.AllFrameworks && !ex.NotForThisPc && !allFrameworks && source is MsixSource)
                {
                    Log.Warn($"{job.Title}: {ex.Message} Retrying with every framework Windows Update offers.");
                    allFrameworks = true;
                    continue;
                }
                catch (InstallFailedException ex) when (ex.Remedy == Remedy.Redownload && !redownloaded)
                {
                    Log.Warn($"{job.Title}: {ex.Message} Downloading the files again.");
                    DeleteFiles(files);
                    redownloaded = true;
                    continue;
                }
                finally
                {
                    _installSlot.Release();
                }
                break;
            }

            if (!settings.KeepInstallers) DeleteFiles(files);
            Finish(job, JobState.Completed, CompletedText(job));
            Log.Info($"{job.Title} ({job.Request.ProductId}) {(job.Kind == JobKind.Update ? "updated to" : "installed")} {job.Version}, {Stopwatch.GetElapsedTime(job.StartedTimestamp).TotalSeconds:0.0} s after the click");

            if (settings.LaunchAfterInstall && job.Kind == JobKind.Install && job.InstalledFamilyName is { } family)
                await LaunchSafelyAsync(family).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (job.PauseRequested)
        {
            Finish(job, JobState.Paused, "Paused", raise: false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            DiscardFiles(job);
            Finish(job, JobState.Cancelled, "Cancelled");
        }
        catch (OperationCanceledException ex)
        {
            // A time-out, not the user: keep what was downloaded so Retry carries on from there.
            Log.Warn($"{job.Title}: timed out ({ex.Message})");
            Fail(job, "Microsoft's servers took too long to answer. Check your internet connection, then try again. It carries on where it stopped.");
        }
        catch (InstallFailedException ex)
        {
            Log.Warn($"{job.Title}: {ex.Message}{(ex.Code is { } code ? $" (0x{code:X8})" : "")}{(ex.WindowsText is { } said ? $" Windows said: {said}" : "")}");
            var fixes = await FixesForAsync(ex).ConfigureAwait(false);
            Set(job, j => j.Fixes = fixes.Count > 0 ? fixes : null);
            if (ex.NotForThisPc && job.Source is MsixSource refused) HoldRefusedUpdate(job, refused, ex.Message);
            Fail(job, ex, settings);
        }
        catch (InstallBlockedException ex)
        {
            Log.Warn($"{job.Title}: {ex.Message}");
            Fail(job, ex.Message);
        }
        catch (Exception ex) when (ex is StoreServiceException or DownloadFailedException or HttpRequestException)
        {
            Log.Warn($"{job.Title}: {ex.Message}");
            // Something on this PC, or a sign-in page: known for sure, no network check can say it better.
            if (NotTheNetwork(job, ex, settings) is { } plain)
            {
                Fail(job, plain);
                return;
            }
            var message = DescribeFailure(job, ex);
            // A blocked server explains a failure better than "check your connection".
            if (await Network.ExplainAsync(CancellationToken.None).ConfigureAwait(false) is { } why)
            {
                Log.Warn($"{job.Title}: {why.Explanation}");
                message = why.Explanation;
                if (why.Fix is { } fix) Set(job, j => j.Fixes = [fix]);
            }
            Fail(job, message);
        }
        catch (Exception ex)
        {
            // Never .NET's own words on the line: the whole error goes to the log.
            Log.Error($"{job.Title} failed", ex);
            var (folder, choice) = FolderFor(job, settings);
            Fail(job, LocalFileProblem.Describe(ex, folder, choice) ?? LocalFileProblem.Unexpected);
        }
    }

    /// <summary>
    /// A download failure that isn't the network's: no room on the drive, a
    /// file on this PC that can't be written, the same app downloading in
    /// another DanStore, or a sign-in page. Null for anything else.
    /// </summary>
    private string? NotTheNetwork(InstallJob job, Exception ex, AppSettings settings)
    {
        if (ex is NotEnoughSpaceException space) return space.For(job.Title);
        if (ex is AlreadyDownloadingException) return AlreadyDownloadingException.For(job.Title);
        var (folder, choice) = FolderFor(job, settings);
        if (LocalFileProblem.Describe(ex, folder, choice) is { } local) return local;
        return ex is DownloadFailedException { InnerException: SignInPageException } ? Downloader.SignInPage : null;
    }

    /// <summary>The folder a job's files go to, as the user knows it, and where they would choose another.</summary>
    private (string Folder, FolderChoice Choice) FolderFor(InstallJob job, AppSettings settings) =>
        job.Kind == JobKind.Download && job.Request.TargetFolder is { } target
            ? (target, FolderChoice.AppPage)
            : (_paths.DownloadsFor(settings), FolderChoice.Settings);

    /// <summary>
    /// Runs a Windows install, and when Windows refuses for a reason DanStore
    /// can fix (a service or policy turned off, Windows busy, a newer version
    /// already there), fixes it and tries again.
    /// </summary>
    private async Task WithRemediesAsync(InstallJob job, AppSettings settings, Func<Task> install, CancellationToken ct)
    {
        var repaired = new HashSet<WindowsFix>();
        var waits = 0;
        while (true)
        {
            try
            {
                await install().ConfigureAwait(false);
                return;
            }
            catch (InstallFailedException ex) when (ex.Remedy == Remedy.WaitAndRetry && waits < 3)
            {
                waits++;
                var delay = BusyRetryDelay * waits;
                Log.Warn($"{job.Title}: {ex.Message} Trying again in {delay.TotalSeconds:0} s.");
                Set(job, j =>
                {
                    j.ProgressKnown = false;
                    j.StatusText = $"Windows is busy; trying again in {delay.TotalSeconds:0} s…";
                });
                await Task.Delay(delay, ct).ConfigureAwait(false);
            }
            catch (InstallFailedException ex) when (ex.Remedy is Remedy.Repair or Remedy.CheckWindows && settings.RepairWindowsAutomatically)
            {
                var fixes = (await FixesForAsync(ex).ConfigureAwait(false)).Where(repaired.Add).ToList();
                if (fixes.Count == 0) throw;
                Log.Warn($"{job.Title}: {ex.Message} Repairing: {string.Join(", ", fixes)}.");
                Set(job, j =>
                {
                    j.ProgressKnown = false;
                    j.StatusText = "Turning back on what Windows needs to install apps…";
                });
                var result = await _platform.RepairAsync(fixes, ct).ConfigureAwait(false);
                Log.Info($"Repair: {(result.Succeeded ? "done" : "failed")}{(result.NeedsRestart ? ", restart needed" : "")}: {result.Message}");
                if (!result.Succeeded)
                    throw new InstallFailedException($"{ex.Message} DanStore tried to fix this but couldn't: {result.Message}", ex.Code) { Remedy = ex.Remedy, Fix = ex.Fix };
                if (result.NeedsRestart)
                    throw new InstallFailedException("Restart your PC, then try again. DanStore fixed what stopped the install, but Windows needs a restart first.", ex.Code);
                Set(job, j => j.StatusText = job.Kind == JobKind.Update ? "Updating…" : "Installing…");
            }
        }
    }

    /// <summary>The Windows settings to put back for a failed install: the one it names, plus any other install blocker found.</summary>
    private async Task<IReadOnlyList<WindowsFix>> FixesForAsync(InstallFailedException ex)
    {
        if (ex.Remedy is not (Remedy.Repair or Remedy.CheckWindows)) return [];
        var fixes = new List<WindowsFix>();
        if (ex.Fix is { } fix) fixes.Add(fix);
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var problems = await _platform.CheckAsync(timeout.Token).ConfigureAwait(false);
            fixes.AddRange(problems
                .Where(p => p is { Status: CheckStatus.Problem, Fix: { } f } && f is not WindowsFix.HostsFile)
                .Select(p => p.Fix!.Value));
        }
        catch (Exception checkError) when (checkError is not OutOfMemoryException)
        {
            Log.Warn($"Couldn't check Windows settings: {checkError.Message}");
        }
        return fixes.Distinct().ToList();
    }

    /// <summary>Puts back the settings a failed job needs (one admin prompt), then runs it again.</summary>
    public async Task<RepairResult> RepairAndRetryAsync(InstallJob job)
    {
        if (job.Fixes is not { Count: > 0 } fixes) return RepairResult.Nothing;
        Set(job, j => j.StatusText = "Turning back on what Windows needs to install apps…");
        RepairResult result;
        try
        {
            result = await _platform.RepairAsync(fixes, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // The line doesn't keep saying it is turning things on: the failure is still what's true.
            Set(job, j => j.StatusText = InstallJob.FinalStatusText(j.State, j.Kind, j.StatusText, j.Error));
            throw;
        }
        Log.Info($"Repair for {job.Title}: {(result.Succeeded ? "done" : "failed")}: {result.Message}");
        if (!result.Succeeded || result.NeedsRestart)
        {
            Set(job, j =>
            {
                j.Error = AfterRepair(result);
                j.StatusText = j.Error;
            });
            return result;
        }
        _post(() =>
        {
            job.Fixes = null;
            Resume(job);
        });
        return result;
    }

    /// <summary>
    /// What a fix that didn't get the job going again says: what to do first (the
    /// headline), then what the fix did. "Restart your PC to finish." becomes the
    /// headline rather than being said twice.
    /// </summary>
    internal static string AfterRepair(RepairResult result)
    {
        var did = result.Message.Replace("Restart your PC to finish.", "", StringComparison.Ordinal).Trim();
        if (!result.Succeeded)
            return $"Couldn't turn everything back on. {did}{(result.NeedsRestart ? " Restart your PC, then try again." : "")}".TrimEnd();
        return did.Length == 0 || did == "Fixed."
            ? "Restart your PC, then try again. DanStore fixed what stopped the install, but Windows needs a restart first."
            : $"Restart your PC, then try again. {did}";
    }

    internal async Task<List<string>> DownloadAsync(InstallJob job, InstallSource source, string folder, CancellationToken ct)
    {
        _downloader.Connections = _settings().ConnectionsPerDownload;
        _downloader.SpeedLimit = _settings().SpeedLimitKBps * 1024L;
        // An app's files are one download: when the drive is full, they aren't "the other downloads".
        var requests = (await DownloadRequestsForAsync(job, source, folder, ct).ConfigureAwait(false)).Select(r => r with { Group = job.Id }).ToList();

        // What earlier attempts left on disk counts from the start, so a resumed bar doesn't drop back to zero.
        var received = requests.Select(Downloader.ReceivedSoFar).ToArray();
        var totals = requests.Select(r => r.ExpectedSize ?? 0).ToArray();
        var waiting = new bool[requests.Count];
        var offline = new bool[requests.Count];
        var signIn = new bool[requests.Count];
        var lastPost = 0L;
        var clock = Stopwatch.StartNew();
        var estimator = new TransferEstimator();
        var startedWith = received.Sum();
        var firstBytes = 0;
        void Report(int index, DownloadProgress p)
        {
            received[index] = p.Received;
            totals[index] = Math.Max(totals[index], p.Total);
            var changedWaiting = waiting[index] != p.WaitingForNetwork || offline[index] != p.Offline || signIn[index] != p.SignInNeeded;
            waiting[index] = p.WaitingForNetwork;
            offline[index] = p.Offline;
            signIn[index] = p.SignInNeeded;
            long got = received.Sum(), total = totals.Sum();
            if (got > startedWith && Interlocked.Exchange(ref firstBytes, 1) == 0)
                Log.Info($"{job.Title}: first bytes {Stopwatch.GetElapsedTime(job.StartedTimestamp).TotalMilliseconds:0} ms after the click");
            double speed;
            TimeSpan? left;
            lock (estimator)
            {
                estimator.Add(clock.Elapsed.TotalSeconds, got, total);
                speed = estimator.BytesPerSecond;
                left = estimator.Left;
                var now = clock.ElapsedMilliseconds;
                if (!changedWaiting && now - lastPost < 200 && p.Received < p.Total) return;
                lastPost = now;
            }
            var stalled = p.BytesPerSecond <= 0 && waiting.Any(w => w);
            var noInternet = stalled && offline.Any(o => o);
            var signInPage = stalled && !noInternet && signIn.Any(s => s);
            Set(job, j =>
            {
                j.Received = got;
                j.Total = total;
                j.BytesPerSecond = stalled ? 0 : speed;
                j.TimeLeft = stalled ? null : left;
                j.ProgressKnown = total > 0;
                j.Progress = total > 0 ? Math.Clamp((double)got / total, 0, 1) : 0;
                j.WaitingForInternet = noInternet;
                j.StatusText = signInPage ? ProgressText.WaitingForSignIn
                    : stalled ? ProgressText.Waiting(noInternet, got, total)
                    : ProgressText.Downloading(got, total, speed, left);
            });
        }

        Set(job, j =>
        {
            long got = received.Sum(), total = totals.Sum();
            j.State = JobState.Downloading;
            j.StatusText = ProgressText.Downloading(got, total, 0, null);
            j.Total = total;
            j.Received = got;
            j.ProgressKnown = total > 0;
            j.Progress = total > 0 ? Math.Clamp((double)got / total, 0, 1) : 0;
        });
        // When one file fails for good, stop the others too (their progress is kept for a resume)
        // instead of letting them run on for a job that has already failed.
        using var siblings = CancellationTokenSource.CreateLinkedTokenSource(ct);
        try
        {
            await Task.WhenAll(requests.Select(async (r, i) =>
            {
                try
                {
                    await _downloader.DownloadAsync(r, new InlineProgress<DownloadProgress>(p => Report(i, p)), siblings.Token).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    await siblings.CancelAsync().ConfigureAwait(false);
                    throw;
                }
            })).ConfigureAwait(false);
        }
        catch (DownloadFailedException ex) when (job.Slice is not null && ex.InnerException is NotSupportedException && !ct.IsCancellationRequested)
        {
            return await DownloadWholeBundleAsync(job, source, folder, ex.Message, ct).ConfigureAwait(false);
        }
        ct.ThrowIfCancellationRequested();
        if (job.Slice is { } slice && await CheckSliceAsync(job, slice, folder, ct).ConfigureAwait(false) is { } failure)
            return await DownloadWholeBundleAsync(job, source, folder, failure, ct).ConfigureAwait(false);
        var bytes = totals.Sum() - startedWith;
        Log.Info($"{job.Title}: downloaded {PackageNames.FormatSize(Math.Max(0, bytes))} in {clock.Elapsed.TotalSeconds:0.0} s" +
                 (clock.Elapsed.TotalSeconds > 0.5 && bytes > 0 ? $" ({ProgressText.Speed(bytes / clock.Elapsed.TotalSeconds)})" : ""));
        Set(job, j =>
        {
            j.State = JobState.Verifying;
            j.WaitingForInternet = false;
            j.Progress = 1;
            j.BytesPerSecond = 0;
            j.TimeLeft = null;
            j.StatusText = "Checked";
        });
        return requests.Select(r => r.Path).ToList();
    }

    /// <summary>
    /// The one place that decides which bytes of which link go to which file:
    /// every file of an MSIX plan (frameworks first, the app last; for a
    /// bundle, only the parts this PC needs when they check out, see
    /// <see cref="PlanDownloadsAsync"/>), or a classic installer. Each request
    /// carries what the file is checked against before Windows sees it.
    /// </summary>
    private async Task<List<DownloadRequest>> DownloadRequestsForAsync(InstallJob job, InstallSource source, string folder, CancellationToken ct)
    {
        var requests = new List<DownloadRequest>();
        switch (source)
        {
            case MsixSource msix:
                requests.AddRange(await PlanDownloadsAsync(job, msix, folder, ct).ConfigureAwait(false));
                break;
            case Win32Source win32:
                requests.Add(new DownloadRequest(new Uri(win32.Choice.Installer.Url), Path.Combine(folder, win32.Choice.FileName))
                {
                    Sha256 = win32.Choice.Installer.Sha256,
                });
                break;
        }
        return requests;
    }

    /// <summary>
    /// Stops the update check offering this app again for nothing: when
    /// Windows Update gave this PC an older version than the newest listed
    /// (the newest isn't for this PC), or the new version is waiting for the
    /// app to close.
    /// </summary>
    /// <summary>
    /// For an update: the installed version, when it's already the newest
    /// Windows Update has for this PC; then there's nothing to download. (The
    /// Store can list a newer version this PC isn't offered.) Null otherwise.
    /// </summary>
    private string? NewestAlreadyInstalled(InstallJob job, MsixSource msix)
    {
        if (PackageNames.FamilyNameOf(msix.Plan.Main.PackageFullName) is not { } family
            || !Version.TryParse(msix.AppVersion, out var offered)
            || _platform.GetPackageVersion(family) is not { } installed
            || installed < offered) return null;
        Log.Info($"{job.Title}: {installed} is installed and Windows Update has nothing newer for this PC ({offered}); nothing to download");
        HoldSettledUpdate(job, msix, installed.ToString());
        return installed.ToString();
    }

    private void HoldSettledUpdate(InstallJob job, MsixSource msix, string? installedText)
    {
        var arch = msix.Plan.Architecture is "neutral" ? null : msix.Plan.Architecture;
        var runnable = arch is null ? PackageNames.RunnableArchitectures(_platform.SystemArchitecture) : [arch];
        var listed = msix.Product.LatestFor(runnable)?.VersionFor(runnable);
        Version.TryParse(installedText, out var installed);
        if (listed is not null && installed is not null && installed < listed)
        {
            Log.Info($"{job.Title}: Windows Update offers {installed} for this PC (the Store lists {listed}); {listed} won't be offered as an update here.");
            _library.HoldUpdate(msix.ProductId, listed);
        }
        if (job.FinishesOnClose && installed is not null) _library.HoldUpdate(msix.ProductId, installed);
    }

    /// <summary>
    /// Windows refused the package because this PC lacks a driver, Windows
    /// version or processor it needs: the update check stops offering this
    /// version until one of those changes (or a newer version comes out),
    /// instead of downloading it again every time.
    /// </summary>
    private void HoldRefusedUpdate(InstallJob job, MsixSource msix, string reason)
    {
        if (!Version.TryParse(msix.Version, out var version)) return;
        var drivers = msix.Plan.Main.Requirements.DriverNames.ToList();
        var pc = PcProfile.Of(_platform);
        Log.Info($"{job.Title}: {version} won't be offered again until this PC's drivers or Windows change, or a newer version comes out.");
        _library.HoldUpdate(msix.ProductId, version, reason, drivers, pc.Fingerprint(drivers));
    }

    /// <summary>
    /// Windows' "a prerequisite isn't met", told in terms of the driver or
    /// Windows version the package names (null when that isn't the reason).
    /// </summary>
    private InstallFailedException? ExplainRefusal(InstallJob job, MsixSource msix, InstallFailedException ex)
    {
        var specific = Applicability.ExplainFailure(ex, msix.Plan.Main.Requirements, PcProfile.Of(_platform), $"{job.Title} {msix.Version}");
        if (specific is not null) Log.Warn($"{job.Title}: Windows refused it (0x{ex.Code ?? 0:X8}): {specific.Message}");
        return specific;
    }

    private async Task InstallAsync(InstallJob job, InstallSource source, List<string> files, AppSettings settings, CancellationToken ct)
    {
        switch (source)
        {
            case MsixSource msix:
            {
                var options = new PackageInstallOptions
                {
                    AllUsers = settings.InstallForAllUsers,
                    ForceAppShutdown = ShouldForceShutdown(job) && !job.Request.KeepAppsOpen,
                    FinishesOnClose = () => job.FinishesOnClose = true,
                };
                var family = msix.Product.PackageFamilyName;
                var version = msix.Version;
                try
                {
                    await _platform.InstallPackageAsync(files[^1], files.Take(files.Count - 1).ToList(), options,
                        f => Set(job, j =>
                        {
                            j.Progress = f;
                            j.StatusText = ProgressText.Installing(job.Kind == JobKind.Update, f);
                        }), ct).ConfigureAwait(false);
                }
                catch (InstallFailedException ex) when (ex.Remedy == Remedy.AlreadyNewer)
                {
                    // Newer than what the Store offers (a preview, or the Store lagging): already done.
                    var installed = family is null ? null : _platform.GetPackageVersion(family);
                    Log.Info($"{job.Title}: a newer version ({installed?.ToString() ?? "unknown"}) is already installed.");
                    if (installed is not null)
                    {
                        version = installed.ToString();
                        Set(job, j => j.Version = version);
                    }
                }
                catch (InstallFailedException ex) when (ex.InstalledForYou)
                {
                    InstalledForYouOnly(job, ex);
                }
                catch (InstallFailedException ex) when (ExplainRefusal(job, msix, ex) is { } refusal)
                {
                    // A missing driver: no framework retry or new download can help.
                    throw refusal;
                }
                Set(job, j => j.InstalledFamilyName = family);
                HoldSettledUpdate(job, msix, version);
                _library.Record(new LibraryEntry
                {
                    ProductId = msix.ProductId,
                    Title = msix.Title,
                    Publisher = msix.Product.Publisher ?? job.Publisher,
                    // A logo file inside the old version's folder goes away with the update.
                    IconUrl = (IsWebAddress(job.IconUrl) ? job.IconUrl : null) ?? msix.Product.IconUrl ?? job.IconUrl,
                    PackageFamilyName = family,
                    Version = version,
                    InstalledUtc = DateTime.UtcNow,
                });
                break;
            }
            case Win32Source win32:
                await InstallWin32Async(job, win32, files, ct).ConfigureAwait(false);
                break;
        }
    }

    /// <summary>Time for the installer line; a stand-in in tests.</summary>
    internal TimeProvider Clock { get; set; } = TimeProvider.System;

    /// <summary>How often the installer line looks at the time.</summary>
    internal TimeSpan InstallerClockTick { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>While an app's own installer runs, its line says how long it has been running (from a minute on).</summary>
    private async Task ShowInstallerTimeAsync(InstallJob job, bool update, long started, CancellationToken ct)
    {
        try
        {
            while (true)
            {
                await Task.Delay(InstallerClockTick, ct).ConfigureAwait(false);
                var text = ProgressText.OwnInstaller(update, Clock.GetElapsedTime(started));
                Set(job, j => j.StatusText = text);
            }
        }
        catch (OperationCanceledException)
        {
            // The installer finished (or was cancelled).
        }
    }

    private async Task InstallLocalAsync(InstallJob job, AppSettings settings, CancellationToken ct)
    {
        var path = job.Request.LocalPath!;
        if (!File.Exists(path)) throw new InstallFailedException($"The app file isn't there anymore: {path}");
        if (!_installSlot.TryTake())
        {
            Set(job, j => j.StatusText = ProgressText.WaitingForInstall);
            await _installSlot.WaitAsync(ct, () => job.QueuePosition).ConfigureAwait(false);
        }
        try
        {
            Set(job, j =>
            {
                j.State = JobState.Installing;
                j.ProgressKnown = true;
                j.Progress = 0;
                j.StatusText = "Installing…";
            });
            try
            {
                await WithRemediesAsync(job, settings, () => _platform.InstallPackageAsync(path, [], new PackageInstallOptions { AllUsers = settings.InstallForAllUsers, Sideloaded = true },
                    f => Set(job, j =>
                    {
                        j.Progress = f;
                        j.StatusText = ProgressText.Installing(false, f);
                    }), ct), ct).ConfigureAwait(false);
            }
            catch (InstallFailedException ex) when (ex.InstalledForYou)
            {
                InstalledForYouOnly(job, ex);
            }
        }
        finally
        {
            _installSlot.Release();
        }
        // A file named like the package it holds tells which app it is, so its line replaces that app's earlier one.
        if (PackageNames.FamilyNameOf(Path.GetFileNameWithoutExtension(path)) is { } family) Set(job, j => j.InstalledFamilyName = family);
        Finish(job, JobState.Completed, CompletedText(job));
    }

    private async Task LaunchSafelyAsync(string family)
    {
        try
        {
            await _platform.LaunchAsync(new InstalledApp { Id = family, Name = family, Kind = InstalledKind.Package, CanLaunch = true }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log.Warn($"Couldn't start {family}: {ex.Message}");
        }
    }

    private void Fail(InstallJob job, string message)
    {
        Set(job, j => j.Error = message);
        Finish(job, JobState.Failed, message);
    }

    private void Finish(InstallJob job, JobState state, string text, bool raise = true)
    {
        // Installed (the plan is out of date now) or failed (it may be why): the next install finds it again.
        if (state is JobState.Completed or JobState.Failed && job.ProductId is { } id && job.Kind != JobKind.LocalPackage)
            Plans.Invalidate(PlanKey(id, _settings()));
        _post(() =>
        {
            // Cancel selected while "Paused" was still on its way here: the later
            // choice wins, as it does for a job already shown paused.
            if (state == JobState.Paused && job.CancelRequested)
            {
                DiscardFiles(job);
                state = JobState.Cancelled;
                text = "Cancelled";
            }
            // The text and time first: the queue is saved (and the Downloads
            // page sorted) when the state changes, and must have the final word.
            job.StatusText = text;
            job.WaitingForUnmetered = false;
            job.WaitingForInternet = false;
            job.FinishedAt = DateTime.Now;
            job.State = state;
            job.BytesPerSecond = 0;
            if (state == JobState.Completed) job.Progress = 1;
            // What an install learned (the package family of a file) can show an older line is the same app.
            if (job.IsFinished && Jobs.Contains(job)) DropReplacedLines(job);
            if (raise) JobFinished?.Invoke(job);
        });
    }

    private void DiscardFiles(InstallJob job)
    {
        if (job.ProductId is null || job.Kind == JobKind.Download) return;
        var folder = Path.Combine(_paths.DownloadsFor(_settings()), Safe(job.ProductId));
        try
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Couldn't clean up {folder}: {ex.Message}");
        }
    }

    private static void DeleteFiles(List<string> files)
    {
        foreach (var file in files)
        {
            try { File.Delete(file); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        var folder = files.Count > 0 ? Path.GetDirectoryName(files[0]) : null;
        try
        {
            if (folder is not null && Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static string Safe(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return name;
    }

    /// <summary>Progress&lt;T&gt; posts to a captured context; this reports right away on the worker thread.</summary>
    private sealed class InlineProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
