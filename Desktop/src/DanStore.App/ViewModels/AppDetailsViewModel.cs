using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DanStore.App.Services;
using DanStore.Core.Jobs;
using DanStore.Core.Platform;
using DanStore.Core.Store;

namespace DanStore.App.ViewModels;

public sealed record DetailRow(string Label, string Value);

/// <summary>A screenshot and the size of its box, known before the picture arrives.</summary>
public sealed record ScreenshotItem(string Url, double BoxWidth, int Number = 0, int Count = 0)
{
    /// <summary>The card around the picture: its box plus the card's 1-pixel edge on each side.</summary>
    public double ButtonWidth => BoxWidth + 2;

    /// <summary>Decoded at the box's width (times the screen's scaling, in ImageLoader).</summary>
    public int DecodeWidth => (int)Math.Ceiling(BoxWidth);

    /// <summary>For screen readers: "Screenshot 2 of 5, show it bigger".</summary>
    public string AccessibleName => Count > 0 ? $"Screenshot {Number} of {Count}, show it bigger" : "Screenshot, show it bigger";
}

/// <summary>An app's page.</summary>
public sealed partial class AppDetailsViewModel : PageViewModel
{
    /// <summary>Screenshot boxes are this tall; their width follows each picture's shape.</summary>
    public const double ScreenshotHeight = 218;

    private readonly AppCard? _seed;
    private bool _installWhenLoaded;
    private CancellationTokenSource _cts = new();
    private bool _interrupted;

    public AppDetailsViewModel(MainViewModel main, string productId, AppCard? seed, bool installWhenLoaded = false) : base(main)
    {
        ProductId = productId;
        _seed = seed;
        _installWhenLoaded = installWhenLoaded;
        _appTitle = seed?.Title ?? "";
        _publisher = seed?.Publisher;
        _iconUrl = seed?.IconUrl;
        Reviews = new ReviewsViewModel(Services.Store, productId);
        // Opened a moment ago, or fetched ahead from a list: show it straight away.
        if (Services.Details.TryGet(productId, out var known)) Apply(known);
    }

    public string ProductId { get; }

    /// <summary>The ratings breakdown and reviews, asked for once the rest of the page is showing.</summary>
    public ReviewsViewModel Reviews { get; }

    /// <summary>A category chip: that category's charts, among apps or games as this one is.</summary>
    [RelayCommand]
    private void OpenCategory(string name) => Main.OpenCategory(Details?.Kind ?? _seed?.Kind ?? ProductKind.App, name);

    public override string Title => DisplayTitle;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDetails), nameof(Description), nameof(ShortDescription), nameof(HeroUrl), nameof(Screenshots), nameof(HasScreenshots),
        nameof(RatingText), nameof(RatingCountText), nameof(HasRating), nameof(Categories), nameof(Features), nameof(HasFeatures), nameof(Permissions), nameof(HasPermissions),
        nameof(WhatsNew), nameof(HasWhatsNew), nameof(Rows), nameof(IsFree), nameof(PriceText), nameof(IsWin32), nameof(KindText), nameof(SizeText), nameof(PrimaryText),
        nameof(IsPaidOnly), nameof(CanInstall), nameof(InfoLine), nameof(HasWebsite), nameof(HasSupport), nameof(HasPrivacy), nameof(AgeRating), nameof(HasAgeRating))]
    private AppDetails? _details;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayTitle))]
    private string _appTitle;
    [ObservableProperty] private string? _publisher;
    [ObservableProperty] private string? _iconUrl;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy), nameof(ShowPrimary), nameof(PrimaryText), nameof(IsPaidOnly))]
    private InstallJob? _job;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PrimaryText), nameof(IsInstalled), nameof(InstalledVersionText), nameof(CanUninstall), nameof(IsPaidOnly), nameof(ShowOpenSecondary))]
    private InstalledApp? _installed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PrimaryText), nameof(HasUpdate), nameof(ShowOpenSecondary), nameof(UpdateText))]
    private Core.Library.AppUpdate? _update;

    /// <summary>Why a newer version isn't offered on this PC ("needs a newer AMD graphics driver…").</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUpdateNote))]
    private string? _updateNote;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DescriptionToggleName))]
    private bool _descriptionExpanded;

    /// <summary>The Show more / Show less link, said in full.</summary>
    public string DescriptionToggleName => DescriptionExpanded ? "Show less of the description" : "Show more of the description";
    [ObservableProperty] private bool _isUninstalling;

    public string DisplayTitle => string.IsNullOrEmpty(AppTitle) ? "App" : AppTitle;
    public bool HasDetails => Details is not null;
    public string? Description => Details?.Description;
    public string? ShortDescription => Details?.ShortDescription ?? _seed?.Description;
    // Without hero art, borrow a screenshot, but only from a real gallery: system
    // components often have a single "screenshot" that is just their transparent
    // icon, which blurs into a grey blob.
    public string? HeroUrl => Details?.HeroUrl ?? (Details?.Screenshots.Count >= 2 ? Details.Screenshots[0] : null);
    public IReadOnlyList<string> Screenshots => Details?.Screenshots ?? [];

    public IReadOnlyList<ScreenshotItem> ScreenshotItems => Details is not { } d ? []
        : d.ScreenshotImages.Count > 0 ? d.ScreenshotImages.Select((i, n) => new ScreenshotItem(i.Url, i.WidthFor(ScreenshotHeight), n + 1, d.ScreenshotImages.Count)).ToList()
        : d.Screenshots.Select((url, n) => new ScreenshotItem(url, ImageBox.WidthFor(0, 0, ScreenshotHeight), n + 1, d.Screenshots.Count)).ToList();

    /// <summary>Placeholders shaped like the page, until its details arrive.</summary>
    public bool ShowSkeleton => IsLoading && Details is null;

    /// <summary>Opened without knowing even the name (a link): the header waits too.</summary>
    public bool ShowHeaderSkeleton => ShowSkeleton && string.IsNullOrEmpty(AppTitle);

    protected override void OnLoadingChanged()
    {
        OnPropertyChanged(nameof(ShowSkeleton));
        OnPropertyChanged(nameof(ShowHeaderSkeleton));
    }
    public bool HasScreenshots => Screenshots.Count > 0;
    public bool HasRating => Details?.Rating is > 0;
    public string RatingText => Fmt.Rating(Details?.Rating);
    public string RatingCountText => Details?.RatingCount is > 0 ? $"{Fmt.Count(Details.RatingCount)} ratings" : "";
    public IReadOnlyList<string> Categories => Details?.Categories ?? [];
    public IReadOnlyList<string> Features => Details?.Features ?? [];
    public bool HasFeatures => Features.Count > 0;
    public IReadOnlyList<string> Permissions => Details?.Permissions ?? [];
    public bool HasPermissions => Permissions.Count > 0;
    public string? WhatsNew => Details?.WhatsNew;
    public bool HasWhatsNew => !string.IsNullOrWhiteSpace(WhatsNew);
    public string? AgeRating => Details?.AgeRating;
    public bool HasAgeRating => !string.IsNullOrWhiteSpace(AgeRating);
    public bool IsFree => Details?.IsFree ?? _seed?.IsFree ?? true;
    public string PriceText => IsFree ? "Free" : Details?.DisplayPrice ?? _seed?.DisplayPrice ?? "Paid";
    public bool IsWin32 => Details?.IsWin32 ?? StoreIds.IsWin32ProductId(ProductId);
    public string KindText => IsWin32 ? "Desktop app" : "Store app";
    /// <summary>What installing downloads on this PC, once worked out (see <see cref="MeasureSizeAsync"/>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SizeText), nameof(SizeTip), nameof(InfoLine), nameof(Rows))]
    private DownloadSizes? _sizes;

    public string SizeText => Sizes is { Smaller: true } s ? Fmt.Size(s.ThisPc)
        : Details?.ApproximateSize is > 0 ? Fmt.Size(Details.ApproximateSize) : "";
    /// <summary>"27.9 MB for this PC (the whole app is 86.8 MB)" when only part of it is downloaded.</summary>
    public string? SizeTip => Sizes is { Smaller: true } s ? $"{Fmt.Size(s.ThisPc)} for this PC (the whole app is {Fmt.Size(s.Full)})" : null;
    public string InfoLine => string.Join(" · ", new[] { PriceText, KindText, SizeText }.Where(s => !string.IsNullOrEmpty(s)));

    public bool IsInstalled => Installed is not null;
    public bool HasUpdate => Update is not null;
    public bool IsBusy => Job is { CanCancel: true };
    public bool ShowPrimary => !IsBusy;
    public bool IsPaidOnly => !IsFree && !IsInstalled;
    public bool CanInstall => HasDetails || _seed is not null;
    public bool ShowOpenSecondary => IsInstalled && HasUpdate;
    public bool CanUninstall => Installed is { CanUninstall: true };
    public string? InstalledVersionText => Installed?.Version is { } v ? $"Installed · version {v}" : IsInstalled ? "Installed" : null;
    public string? UpdateText => Update is { } u ? $"Version {u.VersionWith(PlannedVersion)} is available" : null;

    /// <summary>The version Windows Update offers this PC, once the plan found ahead of time is ready (see <see cref="Core.Library.AppUpdate.VersionWith"/>).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(UpdateText))]
    private string? _plannedVersion;
    public bool HasUpdateNote => !string.IsNullOrEmpty(UpdateNote);

    public string PrimaryText => HasUpdate ? "Update" : IsInstalled ? "Open" : IsFree ? "Get" : "Get in Microsoft Store";

    public IReadOnlyList<DetailRow> Rows
    {
        get
        {
            var d = Details;
            if (d is null) return [];
            var rows = new List<DetailRow>();
            void Add(string label, string? value)
            {
                if (!string.IsNullOrWhiteSpace(value)) rows.Add(new DetailRow(label, value));
            }
            Add("Published by", d.Publisher);
            if (d.Developer != d.Publisher) Add("Developed by", d.Developer);
            Add("Version", d.Version);
            Add("Last updated", d.LastUpdatedUtc is { } u ? Fmt.Date(u) : null);
            Add("Release date", d.ReleasedUtc is { } r ? Fmt.Date(r) : null);
            Add("Size", SizeTip ?? SizeText);
            Add("Category", string.Join(", ", d.Categories));
            Add("Age rating", d.AgeRating);
            Add("Installs as", KindText);
            Add("Works on", d.Architectures.Count == 0 ? null
                : d.Architectures.Any(a => a.Equals("neutral", StringComparison.OrdinalIgnoreCase)) ? "Any PC"
                : string.Join(", ", d.Architectures.Select(PackagePlanner.DescribeArchitecture).Distinct()));
            Add("Product ID", d.ProductId);
            return rows;
        }
    }

    public bool HasWebsite => Details?.Website is not null;
    public bool HasSupport => Details?.SupportUrl is not null;
    public bool HasPrivacy => Details?.PrivacyUrl is not null;

    public override void OnActivated()
    {
        _active = true;
        base.OnActivated();
        Sync();
        Services.State.Changed += Sync;
        Services.Installs.JobFinished += OnJobFinished;
        Prefetch();
        // Left before the page arrived: pick it up again (the fetch carried on meanwhile).
        if (_interrupted && !IsLoading)
        {
            _interrupted = false;
            _ = SafeLoadAsync();
        }
        // Back on the page: reviews that leaving called off come now.
        else if (Reviews.IsStarted)
        {
            Reviews.Start();
        }
    }

    public override void OnDeactivated()
    {
        _active = false;
        Services.State.Changed -= Sync;
        Services.Installs.JobFinished -= OnJobFinished;
        _cts.Cancel();
        _cts.Dispose();
        _cts = new CancellationTokenSource();
        Reviews.Stop();
        // Leaving the page calls off a background search that hasn't started yet.
        _prefetch?.Cancel();
        _prefetch = null;
    }

    public override void OnNetworkRestored()
    {
        if (NeedsRetry) _ = Retry();
    }

    private CancellationTokenSource? _prefetch;
    private bool _active;
    private bool _measuring;

    /// <summary>
    /// Finds this app's files for this PC in the background while the page is
    /// read, so Install (or Update) starts downloading the moment it's clicked.
    /// </summary>
    private void Prefetch()
    {
        if (_prefetch is not null || Job is not null) return;
        if (!(HasUpdate || !IsInstalled && IsFree)) return;
        _prefetch = new CancellationTokenSource();
        Services.Installs.Prefetch(ProductId, _prefetch.Token);
        if (HasUpdate) _ = ShowPlannedVersionAsync(_prefetch.Token);
    }

    private async Task ShowPlannedVersionAsync(CancellationToken ct)
    {
        if (await Services.Installs.PlannedVersionAsync(ProductId, ct) is { } version) PlannedVersion = version;
    }

    private void OnJobFinished(InstallJob job)
    {
        if (string.Equals(job.ProductId, ProductId, StringComparison.OrdinalIgnoreCase)) Sync();
    }

    private void Sync()
    {
        Job = Services.Installs.FindActive(ProductId);
        Installed = Services.State.FindProduct(ProductId, Details?.PackageFamilyNames);
        Update = Services.State.UpdateFor(ProductId);
        UpdateNote = Installed is null ? null : Services.State.NoteFor(ProductId);
    }

    partial void OnJobChanged(InstallJob? oldValue, InstallJob? newValue)
    {
        if (oldValue is not null) oldValue.PropertyChanged -= OnJobPropertyChanged;
        if (newValue is not null) newValue.PropertyChanged += OnJobPropertyChanged;
    }

    private void OnJobPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(InstallJob.State))
        {
            OnPropertyChanged(nameof(IsBusy));
            OnPropertyChanged(nameof(ShowPrimary));
        }
    }

    protected override async Task LoadAsync()
    {
        if (Details is null)
        {
            var ct = _cts.Token;
            AppDetails? details;
            try
            {
                details = await Services.Details.GetAsync(ProductId, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                _interrupted = true;
                return;
            }
            Apply(details ?? throw new Core.Store.StoreServiceException("This app isn't available in your region, or it was removed from the Store."));
        }
        // The page is showing: now the reviews, which nothing above waits for.
        if (_active) Reviews.Start();
        if (_installWhenLoaded)
        {
            _installWhenLoaded = false;
            if (!IsInstalled && IsFree) Install();
        }
    }

    private void Apply(AppDetails details)
    {
        AppTitle = details.Title;
        Publisher = details.Publisher;
        // Keep the icon already showing (from the list it was opened from): no swap.
        IconUrl ??= details.IconUrl;
        Details = details;
        OnPropertyChanged(nameof(DisplayTitle));
        OnPropertyChanged(nameof(ScreenshotItems));
        OnPropertyChanged(nameof(ShowSkeleton));
        OnPropertyChanged(nameof(ShowHeaderSkeleton));
        Sync();
        // An update or free app found out only now (no card to go by).
        if (_active) Prefetch();
        if (!_measuring && !IsWin32 && IsFree && (!IsInstalled || HasUpdate))
        {
            _measuring = true;
            _ = MeasureSizeAsync();
        }
    }

    /// <summary>
    /// Works out, in the background, how much installing downloads on this
    /// PC: often only part of the package (see InstallManager.MeasureAsync).
    /// The listing's size stays until then, and if it can't be worked out.
    /// </summary>
    private async Task MeasureSizeAsync()
    {
        try
        {
            Sizes = await Services.Installs.MeasureAsync(ProductId, CancellationToken.None);
        }
        catch (Exception ex)
        {
            Core.Log.Info($"{ProductId}: no download size for this PC ({ex.GetType().Name}: {ex.Message})");
        }
    }

    private AppCard Card => Details is { } d ? AppCardViewModel.FromDetails(d)
        : _seed ?? new AppCard(ProductId, DisplayTitle, Publisher, IconUrl, null, null, null, null, ProductKind.App, null, null, IsWin32);

    [RelayCommand]
    private async Task Primary()
    {
        if (HasUpdate) Job = Main.Install(Card, JobKind.Update);
        else if (Installed is { } app) await Main.LaunchAsync(app);
        else if (!IsFree) OpenInMicrosoftStore();
        else Install();
    }

    private void Install() => Job = Main.Install(Card);

    [RelayCommand]
    private async Task Open()
    {
        if (Installed is { } app) await Main.LaunchAsync(app);
    }

    [RelayCommand]
    private void Pause()
    {
        if (Job is { } job) Services.Installs.Pause(job);
    }

    [RelayCommand]
    private void Resume()
    {
        if (Job is { } job) Services.Installs.Resume(job);
    }

    [RelayCommand]
    private void Cancel()
    {
        if (Job is { } job) Services.Installs.Cancel(job);
    }

    [RelayCommand]
    private async Task Uninstall()
    {
        if (Installed is not { } app) return;
        if (!await Main.ConfirmAsync($"Uninstall {app.Name}?", "Its data on this PC will be removed too.", "Uninstall", danger: true)) return;
        IsUninstalling = true;
        try
        {
            await Services.Platform.UninstallAsync(app, CancellationToken.None);
            Services.Library.Forget(ProductId);
            Main.Toast(ToastKind.Success, $"{app.Name} was uninstalled");
        }
        catch (Exception ex)
        {
            Main.Toast(ToastKind.Error, $"Couldn't uninstall {app.Name}", ex.Message);
        }
        finally
        {
            IsUninstalling = false;
            await Services.State.RefreshAsync();
        }
    }

    /// <summary>Saves the installer files to a folder instead of installing.</summary>
    public void DownloadTo(string folder)
    {
        Services.Installs.Enqueue(new JobRequest
        {
            ProductId = ProductId,
            Title = DisplayTitle,
            Publisher = Publisher,
            IconUrl = IconUrl,
            Kind = JobKind.Download,
            TargetFolder = folder,
        });
        Main.Toast(ToastKind.Info, $"Downloading {DisplayTitle}", folder, "Downloads", () => Main.Navigate(NavItem.Downloads));
    }

    [RelayCommand]
    private void OpenInMicrosoftStore() => Services.Platform.OpenUri(StoreIds.StoreAppUrl(ProductId));

    [RelayCommand]
    private void OpenWebsite()
    {
        if (Details?.Website is { } url) Services.Platform.OpenUri(url);
    }

    [RelayCommand]
    private void OpenSupport()
    {
        if (Details?.SupportUrl is { } url) Services.Platform.OpenUri(url);
    }

    [RelayCommand]
    private void OpenPrivacy()
    {
        if (Details?.PrivacyUrl is { } url) Services.Platform.OpenUri(url);
    }

    [RelayCommand]
    private void ShowScreenshot(string url) => Main.ShowScreenshots(Screenshots, Screenshots.ToList().IndexOf(url));

    [RelayCommand]
    private void ToggleDescription() => DescriptionExpanded = !DescriptionExpanded;

    [RelayCommand]
    private void SearchPublisher()
    {
        if (string.IsNullOrWhiteSpace(Publisher)) return;
        Main.SearchText = Publisher;
        Main.SearchCommand.Execute(null);
    }

    [RelayCommand]
    private async Task Retry()
    {
        if (IsLoading) return;
        Services.Details.Forget(ProductId);
        await SafeLoadAsync();
    }

    protected override Task RetryAsync() => Retry();

    public string ShareLink => StoreIds.StoreWebUrl(ProductId);
}
