using FluentAssertions;
using SDAHymns.Desktop.Rendering;

namespace SDAHymns.Tests.Rendering;

public class LyricsFitterTests
{
    /// <summary>Every character half an em wide: enough to reason about fits by hand.</summary>
    private sealed class HalfEm : ITextMeasurer
    {
        public double Width(string text, double fontSize) => text.Length * 0.5 * fontSize;
    }

    private static readonly ITextMeasurer Measure = new HalfEm();

    private static FitSettings Area(double width = 1720, double height = 960) =>
        new(width, height, LineHeight: 1.3, CaptionGap: 0.35, MinSize: 40, MaxSize: 150);

    [Fact]
    public void A_short_stanza_grows_well_past_the_old_fixed_size()
    {
        // 30-character lines: 1720 / (30 x 0.5) = 114.7 wide; 4 lines tall is no constraint.
        var fit = LyricsFitter.FitHymn([new SlideText("1.", "123456789012345678901234567890\nline two\nline three\nline four")], Area(), Measure);

        fit.FontSize.Should().BeGreaterThan(100, "the display used to draw this at 56");
        fit.Wrap.Should().BeFalse();
    }

    [Fact]
    public void The_widest_line_decides_when_the_slide_is_wide()
    {
        var fit = LyricsFitter.FitHymn([new SlideText(null, new string('x', 40))], Area(), Measure);

        // 1720 / 20 = 86, less the 3% headroom.
        fit.FontSize.Should().Be(Math.Floor(86 * 0.97));
    }

    [Fact]
    public void The_line_count_decides_when_the_slide_is_tall()
    {
        var eight = string.Join("\n", Enumerable.Repeat("short", 8));
        var fit = LyricsFitter.FitHymn([new SlideText(null, eight)], Area(), Measure);

        // 960 / (8 x 1.3) = 92.3
        fit.FontSize.Should().Be(Math.Floor(960 / (8 * 1.3) * 0.97));
    }

    /// <summary>One size for the whole hymn, so the text does not jump between slides.</summary>
    [Fact]
    public void Every_slide_of_a_hymn_gets_the_size_of_its_tightest_slide()
    {
        var shortRefrain = new SlideText("Refren", "Cântați");
        var longStanza = new SlideText("1.", new string('x', 40));

        var both = LyricsFitter.FitHymn([shortRefrain, longStanza], Area(), Measure);
        var alone = LyricsFitter.FitHymn([longStanza], Area(), Measure);

        both.FontSize.Should().Be(alone.FontSize);
    }

    [Fact]
    public void A_caption_takes_its_share_of_the_height()
    {
        var body = string.Join("\n", Enumerable.Repeat("short", 6));
        var without = LyricsFitter.FitHymn([new SlideText(null, body)], Area(), Measure);
        var with = LyricsFitter.FitHymn([new SlideText("1.", body)], Area(), Measure);

        with.FontSize.Should().BeLessThan(without.FontSize);
    }

    [Fact]
    public void Two_short_lines_stop_at_the_maximum()
    {
        var fit = LyricsFitter.FitHymn([new SlideText(null, "Amin\nAmin")], Area(), Measure);

        fit.FontSize.Should().Be(150);
    }

    [Fact]
    public void A_line_too_long_even_at_the_minimum_wraps_instead()
    {
        var fit = LyricsFitter.FitHymn([new SlideText(null, new string('x', 200))], Area(), Measure);

        fit.Should().Be(new FitResult(40, true));
    }

    [Fact]
    public void A_4x3_canvas_fits_smaller_than_16x9_for_the_same_text()
    {
        var slide = new SlideText("1.", new string('x', 40));

        var wide = LyricsFitter.FitHymn([slide], Area(1720, 960), Measure);
        var square = LyricsFitter.FitHymn([slide], Area(1240, 960), Measure);

        square.FontSize.Should().BeLessThan(wide.FontSize);
    }

    [Fact]
    public void A_title_that_fits_on_one_line_stays_on_one_line()
    {
        var fit = LyricsFitter.FitTitle("24. Măriți pe Isus prin cântare", 1720, 120, 72, Measure);

        fit.Wrap.Should().BeFalse();
        fit.FontSize.Should().BeLessThanOrEqualTo(120);
    }

    [Fact]
    public void A_long_title_wraps_rather_than_shrinking_past_the_floor()
    {
        var fit = LyricsFitter.FitTitle(new string('x', 90), 1720, 120, 72, Measure);

        fit.Should().Be(new FitResult(72, true));
    }

    [Fact]
    public void Blank_lines_do_not_count_as_lines()
    {
        var spaced = LyricsFitter.FitHymn([new SlideText(null, "a\n\n\nb")], Area(), Measure);
        var tight = LyricsFitter.FitHymn([new SlideText(null, "a\nb")], Area(), Measure);

        spaced.Should().Be(tight);
    }

    /// <summary>The decks print "1. " at the start of the first line: it widens that line, adds no row.</summary>
    [Fact]
    public void An_inline_number_widens_the_first_line_instead_of_adding_a_row()
    {
        var body = string.Join("\n", Enumerable.Repeat("short", 6));
        var above = LyricsFitter.FitHymn([new SlideText("1.", body)], Area(), Measure);
        var inline = LyricsFitter.FitHymn([new SlideText("1.", body, CaptionInline: true)], Area(), Measure);

        inline.FontSize.Should().BeGreaterThan(above.FontSize, "an inline number costs no height");
    }

    [Fact]
    public void An_inline_number_on_the_widest_line_can_be_what_limits_the_size()
    {
        var line = new string('x', 40);
        var without = LyricsFitter.FitHymn([new SlideText(null, line)], Area(), Measure);
        var inline = LyricsFitter.FitHymn([new SlideText("12.", line, CaptionInline: true)], Area(), Measure);

        inline.FontSize.Should().BeLessThan(without.FontSize);
    }

    /// <summary>"Refren:" in the PowerPoint preset is a full-size line, as in the decks.</summary>
    [Fact]
    public void A_full_size_label_line_costs_a_full_line()
    {
        var body = string.Join("\n", Enumerable.Repeat("short", 6));
        var small = LyricsFitter.FitHymn([new SlideText("Refren:", body, CaptionScale: 0.5)], Area(), Measure);
        var full = LyricsFitter.FitHymn([new SlideText("Refren:", body, CaptionScale: 1.0)], Area(), Measure);

        full.FontSize.Should().BeLessThan(small.FontSize);
    }

    /// <summary>A stanza and its refrain on one deck slide are fitted together, so they shrink.</summary>
    [Fact]
    public void Two_sections_sharing_a_screen_fit_smaller_than_either_alone()
    {
        var stanza = new SlideText("1.", "a\nb\nc\nd", CaptionInline: true);
        var refrain = new SlideText("Refren:", "e\nf\ng\nh", CaptionScale: 1.0);

        var together = LyricsFitter.FitScreens([[stanza, refrain]], Area(), Measure);
        var apart = LyricsFitter.FitScreens([[stanza], [refrain]], Area(), Measure);

        together.FontSize.Should().BeLessThan(apart.FontSize);
    }

    [Fact]
    public void A_single_section_screen_fits_the_same_as_before()
    {
        var slide = new SlideText("1.", "a\nb\nc", CaptionInline: true);

        LyricsFitter.FitScreens([[slide]], Area(), Measure).Should().Be(LyricsFitter.FitHymn([slide], Area(), Measure));
    }

    /// <summary>In the hanging layout every line starts after the gutter, so all of them are that much wider.</summary>
    [Fact]
    public void A_gutter_widens_every_line_not_just_the_first()
    {
        var lines = "x\n" + new string('x', 40);
        var inline = LyricsFitter.FitHymn([new SlideText("1.", lines, CaptionInline: true)], Area(), Measure);
        var hanging = LyricsFitter.FitHymn([new SlideText("1.", lines, CaptionInline: true, Gutter: "12. ")], Area(), Measure);

        hanging.FontSize.Should().BeLessThan(inline.FontSize, "the widest line is not the first one");
    }
}
