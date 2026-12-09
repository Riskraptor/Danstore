using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.ExceptionServices;

namespace DanStore.Core.Store;

/// <summary>
/// Opens TCP connections the way a lossy network needs. Some networks drop
/// the first SYN to Microsoft's servers now and then; Windows only resends it
/// after 1, 3, 7… seconds, so one unlucky connect takes 7, 15 or 28 seconds,
/// or fails after about 21. Instead, a second attempt starts after a second
/// and a third after three (on the next address, or the same one again: the
/// loss is per packet), the first to connect is kept and the rest are closed.
/// An attempt that fails outright (no route, refused) lets the next one start
/// at once, which also covers an IPv6 address on a PC without IPv6.
/// </summary>
internal static class ConnectionRace
{
    /// <summary>When the second and third attempts start, counted from the first, if nothing has connected by then.</summary>
    internal static readonly TimeSpan[] Stagger = [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3)];

    /// <summary>The most attempts one connect makes; more only when a host has many addresses that fail outright.</summary>
    private const int MaxAttempts = 6;

    /// <summary>A <see cref="SocketsHttpHandler.ConnectCallback"/> that races connections.</summary>
    public static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken ct)
    {
        var endPoint = context.DnsEndPoint;
        var addresses = IPAddress.TryParse(endPoint.Host, out var literal)
            ? new List<IPAddress> { literal }
            : Interleave(await Dns.GetHostAddressesAsync(endPoint.Host, ct).ConfigureAwait(false));
        if (addresses.Count == 0) throw new SocketException((int)SocketError.HostNotFound);
        var attempts = Math.Max(Stagger.Length + 1, Math.Min(addresses.Count, MaxAttempts));
        var socket = await RunAsync(attempts, Stagger,
            (i, token) => ConnectSocketAsync(new IPEndPoint(addresses[i % addresses.Count], endPoint.Port), token), ct).ConfigureAwait(false);
        return new NetworkStream(socket, ownsSocket: true);
    }

    private static async Task<Socket> ConnectSocketAsync(IPEndPoint endPoint, CancellationToken ct)
    {
        var socket = new Socket(endPoint.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(endPoint, ct).ConfigureAwait(false);
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    /// <summary>
    /// The addresses in the system's order of preference, alternating
    /// between IPv6 and IPv4 so a family that doesn't work costs one attempt,
    /// not all of them.
    /// </summary>
    internal static List<IPAddress> Interleave(IReadOnlyList<IPAddress> addresses)
    {
        if (addresses.Count == 0) return [];
        var first = addresses[0].AddressFamily;
        var preferred = addresses.Where(a => a.AddressFamily == first).ToList();
        var other = addresses.Where(a => a.AddressFamily != first).ToList();
        var result = new List<IPAddress>(addresses.Count);
        for (var i = 0; i < Math.Max(preferred.Count, other.Count); i++)
        {
            if (i < preferred.Count) result.Add(preferred[i]);
            if (i < other.Count) result.Add(other[i]);
        }
        return result;
    }

    /// <summary>
    /// The race itself, apart from sockets so it can be tested. Attempt
    /// <c>i</c> starts at <c>stagger[i - 1]</c> (the first at once), or as
    /// soon as every attempt started so far has failed. The first to succeed
    /// wins; the others are cancelled, and any that connects anyway is
    /// disposed. When all fail, their errors come back together.
    /// </summary>
    internal static async Task<T> RunAsync<T>(int attempts, IReadOnlyList<TimeSpan> stagger, Func<int, CancellationToken, Task<T>> connect, CancellationToken ct)
        where T : class, IDisposable
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(attempts, 1);
        using var race = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var running = new List<Task<T>>();
        var errors = new List<Exception>();
        var clock = Stopwatch.StartNew();
        var started = 0;
        try
        {
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                var due = started == 0 || running.Count == 0 || (started <= stagger.Count && clock.Elapsed >= stagger[started - 1]);
                if (started < attempts && due)
                {
                    running.Add(Start(connect, started++, race.Token));
                    continue;
                }
                if (running.Count == 0) break;

                using var wake = CancellationTokenSource.CreateLinkedTokenSource(race.Token);
                var waits = new List<Task>(running);
                if (started < attempts && started <= stagger.Count)
                    waits.Add(Task.Delay(Max(stagger[started - 1] - clock.Elapsed, TimeSpan.Zero), wake.Token));
                else
                    waits.Add(Task.Delay(Timeout.Infinite, wake.Token)); // wakes only when the caller cancels
                var done = await Task.WhenAny(waits).ConfigureAwait(false);
                await wake.CancelAsync().ConfigureAwait(false);
                if (done is not Task<T> attempt) continue; // time for the next attempt, or cancelled

                running.Remove(attempt);
                if (attempt.IsCompletedSuccessfully) return attempt.Result;
                ct.ThrowIfCancellationRequested();
                errors.Add(attempt.Exception?.InnerException ?? new OperationCanceledException("A connection attempt was cancelled."));
            }
        }
        finally
        {
            await race.CancelAsync().ConfigureAwait(false);
            foreach (var loser in running) _ = CloseWhenDoneAsync(loser);
        }

        if (errors.Count == 1) ExceptionDispatchInfo.Throw(errors[0]);
        throw new AggregateException($"None of {errors.Count} connection attempts got through.", errors);
    }

    private static Task<T> Start<T>(Func<int, CancellationToken, Task<T>> connect, int index, CancellationToken ct)
    {
        try
        {
            return connect(index, ct);
        }
        catch (Exception ex)
        {
            return Task.FromException<T>(ex);
        }
    }

    /// <summary>A losing attempt that connects after all is closed; one that fails is simply observed.</summary>
    private static async Task CloseWhenDoneAsync<T>(Task<T> attempt) where T : IDisposable
    {
        try
        {
            (await attempt.ConfigureAwait(false)).Dispose();
        }
        catch
        {
            // It lost, so how it ended doesn't matter.
        }
    }

    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;
}
