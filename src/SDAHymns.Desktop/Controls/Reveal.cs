using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Media.Transformation;
using Avalonia.VisualTree;

namespace SDAHymns.Desktop.Controls;

/// <summary>
/// Shows and hides a control that floats over others (an overlay, a side panel, a dimmer, the pad and
/// the queue sharing one slot) by fading and moving it, never by changing any size: it keeps its place
/// in the layout. Opening eases out over <see cref="OpenMsProperty"/>, closing is the exact reverse,
/// easing in over <see cref="CloseMsProperty"/> (SPEC motion table). Closed it ignores the pointer.
/// </summary>
/// <example><c>c:Reveal.IsOpen="{Binding IsBookPickerOpen}" c:Reveal.From="translateY(4px) scale(0.98)" c:Reveal.OpenMs="140" c:Reveal.CloseMs="120"</c></example>
public static class Reveal
{
    /// <summary>Open by default, so a binding that starts closed is a change (and is applied).</summary>
    public static readonly AttachedProperty<bool> IsOpenProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("IsOpen", typeof(Reveal), true);

    /// <summary>Where it comes from when it opens (a CSS-like transform), e.g. "translateX(24px)"; empty = it only fades.</summary>
    public static readonly AttachedProperty<string> FromProperty =
        AvaloniaProperty.RegisterAttached<Control, string>("From", typeof(Reveal), "");

    public static readonly AttachedProperty<int> OpenMsProperty =
        AvaloniaProperty.RegisterAttached<Control, int>("OpenMs", typeof(Reveal), 200);

    public static readonly AttachedProperty<int> CloseMsProperty =
        AvaloniaProperty.RegisterAttached<Control, int>("CloseMs", typeof(Reveal), 200);

    /// <summary>Waits this long before opening (the one leaving fades out first: a fade-through).</summary>
    public static readonly AttachedProperty<int> OpenDelayMsProperty =
        AvaloniaProperty.RegisterAttached<Control, int>("OpenDelayMs", typeof(Reveal));

    public static int GetOpenDelayMs(Control c) => c.GetValue(OpenDelayMsProperty);

    public static void SetOpenDelayMs(Control c, int value) => c.SetValue(OpenDelayMsProperty, value);

    static Reveal()
    {
        // Before the control is on screen (its first binding) nothing animates.
        IsOpenProperty.Changed.AddClassHandler<Control>((c, e) => Apply(c, animate: c.GetVisualRoot() is not null));
        FromProperty.Changed.AddClassHandler<Control>((c, e) => Apply(c, animate: false));
    }

    public static bool GetIsOpen(Control c) => c.GetValue(IsOpenProperty);

    public static void SetIsOpen(Control c, bool value) => c.SetValue(IsOpenProperty, value);

    public static string GetFrom(Control c) => c.GetValue(FromProperty);

    public static void SetFrom(Control c, string value) => c.SetValue(FromProperty, value);

    public static int GetOpenMs(Control c) => c.GetValue(OpenMsProperty);

    public static void SetOpenMs(Control c, int value) => c.SetValue(OpenMsProperty, value);

    public static int GetCloseMs(Control c) => c.GetValue(CloseMsProperty);

    public static void SetCloseMs(Control c, int value) => c.SetValue(CloseMsProperty, value);

    private static void Apply(Control c, bool animate)
    {
        var open = GetIsOpen(c);
        var from = GetFrom(c);
        if (animate)
        {
            var duration = TimeSpan.FromMilliseconds(open ? GetOpenMs(c) : GetCloseMs(c));
            var easing = open ? SDAHymns.Desktop.Styles.Motion.EaseOut : SDAHymns.Desktop.Styles.Motion.EaseIn;
            var delay = TimeSpan.FromMilliseconds(open ? GetOpenDelayMs(c) : 0);
            c.Transitions =
            [
                new DoubleTransition { Property = Visual.OpacityProperty, Duration = duration, Delay = delay, Easing = easing },
                new TransformOperationsTransition { Property = Visual.RenderTransformProperty, Duration = duration, Delay = delay, Easing = easing },
            ];
        }
        else
        {
            c.Transitions = null;
        }

        c.Opacity = open ? 1 : 0;
        c.IsHitTestVisible = open;
        c.RenderTransform = string.IsNullOrWhiteSpace(from) ? null : TransformOperations.Parse(open ? Rest(from) : from);
    }

    /// <summary>The same transform functions at rest ("translateY(4px) scale(0.98)" → "translateY(0px) scale(1)"), so they interpolate.</summary>
    public static string Rest(string from) =>
        System.Text.RegularExpressions.Regex.Replace(from, @"(\w+)\(([^)]*)\)", m =>
            m.Groups[1].Value.StartsWith("scale", StringComparison.OrdinalIgnoreCase) ? $"{m.Groups[1].Value}(1)"
            : m.Groups[1].Value.StartsWith("rotate", StringComparison.OrdinalIgnoreCase) ? $"{m.Groups[1].Value}(0deg)"
            : $"{m.Groups[1].Value}(0px)");
}
