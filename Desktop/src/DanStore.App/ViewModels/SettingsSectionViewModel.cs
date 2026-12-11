using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace DanStore.App.ViewModels;

/// <summary>
/// One of Settings' pages after its home ("Settings › Downloads"), opened by
/// its card there. Each is made once (MainViewModel), so going back finds it as
/// it was. The settings themselves, and what they do, belong to
/// <see cref="SettingsViewModel"/>; this page shows its rows of them
/// (Views/SettingsSectionView) and its card's summary on the home.
/// </summary>
public sealed partial class SettingsSectionViewModel : PageViewModel
{
    public SettingsSectionViewModel(MainViewModel main, SettingsViewModel settings, SettingsSection section) : base(main)
    {
        Settings = settings;
        Section = section;
        _summary = settings.SummaryOf(section);
        settings.SummariesChanged += () =>
        {
            var now = settings.SummaryOf(section);
            if (!now.SequenceEqual(Summary)) Summary = now;
        };
    }

    public SettingsViewModel Settings { get; }
    public SettingsSection Section { get; }

    /// <summary>The page's heading, and its card's title on the home.</summary>
    public string Name => SettingsIndex.NameOf(Section);

    public string Icon => SettingsIndex.IconOf(Section);

    public override string Title => $"Settings, {Name}";
    public override NavItem Nav => NavItem.Settings;

    /// <summary>What's set on the page, in a line, for its card: "16 connections · 3 at once · No speed limit".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CardName))]
    private IReadOnlyList<string> _summary;

    public string SummaryText => string.Join(" · ", Summary);

    /// <summary>The card's name for screen readers: its title and summary.</summary>
    public string CardName => $"{Name}, {string.Join(", ", Summary)}";

    partial void OnSummaryChanged(IReadOnlyList<string> value) => OnPropertyChanged(nameof(SummaryText));

    /// <summary>
    /// The row "Find a setting" chose (its key in <see cref="SettingsIndex"/>):
    /// the view brings it into view and puts the focus on it once the page is
    /// on screen, then clears this.
    /// </summary>
    [ObservableProperty] private string? _reveal;

    /// <summary>"Settings" in the page's header: back to the home, as Back would when that's where it came from.</summary>
    [RelayCommand]
    private void GoHome()
    {
        if (Main.BackStack.FirstOrDefault() is SettingsViewModel) Main.GoBack();
        else Main.NavigateTo(Main.Settings);
    }

    /// <summary>Opens this page from its card on the home.</summary>
    [RelayCommand]
    private void Open() => Main.OpenSettings(Section);

    public override void OnActivated()
    {
        base.OnActivated();
        // The choice of app for Store links is made in Windows Settings: read it again each time.
        if (Section == SettingsSection.Appearance) Settings.ReadStoreLinkChoice();
    }
}
