using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Media;

namespace SDAHymns.Desktop.Controls;

/// <summary>
/// A thin progress bar (the update window, SPEC §6 Updates): a raised track and an accent fill with
/// round ends that eases to each new value over 300 ms. Indeterminate, a 30 % segment slides across
/// every 1.2 s.
/// </summary>
public sealed class LineProgress : Control
{
    public static readonly StyledProperty<double> ValueProperty =
        AvaloniaProperty.Register<LineProgress, double>(nameof(Value));

    public static readonly StyledProperty<bool> IsIndeterminateProperty =
        AvaloniaProperty.Register<LineProgress, bool>(nameof(IsIndeterminate));

    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        AvaloniaProperty.Register<LineProgress, IBrush?>(nameof(Foreground));

    public static readonly StyledProperty<IBrush?> TrackProperty =
        AvaloniaProperty.Register<LineProgress, IBrush?>(nameof(Track));

    private const double SlideSeconds = 1.2;
    private const double Segment = 0.3;
    private double _phase;
    private bool _sliding;

    static LineProgress()
    {
        AffectsRender<LineProgress>(ValueProperty, IsIndeterminateProperty, ForegroundProperty, TrackProperty);
        HeightProperty.OverrideDefaultValue<LineProgress>(6);
    }

    public LineProgress() =>
        Transitions = [new DoubleTransition { Property = ValueProperty, Duration = TimeSpan.FromMilliseconds(300), Easing = SDAHymns.Desktop.Styles.Motion.EaseOut }];

    /// <summary>0–100.</summary>
    public double Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public bool IsIndeterminate
    {
        get => GetValue(IsIndeterminateProperty);
        set => SetValue(IsIndeterminateProperty, value);
    }

    public IBrush? Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public IBrush? Track
    {
        get => GetValue(TrackProperty);
        set => SetValue(TrackProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsIndeterminateProperty || change.Property == IsVisibleProperty)
        {
            Slide();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Slide();
    }

    private void Slide()
    {
        if (_sliding || !IsIndeterminate || !IsVisible || TopLevel.GetTopLevel(this) is not { } top)
        {
            return;
        }

        _sliding = true;
        TimeSpan? last = null;
        void Next(TimeSpan now)
        {
            if (!IsIndeterminate || !IsEffectivelyVisible || TopLevel.GetTopLevel(this) is null)
            {
                _sliding = false;
                return;
            }

            _phase = (_phase + (last is { } l ? (now - l).TotalSeconds / SlideSeconds : 0)) % 1;
            last = now;
            InvalidateVisual();
            top.RequestAnimationFrame(Next);
        }

        top.RequestAnimationFrame(Next);
    }

    public override void Render(DrawingContext context)
    {
        var (w, h) = (Bounds.Width, Bounds.Height);
        if (w <= 0 || h <= 0)
        {
            return;
        }

        var radius = h / 2;
        if (Track is { } track)
        {
            context.DrawRectangle(track, null, new RoundedRect(new Rect(0, 0, w, h), radius));
        }

        if (Foreground is not { } brush)
        {
            return;
        }

        if (IsIndeterminate)
        {
            // From just off the left to just off the right, clipped to the track.
            var segment = w * Segment;
            var x = -segment + _phase * (w + segment);
            using (context.PushClip(new RoundedRect(new Rect(0, 0, w, h), radius)))
            {
                context.DrawRectangle(brush, null, new RoundedRect(new Rect(x, 0, segment, h), radius));
            }

            return;
        }

        var filled = w * Math.Clamp(Value, 0, 100) / 100;
        if (filled > 0.5)
        {
            context.DrawRectangle(brush, null, new RoundedRect(new Rect(0, 0, Math.Max(filled, h), h), radius));
        }
    }
}
