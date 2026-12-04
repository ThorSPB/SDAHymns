using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.VisualTree;

namespace SDAHymns.Desktop.Controls;

/// <summary>
/// Shows and hides its content by sliding it open: its height (or width) follows the content's
/// size times <see cref="Progress"/>, which eases between 0 and 1 when <see cref="IsOpen"/> changes.
/// Because it changes the layout size, a window sized to its content grows and shrinks smoothly
/// with it instead of snapping (the operator: "an animation instead of this snap").
/// </summary>
public sealed class Drawer : Decorator, ISizeAnimation
{
    public static readonly StyledProperty<bool> IsOpenProperty =
        AvaloniaProperty.Register<Drawer, bool>(nameof(IsOpen));

    /// <summary>0 = closed, 1 = open; animated.</summary>
    public static readonly StyledProperty<double> ProgressProperty =
        AvaloniaProperty.Register<Drawer, double>(nameof(Progress));

    public static readonly StyledProperty<Orientation> OrientationProperty =
        AvaloniaProperty.Register<Drawer, Orientation>(nameof(Orientation), Orientation.Vertical);

    /// <summary>motion.drawer (200 ms): opening eases out, closing is the exact reverse, easing in.</summary>
    public static readonly StyledProperty<TimeSpan> DurationProperty =
        AvaloniaProperty.Register<Drawer, TimeSpan>(nameof(Duration), SDAHymns.Desktop.Styles.Motion.Drawer);

    /// <summary>
    /// While set, every drawer measures as if its animation had finished: what the window will need
    /// once it settles (the remote sizes its window from that before an animation starts).
    /// </summary>
    public static bool MeasureAtTarget { get; set; }

    /// <summary>While set, every drawer measures as if open (the remote's warm-up at start).</summary>
    public static bool MeasureAllOpen { get; set; }

    /// <summary>A drawer (or a <see cref="Morph"/>) started changing the remote's size.</summary>
    public static event Action<Control>? Moving;

    /// <summary>It finished.</summary>
    public static event Action<Control>? Settled;

    internal static void RaiseMoving(Control c) => Moving?.Invoke(c);

    internal static void RaiseSettled(Control c) => Settled?.Invoke(c);

    /// <summary>Somewhere between closed and open.</summary>
    public bool IsAnimating => Math.Abs(Progress - (IsOpen ? 1 : 0)) > 0.0001;

    /// <summary>Its content is hidden while it is closed (or closing).</summary>
    public bool Hides(Visual descendant) => !IsOpen;

    static Drawer()
    {
        ClipToBoundsProperty.OverrideDefaultValue<Drawer>(true);
        AffectsMeasure<Drawer>(ProgressProperty, OrientationProperty);
    }

    public Drawer()
    {
        Transitions =
        [
            new DoubleTransition { Property = ProgressProperty, Duration = Duration, Easing = SDAHymns.Desktop.Styles.Motion.EaseOut },
        ];
    }

    public bool IsOpen
    {
        get => GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }

    public double Progress
    {
        get => GetValue(ProgressProperty);
        set => SetValue(ProgressProperty, value);
    }

    public Orientation Orientation
    {
        get => GetValue(OrientationProperty);
        set => SetValue(OrientationProperty, value);
    }

    public TimeSpan Duration
    {
        get => GetValue(DurationProperty);
        set => SetValue(DurationProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsOpenProperty)
        {
            if (Transitions?.FirstOrDefault() is DoubleTransition transition)
            {
                transition.Easing = IsOpen ? SDAHymns.Desktop.Styles.Motion.EaseOut : SDAHymns.Desktop.Styles.Motion.EaseIn;
            }

            // Hidden, or inside a drawer that is shut (the keypad changing while the remote is a bar): no
            // animation to watch; it is simply in its place when it shows again.
            if (!IsEffectivelyVisible || this.GetVisualAncestors().OfType<ISizeAnimation>().Any(a => a.Hides(this)))
            {
                Snap();
                return;
            }

            Moving?.Invoke(this);
            Progress = IsOpen ? 1 : 0;
        }
        else if (change.Property == DurationProperty && Transitions?.FirstOrDefault() is DoubleTransition transition)
        {
            transition.Duration = Duration;
        }
        else if (change.Property == ProgressProperty && Child is { } child)
        {
            child.Opacity = Math.Clamp(Progress * 1.4 - 0.2, 0, 1);
            child.IsHitTestVisible = Progress > 0.5;
            if (!IsAnimating)
            {
                Settled?.Invoke(this);
            }
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        // Start where IsOpen says, without animating the first layout.
        Snap();
    }

    /// <summary>Open or shut at once, without the animation.</summary>
    public void Snap()
    {
        var transitions = Transitions;
        Transitions = null;
        Progress = IsOpen ? 1 : 0;
        Transitions = transitions;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Child is null)
        {
            return default;
        }

        var vertical = Orientation == Orientation.Vertical;
        Child.Measure(vertical
            ? new Size(availableSize.Width, double.PositiveInfinity)
            : new Size(double.PositiveInfinity, availableSize.Height));
        var full = Child.DesiredSize;
        var progress = MeasureAllOpen ? 1 : MeasureAtTarget ? (IsOpen ? 1 : 0) : Progress;

        // A closed drawer takes no room in either direction: a side panel that is shut must not
        // make the remote taller than its own content.
        if (progress <= 0)
        {
            return default;
        }

        return vertical
            ? new Size(full.Width, full.Height * progress)
            : new Size(full.Width * progress, full.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Child is null)
        {
            return finalSize;
        }

        var full = Child.DesiredSize;
        var vertical = Orientation == Orientation.Vertical;

        // The content keeps its full size and is revealed from its top (or its right edge, for a
        // panel opening to the left) as the drawer grows.
        Child.Arrange(vertical
            ? new Rect(0, 0, finalSize.Width, full.Height)
            : new Rect(finalSize.Width - full.Width, 0, full.Width, finalSize.Height));
        return finalSize;
    }
}
