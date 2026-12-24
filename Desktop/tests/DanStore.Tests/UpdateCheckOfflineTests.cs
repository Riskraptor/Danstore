using System.Net;
using DanStore.Core.Library;
using DanStore.Core.Platform;
using DanStore.Core.Settings;
using DanStore.Core.Store;

namespace DanStore.Tests;

/// <summary>An update check while the connection comes and goes: what was answered counts, and no answer is never "up to date".</summary>
public sealed class UpdateCheckOfflineTests : IDisposable
{
    private const string Terminal = "Microsoft.WindowsTerminal_8wekyb3d8bbwe";
    private readonly string _dir = Directory.CreateTempSubdirectory("danstore-offline-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); }
        catch (IOException) { }
    }

    private static InstalledApp Installed(string family) => new()
    {
        Id = family, Name = family, Version = "1.0.0.0", Architecture = "x64", Kind = InstalledKind.Package, FromStore = true,
    };

    private (UpdateChecker Checker, LibraryStore Library) Checker(Func<string, bool> answers)
    {
        var platform = new DownloadsQueueTests.FakePlatform();
        var library = new LibraryStore(new AppPaths(_dir));
        return (new UpdateChecker(new StoreService(new StoreHttp(new Catalog(answers)), platform, () => StoreMarket.UnitedStates), platform, library), library);
    }

    [Fact]
    public async Task One_app_that_gets_no_answer_doesnt_lose_the_others()
    {
        var (checker, library) = Checker(url => !url.Contains("Contoso", StringComparison.Ordinal));
        var updates = await checker.CheckAsync([Installed("Contoso.App_8wekyb3d8bbwe"), Installed(Terminal)], default);
        Assert.Equal("9N0DX20HK701", Assert.Single(updates).ProductId);
        // The one without an answer is asked for again next time, not remembered as missing from the Store.
        Assert.False(library.TryGetProductForFamily("Contoso.App_8wekyb3d8bbwe", out _));
    }

    [Fact]
    public async Task No_answer_at_all_is_a_failure_and_not_up_to_date()
    {
        var (checker, library) = Checker(_ => false);
        await Assert.ThrowsAsync<HttpRequestException>(() => checker.CheckAsync([Installed(Terminal)], default));
        Assert.Equal(default, library.FamilyMapUpdatedUtc);
    }

    [Fact]
    public async Task Without_a_connection_it_gives_up_soon_instead_of_asking_for_every_app()
    {
        var asked = new System.Collections.Concurrent.ConcurrentDictionary<string, bool>();
        var (checker, _) = Checker(url => !asked.TryAdd(url, true) && false);
        await Assert.ThrowsAsync<HttpRequestException>(() => checker.CheckAsync([.. Enumerable.Range(0, 100).Select(i => Installed($"Contoso.App{i}_8wekyb3d8bbwe"))], default));
        // Eight are asked for at a time, so a few more than three are on their way when it stops.
        Assert.InRange(asked.Count, 3, 12);
    }

    /// <summary>The Store's catalogue, which knows Windows Terminal; no answer at all to the rest.</summary>
    private sealed class Catalog(Func<string, bool> answers) : HttpMessageHandler
    {
        private static readonly string Listing = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "dcat-pfn.json"));

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            answers(request.RequestUri!.AbsoluteUri)
                ? Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Listing) })
                : Task.FromException<HttpResponseMessage>(new HttpRequestException(HttpRequestError.NameResolutionError, "No such host is known."));
    }
}
