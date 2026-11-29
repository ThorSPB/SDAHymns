namespace SDAHymns.Desktop.Rendering;

/// <summary>Measures how wide a single line of text is at a given font size.</summary>
public interface ITextMeasurer
{
    double Width(string text, double fontSize);
}

/// <summary>One lyric slide as the fitter sees it: an optional caption and its lines.</summary>
/// <param name="Caption">"1.", "Refren:", "(continuare – 1)", or null when there is none.</param>
/// <param name="Body">The lyrics, one hymn line per text line.</param>
/// <param name="CaptionInline">
/// True when the caption starts the first line, as the decks print a stanza number
/// ("1. Măriți pe Isus..."); false when it sits on its own line above.
/// </param>
/// <param name="CaptionScale">A caption on its own line, as a fraction of the lyrics' size.</param>
/// <param name="Gutter">
/// The decks' hanging layout: the lyrics start in a column after the stanza numbers, and the
/// number (or "Refren:") sits out in the gutter. Its width is that of this text ("12. "), the
/// widest number of the hymn, so the column lines up on every slide. Null = no gutter.
/// </param>
public sealed record SlideText(string? Caption, string Body, bool CaptionInline = false, double CaptionScale = 0.5, string? Gutter = null);

/// <param name="Width">Safe area width, in the slide canvas's pixels.</param>
/// <param name="Height">Safe area height.</param>
/// <param name="LineHeight">Line height as a multiple of the font size.</param>
/// <param name="CaptionGap">Space between caption and lyrics, in lyric ems.</param>
/// <param name="MinSize">Below this the lyrics wrap instead of shrinking further.</param>
/// <param name="MaxSize">Short hymns stop growing here.</param>
public sealed record FitSettings(
    double Width,
    double Height,
    double LineHeight = 1.3,
    double CaptionGap = 0.35,
    double MinSize = 40,
    double MaxSize = 150);

/// <param name="FontSize">The lyrics' font size for every slide of the hymn.</param>
/// <param name="Wrap">True when even <see cref="FitSettings.MinSize"/> could not keep each hymn line on one line.</param>
public sealed record FitResult(double FontSize, bool Wrap);

/// <summary>
/// Chooses how large lyrics are drawn so that they use the screen.
/// </summary>
/// <remarks>
/// <para>
/// The display used to draw lyrics at a fixed size inside a box that could only shrink
/// them, so a four-line stanza sat small in the middle of the projector with most of the
/// screen empty. Now the size is the largest at which the text fits the safe area.
/// </para>
/// <para>
/// One size per hymn, not per slide: the largest that every lyric slide of the hymn fits
/// at. Sizing each slide on its own makes the text jump between stanza and refrain, which
/// reads as a glitch from the pews. Hymn lines are meaningful breaks, so a line is never
/// wrapped while it can be kept whole above <see cref="FitSettings.MinSize"/>.
/// </para>
/// </remarks>
public static class LyricsFitter
{
    /// <summary>Text width scales linearly with size; measuring at 100 keeps the rounding small.</summary>
    private const double ReferenceSize = 100;

    /// <summary>Headroom for glyph overhang and rounding, so the widest line never clips.</summary>
    private const double Safety = 0.97;

    /// <summary>Space between two sections sharing a screen (a stanza and its refrain), in lyric ems.</summary>
    public const double SectionGap = 0.45;

    /// <summary>Fits a hymn whose every screen holds one section.</summary>
    public static FitResult FitHymn(IEnumerable<SlideText> slides, FitSettings settings, ITextMeasurer measurer) =>
        FitScreens(slides.Select(slide => (IReadOnlyList<SlideText>)[slide]), settings, measurer);

    /// <summary>
    /// Fits a hymn screen by screen; a screen holds the sections the deck put on one slide,
    /// stacked with a gap between them.
    /// </summary>
    public static FitResult FitScreens(IEnumerable<IReadOnlyList<SlideText>> screens, FitSettings settings, ITextMeasurer measurer)
    {
        var best = settings.MaxSize;
        var any = false;

        foreach (var screen in screens)
        {
            var widestEms = 0.0;
            var heightEms = 0.0;
            var parts = 0;

            foreach (var slide in screen)
            {
                var lines = Lines(slide.Body);
                if (lines.Count == 0)
                {
                    continue;
                }

                parts++;
                var gutterEms = slide.Gutter is null ? 0 : measurer.Width(slide.Gutter, ReferenceSize) / ReferenceSize;
                widestEms = Math.Max(widestEms, gutterEms + lines.Max(line => measurer.Width(line, ReferenceSize)) / ReferenceSize);
                heightEms += lines.Count * settings.LineHeight;

                if (!string.IsNullOrWhiteSpace(slide.Caption) && slide.CaptionInline && slide.Gutter is not null)
                {
                    // The number sits in the gutter, which is already counted.
                }
                else if (!string.IsNullOrWhiteSpace(slide.Caption) && slide.CaptionInline)
                {
                    // "1. " widens the first line; it adds no height.
                    widestEms = Math.Max(widestEms, measurer.Width($"{slide.Caption} {lines[0]}", ReferenceSize) / ReferenceSize);
                }
                else if (!string.IsNullOrWhiteSpace(slide.Caption))
                {
                    widestEms = Math.Max(widestEms, measurer.Width(slide.Caption, ReferenceSize) / ReferenceSize * slide.CaptionScale);
                    heightEms += slide.CaptionScale * settings.LineHeight + settings.CaptionGap * Math.Min(1, slide.CaptionScale * 2);
                }
            }

            if (parts == 0)
            {
                continue;
            }

            any = true;
            heightEms += (parts - 1) * SectionGap;
            best = Math.Min(best, Math.Min(settings.Width / widestEms, settings.Height / heightEms) * Safety);
        }

        if (!any)
        {
            return new FitResult(settings.MaxSize, false);
        }

        return best < settings.MinSize
            ? new FitResult(settings.MinSize, true)
            : new FitResult(Math.Floor(best), false);
    }

    /// <summary>
    /// Size for a title slide: one line if it fits at <paramref name="minOneLine"/> or more,
    /// otherwise wrapped at that size.
    /// </summary>
    public static FitResult FitTitle(string title, double width, double maxSize, double minOneLine, ITextMeasurer measurer)
    {
        var ems = measurer.Width(title, ReferenceSize) / ReferenceSize;
        if (ems <= 0)
        {
            return new FitResult(maxSize, false);
        }

        var oneLine = Math.Min(maxSize, width / ems * Safety);
        return oneLine >= minOneLine
            ? new FitResult(Math.Floor(oneLine), false)
            : new FitResult(minOneLine, true);
    }

    private static List<string> Lines(string body) =>
        body.Split('\n').Select(line => line.TrimEnd()).Where(line => line.Length > 0).ToList();
}
