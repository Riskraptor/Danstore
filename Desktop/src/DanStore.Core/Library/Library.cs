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

    public void SetIcons(IEnumerable<KeyValuePair<string, string>> icons)
    {
        lock (_gate)
        {
            foreach (var (product, icon) in icons) Data.ProductIcons[product] = icon;
            Save();
        }
    }

    private void Save() => JsonFile.Save(paths.LibraryFile, Data, CoreJson.Default.LibraryData);
}
