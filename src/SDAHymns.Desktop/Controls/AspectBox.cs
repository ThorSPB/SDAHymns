using Avalonia;
using Avalonia.Controls;

namespace SDAHymns.Desktop.Controls;

/// <summary>
/// Gives its child the largest rectangle of <see cref="Ratio"/> (width ÷ height) that fits, centred: the
/// main window's preview frame has the projector's own shape (16:9 or 4:3), not the panel's.
/// </summary>
public sealed class AspectBox : Decorator
{
    public static readonly StyledProperty<double> RatioProperty =
        AvaloniaProperty.Register<AspectBox, double>(nameof(Ratio), 16.0 / 9);

    static AspectBox() => AffectsMeasure<AspectBox>(RatioProperty);

    public double Ratio
    {
        get => GetValue(RatioProperty);
        set => SetValue(RatioProperty, value);
    }

    private Size Fit(Size available)
    {
        var ratio = Ratio > 0 ? Ratio : 16.0 / 9;
        var width = double.IsInfinity(available.Width) ? available.Height * ratio : available.Width;
        var height = width / ratio;
        if (!double.IsInfinity(available.Height) && height > available.Height)
        {
            height = available.Height;
            width = height * ratio;
        }

        return double.IsFinite(width) && double.IsFinite(height) ? new Size(width, height) : default;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var size = Fit(availableSize);
        Child?.Measure(size);
        return size;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var size = Fit(finalSize);
        Child?.Arrange(new Rect((finalSize.Width - size.Width) / 2, (finalSize.Height - size.Height) / 2, size.Width, size.Height));
        return finalSize;
    }
}
