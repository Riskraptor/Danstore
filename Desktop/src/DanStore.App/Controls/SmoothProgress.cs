using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using DanStore.Core.Jobs;

namespace DanStore.App.Controls;

/// <summary>
/// Makes a progress bar (or <see cref="ProgressRing"/>) glide to each new value
/// at the screen's frame rate instead of jumping every few updates, and never
/// slide backwards: <c>ctl:SmoothProgress.Value="{Binding Job.Progress}"</c> in
/// place of <c>Value</c>, for a bar from 0 to 1 (or any Minimum/Maximum).
/// A lower value means a new stage and is shown at once; so is every value
/// while <see cref="ReduceMotion"/> is on, or while the bar isn't on screen.
/// </summary>
public static class SmoothProgress
{
    public static readonly AttachedProperty<double> ValueProperty =
        AvaloniaProperty.RegisterAttached<Control, double>("Value", typeof(SmoothProgress));

    private static readonly AttachedProperty<Glide?> GlideProperty =
        AvaloniaProperty.RegisterAttached<Control, Glide?>("Glide", typeof(SmoothProgress));

    static SmoothProgress()
    {
        ValueProperty.Changed.AddClassHandler<Control>((control, e) => OnValueChanged(control, e.GetNewValue<double>()));
    }

    /// <summary>When on, bars jump straight to each value with no motion.</summary>
    public static bool ReduceMotion { get; set; }

    public static double GetValue(Control control) => control.GetValue(ValueProperty);

    public static void SetValue(Control control, double value) => control.SetValue(ValueProperty, value);

    private static void OnValueChanged(Control control, double value)
    {
        var glide = control.GetValue(GlideProperty);
        if (glide is null)
        {
            glide = new Glide(control);
            control.SetValue(GlideProperty, glide);
        }
        glide.MoveTo(value);
    }

    private sealed class Glide(Control control)
    {
        private readonly ProgressSmoother _smoother = new();
        private TimeSpan? _lastFrame;
        private bool _frameRequested;

        public void MoveTo(double value)
        {
            var topLevel = TopLevel.GetTopLevel(control);
            _smoother.SetTarget(value, instant: ReduceMotion || topLevel is null || !control.IsEffectivelyVisible);
            Show();
            if (_smoother.IsMoving && !_frameRequested && topLevel is not null)
            {
                _frameRequested = true;
                _lastFrame = null;
                topLevel.RequestAnimationFrame(OnFrame);
            }
        }

        private void OnFrame(TimeSpan time)
        {
            _frameRequested = false;
            // The first frame has no previous one to measure from: count it as one 60 Hz frame.
            var elapsed = _lastFrame is { } last ? time - last : TimeSpan.FromSeconds(1 / 60.0);
            _lastFrame = time;
            var topLevel = TopLevel.GetTopLevel(control);
            if (ReduceMotion || topLevel is null)
            {
                _smoother.SetTarget(_smoother.Target, instant: true);
                Show();
                return;
            }
            var moving = _smoother.Step(elapsed);
            Show();
            if (moving)
            {
                _frameRequested = true;
                topLevel.RequestAnimationFrame(OnFrame);
            }
        }

        private void Show()
        {
            var shown = _smoother.Displayed;
            switch (control)
            {
                case RangeBase bar:
                    bar.Value = bar.Minimum + shown * (bar.Maximum - bar.Minimum);
                    break;
                case ProgressRing ring:
                    ring.Value = shown;
                    break;
            }
        }
    }
}
