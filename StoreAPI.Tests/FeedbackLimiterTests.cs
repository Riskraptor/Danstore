using Microsoft.Extensions.Time.Testing;
using StoreAPI.Feedback;
using Xunit;

namespace StoreAPI.Tests;

public class FeedbackLimiterTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 10, 8, 0, 0, TimeSpan.Zero));

    private FeedbackLimiter Make() => new(_time);

    [Fact]
    public void Sixth_report_in_an_hour_is_refused_with_retry_after()
    {
        var limiter = Make();
        for (var i = 0; i < 5; i++)
        {
            Assert.True(limiter.TryAcquire("a", out _));
            _time.Advance(TimeSpan.FromMinutes(1));
        }
        Assert.False(limiter.TryAcquire("a", out var retry));
        Assert.Equal(TimeSpan.FromMinutes(55), retry);
        Assert.True(limiter.TryAcquire("b", out _));
    }

    [Fact]
    public void Limits_reset_after_an_hour()
    {
        var limiter = Make();
        for (var i = 0; i < 5; i++) Assert.True(limiter.TryAcquire("a", out _));
        Assert.False(limiter.TryAcquire("a", out _));
        _time.Advance(TimeSpan.FromHours(1));
        Assert.True(limiter.TryAcquire("a", out _));
    }

    [Fact]
    public void Twenty_first_in_a_day_is_refused()
    {
        var limiter = Make();
        for (var hour = 0; hour < 5; hour++)
        {
            for (var i = 0; i < 4; i++) Assert.True(limiter.TryAcquire("a", out _));
            _time.Advance(TimeSpan.FromMinutes(61));
        }
        Assert.False(limiter.TryAcquire("a", out var retry));
        Assert.True(retry > TimeSpan.FromHours(10));
    }

    [Fact]
    public void Global_300_per_day()
    {
        var limiter = Make();
        for (var i = 0; i < 300; i++) Assert.True(limiter.TryAcquire("client-" + i, out _));
        Assert.False(limiter.TryAcquire("someone-new", out var retry));
        Assert.Equal(TimeSpan.FromHours(24), retry);
        _time.Advance(TimeSpan.FromHours(24));
        Assert.True(limiter.TryAcquire("someone-new", out _));
    }

    [Fact]
    public void Same_report_id_is_seen()
    {
        var limiter = Make();
        Assert.False(limiter.SeenRecently("id-1"));
        Assert.True(limiter.SeenRecently("id-1"));
        limiter.Forget("id-1");
        Assert.False(limiter.SeenRecently("id-1"));
        _time.Advance(TimeSpan.FromHours(25));
        Assert.False(limiter.SeenRecently("id-1"));
    }

    [Fact]
    public void Only_the_last_1000_ids_are_remembered()
    {
        var limiter = Make();
        for (var i = 0; i < 1001; i++) limiter.SeenRecently("id-" + i);
        Assert.False(limiter.SeenRecently("id-0"));
        Assert.True(limiter.SeenRecently("id-1000"));
    }

    [Fact]
    public void Released_counts_are_given_back()
    {
        var limiter = Make();
        for (var i = 0; i < 5; i++) Assert.True(limiter.TryAcquire("a", out _));
        limiter.Release("a");
        Assert.True(limiter.TryAcquire("a", out _));
        Assert.False(limiter.TryAcquire("a", out _));
        for (var i = 0; i < 295; i++) Assert.True(limiter.TryAcquire("c" + i, out _));
        Assert.False(limiter.TryAcquire("late", out _));
        limiter.Release("c0");
        Assert.True(limiter.TryAcquire("late", out _));
    }
}
