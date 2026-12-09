using DanStore.Core.Serialization;
using DanStore.Core.Settings;

namespace DanStore.Core.Library;

/// <summary>An app DanStore installed, so updates and the app list can find it again.</summary>
public sealed class LibraryEntry
{
    public string ProductId { get; set; } = "";
    public string Title { get; set; } = "";
    public string? Publisher { get; set; }
    public string? IconUrl { get; set; }
    public bool IsWin32 { get; set; }
    public string? PackageFamilyName { get; set; }
    public string? Version { get; set; }
    /// <summary>Uninstall entries a Win32 installer creates (from its manifest).</summary>
    public List<string> ProductCodes { get; set; } = [];
    public List<string> DisplayNames { get; set; } = [];
    public DateTime InstalledUtc { get; set; }
}

public sealed class LibraryData
{
    public List<LibraryEntry> Apps { get; set; } = [];
    /// <summary>Package family name → Store product ID ("" when it has no listing).</summary>
    public Dictionary<string, string> FamilyToProduct { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public DateTime FamilyMapUpdatedUtc { get; set; }
    /// <summary>Product ID → Store icon URL, for installed apps without a local logo.</summary>
    public Dictionary<string, string> ProductIcons { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>
    /// Product ID → a Store version not to offer as an update for a while:
    /// Windows Update gave this PC an older one (the newest isn't for it, or
    /// isn't out to it yet), or it's installed and finishes when the app
    /// closes. A newer version is offered straight away.
    /// </summary>
    public Dictionary<string, HeldUpdate> HeldUpdates { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class HeldUpdate
{
    public string Version { get; set; } = "";
    public DateTime HeldUtc { get; set; }
}

/// <summary>Thread-safe access to library.json.</summary>
public sealed class LibraryStore(AppPaths paths)
{
    private readonly object _gate = new();
    private LibraryData? _data;

    private LibraryData Data => _data ??= JsonFile.Load(paths.LibraryFile, CoreJson.Default.LibraryData, () => new LibraryData());

    public IReadOnlyList<LibraryEntry> Apps
    {
        get { lock (_gate) return Data.Apps.ToList(); }
    }

    public LibraryEntry? Find(string productId)
    {
        lock (_gate) return Data.Apps.FirstOrDefault(a => a.ProductId.Equals(productId, StringComparison.OrdinalIgnoreCase));
    }

    public void Record(LibraryEntry entry)
    {
        lock (_gate)
        {
            Data.Apps.RemoveAll(a => a.ProductId.Equals(entry.ProductId, StringComparison.OrdinalIgnoreCase));
            Data.Apps.Add(entry);
            if (entry.PackageFamilyName is { } pfn) Data.FamilyToProduct[pfn] = entry.ProductId;
            Save();
        }
    }

    public void Forget(string productId)
    {
        lock (_gate)
        {
            if (Data.Apps.RemoveAll(a => a.ProductId.Equals(productId, StringComparison.OrdinalIgnoreCase)) > 0) Save();
        }
    }

    public DateTime FamilyMapUpdatedUtc
    {
        get { lock (_gate) return Data.FamilyMapUpdatedUtc; }
    }

    public bool TryGetProductForFamily(string familyName, out string productId)
    {
        lock (_gate) return Data.FamilyToProduct.TryGetValue(familyName, out productId!);
    }

    public void SetProductsForFamilies(IEnumerable<KeyValuePair<string, string>> map)
    {
        lock (_gate)
        {
            foreach (var (family, product) in map) Data.FamilyToProduct[family] = product;
            Data.FamilyMapUpdatedUtc = DateTime.UtcNow;
            Save();
        }
    }

    public string? IconForFamily(string familyName)
    {
        lock (_gate)
        {
            return Data.FamilyToProduct.TryGetValue(familyName, out var id) && id.Length > 0 && Data.ProductIcons.TryGetValue(id, out var icon) ? icon : null;
        }
    }

    /// <summary>The Store's icon for a product, when an update check has seen it.</summary>
    public string? StoreIconFor(string productId)
    {
        lock (_gate) return Data.ProductIcons.GetValueOrDefault(productId);
    }

    public void SetIcons(IEnumerable<KeyValuePair<string, string>> icons)
    {
        lock (_gate)
        {
            foreach (var (product, icon) in icons) Data.ProductIcons[product] = icon;
            Save();
        }
    }

    /// <summary>How long a held update stays quiet before it's offered (and, if still not for this PC, held) again.</summary>
    public static readonly TimeSpan HoldFor = TimeSpan.FromDays(7);

    public Version? HeldUpdate(string productId)
    {
        lock (_gate) return Held(productId);
    }

    public void HoldUpdate(string productId, Version version)
    {
        lock (_gate)
        {
            if (Held(productId) is { } held && held >= version) return;
            Data.HeldUpdates[productId] = new HeldUpdate { Version = version.ToString(), HeldUtc = DateTime.UtcNow };
            Save();
        }
    }

    private Version? Held(string productId) =>
        Data.HeldUpdates.TryGetValue(productId, out var hold)
        && DateTime.UtcNow - hold.HeldUtc < HoldFor
        && System.Version.TryParse(hold.Version, out var version) ? version : null;

    private void Save() => JsonFile.Save(paths.LibraryFile, Data, CoreJson.Default.LibraryData);
}
