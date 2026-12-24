using CommunityToolkit.Mvvm.ComponentModel;
using DanStore.Core;
using DanStore.Core.Library;
using DanStore.Core.Platform;

namespace DanStore.App.Services;

/// <summary>
/// What's installed and what can be updated, kept current for every page:
/// buttons say Open or Update instead of Get, and the Updates badge counts.
/// </summary>
public sealed partial class InstalledState(AppServices services) : ObservableObject
{
    private readonly SemaphoreSlim _scan = new(1, 1);
    private Dictionary<string, InstalledApp> _byFamily = new(StringComparer.OrdinalIgnoreCase);

    [ObservableProperty] private IReadOnlyList<InstalledApp> _apps = [];
    [ObservableProperty] private IReadOnlyList<AppUpdate> _updates = [];
    [ObservableProperty] private int _updateCount;
    [ObservableProperty] private bool _isCheckingUpdates;
    [ObservableProperty] private DateTime? _lastChecked;
    [ObservableProperty] private string? _updateError;
    /// <summary>Newer versions not offered, and why, by product ID.</summary>
    [ObservableProperty] private IReadOnlyDictionary<string, BlockedUpdate> _blocked = new Dictionary<string, BlockedUpdate>();

    /// <summary>Raised on the UI thread after each rescan.</summary>
    public event Action? Changed;

    public async Task RefreshAsync()
    {
        await _scan.WaitAsync();
        try
        {
            var apps = await services.Platform.GetInstalledAppsAsync(CancellationToken.None);
            var map = new Dictionary<string, InstalledApp>(StringComparer.OrdinalIgnoreCase);
            foreach (var app in apps)
            {
                if (app.PackageFamilyName is { } family) map[family] = app;
            }
            _byFamily = map;
            Apps = apps;
            // Updates for apps that are gone, or already updated, drop out;
            // so does one Windows just refused for this PC (it's held now).
            var refused = new Dictionary<string, BlockedUpdate>(Blocked, StringComparer.OrdinalIgnoreCase);
            Updates = Updates.Where(u => Find(u) is { } now && now.Version == u.InstalledVersion && !IsHeld(u, refused)).ToList();
            Blocked = refused;
            UpdateCount = Updates.Count(u => !IsIgnored(u));
            Changed?.Invoke();
        }
        catch (Exception ex)
        {
            Log.Error("Couldn't list installed apps", ex);
        }
        finally
        {
            _scan.Release();
        }
    }

    public async Task CheckUpdatesAsync()
    {
        if (IsCheckingUpdates) return;
        IsCheckingUpdates = true;
        UpdateError = null;
        try
        {
            if (Apps.Count == 0) await RefreshAsync();
            var updates = await Task.Run(() => services.Updates.CheckAsync(Apps, CancellationToken.None));
            Updates = updates;
            Blocked = services.Updates.Blocked;
            UpdateCount = updates.Count(u => !IsIgnored(u));
            LastChecked = DateTime.Now;
            Changed?.Invoke();
            // Find each update's files in the background (in the order Update all takes them), so updating starts at once.
            foreach (var update in Core.Jobs.UpdateOrder.Order(updates.Where(u => !IsIgnored(u))))
                services.Installs.Prefetch(update.ProductId);
        }
        catch (Exception ex)
        {
            Log.Warn($"Update check failed: {Log.Causes(ex)}");
            UpdateError = ex is HttpRequestException or Core.Store.StoreServiceException
                ? "Couldn't reach the Store. Check your internet connection."
                : Core.FailureText.For(ex, "Couldn't finish checking for updates. Try again in a moment.");
        }
        finally
        {
            IsCheckingUpdates = false;
        }
    }

    private bool IsHeld(AppUpdate update, Dictionary<string, BlockedUpdate> blocked)
    {
        if (services.Library.HeldUpdateDetails(update.ProductId) is not { } held
            || !Version.TryParse(update.NewVersion, out var version) || version > held.Version) return false;
        if (held.Reason is { } reason)
        {
            blocked[update.ProductId] = new BlockedUpdate(update.ProductId, update.Title, update.InstalledVersion, update.NewVersion,
                $"The update to {update.NewVersion} didn't install. {reason} DanStore offers it again when your drivers or Windows change, or a newer version comes out.");
        }
        return true;
    }

    /// <summary>Why a newer version of an installed app isn't offered, or null.</summary>
    public string? NoteFor(string productId) => Blocked.TryGetValue(productId, out var b) ? b.Note : null;

    /// <summary>
    /// Counts an app as installed the moment its job finishes, before the next
    /// rescan confirms it, so its button says Open at once (and an update it
    /// just got stops being offered). The rescan replaces this stand-in.
    /// </summary>
    public void MarkInstalled(Core.Jobs.InstallJob job)
    {
        if (job.InstalledFamilyName is not { } family) return;
        // After an update it's known how the app opens, or that it doesn't (a codec); a new app most likely does.
        var before = _byFamily.GetValueOrDefault(family);
        var app = new InstalledApp
        {
            Id = family,
            Name = job.Title,
            Publisher = job.Publisher,
            Version = job.Version,
            Kind = InstalledKind.Package,
            CanLaunch = before?.CanLaunch ?? true,
            Shortcut = before?.Shortcut,
            FromStore = true,
        };
        _byFamily = new Dictionary<string, InstalledApp>(_byFamily, StringComparer.OrdinalIgnoreCase) { [family] = app };
        Apps = Apps.Where(a => !string.Equals(a.PackageFamilyName, family, StringComparison.OrdinalIgnoreCase)).Append(app).ToList();
        Updates = Updates.Where(u => !string.Equals(u.ProductId, job.ProductId, StringComparison.OrdinalIgnoreCase)).ToList();
        UpdateCount = Updates.Count(u => !IsIgnored(u));
        Changed?.Invoke();
    }

    public bool IsIgnored(AppUpdate update) =>
        services.Settings.IgnoredUpdates.Contains($"{update.ProductId}@{update.NewVersion}", StringComparer.OrdinalIgnoreCase);

    public void Ignore(AppUpdate update)
    {
        services.Settings.IgnoredUpdates.Add($"{update.ProductId}@{update.NewVersion}");
        services.SaveSettings();
        RecountUpdates();
    }

    public void RecountUpdates()
    {
        UpdateCount = Updates.Count(u => !IsIgnored(u));
        Changed?.Invoke();
    }

    private InstalledApp? Find(AppUpdate update) =>
        update.Installed.Kind == InstalledKind.Package
            ? _byFamily.GetValueOrDefault(update.Installed.Id)
            : Apps.FirstOrDefault(a => a.Id == update.Installed.Id);

    /// <summary>The installed copy of a Store product, if any.</summary>
    public InstalledApp? FindProduct(string productId, IEnumerable<string>? familyNames = null)
    {
        if (familyNames is not null)
        {
            foreach (var family in familyNames)
            {
                if (_byFamily.TryGetValue(family, out var app)) return app;
            }
        }
        var entry = services.Library.Find(productId);
        // Not installed by DanStore, but by the Microsoft Store: known by its package family.
        if (entry is null) return _byFamily.FirstOrDefault(p => services.Library.TryGetProductForFamily(p.Key, out var id) && id.Equals(productId, StringComparison.OrdinalIgnoreCase)).Value;
        if (entry.PackageFamilyName is { } pfn) return _byFamily.GetValueOrDefault(pfn);
        return entry.IsWin32 ? UpdateChecker.MatchProgram(entry, Apps.Where(a => a.Kind == InstalledKind.Program).ToList()) : null;
    }

    /// <summary>Whether an installed product has something to open; true while that isn't known.</summary>
    public bool CanOpen(string productId) => FindProduct(productId)?.CanLaunch ?? true;

    /// <summary>Quick check for list cards, which only know the product ID.</summary>
    public bool IsInstalled(string productId)
    {
        if (services.Library.Find(productId) is { } entry)
            return FindProduct(productId) is not null || (entry.PackageFamilyName is null && !entry.IsWin32);
        return FindProduct(productId) is not null;
    }

    public AppUpdate? UpdateFor(string productId) =>
        Updates.FirstOrDefault(u => u.ProductId.Equals(productId, StringComparison.OrdinalIgnoreCase) && !IsIgnored(u));
}
