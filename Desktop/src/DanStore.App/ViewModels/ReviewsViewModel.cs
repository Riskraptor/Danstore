using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DanStore.App.Services;
using DanStore.Core;
using DanStore.Core.Store;

namespace DanStore.App.ViewModels;

/// <summary>One line of the ratings breakdown: how many people gave this many stars.</summary>
public sealed record RatingBar(int Stars, long Count, double Share)
{
    public string StarsText => Stars.ToString(CultureInfo.CurrentCulture);

    private bool Tiny => Share is > 0 and < 0.005;

    public string PercentText => Tiny ? "<1%" : $"{Math.Round(Share * 100):0}%";

    /// <summary>For screen readers: "5 stars, 75% of ratings".</summary>
    public string AccessibleName => $"{Stars} {(Stars == 1 ? "star" : "stars")}, {(Tiny ? "less than 1%" : PercentText)} of ratings";
}

/// <summary>A review as shown: long ones folded, with Show more.</summary>
public sealed partial class ReviewItemViewModel : ObservableObject
{
    // Longer than this (in letters or lines), a review is folded to the shorter size, ending in "…".
    internal const int FoldAbove = 320;
    internal const int FoldTo = 260;
    internal const int LinesAbove = 6;
    internal const int LinesTo = 5;

    private readonly string? _folded;

    public ReviewItemViewModel(Review review)
    {
        Review = review;
        _folded = Fold(review.Text);
    }

    public Review Review { get; }
    public string Id => Review.Id;
    public int Rating => Review.Rating;
    public string Author => Review.Author ?? "Microsoft Store user";
    public string? Title => Review.Title;
    public bool HasTitle => Review.Title is not null;
    public bool HasText => Review.Text is not null;

    /// <summary>"Sam · 3 Dec 2026".</summary>
    public string Byline => Review.SubmittedUtc is null ? Author : $"{Author} · {Fmt.Date(Review.SubmittedUtc)}";

    public string StarsName => $"Rated {Rating} out of 5";

    public string? HelpfulText => Review.HelpfulYes switch
    {
        <= 0 => null,
        1 => "1 person found this helpful",
        var n => $"{n:N0} people found this helpful",
    };

    public bool HasHelpful => Review.HelpfulYes > 0;

    /// <summary>Whether there is more to the review than shows folded.</summary>
    public bool IsLong => _folded is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Text), nameof(ToggleName))]
    private bool _isExpanded;

    public string? Text => IsExpanded || _folded is null ? Review.Text : _folded;

    public string ToggleName => IsExpanded ? $"Show less of {Author}'s review" : $"Show more of {Author}'s review";

    [RelayCommand]
    private void ToggleExpanded() => IsExpanded = !IsExpanded;

    /// <summary>
    /// The start of a long review, cut at a word and ending in "…"; null when
    /// it is short enough to show whole.
    /// </summary>
    internal static string? Fold(string? text)
    {
        if (text is null) return null;
        var lines = text.Count(c => c == '\n') + 1;
        if (text.Length <= FoldAbove && lines <= LinesAbove) return null;
        var cut = Math.Min(text.Length, FoldTo);
        // No more than the first few lines.
        var end = -1;
        for (var i = 0; i < LinesTo && (end = text.IndexOf('\n', end + 1)) >= 0; i++)
        {
            if (i == LinesTo - 1) cut = Math.Min(cut, end);
        }
        if (cut < text.Length && !char.IsWhiteSpace(text[cut]))
        {
            var space = text.LastIndexOfAny([' ', '\n', '\t'], cut);
            if (space > 0) cut = space;
        }
        return text[..cut].TrimEnd().TrimEnd('.', ',', ';', ':', '-', '–', '—').TrimEnd() + "…";
    }
}

/// <summary>
/// An app's ratings and reviews: the breakdown by stars, and the reviews,
/// most helpful or newest first, a page at a time. Asked for only once the
/// rest of the app's page is showing.
/// </summary>
public sealed partial class ReviewsViewModel : ObservableObject
{
    internal const int PageSize = 6;

    // A page can come back with nothing new to show (reviews taken down, or ones already
    // showing that moved): a few more are asked for before giving the person the button again.
    private const int MaxQuietPages = 3;

    private readonly StoreService _store;
    private readonly string _productId;
    private HashSet<string> _seen = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource _cts = new();
    private int _version;
    private int _nextSkip;
    private int _total;
    private bool _summaryDone;
    private bool _summaryFailed;
    private bool _listDone;

    public ReviewsViewModel(StoreService store, string productId)
    {
        _store = store;
        _productId = productId;
    }

    public ObservableCollection<ReviewItemViewModel> Items { get; } = [];

    /// <summary>Set once the app's page is showing: the section appears, loading.</summary>
    [ObservableProperty] private bool _isStarted;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSummary), nameof(ShowBreakdown), nameof(AverageText), nameof(AverageStars), nameof(AverageName), nameof(RatingsCountText), nameof(Bars), nameof(EmptyText))]
    private RatingSummary? _summary;

    /// <summary>The breakdown by stars is on its way (placeholders hold its place).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowBreakdown))]
    private bool _summaryLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMostHelpful), nameof(IsNewest))]
    private ReviewOrder _order;

    /// <summary>The first page of reviews (in this order) is on its way.</summary>
    [ObservableProperty] private bool _isLoading;

    [ObservableProperty] private bool _isLoadingMore;

    [ObservableProperty] private string? _error;

    public bool IsMostHelpful
    {
        get => Order == ReviewOrder.MostHelpful;
        set { if (value) Order = ReviewOrder.MostHelpful; }
    }

    public bool IsNewest
    {
        get => Order == ReviewOrder.Newest;
        set { if (value) Order = ReviewOrder.Newest; }
    }

    public bool HasSummary => Summary is not null;

    /// <summary>The breakdown has its column: it's there, or coming. An app nobody rated gives the reviews the room.</summary>
    public bool ShowBreakdown => Summary is not null || SummaryLoading;

    public string AverageText => Fmt.Rating(Summary?.Average);
    public int AverageStars => (int)Math.Round(Summary?.Average ?? 0, MidpointRounding.AwayFromZero);
    public string AverageName => Summary?.Average is { } average ? $"Average rating {Fmt.Rating(average)} out of 5" : "";

    public string RatingsCountText => Summary?.Total switch
    {
        null or 0 => "",
        1 => "1 rating",
        var n => $"{n:N0} ratings",
    };

    /// <summary>Five stars down to one.</summary>
    public IReadOnlyList<RatingBar> Bars => Summary is { } s
        ? [.. Enumerable.Range(1, 5).Reverse().Select(stars => new RatingBar(stars, s.CountFor(stars), s.ShareOf(stars)))]
        : [];

    /// <summary>There are reviews to sort: the order switch shows.</summary>
    public bool HasReviews => Items.Count > 0 || _total > 0;

    public bool ShowLoading => IsLoading && Items.Count == 0;

    public bool IsEmpty => _listDone && !IsLoading && Error is null && Items.Count == 0;

    public string EmptyText => Summary is null ? "No ratings or reviews yet." : "No written reviews yet.";

    public bool CanShowMore => _nextSkip < _total && Items.Count > 0 && !IsLoading && Error is null;

    /// <summary>"Show more reviews", also while the next page is coming (with its ring).</summary>
    public bool ShowMoreVisible => CanShowMore || IsLoadingMore;

    partial void OnOrderChanged(ReviewOrder value)
    {
        if (IsStarted) _ = LoadPageAsync(reset: true);
    }

    partial void OnIsLoadingChanged(bool value) => NotifyList();
    partial void OnIsLoadingMoreChanged(bool value) => NotifyList();
    partial void OnErrorChanged(string? value) => NotifyList();

    private void NotifyList()
    {
        foreach (var name in new[] { nameof(HasReviews), nameof(ShowLoading), nameof(IsEmpty), nameof(CanShowMore), nameof(ShowMoreVisible) })
            OnPropertyChanged(name);
    }

    /// <summary>The app's page is showing: ask for what isn't here yet (again, if leaving the page called it off).</summary>
    public void Start()
    {
        IsStarted = true;
        if (!_summaryDone && !SummaryLoading) _ = LoadSummaryAsync();
        if (!_listDone && !IsLoading) _ = LoadPageAsync(reset: true);
    }

    /// <summary>The page was left: what is on its way is called off.</summary>
    public void Stop()
    {
        _cts.Cancel();
        _cts.Dispose();
        _cts = new CancellationTokenSource();
    }

    private async Task LoadSummaryAsync()
    {
        SummaryLoading = true;
        _summaryFailed = false;
        var ct = _cts.Token;
        try
        {
            Summary = await _store.GetRatingSummaryAsync(_productId, ct);
            _summaryDone = true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            // The reviews still show without the breakdown; Try again asks for it again.
            _summaryFailed = true;
            Log.Info($"Ratings of {_productId}: {Log.Causes(ex)}");
        }
        finally
        {
            SummaryLoading = false;
        }
    }

    [RelayCommand]
    private Task ShowMore() => CanShowMore ? LoadPageAsync(reset: false) : Task.CompletedTask;

    /// <summary>Asks again for what didn't come: the first page, the next one, or the breakdown.</summary>
    [RelayCommand]
    private Task Retry()
    {
        if (_summaryFailed && !SummaryLoading) _ = LoadSummaryAsync();
        return Items.Count == 0 ? LoadPageAsync(reset: true) : LoadPageAsync(reset: false);
    }

    /// <param name="reset">The first page (of a new order), in place of what shows; or the next page after it.</param>
    private async Task LoadPageAsync(bool reset)
    {
        if (!reset && (IsLoadingMore || IsLoading)) return;
        var version = reset ? ++_version : _version;
        var ct = _cts.Token;
        var order = Order;
        var seen = reset ? new HashSet<string>(StringComparer.OrdinalIgnoreCase) : _seen;
        var skip = reset ? 0 : _nextSkip;
        if (reset) IsLoading = true;
        IsLoadingMore = !reset;
        Error = null;
        try
        {
            var fresh = new List<ReviewItemViewModel>();
            ReviewPage page;
            var asked = 0;
            do
            {
                page = await _store.GetReviewsAsync(_productId, order, skip, PageSize, ct);
                if (version != _version) return;
                skip = page.NextSkip;
                fresh.AddRange(page.Reviews.Where(r => seen.Add(r.Id)).Select(r => new ReviewItemViewModel(r)));
            }
            while (fresh.Count == 0 && page.HasMore && ++asked < MaxQuietPages);

            _seen = seen;
            _nextSkip = skip;
            _total = page.Total;
            _listDone = true;
            if (reset) Items.SyncTo(fresh, ReferenceEquals, r => r);
            else foreach (var review in fresh) Items.Add(review);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            if (version != _version) return;
            Log.Warn($"Reviews of {_productId} ({order}) from {skip}: {Log.Causes(ex)}");
            Error = PageViewModel.Describe(ex);
        }
        finally
        {
            if (version == _version)
            {
                IsLoading = false;
                IsLoadingMore = false;
                NotifyList();
            }
        }
    }
}
