using System.Globalization;
using DanStore.Core.Jobs;
using DanStore.Core.Library;
using DanStore.Core.Platform;

namespace DanStore.Tests;

/// <summary>The words and the motion of a progress bar.</summary>
public sealed class ProgressTests
{
    private const long MB = 1024 * 1024;

    /// <summary>Sizes follow the user's number format; these tests read them in US English.</summary>
    private static IDisposable UsEnglish()
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        return new Restore(() => CultureInfo.CurrentCulture = previous);
    }

    private sealed class Restore(Action undo) : IDisposable
    {
        public void Dispose() => undo();
    }

    [Fact]
    public void Download_progress_reads_naturally()
    {
        using var _ = UsEnglish();
        // Sizes and speeds on the same 1024 base as Windows Explorer.
        Assert.Equal("Downloading 48.0 MB of 120 MB · 12.0 MB/s · 6 s left", ProgressText.Downloading(48 * MB, 120 * MB, 12 * MB, TimeSpan.FromSeconds(6)));
        // Speed and time left only once they are known.
        Assert.Equal("Downloading 0 B of 120 MB", ProgressText.Downloading(0, 120 * MB, 0, null));
        Assert.Equal("Downloading 48.0 MB of 120 MB · 12.0 MB/s", ProgressText.Downloading(48 * MB, 120 * MB, 12 * MB, null));
        Assert.Equal("Downloading…", ProgressText.Downloading(0, 0, 0, null));
        Assert.Equal("48.0 MB of 120 MB", ProgressText.Kept(48 * MB, 120 * MB));
    }

    [Fact]
    public void Time_left_is_rounded_up_into_friendly_units()
    {
        Assert.Equal("1 s left", ProgressText.TimeLeft(TimeSpan.FromMilliseconds(200)));
        Assert.Equal("6 s left", ProgressText.TimeLeft(TimeSpan.FromSeconds(5.2)));
        Assert.Equal("59 s left", ProgressText.TimeLeft(TimeSpan.FromSeconds(59)));
        Assert.Equal("2 min left", ProgressText.TimeLeft(TimeSpan.FromSeconds(61)));
        Assert.Equal("3 min left", ProgressText.TimeLeft(TimeSpan.FromMinutes(3)));
        Assert.Equal("1 h left", ProgressText.TimeLeft(TimeSpan.FromMinutes(60)));
        Assert.Equal("1 h 5 min left", ProgressText.TimeLeft(TimeSpan.FromMinutes(64.5)));
    }

    [Fact]
    public void Install_progress_is_a_plain_percentage()
    {
        Assert.Equal("Installing 63%", ProgressText.Installing(false, 0.634));
        Assert.Equal("Updating 0%", ProgressText.Installing(true, 0));
        // 100% only once it really is done.
        Assert.Equal("Installing 99%", ProgressText.Installing(false, 0.999));
        Assert.Equal("Installing 100%", ProgressText.Installing(false, 1));
    }

    [Fact]
    public void The_overall_line_counts_apps_and_bytes()
    {
        using var _ = UsEnglish();
        Assert.Equal("Updating 5 apps · 180 MB of 420 MB · 3 min left", ProgressText.Overall("Updating", 5, 180 * MB, 420 * MB, TimeSpan.FromMinutes(2.5)));
        Assert.Equal("Updating 1 app", ProgressText.Overall("Updating", 1, 0, 0, null));
    }

    [Fact]
    public void Speed_is_smoothed_and_time_left_waits_until_it_is_steady()
    {
        var estimator = new TransferEstimator();
        const long total = 100 * MB;
        long received = 0;
        var t = 0.0;
        estimator.Add(t, received, total);
        // A burst, then a steady 4 MB/s.
        for (var i = 0; i < 4; i++)
        {
            t += 0.25;
            received += i == 0 ? 8 * MB : MB;
            estimator.Add(t, received, total);
            Assert.Null(estimator.Left);
        }
        while (t < 10)
        {
            t += 0.25;
            received += MB;
            estimator.Add(t, received, total);
        }
        Assert.InRange(estimator.BytesPerSecond, 3.6 * MB, 4.6 * MB);
        Assert.NotNull(estimator.Left);
        var expected = (total - received) / (4.0 * MB);
        Assert.InRange(estimator.Left!.Value.TotalSeconds, expected * 0.85, expected * 1.15);

        // Nothing arriving: the guess goes away rather than growing forever.
        for (var i = 0; i < 12; i++)
        {
            t += 0.25;
            estimator.Add(t, received, total);
        }
        Assert.Null(estimator.Left);
    }

    [Fact]
    public void The_bar_glides_forward_and_never_slides_back()
    {
        var smoother = new ProgressSmoother();
        var random = new Random(3);
        var target = 0.0;
        var last = 0.0;
        for (var update = 0; update < 200; update++)
        {
            target = Math.Min(1, target + random.NextDouble() * 0.02);
            smoother.SetTarget(target);
            // Uneven frames, as a busy UI thread gives.
            for (var frame = 0; frame < random.Next(0, 20); frame++)
            {
                smoother.Step(TimeSpan.FromMilliseconds(random.Next(0, 50)));
                Assert.True(smoother.Displayed >= last, $"went back from {last} to {smoother.Displayed}");
                Assert.True(smoother.Displayed <= target + 1e-9, $"overshot {target} with {smoother.Displayed}");
                last = smoother.Displayed;
            }
        }
        // It always arrives.
        for (var i = 0; i < 600 && smoother.Step(TimeSpan.FromMilliseconds(16)); i++) { }
        Assert.Equal(target, smoother.Displayed, 6);
    }

    [Fact]
    public void A_new_stage_or_reduced_motion_jumps_straight_there()
    {
        var smoother = new ProgressSmoother();
        smoother.SetTarget(0.8);
        smoother.Step(TimeSpan.FromMilliseconds(16));
        Assert.InRange(smoother.Displayed, 0.001, 0.79);

        smoother.SetTarget(0.9, instant: true);
        Assert.Equal(0.9, smoother.Displayed);
        Assert.False(smoother.IsMoving);

        // Downloading done, installing starts at 0: no slide backwards across the bar.
        smoother.SetTarget(0.05);
        Assert.Equal(0.05, smoother.Displayed);
    }

    [Fact]
    public void Update_all_starts_frameworks_then_the_smallest()
    {
        static AppUpdate Update(string title, long size, bool framework = false) =>
            new("9N" + title, title, null, null, "1.0", "2.0", size, false, new InstalledApp { Id = title, Name = title, IsFramework = framework });

        var order = UpdateOrder.Order([
            Update("Big", 900 * MB),
            Update("Unknown", 0),
            Update("Small", 2 * MB),
            Update("Runtime", 50 * MB, framework: true),
            Update("Medium", 80 * MB),
        ]);

        Assert.Equal(["Runtime", "Small", "Medium", "Big", "Unknown"], order.Select(u => u.Title));
    }
}
