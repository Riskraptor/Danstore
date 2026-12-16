using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DanStore.App.Services;
using DanStore.Core;
using DanStore.Core.Sources;

namespace DanStore.App.ViewModels;

/// <summary>
/// A package's page: what its source says about it, every source that has
/// it, and Get / Update / Uninstall. Shows what the list knew at once, then
/// fills in the rest when the source answers.
/// </summary>
public sealed partial class PackageDetailsViewModel : PageViewModel
{
    public PackageDetailsViewModel(MainViewModel main, PackageInfo package, IReadOnlyList<PackageInfo>? offers = null) : base(main)
    {
        Card = main.PackageCard(package, offers);
        Facts = [];
    }

    public PackageCardViewModel Card { get; }
    public override string Title => Card.Title;
    public string? Publisher => Details?.Package.Publisher ?? Card.Package.Publisher;
    public string SourcesText => Card.SourcesText;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Publisher), nameof(Description), nameof(HasDescription), nameof(ReleaseNotes), nameof(HasReleaseNotes),
        nameof(Screenshots), nameof(HasScreenshots), nameof(Homepage), nameof(HasHomepage))]
    private PackageDetails? _details;

    [ObservableProperty] private bool _isUninstalling;

    public string? Description => Details?.Description ?? Card.Summary;
    public bool HasDescription => !string.IsNullOrWhiteSpace(Description);
    public string? ReleaseNotes => Details?.ReleaseNotes;
    public bool HasReleaseNotes => !string.IsNullOrWhiteSpace(ReleaseNotes);
    public IReadOnlyList<string> Screenshots => Details?.Screenshots ?? [];
    public bool HasScreenshots => Screenshots.Count > 0;
    public string? Homepage => Details?.Package.Homepage ?? Card.Package.Homepage;
    public bool HasHomepage => Homepage is not null && Uri.TryCreate(Homepage, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps;
    public bool CanUninstall => Card.IsInstalled && !IsUninstalling && Main.Services.Sources?.Hub.Registry.Find(Card.Ref.Source) is { } s && (s.Capabilities & SourceCapabilities.Uninstall) != 0;

    /// <summary>Label and value pairs for the details list: version, licence, size, where it downloads from.</summary>
    public ObservableCollection<PackageFact> Facts { get; }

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
        Fill();
    }

    protected override async Task LoadAsync()
    {
        if (Services.Sources is not { } sources) return;
        Details = await sources.Hub.DetailsAsync(Card.Ref, CancellationToken.None);
        Fill();
    }

    private void Fill()
    {
        var facts = new List<PackageFact>();
        void Add(string label, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value)) facts.Add(new(label, value!));
        }
        Add("Version", Details?.Package.Version ?? Card.Package.Version);
        Add("Installed", Services.Sources?.InstalledVersion(Card.Ref));
        Add("New version", Services.Sources?.UpdateFor(Card.Ref)?.NewVersion);
        Add("Publisher", Publisher);
        Add("Licence", Details?.License);
        Add("Size", Details?.Size is > 0 ? Fmt.Size(Details.Size) : null);
        Add("Downloads from", Details?.DownloadsFrom);
        Add("Package id", Card.Ref.Id);
        Facts.Clear();
        foreach (var fact in facts) Facts.Add(fact);
    }

    [RelayCommand]
    private void OpenHomepage()
    {
        if (HasHomepage) Services.Platform.OpenUri(Homepage!);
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
            await sources.RefreshAsync();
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

/// <summary>One line of a package's details: "Version", "1.2.3".</summary>
public sealed record PackageFact(string Label, string Value);
