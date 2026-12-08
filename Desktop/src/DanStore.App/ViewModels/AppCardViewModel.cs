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
    public string RatingText => Fmt.Rating(Card.Rating);
    public bool HasRating => Card.Rating is > 0;
    public string? RatingCount => string.IsNullOrEmpty(Card.RatingCount) ? null : $"({Card.RatingCount})";
    public string PriceText => Card.IsFree ? "Free" : Card.DisplayPrice ?? "Paid";
    public string Subtitle => string.Join(" · ", new[] { Card.Publisher, Card.Category }.Where(s => !string.IsNullOrWhiteSpace(s)));

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy), nameof(ActionText), nameof(ShowAction))]
    private InstallJob? _job;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActionText), nameof(IsActionAccent))]
    private bool _isInstalled;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActionText), nameof(IsActionAccent))]
    private bool _hasUpdate;

    public bool IsBusy => Job is { CanCancel: true };
    public bool ShowAction => !IsBusy;
    public bool IsActionAccent => !IsInstalled || HasUpdate;

    public string ActionText => HasUpdate ? "Update" : IsInstalled ? "Open" : Card.IsFree ? "Get" : PriceText;

    public void Sync(AppServices services)
    {
        Job = services.Installs.FindActive(ProductId);
        IsInstalled = services.State.IsInstalled(ProductId);
        HasUpdate = services.State.UpdateFor(ProductId) is not null;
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
        }
    }

    public static AppCard FromDetails(AppDetails d) => new(
        d.ProductId, d.Title, d.Publisher, d.IconUrl, d.Rating, Fmt.Count(d.RatingCount), d.DisplayPrice, d.Price,
        d.Kind, d.Categories.FirstOrDefault(), d.ShortDescription ?? d.Description, d.IsWin32);
}
