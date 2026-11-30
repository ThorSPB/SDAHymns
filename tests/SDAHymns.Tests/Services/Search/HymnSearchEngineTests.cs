using FluentAssertions;
using SDAHymns.Core.Services.Search;

namespace SDAHymns.Tests.Services.Search;

/// <summary>Search forgives what a person would forgive and ranks exact forms first (D5).</summary>
public class HymnSearchEngineTests
{
    private static SearchDocument Hymn(int number, string title, params string[] lines) =>
        new(number, number, title, "crestine", lines.Select(l => new SearchLine(l, "1.")).ToList());

    private static readonly HymnSearchEngine Engine = new([
        Hymn(24, "Măriți pe Isus prin cântare", "Măriți pe Isus prin cântare,", "Slăviți-L cu toții în cor,", "Cântați toți iubirea-I cea mare"),
        Hymn(16, "Cântați mărire-n cor", "Cântați mărire-n cor"),
        Hymn(471, "Eu sunt un sol trimis", "Eu sunt un sol trimis", "De-un mare Împărat,"),
        Hymn(25, "Voi, credincioși, veniți!", "Spre slava Lui cântați!"),
        Hymn(240, "Isus mă iubește", "Isus mă iubește, știu"),
        Hymn(300, "Țara de lumină", "În țara lui Isus"),
    ]);

    [Theory]
    [InlineData("mariti pe isus")]
    [InlineData("MĂRIȚI PE ISUS")]
    [InlineData("Măriţi pe Isus")]          // the old cedilla ţ
    [InlineData("mariti, pe isus!")]
    public void Case_diacritics_and_punctuation_never_decide_a_match(string query)
    {
        Engine.Search(query).Titles.Should().Contain(t => t.Number == 24);
    }

    [Fact]
    public void Word_order_does_not_matter()
    {
        Engine.Search("isus mariti").Titles.Select(t => t.Number).Should().Contain(24);
    }

    [Fact]
    public void Starts_of_words_are_enough()
    {
        Engine.Search("mar is pr").Titles.Select(t => t.Number).Should().Contain(24);
    }

    [Theory]
    [InlineData("marriti")]   // an extra letter
    [InlineData("mariit")]    // swapped
    [InlineData("cnatare")]   // swapped
    [InlineData("trimsi")]    // swapped
    public void A_typo_in_a_longer_word_is_forgiven(string query)
    {
        var results = Engine.Search(query);
        results.Titles.Concat<object>(results.Lyrics).Should().NotBeEmpty();
    }

    [Fact]
    public void Short_words_must_match_exactly()
    {
        // "sol" is too short to carry a typo: "sil" must not find "Eu sunt un sol trimis".
        Engine.Search("sil").Titles.Should().NotContain(t => t.Number == 471);
    }

    [Fact]
    public void An_exact_title_ranks_above_one_that_merely_starts_with_it()
    {
        var titles = Engine.Search("cantati marire n cor").Titles;
        titles.First().Number.Should().Be(16);
        titles.First().Tier.Should().Be(MatchTier.Exact);
    }

    [Fact]
    public void A_query_typed_exactly_ranks_its_exact_forms_first()
    {
        // Both titles contain "isus"; only 240 has the capitalised, diacritic form typed.
        var titles = Engine.Search("Isus mă").Titles;
        titles.First().Number.Should().Be(240);
        titles.First().ExactForm.Should().BeTrue();
    }

    [Fact]
    public void Lyrics_hits_carry_the_matching_line_and_its_caption()
    {
        var hit = Engine.Search("slava lui").Lyrics.Single(l => l.Number == 25);

        hit.Line.Should().Be("Spre slava Lui cântați!");
        hit.Caption.Should().Be("1.");
    }

    [Fact]
    public void A_hymn_found_by_its_title_is_not_repeated_under_lyrics()
    {
        var results = Engine.Search("mariti pe isus");

        results.Titles.Should().Contain(t => t.Number == 24);
        results.Lyrics.Should().NotContain(l => l.Number == 24);
    }

    [Fact]
    public void A_number_finds_the_hymn_with_that_number()
    {
        Engine.Search("471").ByNumber.Should().ContainSingle().Which.Title.Should().Be("Eu sunt un sol trimis");
    }

    [Fact]
    public void Lyrics_with_the_old_cedilla_letters_match_a_comma_query()
    {
        var engine = new HymnSearchEngine([Hymn(7, "Titlu", "Ţi-nalţ, Iehova-n veci cântare")]);
        engine.Search("ți-nalț").Lyrics.Should().ContainSingle();
    }

    [Fact]
    public void An_empty_query_finds_nothing() => Engine.Search("  ").Should().Be(SearchResults.Empty);

    [Fact]
    public void A_category_limits_the_search()
    {
        var engine = new HymnSearchEngine([
            new SearchDocument(1, 1, "Isus", "crestine", []),
            new SearchDocument(2, 1, "Isus", "tineret", []),
        ]);

        engine.Search("isus", "tineret").Titles.Should().ContainSingle().Which.CategorySlug.Should().Be("tineret");
    }

    [Fact]
    public void Matched_words_are_found_in_the_text_as_written()
    {
        var text = "Cântați toți iubirea-I cea mare";

        var words = SearchText.MatchedWords(text, "cantati iubire").Select(m => text.Substring(m.Start, m.Length));

        words.Should().Equal("Cântați", "iubirea");
    }

    [Fact]
    public void A_typo_still_marks_the_word()
    {
        var text = "Măriți pe Isus prin cântare";

        var words = SearchText.MatchedWords(text, "cnatare").Select(m => text.Substring(m.Start, m.Length));

        words.Should().Equal("cântare");
    }
}
