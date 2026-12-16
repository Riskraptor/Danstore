using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DanStore.App.Services;
using DanStore.Core.Jobs;
using DanStore.Core.Library;
using DanStore.Core.Platform;

namespace DanStore.App.ViewModels;

public enum LibraryFilter { All, StoreApps, Programs, OtherSources }

public enum LibrarySort { Name, Recent, Size, Publisher }

/// <summary>One installed app or program in the library.</summary>
public sealed partial class InstalledItemViewModel(InstalledApp app, string? productId, string? storeIcon) : ObservableObject
{
    public InstalledApp App { get; } = app;
    public string? ProductId { get; } = productId;
    public string Name => App.Name;
    public string? Publisher => App.Publisher;
    public string? Version => App.Version;
    public string IconSource => App.LogoPath ?? storeIcon ?? "";
    public string KindText => App.Kind == InstalledKind.Package
        ? (App.IsFramework ? "Shared component" : App.FromStore || ProductId is not null ? "Store app" : "App from a file")
        : "Desktop app";
    public string SizeText => App.Size is > 0 ? Fmt.Size(App.Size) : "";
    public string DateText => App.InstalledUtc is { } d ? Fmt.Date(d) : "";
    public string Meta => string.Join(" · ", new[] { App.Version is { } v ? $"v{v}" : null, SizeText, DateText }.Where(s => !string.IsNullOrEmpty(s)));
    public bool CanLaunch => App.CanLaunch;
    public bool CanUninstall => App.CanUninstall;
    public bool HasFolder => !string.IsNullOrEmpty(App.InstallLocation);
    public bool HasStorePage => ProductId is not null;
    public string UninstallText => App.UninstallNeedsAdmin ? "Uninstall (asks for permission)" : "Uninstall";

    /// <summary>
    /// The row for screen readers: "Spotify, Spotify AB. Store app. Update
    /// available. Version 1.2, 120 MB, installed 3 Mar 2026".
    /// </summary>
    public string AccessibleName
    {
        get
        {
            var parts = new List<string> { string.IsNullOrWhiteSpace(Publisher) ? Name : $"{Name}, {Publisher}", KindText };
            if (IsBusy) parts.Add("Working on it");
            if (HasUpdate) parts.Add("Update available");
            var details = new[] { App.Version is { } v ? $"Version {v}" : null, SizeText, DateText.Length > 0 ? $"installed {DateText}" : null }
                .Where(s => !string.IsNullOrEmpty(s));
            var line = string.Join(", ", details);
            if (line.Length > 0) parts.Add(line);
            return SpokenText.Sentences([.. parts]);
        }
    }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(AccessibleName))] private bool _isBusy;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(AccessibleName))] private bool _hasUpdate;
}

public sealed partial class LibraryViewModel : PageViewModel
{
    /// <summary>An uninstall that failed for a reason DanStore didn't expect (Windows' words go to the log).</summary>
    public const string UninstallFailed = "Something stopped it. Try again, or uninstall it in Windows Settings > Apps > Installed apps.";

    /// <summary>An app list file that couldn't be read (the reason goes to the log).</summary>
    public const string ListUnreadable = "DanStore couldn't open it. Check that the file is still there and no other program has it open, then try again.";

    private List<InstalledItemViewModel> _all = [];

    public LibraryViewModel(MainViewModel main) : base(main)
    {
        _showFrameworks = main.Services.Settings.ShowFrameworksInLibrary;
        // Without the Microsoft Store (Linux, macOS) the library is what the other sources installed.
        if (!main.StoreAvailable && HasSources) _filter = LibraryFilter.OtherSources;
    }

    public bool StoreAvailable => Main.StoreAvailable;

    public override string Title => "Library";
    public override NavItem Nav => NavItem.Library;

    public ObservableCollection<InstalledItemViewModel> Items { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAll), nameof(IsStoreApps), nameof(IsPrograms), nameof(IsOtherSources), nameof(ShowPackages))]
    private LibraryFilter _filter;

    /// <summary>Apps installed by winget, Scoop, Homebrew, the maker's catalogue…: the "From other sources" tab.</summary>
    public ObservableCollection<PackageCardViewModel> Packages { get; } = [];
    public bool HasSources => Services.Sources is not null;
    public bool ShowPackages => Filter == LibraryFilter.OtherSources;
    public bool IsOtherSources { get => Filter == LibraryFilter.OtherSources; set { if (value) Filter = LibraryFilter.OtherSources; } }

    [ObservableProperty] private LibrarySort _sort;
    [ObservableProperty] private string _query = "";
    [ObservableProperty] private bool _showFrameworks;
    [ObservableProperty] private string _summary = "";
    [ObservableProperty] private bool _isEmpty;

    public bool IsAll { get => Filter == LibraryFilter.All; set { if (value) Filter = LibraryFilter.All; } }
    public bool IsStoreApps { get => Filter == LibraryFilter.StoreApps; set { if (value) Filter = LibraryFilter.StoreApps; } }
    public bool IsPrograms { get => Filter == LibraryFilter.Programs; set { if (value) Filter = LibraryFilter.Programs; } }

    public IReadOnlyList<string> SortChoices { get; } = ["Name", "Recently installed", "Size", "Publisher"];

    public int SortIndex
    {
        get => (int)Sort;
        set => Sort = (LibrarySort)value;
    }

    partial void OnFilterChanged(LibraryFilter value)
    {
        Apply();
        RebuildPackages();
    }
    partial void OnSortChanged(LibrarySort value) => Apply();
    partial void OnQueryChanged(string value)
    {
        Apply();
        RebuildPackages();
    }

    partial void OnShowFrameworksChanged(bool value)
    {
        Services.Settings.ShowFrameworksInLibrary = value;
        Services.SaveSettings();
        Apply();
    }

    public override void OnActivated()
    {
        base.OnActivated();
        Rebuild();
        Services.State.Changed += Rebuild;
        if (Services.Sources is { } sources)
        {
            sources.Changed += RebuildPackages;
            if (sources.CheckedAt is null && !sources.IsChecking) _ = sources.RefreshAsync();
        }
        RebuildPackages();
    }

    public override void OnDeactivated()
    {
        Services.State.Changed -= Rebuild;
        if (Services.Sources is { } sources) sources.Changed -= RebuildPackages;
    }

    /// <summary>The other sources' installed apps, filtered by the same box as the rest.</summary>
    private void RebuildPackages()
    {
        if (Services.Sources is not { } sources) return;
        var words = Query.Trim();
        var cards = sources.Installed
            .Where(p => words.Length == 0 || p.Name.Contains(words, StringComparison.CurrentCultureIgnoreCase) || p.Id.Contains(words, StringComparison.OrdinalIgnoreCase))
            .Select(p => Main.PackageCard(p))
            .ToList();
        Packages.Clear();
        foreach (var card in cards) Packages.Add(card);
        if (!ShowPackages) return;
        Summary = sources.IsChecking && cards.Count == 0 ? "Asking the other sources what's installed…" : Fmt.Plural(cards.Count, "app") + " from other sources";
        IsEmpty = !sources.IsChecking && cards.Count == 0;
    }

    protected override async Task LoadAsync()
    {
        if (Services.State.Apps.Count == 0) await Services.State.RefreshAsync();
        Rebuild();
    }

    [RelayCommand]
    private async Task Refresh()
    {
        IsLoading = true;
        try
        {
            await Services.State.RefreshAsync();
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void Rebuild()
    {
        var library = Services.Library;
        var updates = Services.State.Updates.Where(u => !Services.State.IsIgnored(u)).Select(u => u.Installed.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        _all = Services.State.Apps.Select(app =>
        {
            string? productId = null;
            if (app.PackageFamilyName is { } family && library.TryGetProductForFamily(family, out var id) && id.Length > 0) productId = id;
            productId ??= library.Apps.FirstOrDefault(e => e.IsWin32 && UpdateChecker.MatchProgram(e, [app]) is not null)?.ProductId;
            var icon = app.PackageFamilyName is { } f ? library.IconForFamily(f) : null;
            icon ??= productId is not null ? library.Find(productId)?.IconUrl : null;
            return new InstalledItemViewModel(app, productId, icon) { HasUpdate = updates.Contains(app.Id) };
        }).ToList();
        Apply();
    }

    private void Apply()
    {
        IEnumerable<InstalledItemViewModel> items = _all;
        if (!ShowFrameworks) items = items.Where(i => !i.App.IsFramework && !i.App.IsSystem);
        items = Filter switch
        {
            LibraryFilter.StoreApps => items.Where(i => i.App.Kind == InstalledKind.Package),
            LibraryFilter.Programs => items.Where(i => i.App.Kind == InstalledKind.Program),
            LibraryFilter.OtherSources => [],
            _ => items,
        };
        var q = Query.Trim();
        if (q.Length > 0)
        {
            items = items.Where(i => i.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase)
                || (i.Publisher?.Contains(q, StringComparison.CurrentCultureIgnoreCase) ?? false));
        }
        items = Sort switch
        {
            LibrarySort.Recent => items.OrderByDescending(i => i.App.InstalledUtc ?? DateTime.MinValue),
            LibrarySort.Size => items.OrderByDescending(i => i.App.Size ?? 0),
            LibrarySort.Publisher => items.OrderBy(i => i.Publisher ?? "￿", StringComparer.CurrentCultureIgnoreCase).ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase),
            _ => items.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase),
        };
        var list = items.ToList();
        Items.Clear();
        foreach (var item in list) Items.Add(item);

        // The other sources' tab says its own count (RebuildPackages).
        if (ShowPackages) return;
        var visible = _all.Where(i => ShowFrameworks || (!i.App.IsFramework && !i.App.IsSystem)).ToList();
        var packages = visible.Count(i => i.App.Kind == InstalledKind.Package);
        var programs = visible.Count - packages;
        Summary = $"{Fmt.Plural(packages + programs, "app")} on this PC" + (programs > 0 ? $", {Fmt.Plural(programs, "desktop app")} among them" : "");
        IsEmpty = !IsLoading && list.Count == 0;
    }

    [RelayCommand]
    private async Task Launch(InstalledItemViewModel item) => await Main.LaunchAsync(item.App);

    [RelayCommand]
    private void OpenFolder(InstalledItemViewModel item)
    {
        if (item.App.InstallLocation is { } path) Services.Platform.OpenFolder(path);
    }

    [RelayCommand]
    private void OpenStorePage(InstalledItemViewModel item)
    {
        if (item.ProductId is { } id) Main.OpenApp(id);
    }

    [RelayCommand]
    private async Task Uninstall(InstalledItemViewModel item)
    {
        var app = item.App;
        var message = app.Kind == InstalledKind.Program
            ? "Its own uninstaller will run. It may ask you to confirm."
            : "The app and its data on this PC will be removed.";
        if (!await Main.ConfirmAsync($"Uninstall {app.Name}?", message, "Uninstall", danger: true)) return;
        item.IsBusy = true;
        try
        {
            await Services.Platform.UninstallAsync(app, CancellationToken.None);
            if (item.ProductId is { } id) Services.Library.Forget(id);
            Main.Toast(ToastKind.Success, $"{app.Name} was uninstalled");
        }
        catch (Exception ex)
        {
            Core.Log.Error($"Uninstalling {app.Name} failed", ex);
            Main.Toast(ToastKind.Error, $"Couldn't uninstall {app.Name}", Core.FailureText.For(ex, UninstallFailed));
        }
        finally
        {
            item.IsBusy = false;
            await Services.State.RefreshAsync();
        }
    }

    /// <summary>The Store apps on this PC, as a list another PC can install in one go.</summary>
    public string ExportList()
    {
        var list = new AppListExport
        {
            Exported = DateTime.UtcNow,
            Computer = Environment.MachineName,
            Apps = _all.Where(i => i.ProductId is not null && !i.App.IsFramework)
                .GroupBy(i => i.ProductId!, StringComparer.OrdinalIgnoreCase)
                .Select(g => new ExportedApp { ProductId = g.Key, Title = g.First().Name, Publisher = g.First().Publisher })
                .OrderBy(a => a.Title, StringComparer.CurrentCultureIgnoreCase)
                .ToList(),
        };
        return AppListExport.Serialize(list);
    }

    public int ExportableCount => _all.Where(i => i.ProductId is not null && !i.App.IsFramework).Select(i => i.ProductId).Distinct(StringComparer.OrdinalIgnoreCase).Count();

    public async Task ImportListAsync(string json)
    {
        var list = AppListExport.Parse(json);
        if (list is null || list.Apps.Count == 0)
        {
            Main.Toast(ToastKind.Error, "That file isn't a DanStore app list");
            return;
        }
        var missing = list.Apps.Where(a => !Services.State.IsInstalled(a.ProductId)).ToList();
        if (missing.Count == 0)
        {
            Main.Toast(ToastKind.Success, "Everything on that list is already installed");
            return;
        }
        var from = string.IsNullOrWhiteSpace(list.Computer) ? "" : $" from {list.Computer}";
        var names = string.Join(", ", missing.Take(6).Select(a => a.Title)) + (missing.Count > 6 ? $" and {missing.Count - 6} more" : "");
        if (!await Main.ConfirmAsync($"Install {Fmt.Plural(missing.Count, "app")}{from}?", names, "Install all")) return;
        foreach (var app in missing) Main.Install(app.ProductId, string.IsNullOrWhiteSpace(app.Title) ? app.ProductId : app.Title, app.Publisher, null);
        Main.Navigate(NavItem.Downloads);
    }
}
