namespace DanStore.Core.Sources.Catalog;

/// <summary>
/// The apps from DanStore's maker (DanStore, Dannex Download Manager,
/// Dannify), from the signed catalogue. Unlike the package managers this
/// source needs no tool: it downloads the installer itself, checks its
/// SHA-256, and installs it the way this OS does.
/// </summary>
public sealed class KavangiSource(CatalogFeed feed, IFileFetcher fetcher, IInstallerRunner installer, OsKind os, string arch, string downloadFolder) : PackageSource
{
    public const string SourceId = "kavangi";

    public override string Id => SourceId;
    public override string Name => "Kavangi apps";
    public override string About => "Free apps from the maker of DanStore: Dannex Download Manager, Dannify and DanStore itself.";
    public override SourceCapabilities Capabilities =>
        SourceCapabilities.Search | SourceCapabilities.ListInstalled | SourceCapabilities.ListUpdates | SourceCapabilities.Details |
        SourceCapabilities.Install | SourceCapabilities.Update | SourceCapabilities.Uninstall;

    /// <summary>The signed catalogue this source reads (it also holds the hand-picked apps).</summary>
    public CatalogFeed Feed => feed;

    public override bool RunsOn(OsKind kind) => true;

    public override Task<SourceStatus> DetectAsync(CancellationToken ct) => Task.FromResult(new SourceStatus { Found = true });

    /// <summary>Every app in the catalogue that has a file for this computer.</summary>
    public async Task<IReadOnlyList<PackageInfo>> AllAsync(CancellationToken ct) =>
        (await AppsForThisPcAsync(ct).ConfigureAwait(false)).Select(Info).ToList();

    public override async Task<IReadOnlyList<PackageInfo>> SearchAsync(string query, CancellationToken ct)
    {
        var words = Process.SafeText.Query(query).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var apps = await AppsForThisPcAsync(ct).ConfigureAwait(false);
        return apps.Where(a => words.All(w => Mentions(a, w))).Select(Info).ToList();
    }

    public override async Task<IReadOnlyList<PackageInfo>> ListInstalledAsync(CancellationToken ct)
    {
        var installed = new List<PackageInfo>();
        foreach (var app in await AppsForThisPcAsync(ct).ConfigureAwait(false))
        {
            if (await installer.InstalledVersionAsync(app, ct).ConfigureAwait(false) is { } version)
                installed.Add(Info(app) with { Version = version.Length > 0 ? version : null });
        }
        return installed;
    }

    public override async Task<IReadOnlyList<PackageUpdate>> ListUpdatesAsync(CancellationToken ct)
    {
        var updates = new List<PackageUpdate>();
        foreach (var app in await AppsForThisPcAsync(ct).ConfigureAwait(false))
        {
            // DanStore updates itself (signed, with its own checks), never through its own catalogue.
            if (IsDanStore(app)) continue;
            var version = await installer.InstalledVersionAsync(app, ct).ConfigureAwait(false);
            if (version is { Length: > 0 } && PackageVersion.IsNewer(app.Version, version))
                updates.Add(new PackageUpdate(Info(app), version, app.Version!));
        }
        return updates;
    }

    public override async Task<PackageDetails?> GetDetailsAsync(string id, CancellationToken ct)
    {
        var app = (await feed.GetAsync(ct).ConfigureAwait(false)).Apps.FirstOrDefault(a => string.Equals(a.Id, id, StringComparison.OrdinalIgnoreCase));
        if (app is null) return null;
        var file = Pick(app);
        return new PackageDetails
        {
            Package = Info(app),
            Description = app.Description,
            License = app.License,
            ReleaseNotes = app.ReleaseNotes,
            ReleaseNotesUrl = app.ReleaseNotesUrl,
            Screenshots = app.Screenshots,
            Tags = app.Categories,
            Size = file?.Size,
            DownloadsFrom = file is not null && Uri.TryCreate(file.Url, UriKind.Absolute, out var uri) ? uri.Host : null,
        };
    }

    public override async Task<OperationResult> RunAsync(PackageOperation operation, IProgress<OperationProgress>? progress, CancellationToken ct)
    {
        var app = (await feed.GetAsync(ct).ConfigureAwait(false)).Apps.FirstOrDefault(a => string.Equals(a.Id, operation.Package.Id, StringComparison.OrdinalIgnoreCase));
        if (app is null) return OperationResult.Failed($"{operation.DisplayName} isn't in the catalogue any more.");
        if (IsDanStore(app)) return OperationResult.Failed("DanStore keeps itself up to date: look in Settings for its updates.");
        if (operation.Kind == OperationKind.Uninstall)
        {
            progress?.Report(new OperationProgress($"Uninstalling {app.Name}…"));
            var problem = await installer.UninstallAsync(app, ct).ConfigureAwait(false);
            return problem is null ? OperationResult.Done($"{app.Name} was uninstalled.") : OperationResult.Failed(problem);
        }
        if (Pick(app) is not { } file) return OperationResult.Failed($"{app.Name} has no version for {HostOs.Name(os)} on this processor yet.");

        var path = Path.Combine(operation.DownloadFolder ?? downloadFolder, Path.GetFileName(new Uri(file.Url).LocalPath));
        progress?.Report(new OperationProgress($"Downloading {app.Name}…", 0));
        try
        {
            // Passed on at once (not queued on another thread), so "Downloading… 100%" never lands after "Installing".
            await fetcher.FetchAsync(new Uri(file.Url), path, file.Sha256, file.Size, new Now(f => progress?.Report(new OperationProgress($"Downloading {app.Name}…", f))), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return OperationResult.Failed($"{app.Name} couldn't be downloaded. Check your connection and try again.", log: ex.Message);
        }
        progress?.Report(new OperationProgress($"Installing {app.Name}…"));
        var failure = await installer.InstallAsync(path, file, app, ct).ConfigureAwait(false);
        TryDelete(path);
        if (failure is not null) return OperationResult.Failed(failure);
        return OperationResult.Done(operation.Kind == OperationKind.Update ? $"{app.Name} was updated to {app.Version}." : $"{app.Name} was installed.");
    }

    private async Task<IReadOnlyList<CatalogApp>> AppsForThisPcAsync(CancellationToken ct) =>
        (await feed.GetAsync(ct).ConfigureAwait(false)).Apps.Where(a => a.Id.Length > 0 && Pick(a) is not null).ToList();

    private CatalogInstaller? Pick(CatalogApp app) => InstallerChoice.Pick(app, os, arch, installer.CanInstall);

    private PackageInfo Info(CatalogApp app) => new()
    {
        Ref = Ref(app.Id),
        Name = app.Name,
        Version = app.Version,
        Publisher = app.Publisher,
        Summary = app.Summary,
        IconUrl = app.Icon,
        Homepage = app.Homepage,
    };

    private sealed class Now(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }

    /// <summary>The catalogue lists DanStore too, for people finding it on another computer.</summary>
    private static bool IsDanStore(CatalogApp app) => string.Equals(app.Id, "danstore", StringComparison.OrdinalIgnoreCase);

    private static bool Mentions(CatalogApp app, string word) =>
        app.Name.Contains(word, StringComparison.OrdinalIgnoreCase) || app.Id.Contains(word, StringComparison.OrdinalIgnoreCase) ||
        (app.Summary?.Contains(word, StringComparison.OrdinalIgnoreCase) ?? false) ||
        app.Categories.Any(c => c.Contains(word, StringComparison.OrdinalIgnoreCase));

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Info($"Couldn't remove {path}: {ex.Message}"); }
    }
}
