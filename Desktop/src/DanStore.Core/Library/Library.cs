using System.Diagnostics;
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

/// <summary>
/// Access to library.json, safe from several threads and from several copies
/// of DanStore: the window in the tray and "danstore install" in a terminal
/// both write it. Each change starts from what the file says now. Otherwise
/// the window would put its own older list back, and DanStore would forget
/// what the other copy had just installed.
/// </summary>
public sealed class LibraryStore(AppPaths paths)
{
    private readonly object _gate = new();
    private LibraryData? _data;

    private (DateTime WrittenUtc, long Length) _read;
    private long _looked;

    /// <summary>How often the file is looked at for another copy's changes: a page of apps asks hundreds of times over.</summary>
    internal TimeSpan LookEvery { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>The library, read again when another copy of DanStore has written the file.</summary>
    private LibraryData Data
    {
        get
        {
            if (_data is not null && Stopwatch.GetElapsedTime(_looked) < LookEvery) return _data;
            _looked = Stopwatch.GetTimestamp();
            var now = OnDisk();
            if (_data is null || now != _read)
            {
                _data = JsonFile.Load(paths.LibraryFile, CoreJson.Default.LibraryData, () => _data ?? new LibraryData());
                _read = now;
            }
            return _data;
        }
    }

    private (DateTime, long) OnDisk()
    {
        try
        {
            var file = new FileInfo(paths.LibraryFile);
            return file.Exists ? (file.LastWriteTimeUtc, file.Length) : default;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return _read;
        }
    }

    /// <summary>Changes the library and saves it, with no other copy of DanStore writing in between; <paramref name="change"/> says whether there was anything to change.</summary>
    private void Change(Func<LibraryData, bool> change)
    {
        lock (_gate)
        {
            using var turn = JsonFile.TakeTurn(paths.LibraryFile);
            _looked = 0;
            var data = Data;
            if (!change(data)) return;
            JsonFile.Save(paths.LibraryFile, data, CoreJson.Default.LibraryData);
            _read = OnDisk();
        }
    }

    public IReadOnlyList<LibraryEntry> Apps
    {
        get { lock (_gate) return Data.Apps.ToList(); }
    }

    public LibraryEntry? Find(string productId)
    {
        lock (_gate) return Data.Apps.FirstOrDefault(a => a.ProductId.Equals(productId, StringComparison.OrdinalIgnoreCase));
    }

    public void Record(LibraryEntry entry) => Change(data =>
    {
        data.Apps.RemoveAll(a => a.ProductId.Equals(entry.ProductId, StringComparison.OrdinalIgnoreCase));
        data.Apps.Add(entry);
        if (entry.PackageFamilyName is { } pfn) data.FamilyToProduct[pfn] = entry.ProductId;
        return true;
    });

    public void Forget(string productId) =>
        Change(data => data.Apps.RemoveAll(a => a.ProductId.Equals(productId, StringComparison.OrdinalIgnoreCase)) > 0);

    public DateTime FamilyMapUpdatedUtc
    {
        get { lock (_gate) return Data.FamilyMapUpdatedUtc; }
    }

    public bool TryGetProductForFamily(string familyName, out string productId)
    {
        lock (_gate) return Data.FamilyToProduct.TryGetValue(familyName, out productId!);
    }

    public void SetProductsForFamilies(IEnumerable<KeyValuePair<string, string>> map) => Change(data =>
    {
        foreach (var (family, product) in map) data.FamilyToProduct[family] = product;
        data.FamilyMapUpdatedUtc = DateTime.UtcNow;
        return true;
    });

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

    public void SetIcons(IEnumerable<KeyValuePair<string, string>> icons) => Change(data =>
    {
        foreach (var (product, icon) in icons) data.ProductIcons[product] = icon;
        return true;
    });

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
    public void HoldUpdate(string productId, Version version, string? reason = null, IEnumerable<string>? drivers = null, string? fingerprint = null) => Change(data =>
    {
        if (Held(productId, null) is { } held && (held.Version > version || (held.Version == version && fingerprint is null))) return false;
        data.HeldUpdates[productId] = new HeldUpdate
        {
            Version = version.ToString(),
            HeldUtc = DateTime.UtcNow,
            Reason = reason,
            Drivers = fingerprint is null ? null : drivers?.ToList() ?? [],
            Fingerprint = fingerprint,
        };
        return true;
    });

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
}
