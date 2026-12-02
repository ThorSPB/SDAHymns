using Avalonia;
using Avalonia.Controls;

namespace SDAHymns.Desktop.Controls;

/// <summary>
/// Shows the first of its children that fits the width it is given (the others are laid out but
/// invisible): a label that shortens itself, e.g. "▶ Pornește 471 N", then "▶ Pornește 471", then
/// "▶ 471" in the remote's header (SPEC §6). The last child is shown when none fits.
/// </summary>
public sealed class FirstThatFits : Panel
{
    private int _shown = -1;

    protected override Size MeasureOverride(Size availableSize)
    {
        _shown = -1;
        var size = default(Size);
        for (var i = 0; i < Children.Count; i++)
        {
            var child = Children[i];
            child.Measure(new Size(double.PositiveInfinity, availableSize.Height));
            if (_shown < 0 && (child.DesiredSize.Width <= availableSize.Width || i == Children.Count - 1))
            {
                _shown = i;
                size = child.DesiredSize;
            }
        }

        return new Size(Math.Min(size.Width, availableSize.Width), size.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        for (var i = 0; i < Children.Count; i++)
        {
            var child = Children[i];
            var shown = i == _shown;
            child.Arrange(shown ? new Rect(0, 0, Math.Min(child.DesiredSize.Width, finalSize.Width), finalSize.Height) : default);
            child.Opacity = shown ? 1 : 0;
            child.IsHitTestVisible = shown;
        }

        return finalSize;
    }
}
