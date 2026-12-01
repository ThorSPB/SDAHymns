using Avalonia.Animation;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace SDAHymns.Desktop.Controls;

/// <summary>
/// A brush transition that goes straight from one colour to the other, in one movement.
/// </summary>
/// <remarks>
/// Avalonia's BrushTransition blends the colour channels and the alpha separately, so from
/// "Transparent" (transparent white, #00FFFFFF) to the hover grey (#262B34) it passes through a
/// half-transparent light grey first: a flash, then the hover colour - the "two-state" hover the
/// operator saw on every button. Blending premultiplied colours instead, a transparent start simply
/// fades the target colour in, whatever colour "transparent" was written as (D15).
/// </remarks>
public sealed class SmoothBrushTransition : InterpolatingTransitionBase<IBrush?>
{
    protected override IBrush? Interpolate(double progress, IBrush? from, IBrush? to)
    {
        if (progress <= 0)
        {
            return from;
        }

        if (progress >= 1)
        {
            return to;
        }

        if (Solid(from) is not { } a || Solid(to) is not { } b)
        {
            // A gradient or an image: no colour to blend; change halfway.
            return progress < 0.5 ? from : to;
        }

        return new ImmutableSolidColorBrush(Blend(a, b, progress));
    }

    /// <summary>Blends premultiplied colours: alpha and colour move together.</summary>
    public static Color Blend(Color from, Color to, double t)
    {
        double Pre(byte channel, byte alpha) => channel * alpha / 255.0;
        var alpha = from.A + (to.A - from.A) * t;
        if (alpha <= 0.0001)
        {
            return Color.FromArgb(0, to.R, to.G, to.B);
        }

        byte Channel(byte f, byte g)
        {
            var premultiplied = Pre(f, from.A) + (Pre(g, to.A) - Pre(f, from.A)) * t;
            return (byte)Math.Clamp(Math.Round(premultiplied * 255.0 / alpha), 0, 255);
        }

        return Color.FromArgb((byte)Math.Round(alpha), Channel(from.R, to.R), Channel(from.G, to.G), Channel(from.B, to.B));
    }

    /// <summary>A missing brush is no colour at all.</summary>
    private static Color? Solid(IBrush? brush) => brush switch
    {
        null => Colors.Transparent,
        ISolidColorBrush solid => Color.FromArgb((byte)Math.Round(solid.Color.A * solid.Opacity), solid.Color.R, solid.Color.G, solid.Color.B),
        _ => null,
    };
}
