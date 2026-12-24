using DanStore.Core.Downloads;
using DanStore.Core.Packages;
using DanStore.Core.Platform;
using DanStore.Core.Store;

namespace DanStore.Core.Jobs;

/// <summary>What installing an app downloads on this PC, and its full package's size.</summary>
public sealed record DownloadSizes(long ThisPc, long Full)
{
    public bool Smaller => ThisPc > 0 && ThisPc < Full;
}

/// <summary>
/// Downloading only the parts of a bundle this PC needs (see
/// <see cref="BundleSlicer"/>), with the whole bundle, checked by its
/// SHA-256, whenever anything about the parts doesn't check out.
/// </summary>
public sealed partial class InstallManager
{
    /// <summary>Reads bundles' tables of contents so only the parts this PC needs are downloaded; null downloads whole bundles.</summary>
    public BundleSlicer? Slicer { get; init; }

    /// <summary>This PC's processor, display scales and languages, for choosing a bundle's parts.</summary>
    public Func<DeviceProfile>? Device { get; init; }

    /// <summary>
    /// What to download for a Store package: its dependencies, then the
    /// package. For a bundle that can be checked, only the parts this PC
    /// needs (see <see cref="BundleSlicer"/>); otherwise the whole bundle,
    /// checked against its SHA-256 as always.
    /// </summary>
    private async Task<List<DownloadRequest>> PlanDownloadsAsync(InstallJob job, MsixSource msix, string folder, CancellationToken ct)
    {
        var requests = msix.Plan.Dependencies.Select(file => new DownloadRequest(msix.Urls[file.PackageFullName], Path.Combine(folder, file.FileName))
        {
            ExpectedSize = file.Size > 0 ? file.Size : null,
            Digest = file.Digest,
            DigestAlgorithm = file.DigestAlgorithm,
            RefreshUrl = c => _store.Fe3.GetDownloadUrlAsync(file, c),
        }).ToList();
        var main = msix.Plan.Main;
        var url = msix.Urls[main.PackageFullName];
        Func<CancellationToken, Task<Uri>> refresh = c => _store.Fe3.GetDownloadUrlAsync(main, c);

        job.Slice = job.WholeBundle ? null : await SliceAsync(msix, job.Kind, job.Title, ct).ConfigureAwait(false);
        if (job.Slice is { } slice && !slice.Parts.Any(p => requests.Any(r => string.Equals(Path.GetFileName(r.Path), p.FileName, StringComparison.OrdinalIgnoreCase))))
        {
            // Resources first and the app last: Windows gets the last file as the package, the rest alongside it.
            requests.AddRange(slice.Resources.Append(slice.Application).Select(part => new DownloadRequest(url, Path.Combine(folder, part.FileName))
            {
                Offset = part.Package.Offset,
                ExpectedSize = part.Package.Size,
                RefreshUrl = refresh,
            }));
            var others = msix.Plan.Dependencies.Sum(d => d.Size);
            var note = $"Only the parts this PC needs: {PackageNames.FormatSize(slice.Size + others)} (the whole app is {PackageNames.FormatSize(main.Size + others)})";
            Set(job, j => j.SizeNote = note);
            return requests;
        }
        job.Slice = null;
        Set(job, j => j.SizeNote = null);
        requests.Add(new DownloadRequest(url, Path.Combine(folder, main.FileName))
        {
            ExpectedSize = main.Size > 0 ? main.Size : null,
            Digest = main.Digest,
            DigestAlgorithm = main.DigestAlgorithm,
            Sha256 = msix.Plan.ExpectedSha256,
            RefreshUrl = refresh,
        });
        return requests;
    }

    /// <summary>
    /// The parts of a bundle this PC needs, from its checked table of
    /// contents; null to download the whole bundle: for "Download installer
    /// files" and "Keep installer files" (they keep the complete package),
    /// before Windows 10 2004 (which can't take resource packages alongside
    /// a package), or when anything about the bundle doesn't check out.
    /// </summary>
    private async Task<BundleSlice?> SliceAsync(MsixSource msix, JobKind kind, string title, CancellationToken ct)
    {
        var main = msix.Plan.Main;
        if (!CanSlice(kind) || !CanReadBundle(msix)) return null;
        try
        {
            if (await InstalledAsBundleAsync(msix, ct).ConfigureAwait(false))
            {
                Log.Info($"{title}: the whole bundle is needed (Windows installed this app from one, and takes its updates only as one)");
                return null;
            }
            var bundle = await ReadBundleAsync(msix, ct).ConfigureAwait(false);
            var slice = BundleSlicer.Plan(bundle, Device());
            if (slice is null)
            {
                Log.Info($"{title}: downloading the whole bundle (which of its parts this PC needs is for Windows to decide)");
                return null;
            }
            Log.Info($"{title}: downloading {slice.Parts.Count()} of the bundle's {bundle.Manifest.Packages.Count} packages, {PackageNames.FormatSize(slice.Size)} instead of {PackageNames.FormatSize(main.Size)}: {string.Join(", ", slice.Parts.Select(p => p.FileName))}");
            return slice;
        }
        catch (PackageVerificationException ex)
        {
            // Nothing is wrong with the app: its parts can't be checked one by one, so Windows checks it whole.
            Log.Info($"{title}: downloading the whole bundle, because its parts can't be checked on their own. {ex.Message}");
            return null;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            Log.Warn($"{title}: downloading the whole bundle ({Log.Causes(ex)})");
            return null;
        }
    }

    /// <summary>
    /// Whether Windows installed this app from a whole bundle. It then refuses
    /// an update made of the bundle's parts (0x80073CF3), so the whole bundle
    /// is downloaded. An app installed from parts (as DanStore does) takes
    /// updates either way, the Microsoft Store's whole bundles included.
    /// </summary>
    /// <remarks>Asked away from the UI thread: the app page measures sizes from there.</remarks>
    private Task<bool> InstalledAsBundleAsync(MsixSource msix, CancellationToken ct) =>
        PackageNames.FamilyNameOf(msix.Plan.Main.PackageFullName) is { } family
            ? Task.Run(() => _platform.IsInstalledAsBundle(family), ct)
            : Task.FromResult(false);

    /// <summary>Whether the plan's main file is a bundle whose table of contents can be read.</summary>
    private static bool CanReadBundle(MsixSource msix) =>
        msix.Plan.Main is { IsBundle: true, Size: > 0 } main && msix.Urls.ContainsKey(main.PackageFullName)
        && PackageNames.TryParseFullName(main.PackageFullName, out _, out _, out _, out _);

    /// <summary>The plan's bundle's checked table of contents, read once for the app page, the read ahead and the install.</summary>
    private Task<VerifiedBundle> ReadBundleAsync(MsixSource msix, CancellationToken ct)
    {
        var main = msix.Plan.Main;
        PackageNames.TryParseFullName(main.PackageFullName, out var name, out var version, out _, out _);
        return Slicer!.ReadAsync(msix.Urls[main.PackageFullName], main.Size, main.Digest ?? $"{main.PackageFullName}/{main.Size}", (name, version), ct);
    }

    /// <summary>
    /// Reads a bundle's table of contents as soon as its plan is known (on
    /// the app page, or when the update check finds an update), so Install or
    /// Update starts downloading its parts at once instead of reading it then.
    /// Never fails: the install reads it again if this didn't work out.
    /// </summary>
    internal async Task ReadBundleAheadAsync(InstallSource source)
    {
        if (source is not MsixSource msix || !CanSlice(JobKind.Install) || !CanReadBundle(msix)) return;
        try
        {
            if (await InstalledAsBundleAsync(msix, CancellationToken.None).ConfigureAwait(false)) return;
            await ReadBundleAsync(msix, CancellationToken.None).ConfigureAwait(false);
        }
        catch (PackageVerificationException)
        {
            // The install finds the same, and says so.
        }
        catch (Exception ex)
        {
            Log.Info($"{msix.Title}: couldn't read the bundle's table of contents ahead of time ({Log.Causes(ex)}); installing reads it again");
        }
    }

    /// <summary>Whether a job of this kind may download parts of bundles at all on this PC with these settings.</summary>
    [System.Diagnostics.CodeAnalysis.MemberNotNullWhen(true, nameof(Slicer), nameof(Device))]
    private bool CanSlice(JobKind kind) =>
        Slicer is not null && Device is not null && kind != JobKind.Download && !_settings().KeepInstallers
        && _platform.OsVersion >= new Version(10, 0, 19041);

    /// <summary>Checks every downloaded part completely; null when all are good, else what went wrong.</summary>
    private async Task<string?> CheckSliceAsync(InstallJob job, BundleSlice slice, string folder, CancellationToken ct)
    {
        Set(job, j =>
        {
            j.State = JobState.Verifying;
            j.ProgressKnown = false;
            j.BytesPerSecond = 0;
            j.StatusText = "Checking the downloaded files…";
        });
        try
        {
            await Task.Run(() =>
            {
                foreach (var part in slice.Parts) Slicer!.VerifyPackage(Path.Combine(folder, part.FileName), part.Package, slice.Bundle.Manifest.Identity, ct);
            }, ct).ConfigureAwait(false);
            return null;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            return $"{ex.GetType().Name}: {ex.Message}";
        }
    }

    /// <summary>Downloading parts of the bundle didn't work out: remove them and download the whole bundle instead.</summary>
    private async Task<List<string>> DownloadWholeBundleAsync(InstallJob job, InstallSource source, string folder, string why, CancellationToken ct)
    {
        Log.Warn($"{job.Title}: downloading the whole bundle instead of the parts for this PC ({why})");
        foreach (var part in job.Slice?.Parts ?? [])
        {
            var path = Path.Combine(folder, part.FileName);
            try { File.Delete(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            Downloader.DiscardPartial(path);
        }
        job.Slice = null;
        job.WholeBundle = true;
        return await DownloadAsync(job, source, folder, ct).ConfigureAwait(false);
    }

    /// <summary>A failed install of a bundle's parts that the whole bundle might not have: a package Windows rejects or can't place.</summary>
    private static bool SliceMayBeTheCause(InstallFailedException ex) =>
        ex.Remedy is Remedy.Redownload or Remedy.AllFrameworks
        || ex.Code is null
        || ex.Code is unchecked((int)0x80073CF9) or unchecked((int)0x80073CF3) or unchecked((int)0x80073CFD) or unchecked((int)0x80073D10);

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime At, DownloadSizes Sizes)> _measured = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// How much installing a Store app downloads on this PC, and how big its
    /// full package is, to show before anything is downloaded. Null for apps
    /// with a classic installer, and when it can't be worked out.
    /// </summary>
    public async Task<DownloadSizes?> MeasureAsync(string productId, CancellationToken ct)
    {
        // Nothing to work out when every download is the whole package anyway.
        if (!CanSlice(JobKind.Install) || StoreIds.IsWin32ProductId(productId)) return null;
        if (_measured.TryGetValue(productId, out var known) && DateTime.UtcNow - known.At < TimeSpan.FromMinutes(30)) return known.Sizes;
        // The same plan Install uses: found ahead of time for the app page, or being found now, not a second search.
        var settings = _settings();
        var plan = await Plans.GetAsync(PlanKey(productId, settings), c => ResolveLimitedAsync(productId, settings.PreferUserScope, c), ct).ConfigureAwait(false);
        if (plan.Source is not MsixSource { DownloadSize: > 0 } msix) return null;
        var slice = await SliceAsync(msix, JobKind.Install, msix.Title, ct).ConfigureAwait(false);
        var others = msix.Plan.Dependencies.Sum(d => d.Size);
        var sizes = new DownloadSizes(slice is null ? msix.DownloadSize : slice.Size + others, msix.DownloadSize);
        _measured[productId] = (DateTime.UtcNow, sizes);
        return sizes;
    }
}
