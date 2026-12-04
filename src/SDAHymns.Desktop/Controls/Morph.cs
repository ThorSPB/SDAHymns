using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace SDAHymns.Desktop.Controls;

/// <summary>Something in the remote that changes its size in an animation (a drawer, a morph).</summary>
public interface ISizeAnimation
{
    bool IsAnimating { get; }

    /// <summary>Whether a descendant is in a part that is hidden now (its own changes need no animation).</summary>
    bool Hides(Visual descendant);
}

/// <summary>
/// Two things in one place, e.g. the full remote and its bar: switching, the height eases straight from
/// one's to the other's (never dipping below both) while the one leaving fades out and then the other
/// fades in (D17). Children[0] shows when <see cref="ShowSecond"/> is false, Children[1] when it is true.
/// </summary>
public sealed class Morph : Panel, ISizeAnimation
{
    public static readonly StyledProperty<bool> ShowSecondProperty =
        AvaloniaProperty.Register<Morph, bool>(nameof(ShowSecond));

    /// <summary>0 = the first, 1 = the second; animated.</summary>
    public static readonly StyledProperty<double> ProgressProperty =
        AvaloniaProperty.Register<Morph, double>(nameof(Progress));

    public static readonly StyledProperty<TimeSpan> DurationProperty =
        AvaloniaProperty.Register<Morph, TimeSpan>(nameof(Duration), SDAHymns.Desktop.Styles.Motion.Slow);

    static Morph()
    {
        ClipToBoundsProperty.OverrideDefaultValue<Morph>(true);
        AffectsMeasure<Morph>(ProgressProperty);
    }

    public Morph() => Transitions = [new DoubleTransition { Property = ProgressProperty, Duration = Duration, Easing = SDAHymns.Desktop.Styles.Motion.EaseOut }];

    public bool ShowSecond
    {
        get => GetValue(ShowSecondProperty);
        set => SetValue(ShowSecondProperty, value);
    }

    public double Progress
    {
        get => GetValue(ProgressProperty);
        set => SetValue(ProgressProperty, value);
    }

    public TimeSpan Duration
    {
        get => GetValue(DurationProperty);
        set => SetValue(DurationProperty, value);
    }

    private double Target => ShowSecond ? 1 : 0;

    public bool IsAnimating => Math.Abs(Progress - Target) > 0.0001;

    public bool Hides(Visual descendant)
    {
        var hidden = Children.Count > 1 ? Children[ShowSecond ? 0 : 1] : null;
        return hidden is not null && (ReferenceEquals(hidden, descendant) || hidden.IsVisualAncestorOf(descendant));
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ShowSecondProperty)
        {
            if (Transitions?.FirstOrDefault() is DoubleTransition transition)
            {
                transition.Duration = Duration;
                transition.Easing = SDAHymns.Desktop.Styles.Motion.EaseOut;
            }

            if (!IsEffectivelyVisible)
            {
                Snap();
                return;
            }

            Drawer.RaiseMoving(this);
            Progress = Target;
        }
        else if (change.Property == ProgressProperty)
        {
            Fade();
            if (!IsAnimating)
            {
                Drawer.RaiseSettled(this);
            }
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Snap();
    }

    private void Snap()
    {
        var transitions = Transitions;
        Transitions = null;
        Progress = Target;
        Transitions = transitions;
        Fade();
    }

    /// <summary>A fade-through: the first is gone by 40 %, the second comes in from 50 %.</summary>
    private void Fade()
    {
        if (Children.Count < 2)
        {
            return;
        }

        var p = Progress;
        Children[0].Opacity = Math.Clamp(1 - p / 0.4, 0, 1);
        Children[1].Opacity = Math.Clamp((p - 0.5) / 0.5, 0, 1);
        Children[0].IsHitTestVisible = p < 0.5;
        Children[1].IsHitTestVisible = p >= 0.5;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var constraint = new Size(availableSize.Width, double.PositiveInfinity);
        foreach (var child in Children)
        {
            child.Measure(constraint);
        }

        if (Children.Count < 2)
        {
            return Children.Count == 1 ? Children[0].DesiredSize : default;
        }

        var p = Drawer.MeasureAtTarget ? Target : Progress;
        var first = Children[0].DesiredSize;
        var second = Children[1].DesiredSize;
        return new Size(Math.Max(first.Width, second.Width), first.Height + (second.Height - first.Height) * p);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (var child in Children)
        {
            child.Arrange(new Rect(0, 0, finalSize.Width, child.DesiredSize.Height));
        }

        return finalSize;
    }
}
