using DanStore.Core.Platform;
using DanStore.Core.Store;

namespace DanStore.Core.Library;

/// <summary>An installed app with a newer version in the Store.</summary>
public sealed record AppUpdate(
    string ProductId,
    string Title,
    string? Publisher,
    string? IconUrl,
    string? InstalledVersion,
    string NewVersion,
    long DownloadSize,
    bool IsWin32,
    InstalledApp Installed)
{
    /// <summary>
    /// The version this update installs: <paramref name="planned"/>, the one
    /// Windows Update offers this PC (from the plan found ahead of time), when
    /// it is newer than what's installed; else the Store listing's. The
    /// listing can be ahead of what this PC is offered: Feedback Hub was
    /// listed at 2.2609.102.0 while this PC was given 1.2608.17301.0.
    /// </summary>
    public string VersionWith(string? planned) =>
        System.Version.TryParse(planned, out var plan) && (!System.Version.TryParse(InstalledVersion, out var installed) || plan > installed)
            ? planned!
            : NewVersion;
}

/// <summary>
/// An installed app with a newer version in the Store that DanStore doesn't
/// offer, and why: it needs a driver or Windows version this PC lacks, or
/// Windows refused it here before.
/// </summary>
public sealed record BlockedUpdate(string ProductId, string Title, string? InstalledVersion, string NewVersion, string Note);

/// <summary>
/// Finds updates for everything installed, not only what DanStore
/// installed: each Store-signed package is matched to its listing by family
/// name (cached, since that mapping never changes) and compared with the
/// newest version for its architecture. Classic apps DanStore installed are
/// compared with their Store manifest.
/// </summary>
public sealed class UpdateChecker(StoreService store, IPlatform platform, LibraryStore library)
{
    private static readonly TimeSpan MissingListingRecheck = TimeSpan.FromDays(7);

    /// <summary>Lookups without an answer (each already tried three times) before the others aren't tried at all.</summary>
    private const int GiveUpAfter = 3;
    private IReadOnlyDictionary<string, BlockedUpdate> _blocked = new Dictionary<string, BlockedUpdate>();

    /// <summary>Newer versions the last check found but didn't offer, by product ID.</summary>
    public IReadOnlyDictionary<string, BlockedUpdate> Blocked => _blocked;

    public async Task<IReadOnlyList<AppUpdate>> CheckAsync(IReadOnlyList<InstalledApp> installed, CancellationToken ct)
    {
        var packages = installed.Where(a => a.Kind == InstalledKind.Package && a.FromStore && a.PackageFamilyName is not null).ToList();
        var updates = new List<AppUpdate>();
        var blocked = new Dictionary<string, BlockedUpdate>(StringComparer.OrdinalIgnoreCase);
        var pc = PcProfile.Of(platform);

        // 1. Package family → product ID, looking up only what isn't cached.
        var unknown = packages.Where(p => !library.TryGetProductForFamily(p.PackageFamilyName!, out var id)
                                          || (id.Length == 0 && DateTime.UtcNow - library.FamilyMapUpdatedUtc > MissingListingRecheck))
            .Select(p => p.PackageFamilyName!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        Exception? noAnswer = null;
        var unanswered = 0;
        if (unknown.Count > 0)
        {
            var found = new System.Collections.Concurrent.ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            await Parallel.ForEachAsync(unknown, new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = ct }, async (family, token) =>
            {
                // The connection is down, not one app's lookup: the rest are asked next time.
                if (Volatile.Read(ref unanswered) >= GiveUpAfter) return;
                try
                {
                    var product = await store.Catalog.LookupByFamilyNameAsync(family, store.Market, token).ConfigureAwait(false);
                    found[family] = product?.ProductId ?? "";
                }
                catch (Exception ex) when (ex is StoreServiceException or HttpRequestException || (ex is OperationCanceledException && !token.IsCancellationRequested))
                {
                    // One app's lookup, or a connection that dropped for a moment: the other apps' answers still count.
                    Log.Warn($"Lookup of {family} failed: {Log.Causes(ex)}");
                    noAnswer = ex;
                    Interlocked.Increment(ref unanswered);
                }
            }).ConfigureAwait(false);
            if (!found.IsEmpty) library.SetProductsForFamilies(found);
        }

        // 2. Current catalog data for all of them, twenty per request.
        var byProduct = new Dictionary<string, List<InstalledApp>>(StringComparer.OrdinalIgnoreCase);
        foreach (var package in packages)
        {
            if (!library.TryGetProductForFamily(package.PackageFamilyName!, out var id) || id.Length == 0) continue;
            if (!byProduct.TryGetValue(id, out var list)) byProduct[id] = list = [];
            list.Add(package);
        }
        // Nothing to compare because the Store didn't answer isn't the same as being up to date.
        if (byProduct.Count == 0 && noAnswer is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(noAnswer);
        var products = byProduct.Count == 0 ? [] : await store.Catalog.GetProductsAsync(byProduct.Keys, store.Market, ct).ConfigureAwait(false);
        library.SetIcons(products.Where(p => p.IconUrl is not null).Select(p => new KeyValuePair<string, string>(p.ProductId, p.IconUrl!)));
        foreach (var product in products)
        {
            if (!byProduct.TryGetValue(product.ProductId, out var apps)) continue;
            if (NewestInstalled(apps, platform.SystemArchitecture) is { } app && Compare(product, app, pc, blocked) is { } update) updates.Add(update);
        }

        // 3. Classic apps DanStore installed.
        var programs = installed.Where(a => a.Kind == InstalledKind.Program).ToList();
        foreach (var entry in library.Apps.Where(e => e.IsWin32))
        {
            var program = MatchProgram(entry, programs);
            if (program is null) continue;
            try
            {
                var manifest = await store.Storefront.GetManifestAsync(entry.ProductId, store.Market, ct).ConfigureAwait(false);
                if (manifest?.Version is { } latest && IsNewer(latest, program.Version ?? entry.Version))
                {
                    updates.Add(new AppUpdate(entry.ProductId, entry.Title, entry.Publisher, entry.IconUrl, program.Version ?? entry.Version, latest, 0, true, program));
                }
            }
            catch (StoreServiceException ex)
            {
                Log.Warn($"Update check of {entry.Title} failed: {Log.Causes(ex)}");
            }
        }

        _blocked = blocked;
        return updates.OrderBy(u => u.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>
    /// The update to offer for one installed package: the newest version this
    /// PC can install (its drivers, Windows build and device family), when
    /// that's newer than what's installed and not held. A newer version that
    /// can't install here goes into <paramref name="blocked"/> with the reason.
    /// </summary>
    internal AppUpdate? Compare(CatalogProduct product, InstalledApp app, PcProfile? pc = null, IDictionary<string, BlockedUpdate>? blocked = null)
    {
        if (product.IsPaid && product.WuCategoryId is null) return null;
        if (!Version.TryParse(app.Version, out var current)) return null;
        pc ??= PcProfile.Of(platform);
        var arch = app.Architecture is null or "neutral" ? null : app.Architecture;
        var runnable = arch is null ? PackageNames.RunnableArchitectures(platform.SystemArchitecture) : [arch];
        var (latest, newer, why) = Applicability.Pick(product, runnable, pc);
        var latestVersion = latest?.VersionFor(runnable);
        var newerVersion = newer?.VersionFor(runnable);
        if (blocked is not null && newerVersion is not null && Applicability.Note(latestVersion, newerVersion, why, current) is { } note)
            blocked[product.ProductId] = new BlockedUpdate(product.ProductId, product.Title, app.Version, newerVersion.ToString(), note);
        if (latest is null || latestVersion is null || latestVersion <= current) return null;
        if (library.HeldUpdateDetails(product.ProductId, pc.Fingerprint) is { } held && latestVersion <= held.Version)
        {
            if (blocked is not null && held.Reason is { } reason)
            {
                blocked[product.ProductId] = new BlockedUpdate(product.ProductId, product.Title, app.Version, latestVersion.ToString(),
                    $"The update to {latestVersion} didn't install. {reason} DanStore offers it again when your drivers or Windows change, or a newer version comes out.");
            }
            return null;
        }
        var entry = library.Find(product.ProductId);
        return new AppUpdate(product.ProductId, product.Title, product.Publisher ?? app.Publisher, entry?.IconUrl ?? product.IconUrl,
            app.Version, latestVersion.ToString(), latest.DownloadSize, false, app);
    }

    /// <summary>
    /// The installed copy of an app an update is measured against: the newest
    /// for this PC's own architecture (or neutral), else the newest of any.
    /// Windows keeps older versions of a framework next to the newest while
    /// apps still use them, and those older copies aren't out of date.
    /// </summary>
    internal static InstalledApp? NewestInstalled(IReadOnlyList<InstalledApp> copies, string systemArchitecture)
    {
        var native = copies.Where(a => a.Architecture is null
            || string.Equals(a.Architecture, "neutral", StringComparison.OrdinalIgnoreCase)
            || string.Equals(a.Architecture, systemArchitecture, StringComparison.OrdinalIgnoreCase)).ToList();
        return (native.Count > 0 ? native : copies).MaxBy(a => Version.TryParse(a.Version, out var v) ? v : new Version(0, 0));
    }

    public static InstalledApp? MatchProgram(LibraryEntry entry, IReadOnlyList<InstalledApp> programs) =>
        programs.FirstOrDefault(p => p.ProductCode is { } code && entry.ProductCodes.Contains(code, StringComparer.OrdinalIgnoreCase))
        ?? programs.FirstOrDefault(p => entry.DisplayNames.Contains(p.Name, StringComparer.OrdinalIgnoreCase))
        ?? programs.FirstOrDefault(p => string.Equals(p.Name, entry.Title, StringComparison.OrdinalIgnoreCase));

    /// <summary>Compares dotted versions leniently ("1.2" vs "1.2.0.5", "v2.0-beta").</summary>
    public static bool IsNewer(string latest, string? current)
    {
        if (string.IsNullOrWhiteSpace(current)) return false;
        var a = Parts(latest);
        var b = Parts(current);
        if (a.Count == 0 || b.Count == 0) return false;
        for (var i = 0; i < Math.Max(a.Count, b.Count); i++)
        {
            var x = i < a.Count ? a[i] : 0;
            var y = i < b.Count ? b[i] : 0;
            if (x != y) return x > y;
        }
        return false;
    }

    private static List<long> Parts(string version)
    {
        var list = new List<long>();
        foreach (var piece in version.TrimStart('v', 'V').Split('.', '-', '+', ' ', '_'))
        {
            var digits = new string(piece.TakeWhile(char.IsDigit).ToArray());
            if (digits.Length == 0) break;
            list.Add(long.TryParse(digits, out var n) ? n : 0);
        }
        return list;
    }
}
