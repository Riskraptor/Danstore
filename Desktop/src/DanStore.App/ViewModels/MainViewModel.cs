using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DanStore.App.Services;
using DanStore.Core;
using DanStore.Core.Feedback;
using DanStore.Core.Jobs;
using DanStore.Core.Platform;
using DanStore.Core.Settings;
using DanStore.Core.Store;

namespace DanStore.App.ViewModels;

/// <summary>How the page on screen was reached, which decides how it comes in (see Controls/PageHost).</summary>
public enum NavigationDirection { Forward, Back, Replace }

/// <summary>The window: navigation, search, the install queue badge, toasts and dialogs.</summary>
public sealed partial class MainViewModel : ObservableObject
{
    private static readonly string[] PackageExtensions = [".msix", ".msixbundle", ".appx", ".appxbundle"];
    private readonly Stack<PageViewModel> _back = new();
    private readonly Stack<PageViewModel> _forward = new();
    private readonly DispatcherTimer _updateTimer;

    public MainViewModel(AppServices services)
    {
        Services = services;
        AppCardViewModel.Host = this;
        PackageCardViewModel.Host = this;
        Home = new HomeViewModel(this);
        Apps = new BrowseViewModel(this, ProductKind.App);
        Games = new BrowseViewModel(this, ProductKind.Game);
        Library = new LibraryViewModel(this);
        Updates = new UpdatesViewModel(this);
        Downloads = new DownloadsViewModel(this);
        Settings = new SettingsViewModel(this);
        SettingsSections = Enum.GetValues<SettingsSection>().Select(section => new SettingsSectionViewModel(this, Settings, section)).ToList();

        Suggestions = new SuggestionsViewModel(
            (text, ct) =>
            {
                // Suggestions come from the Microsoft Store: none where there's no Store.
                if (!services.Platform.SupportsStoreApps) return Task.FromResult(DanStore.Core.Store.Suggestions.None);
                if (!services.Desktop.IsMetered) _ = FetchResultsAheadAsync(text);
                return services.Store.SuggestAsync(text, ct);
            },
            app => OpenApp(app.ProductId, new AppCard(app.ProductId, app.Title, null, app.IconUrl, null, null, null, null, app.Kind, null, null, StoreIds.IsWin32ProductId(app.ProductId))),
            term =>
            {
                SearchText = term;
                Search();
            },
            highlighted: app => services.Details.Prefetch(app.ProductId));
        // Back online: the page on screen tries again if it couldn't reach the Store.
        services.Connectivity.Restored += () =>
        {
            Lightbox?.OnNetworkRestored();
            if (!CurrentPage.NeedsRetry) return;
            Log.Info($"The network changed: {CurrentPage.GetType().Name} asks the Store again.");
            CurrentPage.OnNetworkRestored();
        };

        // Reports that couldn't go when they were written go once the internet is back.
        _wasOnline = services.Desktop.IsOnline ? 1 : 0;
        services.Desktop.NetworkChanged += OnNetworkChanged;
        // A saved report that can't go any more is never let go without a word.
        services.FeedbackOutbox.Dropped += () => AppServices.Post(SavedReportDropped);

        services.Installs.JobFinished += OnJobFinished;
        services.Installs.Jobs.CollectionChanged += OnJobsChanged;
        services.State.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(InstalledState.UpdateCount)) return;
            OnPropertyChanged(nameof(UpdateCount));
            OnPropertyChanged(nameof(UpdatesNavName));
        };
        services.State.Changed += RefreshJobIcons;
        if (services.Sources is { } sources)
        {
            sources.Changed += () =>
            {
                OnPropertyChanged(nameof(UpdateCount));
                OnPropertyChanged(nameof(UpdatesNavName));
            };
        }

        _currentPage = Home;
        _updateTimer = new DispatcherTimer(TimeSpan.FromHours(6), DispatcherPriority.Background, async (_, _) => await CheckUpdatesInBackgroundAsync());
    }

    public AppServices Services { get; }
    public HomeViewModel Home { get; }
    public BrowseViewModel Apps { get; }
    public BrowseViewModel Games { get; }
    public LibraryViewModel Library { get; }
    public UpdatesViewModel Updates { get; }
    public DownloadsViewModel Downloads { get; }
    public SettingsViewModel Settings { get; }

    /// <summary>Settings' pages after its home, in the order of their cards there.</summary>
    public IReadOnlyList<SettingsSectionViewModel> SettingsSections { get; }

    public SettingsSectionViewModel SettingsPage(SettingsSection section) => SettingsSections[(int)section];

    /// <summary>True away from Windows: everything is real except the final install step.</summary>
    public bool IsPreview => !Services.Platform.CanInstall;

    public ObservableCollection<ToastViewModel> Toasts { get; } = [];

    /// <summary>The list under the search box while typing.</summary>
    public SuggestionsViewModel Suggestions { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsHome), nameof(IsApps), nameof(IsGames), nameof(IsLibrary), nameof(IsUpdates), nameof(IsDownloads), nameof(IsSettings), nameof(CanGoBack), nameof(CanGoForward))]
    private PageViewModel _currentPage;

    /// <summary>How <see cref="CurrentPage"/> was reached; set before it changes. The first page is a <see cref="NavigationDirection.Replace"/>.</summary>
    [ObservableProperty] private NavigationDirection _lastDirection = NavigationDirection.Replace;

    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private DialogViewModel? _dialog;
    [ObservableProperty] private LightboxViewModel? _lightbox;

    /// <summary>The feedback form, while it's open (see <see cref="OpenFeedback"/>).</summary>
    [ObservableProperty] private FeedbackViewModel? _feedback;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DownloadsNavName))]
    private int _activeDownloads;

    /// <summary>The badge: the Store's updates and the other sources' (skipped ones aside).</summary>
    public int UpdateCount => Services.State.UpdateCount + (Services.Sources?.Updates.Count(u => !IsSkipped(u)) ?? 0);

    /// <summary>The badge and the rail's name, after skipping or bringing back an update.</summary>
    public void RefreshUpdateCount()
    {
        OnPropertyChanged(nameof(UpdateCount));
        OnPropertyChanged(nameof(UpdatesNavName));
    }

    /// <summary>A source update the person chose to skip ("Skip this version").</summary>
    public bool IsSkipped(Core.Sources.PackageUpdate update) =>
        Services.Settings.IgnoredUpdates.Contains($"{update.Package.Ref}@{update.NewVersion}", StringComparer.OrdinalIgnoreCase);

    /// <summary>The rail's Updates button for screen readers, with what its badge shows: "Updates, 3 available".</summary>
    public string UpdatesNavName => UpdateCount > 0 ? $"Updates, {UpdateCount} available" : "Updates";

    /// <summary>The rail's Downloads button for screen readers: "Downloads, 2 in progress".</summary>
    public string DownloadsNavName => ActiveDownloads > 0 ? $"Downloads, {ActiveDownloads} in progress" : "Downloads";
    public bool CanGoBack => _back.Count > 0;
    public bool CanGoForward => _forward.Count > 0;

    /// <summary>The pages Back goes through, the most recent first.</summary>
    public IReadOnlyCollection<PageViewModel> BackStack => _back;

    /// <summary>The pages Forward goes through after going back, the next one first.</summary>
    public IReadOnlyCollection<PageViewModel> ForwardStack => _forward;

    public bool IsHome => CurrentPage.Nav == NavItem.Home;

    /// <summary>The Microsoft Store's apps and games (Windows): Linux and macOS show only the other sources.</summary>
    public bool StoreAvailable => Services.Platform.SupportsStoreApps;
    public string SearchHint => StoreAvailable ? "Search apps and games, or paste a Store link" : "Search apps";
    public bool IsApps => CurrentPage.Nav == NavItem.Apps;
    public bool IsGames => CurrentPage.Nav == NavItem.Games;
    public bool IsLibrary => CurrentPage.Nav == NavItem.Library;
    public bool IsUpdates => CurrentPage.Nav == NavItem.Updates;
    public bool IsDownloads => CurrentPage.Nav == NavItem.Downloads;
    public bool IsSettings => CurrentPage.Nav == NavItem.Settings;

    /// <summary>Asks the window to come to the front (a second launch).</summary>
    public event Action? ActivateRequested;

    /// <summary>Asks the window to focus the search box.</summary>
    public event Action? FocusSearchRequested;

    // ── Start-up ────────────────────────────────────────────────────────

    public async Task StartAsync(string[] args)
    {
        CurrentPage.OnActivated();
        if (args.Length > 0) HandleActivation(args);
        // Reports saved last time, now that the window is up (and away from it).
        _ = SendSavedReportsAsync();
        // DanStore's setup may still be finishing: what it did is said once it's done.
        var setupRunning = AppUpdater.SetupIsRunning();
        var updateFailed = !setupRunning && ExplainFailedUpdate();
        if (setupRunning) _ = ExplainFailedUpdateOnceSetupEndsAsync(TimeSpan.FromSeconds(2), TimeSpan.FromMinutes(15));
        // One note about DanStore itself at a time: the question waits for the next start.
        else if (!updateFailed) AskToKeepAppsUpToDate();
        await Services.State.RefreshAsync();
        _updateTimer.Start();
        // The other sources too, in the background: cards then know what's installed.
        _ = Services.Sources?.RefreshAsync();
        await CheckUpdatesInBackgroundAsync();
        // After a failed update its note offers Update; no second note saying it's available.
        // Nor while the setup is installing it.
        await Settings.CheckAppUpdateAsync(quiet: !updateFailed && !setupRunning);
    }

    /// <summary>
    /// DanStore's setup closed it to update, and DanStore is still the same
    /// version: the update didn't happen (the permission prompt declined, the
    /// setup stopped). Says so once, with Update to try again. True when it did.
    /// </summary>
    public bool ExplainFailedUpdate()
    {
        // Still running: its note waits (see ExplainFailedUpdateOnceSetupEndsAsync).
        if (AppUpdater.SetupIsRunning()) return false;
        if (UpdateAttempt.TakeFailed(Services.Paths.UpdateAttemptFile, AppInfo.Version, DateTime.UtcNow) is not { } version) return false;
        Toast(ToastKind.Error, $"DanStore couldn't update to {version.ToString(3)}", "Nothing changed. Select Update to try again.", "Update", () => _ = Settings.UpdateAgainAsync());
        return true;
    }

    /// <summary>
    /// DanStore opened while its setup was still running: looks again every
    /// <paramref name="every"/> until the setup is done, then says if it didn't
    /// update DanStore. After <paramref name="upTo"/> it stops looking, and the
    /// note waits for the next start. True when it said so.
    /// </summary>
    public async Task<bool> ExplainFailedUpdateOnceSetupEndsAsync(TimeSpan every, TimeSpan upTo)
    {
        for (var waited = TimeSpan.Zero; AppUpdater.SetupIsRunning() && waited < upTo; waited += every)
            await Task.Delay(every);
        return ExplainFailedUpdate();
    }

    /// <summary>
    /// Updates are installed by hand, as DanStore 1.0.0 always saved it: asks
    /// once whether to keep apps up to date by themselves, also while DanStore
    /// is closed. Turn on does what the switch in Settings does (which adds
    /// the update task). The note stays until it's answered or closed, and
    /// it's never asked again, whatever the answer. True when it asked.
    /// </summary>
    public bool AskToKeepAppsUpToDate()
    {
        var settings = Services.Settings;
        if (!settings.ShouldAskToKeepAppsUpToDate(Services.Paths.SideBySide)) return false;
        settings.AskedToKeepAppsUpToDate = true;
        Services.SaveSettings();
        Toast(ToastKind.Info, "Keep your apps up to date by themselves?", "DanStore can install updates even while it's closed.", "Turn on", () =>
        {
            Settings.InstallUpdatesAutomatically = true;
            Toast(ToastKind.Success, "Your apps will stay up to date", "You can change this in Settings.");
        }, untilAnswered: true);
        return true;
    }

    private async Task CheckUpdatesInBackgroundAsync()
    {
        if (!Services.Settings.CheckUpdatesAutomatically) return;
        if (Services.Sources is { } sources) _ = sources.RefreshAsync();
        await Services.State.CheckUpdatesAsync();
        var count = Services.State.UpdateCount;
        if (count == 0) return;
        if (Services.Settings.InstallUpdatesAutomatically)
        {
            Updates.UpdateAll(includeOtherSources: Services.Settings.UpdateOtherSourcesAutomatically);
            Toast(ToastKind.Info, $"Updating {Fmt.Plural(count, "app")}", "You can keep using your PC.", "View", () => Navigate(NavItem.Downloads));
        }
        else
        {
            Toast(ToastKind.Info, $"{Fmt.Plural(count, "update")} available", null, "View", () => Navigate(NavItem.Updates));
        }
    }

    // ── Navigation ──────────────────────────────────────────────────────

    [RelayCommand]
    public void Navigate(NavItem item)
    {
        PageViewModel page = item switch
        {
            // Apps and Games are the Microsoft Store's: Home where there's no Store (Ctrl+2, an old link).
            NavItem.Apps when StoreAvailable => Apps,
            NavItem.Games when StoreAvailable => Games,
            NavItem.Library => Library,
            NavItem.Updates => Updates,
            NavItem.Downloads => Downloads,
            NavItem.Settings => Settings,
            _ => Home,
        };
        // Leaving for a rail page ends the search, so the box shouldn't keep the old query.
        Suggestions.Close();
        SearchText = "";
        NavigateTo(page);
    }

    /// <summary>Opens a page: Back returns from it, and what Forward had is dropped.</summary>
    public void NavigateTo(PageViewModel page)
    {
        // A shortcut, a link or a second launch: the picture viewer doesn't stay over the new page.
        Lightbox = null;
        if (ReferenceEquals(page, CurrentPage)) return;
        CurrentPage.OnDeactivated();
        _back.Push(CurrentPage);
        // A long trail of pages is never useful and only holds memory.
        if (_back.Count > 30)
        {
            var keep = _back.Take(20).Reverse().ToList();
            _back.Clear();
            foreach (var p in keep) _back.Push(p);
        }
        _forward.Clear();
        LastDirection = NavigationDirection.Forward;
        CurrentPage = page;
        page.OnActivated();
    }

    /// <summary>Back (Alt+Left, the mouse's back button): the page before, or out of the picture viewer.</summary>
    [RelayCommand]
    public void GoBack()
    {
        if (Lightbox is not null)
        {
            Lightbox = null;
            return;
        }
        if (_back.Count == 0) return;
        CurrentPage.OnDeactivated();
        _forward.Push(CurrentPage);
        LastDirection = NavigationDirection.Back;
        CurrentPage = _back.Pop();
        CurrentPage.OnActivated();
    }

    /// <summary>Forward (Alt+Right, the mouse's forward button): the page Back last left.</summary>
    [RelayCommand]
    public void GoForward()
    {
        if (Lightbox is not null || _forward.Count == 0) return;
        CurrentPage.OnDeactivated();
        _back.Push(CurrentPage);
        LastDirection = NavigationDirection.Forward;
        CurrentPage = _forward.Pop();
        CurrentPage.OnActivated();
    }

    public void OpenApp(string productId, AppCard? seed = null) => NavigateTo(new AppDetailsViewModel(this, productId, seed));

    /// <summary>Opens one of Settings' pages; with <paramref name="reveal"/> (a row's key in SettingsIndex), shows that row on it.</summary>
    public void OpenSettings(SettingsSection section, string? reveal = null)
    {
        var page = SettingsPage(section);
        page.Reveal = reveal;
        NavigateTo(page);
    }

    /// <summary>The feedback form over the window: a report about an app or a problem, or a suggestion of an app or an idea.</summary>
    public void OpenFeedback(FeedbackKind kind, FeedbackPrefill prefill)
    {
        Suggestions.Close();
        var form = new FeedbackViewModel(this, kind, prefill);
        Feedback = form;
        // The focus goes into the form; this says what it's for.
        Announce($"{form.Title}. {form.Intro}");
    }

    /// <summary>Closes <paramref name="form"/>, if it's still the one open.</summary>
    public void CloseFeedback(FeedbackViewModel form)
    {
        if (ReferenceEquals(Feedback, form)) Feedback = null;
    }

    private int _wasOnline;

    /// <summary>Raised on any thread. Back online with reports waiting: they go.</summary>
    private void OnNetworkChanged()
    {
        var online = Services.Desktop.IsOnline;
        var wasOnline = Interlocked.Exchange(ref _wasOnline, online ? 1 : 0) == 1;
        if (online && !wasOnline && Services.FeedbackOutbox.Pending > 0) _ = SendSavedReportsAsync();
    }

    /// <summary>
    /// Saved reports were let go (two weeks old, or ones the site won't take): one error
    /// note however many, shown with notifications off too, offering the website's form.
    /// </summary>
    private void SavedReportDropped() =>
        Toast(ToastKind.Error, "A report you saved couldn't be sent.", "You can send it on the feedback page of the DanStore website.",
            "Open the feedback page", () => Services.Platform.OpenUri(FeedbackViewModel.FeedbackPage));

    /// <summary>Sends the reports that waited, away from the window's thread.</summary>
    private Task SendSavedReportsAsync() => Task.Run(async () =>
    {
        try
        {
            await Services.FeedbackOutbox.FlushAsync();
        }
        catch (Exception ex)
        {
            Log.Error("Couldn't send the saved reports", ex);
        }
    });

    /// <summary>Puts text on the clipboard: the window's, once it is shown (see MainWindow).</summary>
    public Func<string, Task> CopyText { get; set; } = Pickers.CopyAsync;

    /// <summary>
    /// Copies <paramref name="text"/> and says whether that worked. Windows can
    /// refuse (another app has the clipboard open): that is a note titled
    /// <paramref name="failed"/>, not a crash. Success is for the caller to show,
    /// quietly, where the person clicked (<see cref="CopiedMark"/>).
    /// </summary>
    public async Task<bool> TryCopyAsync(string text, string failed)
    {
        try
        {
            await CopyText(text);
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn($"Copying to the clipboard: {Log.Causes(ex)}");
            Toast(ToastKind.Error, failed, "Another app may be using the clipboard. Try again in a moment.");
            return false;
        }
    }

    private string? _terminalProgram;

    /// <summary>What to type in a terminal to run this copy of DanStore (see <see cref="Platform.Terminal.Program"/>).</summary>
    public string TerminalProgram
    {
        get => _terminalProgram ??= Platform.Terminal.Program();
        internal set => _terminalProgram = value;
    }

    /// <summary>A category's charts (top free, top paid, best rated), from the categories on Apps or Games.</summary>
    public void OpenCategory(ProductKind kind, StoreCategory category) => NavigateTo(new BrowseViewModel(this, kind, category));

    /// <summary>A category's charts from its name on an app's page, which the page looks up in the Store's list.</summary>
    public void OpenCategory(ProductKind kind, string name) =>
        NavigateTo(new BrowseViewModel(this, kind, new StoreCategory(name.Trim(), name.Trim()), found: false));

    public void ShowScreenshots(IReadOnlyList<string> images, int index) => Show(new LightboxViewModel(this, images, index));

    /// <summary>An app's screenshots, with their sizes and the row's copies, so the viewer shows each at once and decodes it to fit.</summary>
    /// <param name="gone">Told when one turns out to be gone for good, so the row drops it too (and the row tells the viewer).</param>
    public void ShowScreenshots(IReadOnlyList<ViewerPicture> pictures, int index, string appName, Action<string>? gone = null) =>
        Show(new LightboxViewModel(this, pictures, index, appName, gone));

    private void Show(LightboxViewModel viewer)
    {
        Lightbox = viewer;
        Announce(viewer.Count > 1
            ? $"{viewer.SpokenPosition}. The left and right arrow keys move between pictures."
            : viewer.SpokenPosition);
    }

    /// <summary>A viewer closed or replaced lets its big pictures go.</summary>
    partial void OnLightboxChanged(LightboxViewModel? oldValue, LightboxViewModel? newValue) => oldValue?.Release();

    /// <summary>Ctrl+K, F or L: the search box, which the picture viewer would cover, so it closes first.</summary>
    [RelayCommand]
    private void FocusSearch()
    {
        Lightbox = null;
        FocusSearchRequested?.Invoke();
    }

    /// <summary>
    /// While the suggestions are up, the results and their first icons are fetched
    /// too, so Enter shows them at once. Not on a metered connection: they may
    /// never be looked at.
    /// </summary>
    private async Task FetchResultsAheadAsync(string text)
    {
        if (Services.Store.SearchAhead(text) is not { } ahead) return;
        SearchPage page;
        try
        {
            page = await ahead;
        }
        catch (Exception ex) when (ex is StoreServiceException or HttpRequestException or OperationCanceledException)
        {
            return; // The search itself asks again.
        }
        // At the size of the view the results will show in, so each icon is fetched once.
        var layout = Services.Settings.SearchLayout;
        foreach (var icon in SearchViewModel.IconsToFetchAhead(page, layout)) _ = Services.Images.LoadAsync(icon, SearchViewModel.IconWidth(layout));
    }

    [RelayCommand]
    private void Search()
    {
        Suggestions.Close();
        var text = SearchText.Trim();
        if (text.Length == 0) return;
        if (StoreIds.AsDirectProductId(text) is { } id)
        {
            SearchText = "";
            OpenApp(id);
            return;
        }
        RememberSearch(text);
        if (CurrentPage is SearchViewModel current && current.Query == text) return;
        NavigateTo(new SearchViewModel(this, text));
    }

    private void RememberSearch(string text)
    {
        var recent = Services.Settings.RecentSearches;
        recent.RemoveAll(s => s.Equals(text, StringComparison.OrdinalIgnoreCase));
        recent.Insert(0, text);
        if (recent.Count > 8) recent.RemoveRange(8, recent.Count - 8);
        Services.SaveSettings();
    }

    // ── Installing and launching ────────────────────────────────────────

    /// <summary>What a card's button does: Get, Open or Update.</summary>
    [RelayCommand]
    public async Task CardAction(AppCardViewModel card)
    {
        if (card.IsBusy) return;
        if (card.HasUpdate) card.Job = Install(card.Card, JobKind.Update);
        else if (card.IsInstalled)
        {
            if (card.CanOpen) await LaunchProductAsync(card.ProductId, card.Title);
        }
        // Paid, or only the Microsoft Store can install it: the app's page says so and hands over.
        else if (!card.Card.IsFree || card.IsStoreOnly) OpenApp(card.ProductId, card.Card);
        else card.Job = Install(card.Card);
    }

    [RelayCommand]
    public void OpenCard(AppCardViewModel card) => OpenApp(card.ProductId, card.Card);

    public InstallJob Install(AppCard card, JobKind kind = JobKind.Install) =>
        Install(card.ProductId, card.Title, card.Publisher, card.IconUrl, kind);

    public InstallJob Install(string productId, string title, string? publisher, string? iconUrl, JobKind kind = JobKind.Install)
    {
        var job = Services.Installs.Enqueue(new JobRequest
        {
            ProductId = productId,
            Title = title,
            Publisher = publisher,
            IconUrl = iconUrl,
            Kind = kind,
        });
        return job;
    }

    public void InstallPackageFile(string path)
    {
        Services.Installs.Enqueue(new JobRequest
        {
            Title = Path.GetFileNameWithoutExtension(path).Split('_')[0],
            Kind = JobKind.LocalPackage,
            LocalPath = path,
        });
        Navigate(NavItem.Downloads);
    }

    public static bool IsPackageFile(string path) =>
        PackageExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    public async Task LaunchProductAsync(string productId, string title)
    {
        // "winget:Google.Antigravity", "kavangi:dannify": an app from another source.
        if (Core.Sources.PackageRef.TryParse(productId, out var package) && Services.Sources is { } sources)
        {
            await OpenPackageAsync(sources.Describe(package, title));
            return;
        }
        if (Services.State.FindProduct(productId) is { } app) await LaunchAsync(app);
        else Toast(ToastKind.Error, $"Couldn't find {title} on this PC", "It may have been removed. Refresh your library and try again.");
    }

    public async Task LaunchAsync(InstalledApp app)
    {
        try
        {
            await Services.Platform.LaunchAsync(app);
            if (IsPreview) Toast(ToastKind.Info, $"Opening {app.Name}", "Preview mode: apps open only on Windows.");
        }
        catch (Exception ex)
        {
            Log.Warn($"Couldn't open {app.Name}: {Log.Causes(ex)}");
            Toast(ToastKind.Error, $"Couldn't open {app.Name}", Core.FailureText.For(ex, "Windows didn't open it. Try opening it from the Start menu."));
        }
    }

    private void OnJobFinished(InstallJob job)
    {
        // Open at once; the rescan right after confirms it.
        if (job.State == JobState.Completed && job.Kind is JobKind.Install or JobKind.Update) Services.State.MarkInstalled(job);
        _ = Services.State.RefreshAsync();
        UpdateActiveCount();
        if (job.State == JobState.Completed)
        {
            switch (job.Kind)
            {
                case JobKind.Download:
                    Toast(ToastKind.Success, $"{job.Title} downloaded", job.OutputFolder, "Show files",
                        () => { if (job.OutputFolder is { } f) Services.Platform.OpenFolder(f); });
                    break;
                case JobKind.Install or JobKind.Update when job.Request.Package is not null:
                    _ = ToastPackageDoneAsync(job);
                    break;
                default:
                    var verb = job.WasUpToDate ? "up to date" : job.Kind == JobKind.Update ? "updated" : "installed";
                    var canOpen = job.ProductId is { } product && Services.State.CanOpen(product);
                    Toast(ToastKind.Success, $"{job.Title} is {verb}", job.WasUpToDate && job.Version is { } v ? $"Version {v} is the newest for this PC" : BackgroundMode.FinishedMessage(job),
                        canOpen ? "Open" : null,
                        canOpen && job.ProductId is { } id ? () => _ = LaunchProductAsync(id, job.Title) : null);
                    break;
            }
        }
        else if (job.State == JobState.Failed)
        {
            var failed = job.Kind == JobKind.Update ? $"Couldn't update {job.Title}" : $"Couldn't install {job.Title}";
            if (job.CanFix)
                Toast(ToastKind.Error, failed, job.Error, "Fix and retry", () => _ = Downloads.FixAndRetryAsync(job), job.Title);
            else
                Toast(ToastKind.Error, failed, job.Error, "Details", () => Navigate(NavItem.Downloads), job.Title);
        }
    }

    private void OnJobsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.NewItems is not null)
        {
            foreach (InstallJob job in e.NewItems) job.PropertyChanged += OnJobPropertyChanged;
        }
        if (e.OldItems is not null)
        {
            foreach (InstallJob job in e.OldItems) job.PropertyChanged -= OnJobPropertyChanged;
        }
        UpdateActiveCount();
    }

    private void OnJobPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(InstallJob.State)) return;
        UpdateActiveCount();
        if (sender is InstallJob job && SpokenText.Step(job.State, job.Kind, job.Title) is { } words) Announce(words);
    }

    private void UpdateActiveCount() => ActiveDownloads = Services.Installs.ActiveCount;

    /// <summary>
    /// A job's icon can be a logo file inside the app's old version folder,
    /// gone once the app updates: use the logo of the version installed now.
    /// The installed app's own logo also stands in for the Store's picture,
    /// which needs the internet and may not have come.
    /// </summary>
    private void RefreshJobIcons()
    {
        foreach (var job in Services.Installs.Jobs)
        {
            if (job.ProductId is not { } id) continue;
            var web = job.IconUrl?.StartsWith("http", StringComparison.OrdinalIgnoreCase) == true;
            if (job.IconUrl is not null && !web && !InstallManager.IsMissingFile(job.IconUrl)) continue;
            if (Services.State.FindProduct(id)?.LogoPath is { } logo && logo != job.IconUrl && File.Exists(logo)) job.IconUrl = logo;
        }
    }

    // ── Messages ────────────────────────────────────────────────────────

    /// <param name="appName">The app the note is about, if any: keeps its name whole in a short error.</param>
    /// <param name="untilAnswered">A question asked only once: it stays until its action is chosen or it's closed.</param>
    public void Toast(ToastKind kind, string title, string? message = null, string? actionText = null, Action? action = null, string? appName = null, bool untilAnswered = false)
    {
        // Notifications off: only errors, and notes that offer something to do.
        if (!Services.Settings.ShowNotifications && kind != ToastKind.Error && actionText is null) return;
        ShowToast(kind, title, message, actionText, action, appName, untilAnswered);
    }

    /// <summary>
    /// A note that answers the person's own click, such as the thanks for a
    /// report: shown and said whatever the notifications setting, as an error is.
    /// </summary>
    public void Acknowledge(ToastKind kind, string title, string? message = null) => ShowToast(kind, title, message, null, null, null, untilAnswered: false);

    private void ShowToast(ToastKind kind, string title, string? message, string? actionText, Action? action, string? appName, bool untilAnswered)
    {
        var toast = new ToastViewModel(this, kind, title, message, actionText, action, appName) { UntilAnswered = untilAnswered };
        // The same note again (a second click, a retry) takes the first one's place instead of piling up.
        Toasts.FirstOrDefault(t => t.SaysTheSameAs(toast))?.Dismiss();
        Toasts.Add(toast);
        // The oldest note makes room, but not a question that hasn't been answered.
        while (Toasts.Count > 3) Toasts.Remove(Toasts.FirstOrDefault(t => !t.UntilAnswered) ?? Toasts[0]);
        // A few words with nothing to do are read at a glance.
        if (!untilAnswered) toast.StartAutoDismiss(TimeSpan.FromSeconds(kind == ToastKind.Error ? 10 : toast.HasMessage || toast.HasAction ? 6 : 3), _windowAway);
        // Said as it appears; an error interrupts, anything else waits for a pause.
        var said = string.IsNullOrWhiteSpace(message) ? title : title.EndsWith('.') || title.EndsWith('?') ? $"{title} {message}" : $"{title}. {message}";
        Announce(said, urgent: kind == ToastKind.Error);
    }

    /// <summary>The last words for screen readers to say when they get a moment (see <see cref="Announce"/>).</summary>
    [ObservableProperty] private string _politeAnnouncement = "";

    /// <summary>The last words for screen readers to say straight away: errors.</summary>
    [ObservableProperty] private string _urgentAnnouncement = "";

    /// <summary>
    /// Has screen readers say <paramref name="text"/> without moving the focus:
    /// a step of an install, a note that popped up, an error. The window keeps
    /// each kind in an invisible live region, and Windows reads out its changes.
    /// </summary>
    public void Announce(string text, bool urgent = false)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        // The same words twice in a row wouldn't change the text, so nothing
        // would be said: the second time carries an invisible space.
        static string Fresh(string previous, string next) => previous == next ? next + "​" : next;
        if (urgent) UrgentAnnouncement = Fresh(UrgentAnnouncement, text);
        else PoliteAnnouncement = Fresh(PoliteAnnouncement, text);
    }

    private bool _windowAway;

    /// <summary>
    /// The window is hidden or another app has the focus: notes stay until
    /// someone can read them, then count down again.
    /// </summary>
    public void SetWindowAway(bool away)
    {
        if (_windowAway == away) return;
        _windowAway = away;
        foreach (var toast in Toasts) toast.SetAway(away);
        // Back from Windows Settings, where the choice of app for Store links is made.
        if (!away && CurrentPage is SettingsSectionViewModel { Section: SettingsSection.Appearance }) Settings.ReadStoreLinkChoice();
    }

    public async Task<bool> ConfirmAsync(string title, string message, string primary, string? secondary = "Cancel", bool danger = false)
    {
        var dialog = new DialogViewModel(title, message, primary, secondary, danger);
        Dialog = dialog;
        // The focus goes to one of its buttons; this says what the question is.
        Announce($"{title}. {message}");
        try
        {
            return await dialog.Result;
        }
        finally
        {
            if (ReferenceEquals(Dialog, dialog)) Dialog = null;
        }
    }

    [RelayCommand]
    private void Escape()
    {
        if (Lightbox is not null) Lightbox = null;
        else if (Dialog is not null) Dialog.SecondaryCommand.Execute(null);
        else if (Feedback?.CancelCommand.CanExecute(null) == true) Feedback.CancelCommand.Execute(null);
    }

    // ── Links and files from outside ────────────────────────────────────

    private static bool IsBackgroundArgument(string arg) =>
        arg.Trim().Trim('"') is var a
        && (a.Equals(SignInStart.BackgroundArgument, StringComparison.OrdinalIgnoreCase) || a.Equals(UpdateSchedule.Argument, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Handles what Windows passes in: package files ("Open with DanStore"),
    /// danstore:// links, Microsoft Store links and product IDs.
    /// </summary>
    public void HandleActivation(IReadOnlyList<string> args)
    {
        // The sign-in start and the update schedule run hidden; they bring nothing to the front.
        if (args.Count > 0 && args.All(IsBackgroundArgument)) return;
        ActivateRequested?.Invoke();
        foreach (var raw in args)
        {
            var arg = raw.Trim().Trim('"');
            if (arg.Length == 0 || arg == "--show" || IsBackgroundArgument(arg)) continue;
            if (IsPackageFile(arg) && File.Exists(arg))
            {
                InstallPackageFile(arg);
                continue;
            }
            if (arg.StartsWith("danstore:", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(arg, UriKind.Absolute, out var uri))
            {
                HandleLink(uri);
                continue;
            }
            if (StoreLinks.Parse(arg) is { } link)
            {
                OpenStoreLink(link);
                continue;
            }
            if (StoreIds.FindProductId(arg) is { } id) OpenApp(id);
        }
    }

    /// <summary>
    /// A Microsoft Store link (DanStore can be the app Windows opens them
    /// with) goes where the Store would have gone.
    /// </summary>
    private void OpenStoreLink(StoreLink link)
    {
        switch (link.Target)
        {
            case StoreLinkTarget.App:
                OpenApp(link.Value!);
                break;
            case StoreLinkTarget.Family:
                _ = OpenFamilyAsync(link.Value!);
                break;
            case StoreLinkTarget.Search:
                SearchText = link.Value!;
                Search();
                break;
            case StoreLinkTarget.Updates:
                Navigate(NavItem.Updates);
                break;
            case StoreLinkTarget.Library:
                Navigate(NavItem.Library);
                break;
            default:
                Navigate(NavItem.Home);
                break;
        }
    }

    /// <summary>
    /// A link that names an app by its package family: its listing is found
    /// the way the update check finds one (the saved answer, else the
    /// catalog). Without one, DanStore searches for the app's name.
    /// </summary>
    private async Task OpenFamilyAsync(string family)
    {
        var id = Services.Library.TryGetProductForFamily(family, out var known) && known.Length > 0 ? known : null;
        if (id is null)
        {
            try
            {
                id = (await Services.Store.Catalog.LookupByFamilyNameAsync(family, Services.Store.Market, CancellationToken.None))?.ProductId;
            }
            catch (Exception ex) when (ex is HttpRequestException or StoreServiceException or TaskCanceledException)
            {
                Log.Warn($"Lookup of {family} failed: {Log.Causes(ex)}");
            }
        }
        if (id is not null)
        {
            OpenApp(id);
            return;
        }
        SearchText = StoreLinks.FamilySearchWords(family);
        Search();
    }

    private void HandleLink(Uri uri)
    {
        // danstore://app/9NKSQGP7F2NH, danstore://install/<id>, danstore://search/<words>, danstore://updates,
        // danstore://downloads, danstore://library. Any case, with or without a trailing "/", and also
        // without the "//" (danstore:downloads), where the page name is the path rather than the host.
        var path = $"{uri.Host}/{uri.AbsolutePath}".Trim('/');
        var slash = path.IndexOf('/');
        var target = (slash < 0 ? path : path[..slash]).ToLowerInvariant();
        var value = slash < 0 ? "" : Uri.UnescapeDataString(path[(slash + 1)..].Trim('/'));
        switch (target)
        {
            case "app" when StoreIds.FindProductId(value) is { } id:
                OpenApp(id);
                break;
            case "install" when StoreIds.FindProductId(value) is { } id:
                // Open the page first so the job gets the app's real name and icon.
                NavigateTo(new AppDetailsViewModel(this, id, null, installWhenLoaded: true));
                break;
            case "search" when value.Length > 0:
                SearchText = value;
                Search();
                break;
            case "updates":
                Navigate(NavItem.Updates);
                break;
            case "downloads":
                Navigate(NavItem.Downloads);
                break;
            case "library":
                Navigate(NavItem.Library);
                break;
            default:
                Log.Warn($"Unknown link {uri}");
                break;
        }
    }
}
