namespace DanStore.Core.Jobs;

/// <summary>
/// Turns "how many bytes so far" samples into a steady speed and an honest
/// time left. The speed is a moving average (recent seconds count most), so
/// it doesn't flicker with every burst; the time left stays hidden until a
/// few seconds of downloading agree on it, and hides again while nothing
/// arrives.
/// </summary>
public sealed class TransferEstimator
{
    /// <summary>A rate measured this long ago counts half as much as one measured now.</summary>
    public static readonly TimeSpan HalfLife = TimeSpan.FromSeconds(2);

    /// <summary>How long bytes must have been arriving before a time left is shown.</summary>
    public static readonly TimeSpan Warmup = TimeSpan.FromSeconds(3);

    /// <summary>After this long with nothing arriving, the time left is hidden.</summary>
    public static readonly TimeSpan Quiet = TimeSpan.FromSeconds(2);

    /// <summary>Recent estimates may differ by this much (largest over smallest) and still count as agreeing.</summary>
    private const double Agreement = 1.35;
    private const int Window = 6;

    private readonly Queue<double> _recent = new();
    private double? _lastTime;
    private long _lastBytes;
    private double _startTime;
    private long _startBytes;
    private double? _firstByteTime;
    private double? _lastByteTime;
    private bool _stable;

    /// <summary>The smoothed speed, in bytes per second.</summary>
    public double BytesPerSecond { get; private set; }

    /// <summary>How long the rest should take, or null while that isn't known well enough to show.</summary>
    public TimeSpan? Left { get; private set; }

    /// <summary>Adds a sample: <paramref name="received"/> of <paramref name="total"/> bytes at <paramref name="seconds"/> (any steady clock).</summary>
    public void Add(double seconds, long received, long total)
    {
        if (_lastTime is not { } lastTime)
        {
            _lastTime = _startTime = seconds;
            _lastBytes = _startBytes = received;
            return;
        }
        var elapsed = seconds - lastTime;
        // Too close together to measure anything but noise.
        if (elapsed < 0.1) return;

        var rate = Math.Max(0, (received - _lastBytes) / elapsed);
        if (received > _lastBytes)
        {
            _firstByteTime ??= lastTime;
            _lastByteTime = seconds;
        }
        if (seconds - _startTime < HalfLife.TotalSeconds)
        {
            // Too soon for a moving average: the first burst would weigh on it for long. The plain average so far it is.
            BytesPerSecond = Math.Max(0, (received - _startBytes) / (seconds - _startTime));
        }
        else
        {
            var weight = 1 - Math.Pow(0.5, elapsed / HalfLife.TotalSeconds);
            BytesPerSecond += weight * (rate - BytesPerSecond);
        }
        if (BytesPerSecond < 1) BytesPerSecond = 0;
        _lastTime = seconds;
        _lastBytes = received;

        if (total <= 0 || BytesPerSecond <= 0 || _lastByteTime is not { } lastByte || seconds - lastByte > Quiet.TotalSeconds)
        {
            // Nothing arriving: no guess until it picks up again.
            Hide();
            return;
        }
        var estimate = Math.Max(0, total - received) / Math.Max(1, BytesPerSecond);
        _recent.Enqueue(estimate);
        while (_recent.Count > Window) _recent.Dequeue();

        if (!_stable)
        {
            var warm = _firstByteTime is { } first && seconds - first >= Warmup.TotalSeconds;
            var min = _recent.Min();
            var max = _recent.Max();
            _stable = warm && _recent.Count >= 3 && (max <= 2 || max <= Agreement * Math.Max(min, 0.001));
        }
        Left = _stable ? TimeSpan.FromSeconds(estimate) : null;
    }

    /// <summary>Starts over (after a pause, or when the network went away).</summary>
    public void Reset()
    {
        _lastTime = null;
        _lastByteTime = null;
        BytesPerSecond = 0;
        Hide();
    }

    private void Hide()
    {
        _stable = false;
        _recent.Clear();
        _firstByteTime = null;
        Left = null;
    }
}
