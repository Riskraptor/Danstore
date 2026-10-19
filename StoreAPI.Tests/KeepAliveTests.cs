using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using StoreAPI.Hosting;
using Xunit;

namespace StoreAPI.Tests;

public class KeepAliveTests
{
    private static Func<string, string?> Env(params (string Key, string Value)[] vars) =>
        key => vars.FirstOrDefault(v => v.Key == key).Value;

    [Fact]
    public void Turns_on_automatically_on_render()
    {
        var options = KeepAliveOptions.FromEnvironment(Env(("RENDER_EXTERNAL_URL", "https://danstore-218d.onrender.com/")));
        Assert.True(options.Enabled);
        Assert.Equal(new Uri("https://danstore-218d.onrender.com/health/live"), options.Target);
        Assert.Equal(TimeSpan.FromMinutes(10), options.Interval);
    }

    [Fact]
    public void Is_off_without_a_public_url()
    {
        Assert.False(KeepAliveOptions.FromEnvironment(Env()).Enabled);
        Assert.False(KeepAliveOptions.FromEnvironment(Env(("DANSTORE_KEEPALIVE_URL", "not a url"))).Enabled);
        Assert.False(KeepAliveOptions.FromEnvironment(Env(("DANSTORE_KEEPALIVE_URL", "ftp://example.test/health"))).Enabled);
    }

    [Fact]
    public void Can_be_turned_off_or_redirected()
    {
        Assert.False(KeepAliveOptions.FromEnvironment(Env(
            ("RENDER_EXTERNAL_URL", "https://x.onrender.com"), ("DANSTORE_KEEPALIVE", "false"))).Enabled);

        var custom = KeepAliveOptions.FromEnvironment(Env(
            ("RENDER_EXTERNAL_URL", "https://x.onrender.com"), ("DANSTORE_KEEPALIVE_URL", "https://api.example.test/health")));
        Assert.Equal(new Uri("https://api.example.test/health"), custom.Target);
    }

    [Theory]
    [InlineData("5", 5)]
    [InlineData("0", 1)]
    [InlineData("60", 14)] // never longer than Render's 15-minute idle limit
    [InlineData("soon", 10)]
    public void Keeps_the_interval_under_the_idle_limit(string value, int expectedMinutes)
    {
        var options = KeepAliveOptions.FromEnvironment(Env(("RENDER_EXTERNAL_URL", "https://x.onrender.com"), ("DANSTORE_KEEPALIVE_MINUTES", value)));
        Assert.Equal(TimeSpan.FromMinutes(expectedMinutes), options.Interval);
    }

    private sealed class RecordingHandler(HttpStatusCode status) : HttpMessageHandler
    {
        private readonly List<Uri> _requests = new();
        private readonly SemaphoreSlim _received = new(0);

        public IReadOnlyList<Uri> Requests
        {
            get { lock (_requests) return _requests.ToList(); }
        }

        /// <summary>Waits until <paramref name="count"/> requests have arrived in total.</summary>
        public async Task<bool> WaitForAsync(int count, TimeSpan timeout)
        {
            using var cts = new CancellationTokenSource(timeout);
            try
            {
                for (var seen = 0; seen < count; seen++) await _received.WaitAsync(cts.Token);
                return true;
            }
            catch (OperationCanceledException)
            {
                return false;
            }
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (_requests) _requests.Add(request.RequestUri!);
            _received.Release();
            return Task.FromResult(new HttpResponseMessage(status));
        }
    }

    [Fact]
    public async Task Pings_the_target_and_records_success()
    {
        var handler = new RecordingHandler(HttpStatusCode.OK);
        var target = new Uri("https://x.onrender.com/health/live");
        using var service = new KeepAliveService(new KeepAliveOptions(target, TimeSpan.FromMinutes(10)), NullLogger<KeepAliveService>.Instance, handler);

        Assert.True(await service.PingOnceAsync(CancellationToken.None));
        Assert.Equal(new[] { target }, handler.Requests);
        Assert.NotNull(KeepAliveService.LastSuccessUtc);
    }

    [Fact]
    public async Task Reports_a_failed_ping_without_throwing()
    {
        var handler = new RecordingHandler(HttpStatusCode.ServiceUnavailable);
        using var service = new KeepAliveService(
            new KeepAliveOptions(new Uri("https://x.onrender.com/health/live"), TimeSpan.FromMinutes(10)),
            NullLogger<KeepAliveService>.Instance, handler);
        Assert.False(await service.PingOnceAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Keeps_pinging_on_its_schedule()
    {
        var handler = new RecordingHandler(HttpStatusCode.OK);
        using var service = new KeepAliveService(
            new KeepAliveOptions(new Uri("https://x.onrender.com/health/live"), TimeSpan.FromMilliseconds(50)),
            NullLogger<KeepAliveService>.Instance, handler);

        await service.StartAsync(CancellationToken.None);
        // Wait for the pings rather than a fixed time: a busy CI runner can
        // stretch a 50ms tick well past its schedule.
        var pinged = await handler.WaitForAsync(3, TimeSpan.FromSeconds(30));
        await service.StopAsync(CancellationToken.None);

        Assert.True(pinged, $"expected several pings, got {handler.Requests.Count}");
    }
}
