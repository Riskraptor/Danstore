namespace DanStore.UiTests;

/// <summary>
/// A clock that moves only when a test moves it. Its timers never go off by
/// themselves: a test does what they would (a flush, say) when it wants.
/// </summary>
internal sealed class PretendClock : TimeProvider
{
    public DateTimeOffset Now { get; set; } = new(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => Now;

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) => new StillTimer();

    private sealed class StillTimer : ITimer
    {
        public bool Change(TimeSpan dueTime, TimeSpan period) => true;
        public void Dispose() { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
