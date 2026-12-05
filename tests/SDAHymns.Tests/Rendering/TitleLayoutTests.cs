using FluentAssertions;
using SDAHymns.Desktop.Rendering;

namespace SDAHymns.Tests.Rendering;

/// <summary>Where a title breaks (D28; the design's examples, SPEC §8).</summary>
public class TitleLayoutTests
{
    private sealed class HalfEm : ITextMeasurer
    {
        public double Width(string text, double fontSize) => text.Length * 0.5 * fontSize;
    }

    /// <summary>The number drawn bold: a little wider.</summary>
    private sealed class Bold : ITextMeasurer
    {
        public double Width(string text, double fontSize) => text.Length * 0.55 * fontSize;
    }

    private static TitleLines Lay(string number, string title, double width = 1920) =>
        TitleLayout.Lay(number, title, width, 120, 56, new HalfEm(), new Bold());

    [Fact]
    public void A_title_that_fits_at_the_full_size_stays_on_one_line()
    {
        var layout = Lay("24.", "Măriți pe Isus");

        layout.Lines.Should().Equal("24. Măriți pe Isus");
        layout.FontSize.Should().Be(120);
    }

    [Fact]
    public void It_breaks_after_punctuation()
    {
        Lay("487.", "Trâmbiți, sunați, că noaptea s-a sfârșit!").Lines.Should().Equal("487. Trâmbiți, sunați,", "că noaptea s-a sfârșit!");
    }

    [Fact]
    public void It_breaks_before_a_pronoun_of_God_rather_than_inside_a_name()
    {
        Lay("333.", "Când Domnul Hristos Se pleacă spre noi").Lines.Should().Equal("333. Când Domnul Hristos", "Se pleacă spre noi");
    }

    [Fact]
    public void Lines_of_even_length_win_over_a_slightly_better_break()
    {
        Lay("316.", "Când val de durere mă poartă spre cer").Lines.Should().Equal("316. Când val de durere", "mă poartă spre cer");
    }

    [Fact]
    public void A_title_that_fits_at_the_design_size_stays_on_one_line_even_below_the_app_maximum()
    {
        var layout = Lay("24.", "Măriți pe Isus prin cântare", width: 1600);

        layout.Lines.Should().ContainSingle();
        layout.FontSize.Should().BeInRange(96, 119);
    }

    [Fact]
    public void A_closing_parenthesis_may_stand_alone()
    {
        Lay("49.", "Slavă și glorie lui Dumnezeu! (canon)").Lines.Should().Equal("49. Slavă și glorie lui Dumnezeu!", "(canon)");
    }

    [Fact]
    public void Never_right_after_the_number_and_never_a_lone_short_word()
    {
        var layout = Lay("7.", "Eu sunt un sol trimis de Domnul meu", width: 1000);

        layout.Lines[0].Should().NotBe("7.");
        layout.Lines.Should().NotContain(line => line.Split(' ').Length == 1 && line.Length <= 3);
    }

    [Fact]
    public void Every_line_has_one_size_and_the_widest_fits()
    {
        var layout = Lay("605.", "Ce scurtă-mi pare a Domnului zi sfântă!", width: 1200);

        var widest = layout.Lines.Max(l => l.Length * 0.5 + (l == layout.Lines[0] ? 4 * 0.05 : 0));
        (widest * layout.FontSize).Should().BeLessThanOrEqualTo(1200 * 0.97);
    }

    [Fact]
    public void Too_long_for_the_floor_wraps()
    {
        var layout = Lay("1.", string.Join(' ', Enumerable.Repeat("cuvântlung", 30)), width: 800);

        layout.Wrap.Should().BeTrue();
        layout.FontSize.Should().Be(56);
    }
}
