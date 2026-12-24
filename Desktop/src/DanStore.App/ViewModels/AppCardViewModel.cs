using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DanStore.App.Services;
using DanStore.Core.Jobs;
using DanStore.Core.Store;

namespace DanStore.App.ViewModels;

/// <summary>
/// An app in a list, with its live state: Get, installing (with progress),
/// Open, or Update. The card's button acts without opening the app's page.
/// </summary>
public sealed partial class AppCardViewModel : ObservableObject
{
    public AppCardViewModel(AppCard card) => Card = card;

    /// <summary>The window, so a card's buttons work wherever the card is shown.</summary>
    internal static MainViewModel? Host { get; set; }

    [RelayCommand]
    private Task Act() => Host?.CardAction(this) ?? Task.CompletedTask;

    [RelayCommand]
    private void Open() => Host?.OpenCard(this);

    [RelayCommand]
    private void Cancel()
    {
        if (Job is { } job) Host?.Services.Installs.Cancel(job);
    }

    public AppCard Card { get; }
    public string ProductId => Card.ProductId;
    public string Title => Card.Title;
    public string? Publisher => Card.Publisher;
    public string? IconUrl => Card.IconUrl;
    public string? Category => Card.Category;
    public string? Description => Card.Description;

    /// <summary>The description's opening line, for the hover card and search rows, not the whole text.</summary>
    public string? Teaser => _teaser ??= Fmt.Teaser(Card.Description);
    private string? _teaser;
    public string RatingText => Fmt.Rating(Card.Rating);
    public bool HasRating => Card.Rating is > 0;
    public string? RatingCount => string.IsNullOrEmpty(Card.RatingCount) ? null : $"({Card.RatingCount})";
    public string PriceText => Card.IsFree ? "Free" : Card.DisplayPrice ?? "Paid";
    public string Subtitle => string.Join(" · ", new[] { Card.Publisher, Card.Category }.Where(s => !string.IsNullOrWhiteSpace(s)));

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy), nameof(ActionText), nameof(ShowAction), nameof(AccessibleName), nameof(ActionName), nameof(CancelName), nameof(CanStop), nameof(ShowRingOnly))]
    private InstallJob? _job;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActionText), nameof(CanAct), nameof(IsActionAccent), nameof(AccessibleName), nameof(ActionName), nameof(IsStoreOnly))]
    private bool _isInstalled;

    /// <summary>False once it's known that the installed app has nothing to open (a codec, a part other apps use).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActionText), nameof(CanAct), nameof(ActionName))]
    private bool _canOpen = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanAct), nameof(ActionText), nameof(IsActionAccent), nameof(AccessibleName), nameof(ActionName), nameof(IsStoreOnly))]
    private bool _hasUpdate;

    /// <summary>
    /// Why only the Microsoft Store can install it, when that's already known
    /// without asking the Store anything: from its page opened earlier, or a
    /// search for its files this session (see <see cref="Sync"/>).
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStoreOnly), nameof(ActionText), nameof(IsActionAccent), nameof(AccessibleName), nameof(ActionName))]
    private string? _storeOnlyReason;

    public bool IsBusy => Job is { IsUnderway: true };
    public bool ShowAction => !IsBusy;
    /// <summary>Busy, and DanStore can stop it (not while an app's own installer runs).</summary>
    public bool CanStop => Job is { CanCancel: true };
    /// <summary>Busy with nothing DanStore can stop: the progress ring alone, saying why on hover.</summary>
    public bool ShowRingOnly => IsBusy && !CanStop;
    public bool IsStoreOnly => StoreOnlyReason is not null && Card.IsFree && !IsInstalled && !HasUpdate;
    public bool IsActionAccent => (!IsInstalled && !IsStoreOnly) || HasUpdate;

    /// <summary>The button does something: not for an app that's installed, up to date and has nothing to open.</summary>
    public bool CanAct => !IsInstalled || HasUpdate || CanOpen;

    public string ActionText => HasUpdate ? "Update" : IsInstalled ? CanOpen ? "Open" : "Installed" : IsStoreOnly ? "Store only" : Card.IsFree ? "Get" : PriceText;

    /// <summary>
    /// What a screen reader says for the card: "Spotify, Spotify AB. 4.4 stars.
    /// Free. Installed". It follows the app's state (installing, installed,
    /// update available) but not every bit of progress.
    /// </summary>
    public string AccessibleName
    {
        get
        {
            var parts = new List<string>(4)
            {
                string.IsNullOrWhiteSpace(Publisher) ? Title : $"{Title}, {Publisher}",
            };
            if (HasRating) parts.Add($"{RatingText} stars");
            parts.Add(PriceText);
            var state = Job is { IsUnderway: true } job ? SpokenText.Brief(job.State, job.Kind)
                : HasUpdate ? "Update available"
                : IsInstalled ? "Installed"
                : IsStoreOnly ? "Only the Microsoft Store can install it"
                : null;
            if (state is not null) parts.Add(state);
            return SpokenText.Sentences([.. parts]);
        }
    }

    /// <summary>The card's button, named for what it does: "Get Spotify", "Open Spotify", "Buy Spotify, $9.99".</summary>
    public string ActionName => HasUpdate ? $"Update {Title}"
        : IsInstalled ? CanOpen ? $"Open {Title}" : $"{Title} is installed"
        : IsStoreOnly ? $"See why only the Microsoft Store can install {Title}"
        : Card.IsFree ? $"Get {Title}"
        : Card.DisplayPrice is { } price ? $"Buy {Title}, {price}" : $"Buy {Title}";

    /// <summary>The stop button shown while it installs: "Cancel installing Spotify"; why there's none while its own installer runs.</summary>
    public string CancelName => Job?.StopHint ?? Job?.Kind switch
    {
        JobKind.Update => $"Cancel updating {Title}",
        JobKind.Download => $"Cancel downloading {Title}",
        _ => $"Cancel installing {Title}",
    };

    public void Sync(AppServices services)
    {
        Job = services.Installs.FindActive(ProductId);
        IsInstalled = services.State.IsInstalled(ProductId);
        CanOpen = !IsInstalled || services.State.CanOpen(ProductId);
        HasUpdate = services.State.UpdateFor(ProductId) is not null;
        // Only what's already in memory: no request to the Store for a card.
        var searched = services.Installs.TryGetPlanOutcome(ProductId, out var blocked);
        StoreOnlyReason = StoreOnly.Reason(services.Details.TryGet(ProductId, out var details) ? details : null, blocked, searched && blocked is null);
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
            OnPropertyChanged(nameof(ShowAction));
            OnPropertyChanged(nameof(AccessibleName));
        }
        if (e.PropertyName is nameof(InstallJob.State) or nameof(InstallJob.StopHint))
        {
            OnPropertyChanged(nameof(CanStop));
            OnPropertyChanged(nameof(ShowRingOnly));
            OnPropertyChanged(nameof(CancelName));
        }
    }

    public static AppCard FromDetails(AppDetails d) => new(
        d.ProductId, d.Title, d.Publisher, d.IconUrl, d.Rating, Fmt.Count(d.RatingCount), d.DisplayPrice, d.Price,
        d.Kind, d.Categories.FirstOrDefault(), d.ShortDescription ?? d.Description, d.IsWin32);
}
