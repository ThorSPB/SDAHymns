using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Media;

namespace SDAHymns.Desktop.Controls;

/// <summary>
/// A small progress ring (the update's download in the header, SPEC §6 Updates): a faint track and an
/// arc that eases to each new value over 300 ms. Indeterminate, a 30 % arc turns once a second.
/// </summary>
public sealed class ProgressRing : Control
{
    public static readonly StyledProperty<double> ValueProperty =
        AvaloniaProperty.Register<ProgressRing, double>(nameof(Value));

    public static readonly StyledProperty<bool> IsIndeterminateProperty =
        AvaloniaProperty.Register<ProgressRing, bool>(nameof(IsIndeterminate));

    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        AvaloniaProperty.Register<ProgressRing, IBrush?>(nameof(Foreground));

    public static readonly StyledProperty<IBrush?> TrackProperty =
        AvaloniaProperty.Register<ProgressRing, IBrush?>(nameof(Track));

    private double _angle;
    private bool _spinning;

    static ProgressRing()
    {
        AffectsRender<ProgressRing>(ValueProperty, IsIndeterminateProperty, ForegroundProperty, TrackProperty);
        WidthProperty.OverrideDefaultValue<ProgressRing>(12);
        HeightProperty.OverrideDefaultValue<ProgressRing>(12);
    }

    public ProgressRing() =>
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
            Spin();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Spin();
    }

    /// <summary>Indeterminate and shown: one turn a second, frame by frame, while it stays so.</summary>
    private void Spin()
    {
        if (_spinning || !IsIndeterminate || !IsVisible || TopLevel.GetTopLevel(this) is not { } top)
        {
            return;
        }

        _spinning = true;
        TimeSpan? last = null;
        void Next(TimeSpan now)
        {
            if (!IsIndeterminate || !IsEffectivelyVisible || TopLevel.GetTopLevel(this) is null)
            {
                _spinning = false;
                return;
            }

            _angle = (_angle + (last is { } l ? (now - l).TotalSeconds * 360 : 0)) % 360;
            last = now;
            InvalidateVisual();
            top.RequestAnimationFrame(Next);
        }

        top.RequestAnimationFrame(Next);
    }

    public override void Render(DrawingContext context)
    {
        var size = Math.Min(Bounds.Width, Bounds.Height);
        if (size <= 0)
        {
            return;
        }

        const double stroke = 2;
        var r = (size - stroke) / 2;
        var centre = new Point(Bounds.Width / 2, Bounds.Height / 2);
        if (Track is { } track)
        {
            context.DrawEllipse(null, new Pen(track, stroke), centre, r, r);
        }

        var (start, sweep) = IsIndeterminate ? (_angle, 108.0) : (0.0, Math.Clamp(Value, 0, 100) * 3.6);
        if (sweep <= 0.1 || Foreground is not { } brush)
        {
            return;
        }

        if (sweep >= 359.9)
        {
            context.DrawEllipse(null, new Pen(brush, stroke), centre, r, r);
            return;
        }

        static Point At(Point c, double radius, double degrees)
        {
            var a = (degrees - 90) * Math.PI / 180;
            return new Point(c.X + radius * Math.Cos(a), c.Y + radius * Math.Sin(a));
        }

        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(At(centre, r, start), false);
            g.ArcTo(At(centre, r, start + sweep), new Size(r, r), 0, sweep > 180, SweepDirection.Clockwise);
            g.EndFigure(false);
        }

        context.DrawGeometry(null, new Pen(brush, stroke, lineCap: PenLineCap.Round), geometry);
    }
}
