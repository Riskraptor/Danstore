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
    /// closes; or Windows refused it because this PC lacks a driver, Windows
    /// version or processor it needs (held until one of those changes). A
    /// newer version is offered straight away.
    /// </summary>
    public Dictionary<string, HeldUpdate> HeldUpdates { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class HeldUpdate
{
    public string Version { get; set; } = "";
    public DateTime HeldUtc { get; set; }
    /// <summary>Why it's held, in words for people (an update Windows refused).</summary>
    public string? Reason { get; set; }
    /// <summary>The drivers the package depends on, for <see cref="Fingerprint"/>.</summary>
    public List<string>? Drivers { get; set; }
    /// <summary>
    /// This PC's Windows build and those drivers when the hold began
    /// (<see cref="Platform.PcProfile.Fingerprint"/>): the hold lasts until it
    /// changes, rather than for <see cref="LibraryStore.HoldFor"/>.
    /// </summary>
    public string? Fingerprint { get; set; }
}

/// <summary>A held update as callers see it.</summary>
public sealed record HeldUpdateInfo(Version Version, string? Reason, bool UntilPcChanges);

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

    /// <param name="fingerprint">This PC's fingerprint for a list of driver names
    /// (<see cref="Platform.PcProfile.Fingerprint"/>); without it, a hold that
    /// lasts until the PC changes counts as still held.</param>
    public Version? HeldUpdate(string productId, Func<IEnumerable<string>, string>? fingerprint = null)
    {
        lock (_gate) return Held(productId, fingerprint)?.Version;
    }

    public HeldUpdateInfo? HeldUpdateDetails(string productId, Func<IEnumerable<string>, string>? fingerprint = null)
    {
        lock (_gate) return Held(productId, fingerprint);
    }

    /// <summary>
    /// Holds a version back. It only moves up; a hold with a
    /// <paramref name="fingerprint"/> (an update Windows refused for this PC)
    /// replaces a plain one (or an older fingerprint) of the same version and
    /// lasts until the fingerprint changes or a newer version comes out.
    /// </summary>
    public void HoldUpdate(string productId, Version version, string? reason = null, IEnumerable<string>? drivers = null, string? fingerprint = null)
    {
        lock (_gate)
        {
            if (Held(productId, null) is { } held && (held.Version > version || (held.Version == version && fingerprint is null))) return;
            Data.HeldUpdates[productId] = new HeldUpdate
            {
                Version = version.ToString(),
                HeldUtc = DateTime.UtcNow,
                Reason = reason,
                Drivers = fingerprint is null ? null : drivers?.ToList() ?? [],
                Fingerprint = fingerprint,
            };
            Save();
        }
    }

    private HeldUpdateInfo? Held(string productId, Func<IEnumerable<string>, string>? fingerprint)
    {
        if (!Data.HeldUpdates.TryGetValue(productId, out var hold) || !System.Version.TryParse(hold.Version, out var version)) return null;
        if (hold.Fingerprint is { } then)
        {
            // Released as soon as the drivers or Windows change.
            return fingerprint is null || fingerprint(hold.Drivers ?? []) == then ? new HeldUpdateInfo(version, hold.Reason, true) : null;
        }
        return DateTime.UtcNow - hold.HeldUtc < HoldFor ? new HeldUpdateInfo(version, hold.Reason, false) : null;
    }

    private void Save() => JsonFile.Save(paths.LibraryFile, Data, CoreJson.Default.LibraryData);
}
