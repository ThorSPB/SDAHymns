using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace SDAHymns.Desktop.Rendering;

/// <summary>Measures text with Avalonia's own layout, so fitting agrees with what is drawn.</summary>
public sealed class AvaloniaTextMeasurer(Typeface typeface, double letterSpacing = 0) : ITextMeasurer
{
    public double Width(string text, double fontSize)
    {
        using var layout = new TextLayout(
            text, typeface, fontSize, foreground: null,
            textWrapping: TextWrapping.NoWrap, letterSpacing: letterSpacing);
        return layout.WidthIncludingTrailingWhitespace;
    }
}
