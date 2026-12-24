using System.Collections.ObjectModel;
using System.ComponentModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DanStore.App.Services;
using DanStore.Core;
using DanStore.Core.Feedback;
using DanStore.Core.Jobs;
using DanStore.Core.Platform;
using DanStore.Core.Store;

namespace DanStore.App.ViewModels;

/// <summary>A line of the additional information: some text, or a link ("Privacy policy") when it has an address.</summary>
public sealed record InfoRow(string Text, string? Url = null)
{
    public bool IsLink => Url is not null;
    public bool IsText => Url is null;
}

/// <summary>An item of the additional information, as the Microsoft Store lists it: "Published by", "Spotify AB".</summary>
public record InfoGroup(string Heading, IReadOnlyList<InfoRow> Rows);

/// <summary>The age rating in full: who rated it, for what ages and why.</summary>
public sealed record AgeRatingGroup(AgeRatingCard Card) : InfoGroup("Age rating", []);

/// <summary>The languages, a few and then "and 12 more" until Show all (its text is the page's, so the toggle keeps the focus).</summary>
public sealed record LanguagesGroup() : InfoGroup("Languages", []);

/// <summary>The download size, which changes once DanStore has worked out the part this PC needs.</summary>
public sealed record SizeGroup() : InfoGroup("Size", []);

/// <summary>Warnings the Store shows with it, such as the photosensitive seizure warning.</summary>
public sealed record WarningsGroup(IReadOnlyList<WarningItem> Items) : InfoGroup("Warnings", []);

/// <summary>A screenshot and the size of its box, known before the picture arrives.</summary>
/// <param name="ListedWidth">The picture's own size as the Store lists it (0 when it doesn't): never asked for bigger.</param>
public sealed record ScreenshotItem(string Url, double BoxWidth, int Number = 0, int Count = 0, int ListedWidth = 0, int ListedHeight = 0)
{
    /// <summary>The card around the picture: its box plus the card's 1-pixel edge on each side.</summary>
    public double ButtonWidth => BoxWidth + 2;

    /// <summary>Decoded at the box's width (times the screen's scaling, in ImageLoader).</summary>
    public int DecodeWidth => (int)Math.Ceiling(BoxWidth);

    /// <summary>For screen readers: "Screenshot 2 of 5, show it bigger".</summary>
    public string AccessibleName => Count > 0 ? $"Screenshot {Number} of {Count}, show it bigger" : "Screenshot, show it bigger";
}

/// <summary>
/// A trailer's picture, in a box sized before it arrives, with a play button
/// that opens DanStore's trailer page in the browser.
/// </summary>
/// <param name="Number">Its place among the listing's trailers, from 1: the trailer page's number for it.</param>
public sealed record TrailerItem(Trailer Trailer, double BoxWidth, string ProductId = "", int Number = 1)
{
    /// <summary>
    /// Longer titles than this are usually a description of the picture
    /// ("Tai chainsawing a locust with…"): the card says "Trailer 1" instead.
    /// </summary>
    public const int LongTitle = 60;

    public string ImageUrl => Trailer.ImageUrl;
    public string Title => Trailer.Title;

    /// <summary>The picture's own width as the Store lists it (0 when it doesn't): never asked for wider.</summary>
    public int ListedWidth => Trailer.Width;

    /// <summary>What the card says: its title, or "Trailer 2" when the title is too long to read there (the tooltip has it).</summary>
    public string Label => Title.Length > LongTitle ? $"Trailer {Number}" : Title;
    public double ButtonWidth => BoxWidth + 2;
    public int DecodeWidth => (int)Math.Ceiling(BoxWidth);
    public string AccessibleName => $"Play the trailer \"{Title}\" in your browser";

    /// <summary>The title in full, then where it plays.</summary>
    public string ToolTipText => $"{Title}\nPlays in your browser";

    /// <summary>DanStore's page that plays it (see <see cref="Trailer.PageUrl"/>).</summary>
    public string PageUrl => Trailer.PageUrl(ProductId, Number);
}

/// <summary>A line of the system requirements card: "Memory", "8 GB", and whether this PC has it.</summary>
public sealed record RequirementRow(string Name, string Value, RequirementState State)
{
    public bool IsMet => State == RequirementState.Met;
    public bool IsNotMet => State == RequirementState.NotMet;
    public bool IsNotChecked => State == RequirementState.NotChecked;

    /// <summary>What the icon beside it means, in words (its tooltip and part of what a screen reader says).</summary>
    public string StateText => State switch
    {
        RequirementState.Met => "This PC meets it",
        RequirementState.NotMet => "This PC falls short",
        _ => "Not checked",
    };

    public string AccessibleName => $"{Name}: {Value}. {StateText}";
}

/// <summary>The system requirements card: a line that sums it up, then the minimum and recommended lines.</summary>
public sealed class RequirementsCard(RequirementsVerdict verdict)
{
    public string Summary => verdict.Summary;
    public string? NotChecked => verdict.NotChecked;
    public bool HasNotChecked => NotChecked is not null;
    public bool AllMet => verdict.Overall == RequirementState.Met;
    public bool FallsShort => !AllMet;
    public IReadOnlyList<RequirementRow> Minimum { get; } = Rows(verdict.Minimum);
    public IReadOnlyList<RequirementRow> Recommended { get; } = Rows(verdict.Recommended);
    public bool HasMinimum => Minimum.Count > 0;
    public bool HasRecommended => Recommended.Count > 0;

    private static List<RequirementRow> Rows(IReadOnlyList<CheckedRequirement> items) =>
        items.Select(r => new RequirementRow(r.Item.Name, r.Item.Value, r.State)).ToList();
}

/// <summary>The age rating card: "TEEN", "For ages 13 and up · ESRB", and what earned it.</summary>
public sealed class AgeRatingCard(AgeRatingDetails rating)
{
    public string Value => rating.Value;
    public string Subtitle => string.Join(" · ", new[] { rating.Description, rating.System }.Where(s => !string.IsNullOrWhiteSpace(s)));
    public string? LogoUrl => rating.LogoUrl;
    public bool HasLogo => LogoUrl is not null;
    public string Descriptors => string.Join(", ", rating.Descriptors);
    public bool HasDescriptors => rating.Descriptors.Count > 0;
    public string InteractiveElements => string.Join(", ", rating.InteractiveElements);
    public bool HasInteractiveElements => rating.InteractiveElements.Count > 0;

    /// <summary>The logo's name for screen readers: "ESRB rating: TEEN".</summary>
    public string LogoName => $"{rating.System} rating: {rating.Value}".Trim();
}

/// <summary>A warning shown with the product, with its link said in full for screen readers.</summary>
public sealed record WarningItem(string Header, string Text, string? Url)
{
    public bool HasLink => Url is not null;
    public string LinkName => $"Learn more about the {Text.ToLowerInvariant()}";
}

/// <summary>An app's page.</summary>
public sealed partial class AppDetailsViewModel : PageViewModel
{
    /// <summary>Screenshot boxes are this tall; their width follows each picture's shape.</summary>
    public const double ScreenshotHeight = 218;

    /// <summary>Trailers share the screenshots' row, so their pictures are as tall.</summary>
    public const double TrailerHeight = ScreenshotHeight;

    /// <summary>How many apps "People also like" shows.</summary>
    public const int RelatedCount = 12;

    /// <summary>Licence terms given as text rather than a link are cut to about this many characters.</summary>
    public const int LicenseTextLength = 400;

    /// <summary>Languages listed before "and 12 more".</summary>
    public const int LanguagesShown = 5;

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
        nameof(WhatsNew), nameof(HasWhatsNew), nameof(IsFree), nameof(PriceText), nameof(IsWin32), nameof(KindText), nameof(SizeText), nameof(SizeInfo), nameof(PrimaryText),
        nameof(IsPaidOnly), nameof(CanInstall), nameof(InfoLine), nameof(AgeRating), nameof(HasAgeRating), nameof(Lead), nameof(HasLead),
        nameof(HasGallery), nameof(GalleryTitle))]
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
    [NotifyPropertyChangedFor(nameof(PrimaryText), nameof(CanInstall), nameof(IsInstalled), nameof(InstalledVersionText), nameof(CanUninstall), nameof(IsPaidOnly), nameof(ShowOpenSecondary))]
    private InstalledApp? _installed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PrimaryText), nameof(CanInstall), nameof(HasUpdate), nameof(ShowOpenSecondary), nameof(UpdateText))]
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

    /// <summary>The screenshots in the row, numbered among themselves: one that's gone for good isn't there.</summary>
    public IReadOnlyList<ScreenshotItem> ScreenshotItems
    {
        get
        {
            if (Details is not { } d) return [];
            var images = (d.ScreenshotImages.Count > 0 ? d.ScreenshotImages : d.Screenshots.Select(url => new StoreImage("screenshot", url, 0, 0)))
                .Where(i => !_goneShots.Contains(i.Url)).ToList();
            return images.Select((i, n) => new ScreenshotItem(i.Url, i.WidthFor(ScreenshotHeight), n + 1, images.Count, i.Width, i.Height)).ToList();
        }
    }

    private readonly HashSet<string> _goneShots = [];

    /// <summary>
    /// A screenshot gone for good (the server has no such picture, or it isn't one) leaves
    /// the row and the viewer, as on the website, and the rest are renumbered.
    /// </summary>
    public void ScreenshotGone(string url)
    {
        if (!_goneShots.Add(url)) return;
        Core.Log.Info($"A screenshot of {ProductId} can't be had, so it leaves the row.");
        OnPropertyChanged(nameof(ScreenshotItems));
        OnPropertyChanged(nameof(GalleryItems));
        OnPropertyChanged(nameof(HasScreenshots));
        OnPropertyChanged(nameof(HasGallery));
        OnPropertyChanged(nameof(GalleryTitle));
        Main.Lightbox?.Drop(url);
    }

    /// <summary>Placeholders shaped like the page, until its details arrive.</summary>
    public bool ShowSkeleton => IsLoading && Details is null;

    /// <summary>Opened without knowing even the name (a link): the header waits too.</summary>
    public bool ShowHeaderSkeleton => ShowSkeleton && string.IsNullOrEmpty(AppTitle);

    protected override void OnLoadingChanged()
    {
        OnPropertyChanged(nameof(ShowSkeleton));
        OnPropertyChanged(nameof(ShowHeaderSkeleton));
    }
    public bool HasScreenshots => ScreenshotItems.Count > 0;

    /// <summary>The listing's one-line summary, above the description, unless the description starts with it anyway.</summary>
    public string? Lead => Details is { ShortDescription: { } lead } d && !string.IsNullOrWhiteSpace(lead)
                           && d.Description?.TrimStart().StartsWith(lead.Trim(), StringComparison.Ordinal) != true
        ? lead.Trim()
        : null;
    public bool HasLead => Lead is not null;

    /// <summary>Trailers, then screenshots, in one row.</summary>
    public bool HasGallery => HasTrailers || HasScreenshots;
    public IReadOnlyList<object> GalleryItems => [.. TrailerItems, .. ScreenshotItems];
    public string GalleryTitle => HasTrailers && HasScreenshots ? "Trailers and screenshots" : HasTrailers ? "Trailers" : "Screenshots";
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
    [NotifyPropertyChangedFor(nameof(SizeText), nameof(SizeTip), nameof(SizeInfo), nameof(InfoLine))]
    private DownloadSizes? _sizes;

    public string SizeText => Sizes is { Smaller: true } s ? Fmt.Size(s.ThisPc)
        : Details?.ApproximateSize is > 0 ? Fmt.Size(Details.ApproximateSize) : "";
    /// <summary>"27.9 MB for this PC (the whole app is 86.8 MB)" when only part of it is downloaded.</summary>
    public string? SizeTip => Sizes is { Smaller: true } s ? $"{Fmt.Size(s.ThisPc)} for this PC (the whole app is {Fmt.Size(s.Full)})" : null;
    public string InfoLine => string.Join(" · ", new[] { PriceText, KindText, SizeText }.Where(s => !string.IsNullOrEmpty(s)));

    /// <summary>The size in the additional information: "27.9 MB for this PC (the whole app is 86.8 MB)", or the listing's.</summary>
    public string SizeInfo => SizeTip ?? SizeText;

    public bool IsInstalled => Installed is not null;
    public bool HasUpdate => Update is not null;
    public bool IsBusy => Job is { IsUnderway: true };
    public bool ShowPrimary => !IsBusy;
    public bool IsPaidOnly => !IsFree && !IsInstalled;
    /// <summary>The main button does something: not for an app that's installed, up to date and has nothing to open (a codec, a driver's helper).</summary>
    public bool CanInstall => (HasDetails || _seed is not null) && (HasUpdate || !IsInstalled || CanOpen);
    private bool CanOpen => Installed is { CanLaunch: true };
    public bool ShowOpenSecondary => CanOpen && HasUpdate;
    public bool CanUninstall => Installed is { CanUninstall: true };
    public string? InstalledVersionText => Installed?.Version is { } v ? $"Installed · version {v}" : IsInstalled ? "Installed" : null;
    public string? UpdateText => Update is { } u ? $"Version {u.VersionWith(PlannedVersion)} is available" : null;

    /// <summary>The version Windows Update offers this PC, once the plan found ahead of time is ready (see <see cref="Core.Library.AppUpdate.VersionWith"/>).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(UpdateText))]
    private string? _plannedVersion;
    public bool HasUpdateNote => !string.IsNullOrEmpty(UpdateNote);

    public string PrimaryText => HasUpdate ? "Update" : CanOpen ? "Open" : IsInstalled ? "Installed" : IsFree && !IsStoreOnly ? "Get" : "Get it in the Microsoft Store";

    // ── Only the Microsoft Store can install it ─────────────────────────

    /// <summary>Why the last search for this app's files found nothing DanStore can install, if it didn't.</summary>
    [ObservableProperty] private InstallBlockedException? _blocked;

    /// <summary>The last search found files DanStore can install: Get stays, whatever the listing says.</summary>
    [ObservableProperty] private bool _filesFound;

    /// <summary>
    /// "This game is copy-protected, so only the Microsoft Store can install
    /// it.", said beside the button before anything is queued; null when
    /// DanStore can, or might, install it.
    /// </summary>
    public string? StoreOnlyReason => IsInstalled || HasUpdate ? null : StoreOnly.Reason(Details, Blocked, FilesFound);
    public bool IsStoreOnly => StoreOnlyReason is not null;
    public bool CanDownloadFiles => IsFree && !IsStoreOnly;

    partial void OnBlockedChanged(InstallBlockedException? value) => StoreOnlyChanged();
    partial void OnFilesFoundChanged(bool value) => StoreOnlyChanged();
    partial void OnInstalledChanged(InstalledApp? value) => StoreOnlyChanged();
    partial void OnUpdateChanged(Core.Library.AppUpdate? value) => StoreOnlyChanged();

    private void StoreOnlyChanged()
    {
        OnPropertyChanged(nameof(StoreOnlyReason));
        OnPropertyChanged(nameof(IsStoreOnly));
        OnPropertyChanged(nameof(PrimaryText));
        OnPropertyChanged(nameof(CanDownloadFiles));
    }

    /// <summary>What the last search for this app's files found, if one has finished (it's kept for the session).</summary>
    private void NotePlanOutcome()
    {
        if (!Services.Installs.TryGetPlanOutcome(ProductId, out var blocked)) return;
        Blocked = blocked;
        FilesFound = blocked is null;
    }

    // ── What the listing says beyond the description ────────────────────

    /// <summary>Things to buy inside it: the Store's own in-app purchases, the publisher's, or add-ons.</summary>
    public bool HasInAppPurchases => Details is { HasInAppPurchases: true } or { HasAddOns: true };

    /// <summary>
    /// A trial of a paid app (or one the Store lists as "Free trial"). The
    /// Store marks most free apps as having a trial too, which means nothing.
    /// </summary>
    public bool HasFreeTrial => Details is { HasFreeTrial: true } d
                                && (!d.IsFree || d.DisplayPrice?.Contains("trial", StringComparison.OrdinalIgnoreCase) == true);
    public bool HasOfferChips => HasInAppPurchases || HasFreeTrial;

    public RequirementsCard? Requirements { get; private set; }
    public bool HasRequirements => Requirements is not null;

    public AgeRatingCard? AgeRatingCard { get; private set; }
    public bool HasAgeRatingCard => AgeRatingCard is not null;

    public IReadOnlyList<WarningItem> Warnings { get; private set; } = [];
    public bool HasWarnings => Warnings.Count > 0;

    public IReadOnlyList<TrailerItem> TrailerItems { get; private set; } = [];
    public bool HasTrailers => TrailerItems.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LanguagesText), nameof(LanguagesToggleText), nameof(LanguagesToggleName))]
    private bool _languagesExpanded;

    public IReadOnlyList<string> Languages => Details?.Languages ?? [];
    public bool HasLanguages => Languages.Count > 0;
    /// <summary>Folded only when it hides at least two: "and 1 more" would take as much room as the one.</summary>
    public bool HasMoreLanguages => Languages.Count > LanguagesShown + 1;
    public string LanguagesText => !HasMoreLanguages || LanguagesExpanded
        ? Fmt.JoinAnd(Languages)
        : $"{string.Join(", ", Languages.Take(LanguagesShown))} and {Languages.Count - LanguagesShown} more";
    public string LanguagesToggleText => LanguagesExpanded ? "Show fewer" : "Show all";
    public string LanguagesToggleName => LanguagesExpanded ? "Show fewer languages" : $"Show all {Languages.Count} languages";

    partial void OnDetailsChanged(AppDetails? value)
    {
        // A membership whose apps can be installed another way (Microsoft 365): AppDetailsViewModel.Sources.cs.
        if (value is not null && AppsInstead is null) _ = FindAppsInsteadAsync(value);
        var platform = Services.Platform;
        Requirements = value is { Requirements.IsEmpty: false } d
            ? new RequirementsCard(RequirementsCheck.Check(d.Requirements, new PcFacts(platform.SystemArchitecture, platform.OsVersion, platform.InstalledMemory)))
            : null;
        AgeRatingCard = value?.AgeRatingDetails is { } rating ? new AgeRatingCard(rating) : null;
        Warnings = value?.Warnings.Select(w => new WarningItem(w.Header, w.Text, w.Url)).ToList() ?? [];
        TrailerItems = value?.Trailers.Select((t, i) => new TrailerItem(t, ImageBox.WidthFor(t.Width, t.Height, TrailerHeight), ProductId, i + 1)).ToList() ?? [];
        // High contrast keeps the system's own colours everywhere.
        var tint = Avalonia.Application.Current is { } app && SystemTheme.IsHighContrast(app) ? null : HeroBackdrop.Tint(value?.BackgroundColor);
        HeroTint = tint is { } c ? new Avalonia.Media.Immutable.ImmutableSolidColorBrush(c) : null;
        AdditionalInfo = value is null ? [] : BuildAdditionalInfo(value);
        foreach (var name in (string[])[nameof(Requirements), nameof(HasRequirements), nameof(AgeRatingCard), nameof(HasAgeRatingCard), nameof(Warnings), nameof(HasWarnings),
                     nameof(TrailerItems), nameof(HasTrailers), nameof(HasInAppPurchases), nameof(HasFreeTrial), nameof(HasOfferChips),
                     nameof(Languages), nameof(HasLanguages), nameof(HasMoreLanguages), nameof(LanguagesText), nameof(LanguagesToggleName),
                     nameof(HeroTint), nameof(UsesTint), nameof(AdditionalInfo), nameof(GalleryItems)])
        {
            OnPropertyChanged(name);
        }
        StoreOnlyChanged();
    }

    // ── The Microsoft Store's layout ────────────────────────────────────

    /// <summary>
    /// The app's own colour from its listing, behind its panel, or null for
    /// the page's own look (nearly every app: the Store gives most plain white).
    /// </summary>
    public IBrush? HeroTint { get; private set; }
    public bool UsesTint => HeroTint is not null;

    /// <summary>The panel with the name and the button stays at the left while the page scrolls (set by the view: a wide enough window).</summary>
    [ObservableProperty] private bool _isPanelPinned;

    /// <summary>A narrow window scrolled past the header: a bar at the top keeps the name and the button in reach (set by the view).</summary>
    [ObservableProperty] private bool _showCompactBar;

    /// <summary>"People also like": the Store website's related apps, or the top free in the app's category.</summary>
    public ObservableCollection<AppCardViewModel> Related { get; } = [];
    public bool HasRelated => Related.Count > 0;

    /// <summary>"People also like" for the website's related apps; "Popular in Music" when the category's chart stands in.</summary>
    [ObservableProperty] private string _relatedTitle = "People also like";

    /// <summary>What the Microsoft Store lists under "Additional information", in its order.</summary>
    public IReadOnlyList<InfoGroup> AdditionalInfo { get; private set; } = [];

    private IReadOnlyList<InfoGroup> BuildAdditionalInfo(AppDetails d)
    {
        var groups = new List<InfoGroup>();
        void Add(string heading, params InfoRow?[] rows)
        {
            var shown = rows.OfType<InfoRow>().Where(r => !string.IsNullOrWhiteSpace(r.Text)).ToList();
            if (shown.Count > 0) groups.Add(new InfoGroup(heading, shown));
        }
        InfoRow? Text(string? text) => string.IsNullOrWhiteSpace(text) ? null : new InfoRow(text.Trim());
        // A web address with spaces round it is still that address; one that is only spaces is none.
        InfoRow? Link(string text, string? url) => string.IsNullOrWhiteSpace(url) ? null : new InfoRow(text, url.Trim());

        Add("Published by", Text(d.Publisher));
        if (d.Developer != d.Publisher) Add("Developed by", Text(d.Developer));
        Add("Release date", Text(d.ReleasedUtc is { } r ? Fmt.Date(r) : null));
        Add("Last updated", Text(d.LastUpdatedUtc is { } u ? Fmt.Date(u) : null));
        Add("Version", Text(d.Version));
        if (!string.IsNullOrEmpty(SizeInfo) || !IsWin32 && IsFree) groups.Add(new SizeGroup());
        Add("Category", Text(string.Join(", ", d.Categories)));
        if (AgeRatingCard is { } rating) groups.Add(new AgeRatingGroup(rating));
        else Add("Age rating", Text(d.AgeRating));
        if (Warnings.Count > 0) groups.Add(new WarningsGroup(Warnings));
        Add("Type", Text(KindText));
        Add("Works on", Text(d.Architectures.Count == 0 ? null
            : d.Architectures.Any(a => a.Equals("neutral", StringComparison.OrdinalIgnoreCase)) ? "Any PC"
            : string.Join(", ", d.Architectures.Select(PackagePlanner.DescribeArchitecture).Distinct())));
        Add("This app can use", d.Permissions.Select(p => new InfoRow(p)).ToArray());
        if (d.Languages.Count > 0) groups.Add(new LanguagesGroup());
        Add("Publisher info", Link("Publisher website", d.Website), Link("Support", d.SupportUrl));
        var license = string.IsNullOrWhiteSpace(d.LicenseTerms) ? null : d.LicenseTerms.Trim();
        var licenseLink = IsWebAddress(license);
        Add("Privacy and licence", Link("Privacy policy", d.PrivacyUrl), licenseLink ? Link("License terms", license) : null);
        if (!licenseLink) Add("License terms", Text(Shorten(license, LicenseTextLength)));
        Add("Copyright", Text(d.Copyright));
        Add("Product ID", Text(d.ProductId));
        return groups;
    }

    private static bool IsWebAddress(string? text) =>
        Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https";

    private static string? Shorten(string? text, int length)
    {
        var t = text?.Trim();
        if (t is null || t.Length <= length) return t;
        var cut = t.LastIndexOf(' ', length);
        return t[..(cut > length / 2 ? cut : length)].TrimEnd(' ', ',', ';', '.') + "…";
    }

    [RelayCommand]
    private void OpenLink(InfoRow? row)
    {
        if (row?.Url is { } url) Services.Platform.OpenUri(url);
    }

    private bool _relatedLoaded;

    /// <summary>When the related apps last couldn't be had: asked again on a later visit, but not within <see cref="RelatedRetryAfter"/>.</summary>
    private DateTimeOffset? _relatedFailedAt;

    public static readonly TimeSpan RelatedRetryAfter = TimeSpan.FromSeconds(30);

    /// <summary>
    /// The visit (its token) whose fetch of the related apps is under way. A
    /// fetch called off by leaving can still be winding down when the page is
    /// back: that one doesn't stop the new visit asking again.
    /// </summary>
    private CancellationToken? _relatedFor;

    /// <summary>
    /// Fills "People also like" once the page is showing; leaving the page calls it off until
    /// it comes back. One that failed is asked for again when the page is back, at most once
    /// every 30 seconds.
    /// </summary>
    private async Task LoadRelatedAsync()
    {
        if (_relatedLoaded || !_active || Details is not { } details) return;
        if (_relatedFailedAt is { } failed && Services.Time.GetUtcNow() - failed < RelatedRetryAfter) return;
        var ct = _cts.Token;
        if (_relatedFor == ct) return;
        _relatedFor = ct;
        try
        {
            var related = await RelatedApps.GetAsync(Services.Store, details, RelatedCount, ct);
            if (ct.IsCancellationRequested) return;
            RelatedTitle = related.Category is { } category ? $"Popular in {category}" : "People also like";
            Related.Clear();
            foreach (var card in related.Apps)
            {
                var vm = new AppCardViewModel(card);
                vm.Sync(Services);
                Related.Add(vm);
            }
            // Done, even when there was genuinely nothing to show.
            _relatedLoaded = true;
            _relatedFailedAt = null;
            OnPropertyChanged(nameof(HasRelated));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            // Nothing to show for now: the row stays hidden, and a later visit asks again.
            _relatedFailedAt = Services.Time.GetUtcNow();
            Core.Log.Warn($"{ProductId}: no related apps ({Core.Log.Causes(ex)})");
        }
        finally
        {
            if (_relatedFor == ct) _relatedFor = null;
        }
    }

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
            _ = LoadRelatedAsync();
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
        else _ = NotePlanOutcomeAsync(_prefetch.Token);
    }

    private async Task ShowPlannedVersionAsync(CancellationToken ct)
    {
        if (await Services.Installs.PlannedVersionAsync(ProductId, ct) is { } version) PlannedVersion = version;
    }

    /// <summary>Once the search started above finishes: Get, or why only the Microsoft Store can install it.</summary>
    private async Task NotePlanOutcomeAsync(CancellationToken ct)
    {
        await Services.Installs.WhenPlanSettledAsync(ProductId, ct);
        if (!ct.IsCancellationRequested) NotePlanOutcome();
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
        NotePlanOutcome();
        foreach (var card in Related) card.Sync(Services);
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
        // The page is showing: now the reviews and the related apps, which nothing above waits for.
        if (_active)
        {
            Reviews.Start();
            _ = LoadRelatedAsync();
        }
        if (_installWhenLoaded)
        {
            _installWhenLoaded = false;
            // Nothing queued for an app only the Microsoft Store can install: the page says why.
            if (!IsInstalled && IsFree && !IsStoreOnly) Install();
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
            Core.Log.Info($"{ProductId}: no download size for this PC ({Core.Log.Causes(ex)})");
        }
    }

    private AppCard Card => Details is { } d ? AppCardViewModel.FromDetails(d)
        : _seed ?? new AppCard(ProductId, DisplayTitle, Publisher, IconUrl, null, null, null, null, ProductKind.App, null, null, IsWin32);

    [RelayCommand]
    private async Task Primary()
    {
        if (HasUpdate) Job = Main.Install(Card, JobKind.Update);
        else if (Installed is { } app) await Main.LaunchAsync(app);
        else if (!IsFree || IsStoreOnly) OpenInMicrosoftStore();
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
        // Pause and Resume (or Try again) take each other's place: a Pause just after Resume is a double click.
        if (Job is { } job) Services.Installs.PauseUnlessDoubleClick(job, "Pause on its app page");
    }

    [RelayCommand]
    private void Resume()
    {
        if (Job is { } job) Services.Installs.ResumeClicked(job);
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
            Core.Log.Error($"Uninstalling {app.Name} failed", ex);
            Main.Toast(ToastKind.Error, $"Couldn't uninstall {app.Name}", Core.FailureText.For(ex, LibraryViewModel.UninstallFailed));
        }
        finally
        {
            IsUninstalling = false;
            await Services.State.RefreshAsync();
        }
    }

    /// <summary>Saves the app's files (its installer or package) to a folder instead of installing.</summary>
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
    private void ShowScreenshot(string url)
    {
        var items = ScreenshotItems;
        var pictures = items.Select(i => new ViewerPicture(i.Url, i.ListedWidth, i.ListedHeight, i.DecodeWidth)).ToList();
        Main.ShowScreenshots(pictures, Math.Max(0, items.ToList().FindIndex(i => i.Url == url)), Title, ScreenshotGone);
    }

    /// <summary>
    /// Plays a trailer on DanStore's trailer page, in the browser: DanStore has no video
    /// player of its own, and a browser plays the Store's stream on its own small and blurred.
    /// </summary>
    [RelayCommand]
    private void PlayTrailer(TrailerItem? trailer)
    {
        if (trailer is not null) Services.Platform.OpenUri(trailer.PageUrl);
    }

    [RelayCommand]
    private void OpenWarning(WarningItem? warning)
    {
        if (warning?.Url is { } url) Services.Platform.OpenUri(url);
    }

    [RelayCommand]
    private void ToggleLanguages() => LanguagesExpanded = !LanguagesExpanded;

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

    protected override void ForgetFailure() => Services.Details.Forget(ProductId);

    /// <summary>DanStore's own page for the app, which opens it in DanStore or offers DanStore to people without it.</summary>
    public string ShareLink => $"{AppInfo.Website}/product/{ProductId}";

    /// <summary>The Share button shows a check mark for a moment once the link is copied.</summary>
    public CopiedMark LinkCopied { get; } = new();

    [RelayCommand]
    private async Task Share()
    {
        if (!await Main.TryCopyAsync(ShareLink, "Couldn't copy the link")) return;
        LinkCopied.Show();
        Main.Announce("Link copied");
    }

    /// <summary>
    /// "Copy Product ID" in the "…" menu, which closes as it's chosen: there is
    /// no button left to say it on, so a short note does.
    /// </summary>
    [RelayCommand]
    private async Task CopyProductId()
    {
        if (await Main.TryCopyAsync(ProductId, "Couldn't copy the Product ID")) Main.Toast(ToastKind.Success, "Product ID copied");
    }

    /// <summary>Report this app: the feedback form, already about this app.</summary>
    [RelayCommand]
    private void Report() => Main.OpenFeedback(FeedbackKind.AppReport, new FeedbackPrefill(ProductId, DisplayTitle));
}
