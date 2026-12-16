using DanStore.Core.Downloads;

namespace DanStore.Core.Sources.Catalog;

/// <summary>Catalogue downloads through DanStore's own downloader: several connections, resuming, and the SHA-256 check.</summary>
public sealed class DownloaderFetcher(Downloader downloader) : IFileFetcher
{
    public Task FetchAsync(Uri url, string path, string sha256, long size, IProgress<double>? progress, CancellationToken ct)
    {
        var request = new DownloadRequest(url, path) { Sha256 = sha256.ToLowerInvariant(), ExpectedSize = size > 0 ? size : null };
        var bytes = progress is null ? null : new Progress<DownloadProgress>(p => progress.Report(p.Total > 0 ? (double)p.Received / p.Total : 0));
        return downloader.DownloadAsync(request, bytes, ct);
    }
}
