namespace DanStore.Core.Jobs;

/// <summary>
/// What a progress bar shows between two updates: it glides toward the
/// latest value frame by frame instead of jumping every quarter second, and
/// never slides backwards. A lower value means a new stage (installing after
/// downloading), so the bar goes straight there; with reduced motion it
/// always goes straight there.
/// </summary>
public sealed class ProgressSmoother
{
    /// <summary>How quickly the bar catches up: about two thirds of the way in this time.</summary>
    public static readonly TimeSpan CatchUp = TimeSpan.FromMilliseconds(220);

    /// <summary>The slowest the bar moves while behind, in fractions per second, so it always arrives.</summary>
    private const double MinSpeed = 0.08;

    public double Displayed { get; private set; }
    public double Target { get; private set; }

    /// <summary>True while the bar is still catching up.</summary>
    public bool IsMoving => Displayed < Target;

    /// <summary>Sets the value to show; the bar moves there over the next frames, or at once when <paramref name="instant"/> or lower.</summary>
    public void SetTarget(double value, bool instant = false)
    {
        Target = double.IsNaN(value) ? 0 : Math.Clamp(value, 0, 1);
        if (instant || Target < Displayed) Displayed = Target;
    }

    /// <summary>Moves one frame on; returns true while it still has further to go.</summary>
    public bool Step(TimeSpan elapsed)
    {
        if (Displayed >= Target)
        {
            Displayed = Target;
            return false;
        }
        var seconds = Math.Clamp(elapsed.TotalSeconds, 0, 0.25);
        var gap = Target - Displayed;
        var move = Math.Max(gap * (1 - Math.Exp(-seconds / CatchUp.TotalSeconds)), MinSpeed * seconds);
        Displayed = gap - move < 0.0005 ? Target : Displayed + move;
        return Displayed < Target;
    }
}
