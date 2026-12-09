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
            // Updates for apps that are gone, or already updated, drop out.
            Updates = Updates.Where(u => Find(u) is { } now && now.Version == u.InstalledVersion).ToList();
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
            UpdateCount = updates.Count(u => !IsIgnored(u));
            LastChecked = DateTime.Now;
            Changed?.Invoke();
            // Find each update's files in the background (in the order Update all takes them), so updating starts at once.
            foreach (var update in Core.Jobs.UpdateOrder.Order(updates.Where(u => !IsIgnored(u))))
                services.Installs.Prefetch(update.ProductId);
        }
        catch (Exception ex)
        {
            Log.Warn($"Update check failed: {ex.Message}");
            UpdateError = ex is HttpRequestException or Core.Store.StoreServiceException
                ? "Couldn't reach the Store. Check your internet connection."
                : ex.Message;
        }
        finally
        {
            IsCheckingUpdates = false;
        }
    }

    /// <summary>
    /// Counts an app as installed the moment its job finishes, before the next
    /// rescan confirms it, so its button says Open at once (and an update it
    /// just got stops being offered). The rescan replaces this stand-in.
    /// </summary>
    public void MarkInstalled(Core.Jobs.InstallJob job)
    {
        if (job.InstalledFamilyName is not { } family) return;
        var app = new InstalledApp
        {
            Id = family,
            Name = job.Title,
            Publisher = job.Publisher,
            Version = job.Version,
            Kind = InstalledKind.Package,
            CanLaunch = true,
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
        if (entry is null) return null;
        if (entry.PackageFamilyName is { } pfn) return _byFamily.GetValueOrDefault(pfn);
        return entry.IsWin32 ? UpdateChecker.MatchProgram(entry, Apps.Where(a => a.Kind == InstalledKind.Program).ToList()) : null;
    }

    /// <summary>Quick check for list cards, which only know the product ID.</summary>
    public bool IsInstalled(string productId)
    {
        if (services.Library.Find(productId) is { } entry)
            return FindProduct(productId) is not null || (entry.PackageFamilyName is null && !entry.IsWin32);
        foreach (var family in _byFamily.Keys)
        {
            if (services.Library.TryGetProductForFamily(family, out var id) && id.Equals(productId, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    public AppUpdate? UpdateFor(string productId) =>
        Updates.FirstOrDefault(u => u.ProductId.Equals(productId, StringComparison.OrdinalIgnoreCase) && !IsIgnored(u));
}
