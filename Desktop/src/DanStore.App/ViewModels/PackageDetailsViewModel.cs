using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DanStore.App.Services;
using DanStore.Core;
using DanStore.Core.Platform;
using DanStore.Core.Sources;

namespace DanStore.App.ViewModels;

/// <summary>One line of a package's details: "Version", "1.2.3", and a link when it has one.</summary>
public sealed record PackageFact(string Label, string Value, string? Url = null)
{
    public bool IsLink => Url is not null;
}

/// <summary>One source that has the app, as a choice on its page ("winget · 3.0.24").</summary>
public sealed partial class OfferChoice(PackageInfo offer, string sourceName, Action<OfferChoice> chosen, bool startChosen = false) : ObservableObject
{
    public PackageInfo Offer { get; } = offer;
    public string Label => Offer.Version is { Length: > 0 } v ? $"{sourceName} · {v}" : sourceName;
    public string AccessibleName => $"Get it from {sourceName}{(Offer.Version is { Length: > 0 } v ? $", version {v}" : "")}";

    /// <summary>Starts set without telling the page (it isn't built yet).</summary>
    [ObservableProperty] private bool _isChosen = startChosen;

    partial void OnIsChosenChanged(bool value)
    {
        if (value) chosen(this);
    }
}

/// <summary>
/// A package's page, for every source: what it is (its source's description,
/// release notes, screenshots and details), every source that has it with a
/// choice between them, and Get / Update / Open / Uninstall with the
/// install's progress. Shows what the list knew at once, then fills in.
/// </summary>
public sealed partial class PackageDetailsViewModel : PageViewModel
{
    private readonly IReadOnlyList<PackageInfo> _offers;
    private CancellationTokenSource _loading = new();

    public PackageDetailsViewModel(MainViewModel main, PackageInfo package, IReadOnlyList<PackageInfo>? offers = null) : base(main)
    {
        _offers = offers is { Count: > 0 } ? offers : [package];
        _card = main.PackageCard(package, _offers);
        Offers = new(_offers.Select(o => new OfferChoice(o, main.SourceName(o.Source), Choose, o.Ref == package.Ref)));
    }

    public override string Title => Card.Title;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Publisher), nameof(IconUrl), nameof(CommandLine), nameof(SourceName), nameof(VersionLine))]
    private PackageCardViewModel _card;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Publisher), nameof(Description), nameof(HasDescription), nameof(ReleaseNotes), nameof(HasReleaseNotes),
        nameof(Homepage), nameof(HasHomepage), nameof(IconUrl), nameof(HasReleaseNotesLink), nameof(VersionLine), nameof(HasLongDescription), nameof(HasLongReleaseNotes))]
    private PackageDetails? _details;

    /// <summary>When it's one of the hand-picked apps: its note ("Sign in with your subscription…"), homepage and icon.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Note), nameof(HasNote), nameof(Homepage), nameof(HasHomepage), nameof(IconUrl), nameof(Description), nameof(HasDescription))]
    private Core.Sources.Catalog.CatalogPick? _pick;

    [ObservableProperty] private bool _isLoadingDetails = true;
    [ObservableProperty] private bool _isUninstalling;
    [ObservableProperty] private bool _descriptionExpanded;
    [ObservableProperty] private bool _releaseNotesExpanded;

    public ObservableCollection<OfferChoice> Offers { get; }
    public bool HasChoice => Offers.Count > 1;
    public ObservableCollection<PackageFact> Facts { get; } = [];
    public ObservableCollection<string> Tags { get; } = [];
    public ObservableCollection<string> Screenshots { get; } = [];
    public bool HasScreenshots => Screenshots.Count > 0;
    public bool HasTags => Tags.Count > 0;

    public string SourceName => Main.SourceName(Card.Ref.Source);
    public string? Publisher => Details?.Package.Publisher ?? Card.Package.Publisher ?? Pick?.Publisher;
    public string? IconUrl => Card.IconUrl ?? Details?.Package.IconUrl ?? Pick?.Icon;
    public string? Description => Details?.Description ?? Card.Summary ?? Pick?.Summary;
    public bool HasDescription => !string.IsNullOrWhiteSpace(Description);
    public bool HasLongDescription => PackageText.IsLong(Description);
    public string? ReleaseNotes => Details?.ReleaseNotes;
    public bool HasReleaseNotes => !string.IsNullOrWhiteSpace(ReleaseNotes);
    public bool HasLongReleaseNotes => PackageText.IsLong(ReleaseNotes);
    public bool HasReleaseNotesLink => IsWebLink(Details?.ReleaseNotesUrl);
    public string? Homepage => Details?.Package.Homepage ?? Card.Package.Homepage ?? Pick?.Homepage;
    public bool HasHomepage => IsWebLink(Homepage);
    public string? Note => Pick?.Note;
    public bool HasNote => !string.IsNullOrWhiteSpace(Note);
    public bool CanUninstall => Card.IsInstalled && !IsUninstalling && !Card.IsBusy && !IsDanStoreItself
        && Main.Services.Sources?.Hub.Registry.Find(Card.Ref.Source) is { } s && (s.Capabilities & SourceCapabilities.Uninstall) != 0;

    /// <summary>DanStore's own entry in the maker's catalogue: it updates itself and is uninstalled from Windows Settings.</summary>
    private bool IsDanStoreItself => Card.Ref == new PackageRef(Core.Sources.Catalog.KavangiSource.SourceId, "danstore");

    /// <summary>"Version 3.0.24 · installed 3.0.21" under the name.</summary>
    public string VersionLine
    {
        get
        {
            var newest = Details?.Package.Version ?? Card.Package.Version;
            var installed = Services.Sources?.InstalledVersion(Card.Ref);
            var parts = new List<string>();
            if (newest is { Length: > 0 }) parts.Add($"Version {newest}");
            if (installed is { Length: > 0 } && installed != newest) parts.Add($"installed {installed}");
            else if (Card.IsInstalled) parts.Add("installed");
            return string.Join(" · ", parts);
        }
    }

    /// <summary>The same install from a terminal, for people who'd rather type it.</summary>
    public string CommandLine => TerminalCommand.Install(Platform.BuildTarget.Os, Main.TerminalProgram, Card.Ref);

    /// <summary>The Copy button next to it says "Copied" for a moment.</summary>
    public CopiedMark CommandCopied { get; } = new();

    private static bool IsWebLink(string? url) => url is not null && Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps;

    public override void OnActivated()
    {
        base.OnActivated();
        Card.Sync(Services);
        if (Services.Sources is { } sources) sources.Changed += Resync;
        Fill();
    }

    public override void OnDeactivated()
    {
        if (Services.Sources is { } sources) sources.Changed -= Resync;
    }

    private void Resync()
    {
        Card.Sync(Services);
        OnPropertyChanged(nameof(CanUninstall));
        OnPropertyChanged(nameof(VersionLine));
        Fill();
    }

    /// <summary>Another source chosen: its card, its details, its command line.</summary>
    private void Choose(OfferChoice choice)
    {
        foreach (var other in Offers.Where(o => o != choice)) other.IsChosen = false;
        if (choice.Offer.Ref == Card.Ref) return;
        Card = Main.PackageCard(choice.Offer, _offers);
        Details = null;
        OnPropertyChanged(nameof(CanUninstall));
        _ = SafeLoadAsync();
    }

    protected override async Task LoadAsync()
    {
        if (Services.Sources is not { } sources) return;
        await _loading.CancelAsync();
        _loading = new CancellationTokenSource();
        var ct = _loading.Token;
        IsLoadingDetails = true;
        try
        {
            var reference = Card.Ref;
            var pick = sources.Hub.PickForAsync(reference, ct);
            var details = await sources.Hub.DetailsAsync(reference, ct);
            if (ct.IsCancellationRequested || reference != Card.Ref) return;
            Details = details;
            Pick = await pick;
            Fill();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        finally
        {
            if (!ct.IsCancellationRequested) IsLoadingDetails = false;
        }
    }

    private void Fill()
    {
        var facts = new List<PackageFact>();
        void Add(string label, string? value, string? url = null)
        {
            if (!string.IsNullOrWhiteSpace(value)) facts.Add(new(label, value!, IsWebLink(url) ? url : null));
        }
        Add("Version", Details?.Package.Version ?? Card.Package.Version);
        Add("Installed", Services.Sources?.InstalledVersion(Card.Ref));
        Add("Update", Services.Sources?.UpdateFor(Card.Ref) is { } update ? $"{update.InstalledVersion} → {update.NewVersion}" : null);
        Add("Publisher", Publisher);
        Add("Licence", Details?.License, Details?.LicenseUrl);
        Add("Size", Details?.Size is > 0 ? Fmt.Size(Details.Size) : null);
        Add("Downloads from", Details?.DownloadsFrom);
        Add("Website", Homepage is { } home && IsWebLink(home) ? new Uri(home).Host : null, Homepage);
        Add("Comes from", SourceName);
        Add("Package id", Card.Ref.Id);
        Sync(Facts, facts);
        Sync(Tags, (Details?.Tags ?? []).Where(t => t.Length is > 0 and < 30).Take(12).ToList());
        Sync(Screenshots, (Details?.Screenshots ?? []).Where(IsWebLink).ToList());
        OnPropertyChanged(nameof(HasScreenshots));
        OnPropertyChanged(nameof(HasTags));
    }

    private static void Sync<T>(ObservableCollection<T> list, IReadOnlyList<T> items)
    {
        if (list.SequenceEqual(items)) return;
        list.Clear();
        foreach (var item in items) list.Add(item);
    }

    [RelayCommand]
    private void ToggleDescription() => DescriptionExpanded = !DescriptionExpanded;

    [RelayCommand]
    private void ToggleReleaseNotes() => ReleaseNotesExpanded = !ReleaseNotesExpanded;

    [RelayCommand]
    private void OpenHomepage()
    {
        if (HasHomepage) Services.Platform.OpenUri(Homepage!);
    }

    [RelayCommand]
    private void OpenLink(string? url)
    {
        if (IsWebLink(url)) Services.Platform.OpenUri(url!);
    }

    [RelayCommand]
    private void OpenReleaseNotes() => OpenLink(Details?.ReleaseNotesUrl);

    [RelayCommand]
    private void SearchPublisher()
    {
        if (!string.IsNullOrWhiteSpace(Publisher)) Main.NavigateTo(new SearchViewModel(Main, Publisher!));
    }

    [RelayCommand]
    private void ShowScreenshot(string? url)
    {
        if (url is null) return;
        var list = Screenshots.ToList();
        Main.ShowScreenshots(list.Select(u => new ViewerPicture(u)).ToList(), Math.Max(0, list.IndexOf(url)), Title);
    }

    [RelayCommand]
    private async Task CopyCommandLine()
    {
        if (!await Main.TryCopyAsync(CommandLine, "Couldn't copy the command")) return;
        CommandCopied.Show();
        Main.Announce("Copied");
    }

    [RelayCommand]
    private async Task Uninstall()
    {
        if (Services.Sources is not { } sources || !CanUninstall) return;
        IsUninstalling = true;
        OnPropertyChanged(nameof(CanUninstall));
        try
        {
            var result = await sources.Hub.RunAsync(new PackageOperation(OperationKind.Uninstall, Card.Ref) { Title = Card.Title }, null, CancellationToken.None);
            if (result.Succeeded) Main.Toast(ToastKind.Success, result.Message, appName: Card.Title);
            else Main.Toast(ToastKind.Error, $"Couldn't uninstall {Card.Title}", result.Message, appName: Card.Title);
            sources.Applied(Card.Ref, OperationKind.Uninstall, result.Succeeded);
        }
        catch (Exception ex)
        {
            Log.Error($"Uninstalling {Card.Ref}", ex);
            Main.Toast(ToastKind.Error, $"Couldn't uninstall {Card.Title}", "Something went wrong. Try again.", appName: Card.Title);
        }
        finally
        {
            IsUninstalling = false;
            OnPropertyChanged(nameof(CanUninstall));
        }
    }
}

/// <summary>Folding long text on package pages.</summary>
public static class PackageText
{
    /// <summary>Lines shown before "Show more".</summary>
    public const int FoldedLines = 7;

    public static Avalonia.Data.Converters.FuncValueConverter<bool, string> MoreOrLess { get; } = new(expanded => expanded ? "Show less" : "Show more");
    public static Avalonia.Data.Converters.FuncValueConverter<bool, int> FoldLines { get; } = new(expanded => expanded ? 0 : FoldedLines);

    /// <summary>Longer than the folded lines can hold (roughly: many lines, or a lot of words).</summary>
    public static bool IsLong(string? text) =>
        text is not null && (text.Length > 520 || text.Count(c => c == '\n') >= FoldedLines);
}
