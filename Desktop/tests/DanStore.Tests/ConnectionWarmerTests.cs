using System.Collections.Concurrent;
using DanStore.Core.Store;
using Xunit;

namespace DanStore.Tests;

public sealed class ConnectionWarmerTests
{
    [Fact]
    public async Task Each_host_is_opened_once_however_many_links_point_there()
    {
        var opened = new ConcurrentQueue<string>();
        var warmer = new ConnectionWarmer((origin, _) => { opened.Enqueue(origin.AbsoluteUri); return Task.CompletedTask; }, TimeSpan.FromHours(1));

        await warmer.WarmAsync([
            new Uri("http://cdn.example.test/files/a.msix?sig=1"),
            new Uri("http://CDN.example.test/files/b.msix"),
            new Uri("https://store.example.test/v7.0/products"),
            new Uri("ftp://elsewhere.example.test/"),
        ], CancellationToken.None);

        Assert.Equal(["http://cdn.example.test/", "https://store.example.test/"], opened.Order());
    }

    [Fact]
    public async Task A_host_opened_lately_isnt_asked_again()
    {
        var count = 0;
        var warmer = new ConnectionWarmer((_, _) => { Interlocked.Increment(ref count); return Task.CompletedTask; }, TimeSpan.FromHours(1));
        Uri[] hosts = [new("https://store.example.test/")];

        await warmer.WarmAsync(hosts, CancellationToken.None);
        await warmer.WarmAsync(hosts, CancellationToken.None);
        await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => warmer.WarmAsync(hosts, CancellationToken.None)));

        Assert.Equal(1, count);
    }

    [Fact]
    public async Task Once_the_interval_has_passed_the_host_is_opened_again()
    {
        var count = 0;
        var warmer = new ConnectionWarmer((_, _) => { Interlocked.Increment(ref count); return Task.CompletedTask; }, TimeSpan.Zero);
        Uri[] hosts = [new("https://store.example.test/")];

        await warmer.WarmAsync(hosts, CancellationToken.None);
        await warmer.WarmAsync(hosts, CancellationToken.None);

        Assert.Equal(2, count);
    }

    [Fact]
    public async Task A_failure_never_throws_and_the_next_call_tries_again()
    {
        var tries = 0;
        var warmer = new ConnectionWarmer((_, _) =>
        {
            if (Interlocked.Increment(ref tries) == 1) throw new HttpRequestException("no route to host");
            return Task.CompletedTask;
        }, TimeSpan.FromHours(1));
        Uri[] hosts = [new("https://store.example.test/")];

        await warmer.WarmAsync(hosts, CancellationToken.None);
        await warmer.WarmAsync(hosts, CancellationToken.None);
        await warmer.WarmAsync(hosts, CancellationToken.None);

        Assert.Equal(2, tries);
    }
}
