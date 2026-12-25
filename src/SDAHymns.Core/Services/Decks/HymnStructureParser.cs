using System.Text.RegularExpressions;

namespace SDAHymns.Core.Services.Decks;

/// <summary>
/// Turns a deck's slide text into a hymn: number, title, and sections in singing order.
/// </summary>
/// <remarks>
/// <para>
/// The rules here are shaped by what the 1256 decks in the library actually do, which is
/// not what a hymnbook would lead you to expect:
/// </para>
/// <list type="bullet">
///   <item>
///     Only 543 refrain slides say "Refren". Another 505 are the refrain repeated between
///     verses with no label at all, so <b>repetition is the primary signal and the label
///     is the secondary one</b> - the reverse of the obvious design.
///   </item>
///   <item>
///     134 hymns do not start at verse 1, 10 repeat a number and 4 skip one, so stated
///     numbers are a hint, not a source of truth.
///   </item>
///   <item>
///     125 slides hold more than one section, so a slide is not a unit of meaning.
///   </item>
/// </list>
/// </remarks>
public sealed partial class HymnStructureParser
{
    /// <summary>A title slide is short. Verse slides in this library run to eight lines or more.</summary>
    private const int MaxTitleSlideLines = 4;

    private readonly LegacyHymnIndex _index;

    public HymnStructureParser(LegacyHymnIndex? index = null) => _index = index ?? LegacyHymnIndex.Empty;

    public ParsedHymn Parse(SlideDeck deck)
    {
        var notes = new List<string>();
        var slides = deck.Slides.Select(HymnTextNormalizer.Normalize).ToList();

        var number = NumberFromFileName(deck.Path);
        var (title, source, bodyStart) = ResolveTitle(slides, number, notes);
        var body = WithoutSecondCopy(slides.Skip(bodyStart).ToList(), title, notes);
        var segments = WithoutRepeatedSlides(SplitIntoBlocks(body), notes);
        var sections = Classify(segments, notes);

        // The same observation can arise from several slides; report it once.
        return new ParsedHymn(number, title, source, sections, notes.Distinct().ToList());
    }

    // ---------- number and title ----------

    /// <summary>The file name is the one identifier every deck agrees on.</summary>
    private static int NumberFromFileName(string path)
    {
        var match = LeadingDigits().Match(Path.GetFileNameWithoutExtension(path));
        return match.Success ? int.Parse(match.Groups[1].Value) : 0;
    }

    /// <summary>
    /// Prefers index.xml, falls back to the title slide, then to the number alone.
    /// Also reports how many leading slides are titles rather than lyrics.
    /// </summary>
    private (string Title, TitleSource Source, int BodyStart) ResolveTitle(
        List<string> slides, int number, List<string> notes)
    {
        var first = slides.Count > 0 ? slides[0] : "";
        var indexed = number > 0 && _index.TryGetTitle(number, out var t) ? t : null;

        // A title slide usually carries the number. Some carry only the title (companioni
        // 1, exploratori 63, licurici 1); index.xml recognises those, which keeps the title
        // from being projected a second time as stanza 1.
        var isTitleSlide = LooksLikeTitleSlide(first) || CarriesOwnNumber(first, number)
                           || (indexed is not null && SameTitle(first, indexed));
        var bodyStart = isTitleSlide ? 1 : 0;

        if (!isTitleSlide && slides.Count > 0)
        {
            notes.Add("no title slide; first slide treated as lyrics");
        }

        if (indexed is not null)
        {
            return (indexed, TitleSource.LegacyIndex, bodyStart);
        }

        if (isTitleSlide)
        {
            var fromSlide = TitleFromSlide(first);
            if (fromSlide.Length > 0)
            {
                notes.Add("title taken from the deck; not in index.xml");
                return (fromSlide, TitleSource.TitleSlide, bodyStart);
            }
        }

        notes.Add("no usable title; falling back to the hymn number");
        return (number > 0 ? $"Imnul {number}" : "(fără titlu)", TitleSource.FileName, bodyStart);
    }

    /// <summary>
    /// A short slide with the hymn's own number on a line by itself is its title slide,
    /// wherever the number sits: exploratori 11 puts it under the title, and exploratori 63
    /// under two overlaid WordArt copies of it.
    /// </summary>
    private static bool CarriesOwnNumber(string slide, int number)
    {
        var lines = slide.Split('\n');
        return number > 0 && lines.Length <= MaxTitleSlideLines
            && lines.Any(line => line.Trim() == number.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>The slide shows the title and nothing else, ignoring numbers, case and punctuation.</summary>
    private static bool SameTitle(string slide, string title)
    {
        if (slide.Split('\n').Length > MaxTitleSlideLines)
        {
            return false;
        }

        // Diacritics are folded too: many exploratori decks are typed without them
        // ("Iti multumesc") while index.xml has "Îți mulțumesc".
        static string Key(string text) =>
            Whitespace().Replace(FoldDiacritics(Digits().Replace(HymnTextNormalizer.NormalizeForComparison(text), "")), "");

        var slideKey = Key(slide);
        return slideKey.Length > 0 && slideKey == Key(title);
    }

    private static string FoldDiacritics(string text)
    {
        var decomposed = text.Normalize(System.Text.NormalizationForm.FormD);
        var kept = decomposed.Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c)
                                         != System.Globalization.UnicodeCategory.NonSpacingMark);
        return new string(kept.ToArray()).Normalize(System.Text.NormalizationForm.FormC);
    }

    private static bool LooksLikeTitleSlide(string slide)
    {
        if (slide.Length == 0)
        {
            return true;   // an empty leading slide is a title slide with nothing on it
        }

        var lines = slide.Split('\n');
        if (lines.Length > MaxTitleSlideLines)
        {
            return false;
        }

        // Both title conventions in the library, plus decks whose first slide is the
        // bare hymn number.
        return ImnulTitle().IsMatch(slide) || NumberedLine().IsMatch(lines[0]) || BareNumber().IsMatch(lines[0]);
    }

    /// <summary>Strips "Imnul 737" / "422." from the title slide, leaving the name.</summary>
    private static string TitleFromSlide(string slide)
    {
        var text = ImnulTitle().Replace(slide, "");
        text = NumberedLine().Replace(text, "");
        return string.Join(" ", text.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                                    .Select(l => l.Trim())).Trim();
    }

    /// <summary>
    /// One deck (tineret 2) holds its hymn twice: after the last stanza comes the title slide again and a
    /// second, retyped copy. Shown in full, the hymn started over half way. When the title comes again and
    /// the slide after it opens with the same line as the first stanza, the deck ends before that title.
    /// </summary>
    private static List<string> WithoutSecondCopy(List<string> body, string title, List<string> notes)
    {
        static string FirstLine(string slide) =>
            FoldDiacritics(Digits().Replace(HymnTextNormalizer.NormalizeForComparison(slide.Split('\n')[0]), "")).Trim(' ', '.', ',');

        for (var i = 1; i + 1 < body.Count; i++)
        {
            if (SameTitle(body[i], title) && FirstLine(body[i + 1]).Length > 0 && FirstLine(body[i + 1]) == FirstLine(body[0]))
            {
                notes.Add("the deck holds the hymn twice; the second copy left out");
                return body.Take(i).ToList();
            }
        }

        return body;
    }

    // ---------- segmentation ----------

    /// <summary>
    /// The same numbered stanza on two slides in a row is one slide copied by mistake (hymn 434: "1." twice,
    /// the first without its refrain). It is shown once; numbered again as a new stanza it pushed every later
    /// number up by one, and the congregation got stanza 1, no refrain, stanza 1 again as "2.".
    /// </summary>
    private static List<Block> WithoutRepeatedSlides(List<Block> blocks, List<string> notes)
    {
        static string Key(Block block) => HymnTextNormalizer.NormalizeForComparison(string.Join("\n", block.Lines));

        var kept = new List<Block>(blocks.Count);
        foreach (var block in blocks)
        {
            if (kept.Count > 0 && kept[^1] is { Number: { } before } previous && block.Number == before
                && block.Slide != previous.Slide && Key(block) == Key(previous))
            {
                notes.Add($"stanza {before} is on two slides in a row; shown once");
                continue;
            }

            kept.Add(block);
        }

        return kept;
    }

    /// <param name="ContinuesStanza">
    /// Set when the deck marks the slide "(continuare - N)": a stanza too long for one
    /// slide, explicitly carried on.
    /// </param>
    /// <param name="Slide">Which deck slide the text came from, so sections that shared one stay together on screen.</param>
    /// <param name="Inferred">The number is worked out from the ones around it, not on the slide's text.</param>
    private sealed record Block(string Head, List<string> Lines, int? Number, bool Labelled, int? ContinuesStanza = null, int Slide = 0, bool Inferred = false);

    /// <summary>
    /// Splits slides into sections. A slide can hold several, and one section can run
    /// across two slides, so slide boundaries only start a new segment when the text
    /// itself does not say otherwise.
    /// </summary>
    private static List<Block> SplitIntoBlocks(IEnumerable<string> slides)
    {
        var segments = new List<Block>();
        var slideIndex = -1;

        foreach (var slide in slides)
        {
            slideIndex++;
            var lines = slide.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                             .Select(l => l.Trim())
                             .Where(l => l.Length > 0 && !NavigationLabel().IsMatch(l) && !Footer().IsMatch(l))
                             .SelectMany(SplitAtRefrainLabel)
                             .ToList();
            if (lines.Count == 0)
            {
                continue;
            }

            var continues = TakeContinuationMarker(lines);
            var firstOfSlide = segments.Count;

            Block? current = null;
            foreach (var line in lines)
            {
                var verse = NumberedLine().Match(line);
                var refrain = RefrainLabel().Match(line);

                if (verse.Success || refrain.Success)
                {
                    if (current is not null)
                    {
                        segments.Add(current);
                    }

                    var remainder = line[(verse.Success ? verse.Length : refrain.Length)..].Trim();
                    current = new Block(
                        line,
                        remainder.Length > 0 ? [remainder] : [],
                        verse.Success ? int.Parse(verse.Groups[1].Value) : null,
                        refrain.Success,
                        Slide: slideIndex);
                }
                else if (current is null)
                {
                    current = new Block(line, [line], null, false, Slide: slideIndex);
                }
                else
                {
                    current.Lines.Add(line);
                }
            }

            if (current is not null)
            {
                segments.Add(current);
            }

            if (continues is { } stanza)
            {
                // The marked text is the slide's unlabelled block; a "Refren:" or numbered
                // block on the same slide keeps its own meaning.
                for (var k = firstOfSlide; k < segments.Count; k++)
                {
                    if (segments[k].Number is null && !segments[k].Labelled)
                    {
                        segments[k] = segments[k] with { ContinuesStanza = stanza };
                        break;
                    }
                }
            }
        }

        return segments;
    }

    /// <summary>"... au căzut! Refren:" at the end of a lyric line (tineret 5 and 34): the label is a line of its own.</summary>
    private static IEnumerable<string> SplitAtRefrainLabel(string line)
    {
        var match = RefrainLabelAtLineEnd().Match(line);
        return match.Success ? [match.Groups[1].Value, match.Groups[2].Value] : [line];
    }

    /// <summary>
    /// The marker as the app shows it. The decks spell it four ways ("(continuare - 1)",
    /// "(continuare – 1)", "continuare 1 .", "CONTINUARE1."); it is shown, in one spelling,
    /// where a stanza shows its number.
    /// </summary>
    public static string ContinuationCaption(int stanza) =>
        $"(continuare – {stanza.ToString(System.Globalization.CultureInfo.InvariantCulture)})";

    /// <summary>
    /// Finds a "(continuare - N)" marker in a slide's lines and takes it out of the lyrics,
    /// returning N; the section shows it as its caption instead.
    /// </summary>
    /// <remarks>
    /// The marker is a separate text box, so in reading order it can land before the
    /// lyrics or after them (hymn 463 has both), and in the OOXML decks it shares a
    /// paragraph with the first lyric line ("continuare1. Precum noi..."). Left in the text it
    /// would sit wherever reading order put it, mid-lyrics or mangled, so it moves to the
    /// caption, where every deck's marker reads the same.
    /// </remarks>
    private static int? TakeContinuationMarker(List<string> lines)
    {
        for (var i = 0; i < lines.Count; i++)
        {
            var match = ContinuationMarker().Match(lines[i]);
            if (!match.Success)
            {
                continue;
            }

            var remainder = lines[i][match.Length..].Trim();
            if (remainder.Length > 0)
            {
                lines[i] = remainder;
            }
            else
            {
                lines.RemoveAt(i);
            }

            return int.Parse(match.Groups[1].Value);
        }

        return null;
    }

    // ---------- classification ----------

    private static List<HymnSection> Classify(List<Block> segments, List<string> notes)
    {
        var keys = segments.Select(s => HymnTextNormalizer.NormalizeForComparison(string.Join("\n", s.Lines)))
                           .ToList();

        // Repetition is what identifies an unlabelled refrain. Only unnumbered, unlabelled
        // text is eligible: a numbered stanza that happens to repeat is still a stanza.
        var repeated = keys
            .Where((k, i) => k.Length > 0 && segments[i].Number is null && !segments[i].Labelled
                             && segments[i].ContinuesStanza is null)
            .GroupBy(k => k)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToHashSet();

        var kinds = new SectionKind[segments.Count];
        var unlabelledRefrains = 0;

        for (var i = 0; i < segments.Count; i++)
        {
            var segment = segments[i];
            if (segment.ContinuesStanza is not null)
            {
                kinds[i] = SectionKind.Continuation;   // stated by the deck; never re-guessed
            }
            else if (segment.Labelled)
            {
                kinds[i] = SectionKind.Refrain;
            }
            else if (segment.Number is not null)
            {
                kinds[i] = SectionKind.Verse;
            }
            else if (repeated.Contains(keys[i]))
            {
                kinds[i] = SectionKind.Refrain;
                unlabelledRefrains++;
            }
            else
            {
                kinds[i] = SectionKind.Continuation;   // provisional; may become a verse below
            }
        }

        if (unlabelledRefrains > 0)
        {
            notes.Add($"{unlabelledRefrains} refrain slide(s) identified by repetition, not by a label");
        }

        var marked = segments.Count(s => s.ContinuesStanza is not null);
        if (marked > 0)
        {
            notes.Add($"{marked} slide(s) marked \"continuare\", joined to the stanza they carry on");
        }

        PromoteGapFillingVerses(segments, kinds, notes);
        (segments, kinds) = InNumberOrder(segments, kinds, notes);
        (segments, kinds) = WithRefrainAfterEveryStanza(segments, kinds, notes);

        // A hymn that never states a number still has stanzas; without this every slide
        // would be a continuation of nothing.
        if (kinds.All(k => k != SectionKind.Verse))
        {
            for (var i = 0; i < kinds.Length; i++)
            {
                if (kinds[i] == SectionKind.Continuation && segments[i].ContinuesStanza is null)
                {
                    kinds[i] = SectionKind.Verse;
                }
            }

            notes.Add("no verse numbers anywhere; each non-refrain slide treated as a stanza");
        }

        return Number(segments, kinds, notes);
    }

    /// <summary>
    /// Turns unlabelled slides into the stanzas whose numbers the deck does not state, when there are exactly
    /// as many of them as missing numbers: "_ 2. 3.", "_ _ 3.", "1. _ 3.".
    /// </summary>
    /// <remarks>
    /// In 133 decks PowerPoint draws the first stanza's "1." as an automatic list number, which is not in the
    /// slide's text (its editor turns a typed "1. " into one), so the first slide looked like a continuation
    /// and was projected without its number. Any other count is ambiguous: guessing would caption the wrong
    /// stanza, so those stay continuations, which preserves order without inventing a number.
    /// </remarks>
    private static void PromoteGapFillingVerses(List<Block> segments, SectionKind[] kinds, List<string> notes)
    {
        var candidates = new List<int>();
        var previous = 0;
        for (var i = 0; i < segments.Count; i++)
        {
            if (kinds[i] == SectionKind.Continuation && segments[i].ContinuesStanza is null)
            {
                candidates.Add(i);
                continue;
            }

            if (kinds[i] != SectionKind.Verse || segments[i].Number is not { } stated)
            {
                continue;
            }

            var missing = stated - previous - 1;
            if (missing > 0 && candidates.Count == missing)
            {
                for (var k = 0; k < candidates.Count; k++)
                {
                    kinds[candidates[k]] = SectionKind.Verse;
                    segments[candidates[k]] = segments[candidates[k]] with { Number = previous + k + 1, Inferred = true };
                    notes.Add($"unnumbered slide treated as stanza {previous + k + 1} (the deck does not state it)");
                }
            }
            else if (previous == 0 && missing == 1 && candidates.Count > 1)
            {
                // Whatever the others are, a hymn opens with its first stanza (exploratori 43: "_ _ 2.").
                kinds[candidates[0]] = SectionKind.Verse;
                segments[candidates[0]] = segments[candidates[0]] with { Number = 1, Inferred = true };
                notes.Add("unnumbered slide treated as stanza 1 (the deck does not state it)");
            }
            else if (missing > 0 && candidates.Count > 0)
            {
                notes.Add($"{missing} stanza number(s) missing before {stated} and {candidates.Count} unlabelled slides could be them; left unnumbered");
            }

            candidates.Clear();
            previous = Math.Max(previous, stated);
        }
    }

    /// <summary>
    /// A labelled refrain is sung after every stanza. Five decks (companioni 51, tineret 6, 12, 14, 54) show
    /// it after some stanzas only, as a hymnbook prints it once; the others get it too. Only when the deck
    /// has one refrain, labelled, right after its first stanza: a hymn that opens with its refrain, or has
    /// several, is left as the deck has it.
    /// </summary>
    private static (List<Block> Segments, SectionKind[] Kinds) WithRefrainAfterEveryStanza(
        List<Block> segments, SectionKind[] kinds, List<string> notes)
    {
        static string Key(Block block) => HymnTextNormalizer.NormalizeForComparison(string.Join("\n", block.Lines));

        var refrains = Enumerable.Range(0, segments.Count).Where(i => kinds[i] == SectionKind.Refrain).ToList();
        if (refrains.Count == 0 || refrains.Any(i => !segments[i].Labelled || segments[i].Lines.Count == 0)
            || refrains.Select(i => Key(segments[i])).Distinct().Count() != 1
            || segments.Count == 0 || kinds[0] != SectionKind.Verse || kinds.Take(refrains[0]).Count(k => k == SectionKind.Verse) != 1)
        {
            return (segments, kinds);
        }

        var refrain = segments[refrains[0]];
        var filled = new List<Block>();
        var filledKinds = new List<SectionKind>();
        var added = new List<int>();
        var stanza = 0;
        for (var i = 0; i < segments.Count; i++)
        {
            filled.Add(segments[i]);
            filledKinds.Add(kinds[i]);
            if (kinds[i] == SectionKind.Verse)
            {
                stanza++;
            }

            // The end of a stanza (its continuations included) with no refrain after it.
            var ends = kinds[i] != SectionKind.Refrain && (i + 1 == segments.Count || kinds[i + 1] == SectionKind.Verse);
            if (ends)
            {
                filled.Add(refrain with { Slide = -1 - i });   // a slide of its own, like the deck's
                filledKinds.Add(SectionKind.Refrain);
                added.Add(stanza);
            }
        }

        if (added.Count == 0)
        {
            return (segments, kinds);
        }

        notes.Add($"refrain added after stanza {string.Join(", ", added)}; the deck shows it only after some");
        return (filled, [.. filledKinds]);
    }

    /// <summary>
    /// 721 has the slide with "2." before the one with "1.": when the stanzas state every number from 1 up once,
    /// they are sung in that order, each with its refrain and continuations. Any other mix is left to
    /// <see cref="Number"/>, which cannot tell a wrong place from a wrong number.
    /// </summary>
    private static (List<Block> Segments, SectionKind[] Kinds) InNumberOrder(
        List<Block> segments, SectionKind[] kinds, List<string> notes)
    {
        var starts = Enumerable.Range(0, segments.Count).Where(i => kinds[i] == SectionKind.Verse).ToList();
        var numbers = starts.Select(i => segments[i].Number ?? 0).ToList();
        if (numbers.SequenceEqual(numbers.Order()) || !numbers.Order().SequenceEqual(Enumerable.Range(1, numbers.Count)))
        {
            return (segments, kinds);
        }

        var order = Enumerable.Range(0, starts[0]).Concat(
            Enumerable.Range(0, starts.Count)
                .OrderBy(stanza => numbers[stanza])
                .SelectMany(stanza =>
                {
                    var end = stanza + 1 < starts.Count ? starts[stanza + 1] : segments.Count;
                    return Enumerable.Range(starts[stanza], end - starts[stanza]);
                })).ToList();
        notes.Add($"stanzas put in order; the deck has them as {string.Join(", ", numbers)}");
        return (order.Select(i => segments[i]).ToList(), order.Select(i => kinds[i]).ToArray());
    }

    /// <summary>
    /// Assigns final stanza numbers. Stated numbers are kept when they are consistent;
    /// where a deck repeats or reverses them the sequence wins, because a duplicate number
    /// breaks navigation while a renumbered stanza only differs by its caption.
    /// </summary>
    private static List<HymnSection> Number(List<Block> segments, SectionKind[] kinds, List<string> notes)
    {
        var sections = new List<HymnSection>(segments.Count);
        var used = new HashSet<int>();
        var next = 1;
        var order = 1;
        var renumbered = 0;
        var lastStanza = 0;
        int? previousSlide = null;

        for (var i = 0; i < segments.Count; i++)
        {
            var segment = segments[i];
            var content = string.Join("\n", segment.Lines).Trim();
            if (content.Length == 0)
            {
                continue;
            }

            var number = 0;
            if (kinds[i] == SectionKind.Verse)
            {
                var stated = segment.Number;
                if (stated is { } value && value > 0 && used.Add(value))
                {
                    number = value;
                }
                else
                {
                    while (!used.Add(next))
                    {
                        next++;
                    }

                    number = next;
                    if (stated is not null)
                    {
                        renumbered++;
                    }
                }

                next = Math.Max(next, number + 1);
                lastStanza = number;
            }
            else if (kinds[i] == SectionKind.Continuation)
            {
                // The stanza it carries on: stated by a "continuare" marker, otherwise the
                // stanza just before it.
                number = segment.ContinuesStanza ?? lastStanza;
            }

            sections.Add(new HymnSection(
                kinds[i], number, content, order++,
                WasNumbered: segment.Number is not null && !segment.Inferred,
                WasLabelled: segment.Labelled,
                Caption: segment.ContinuesStanza is { } continued ? ContinuationCaption(continued) : null,
                SharesSlideWithPrevious: previousSlide == segment.Slide));
            previousSlide = segment.Slide;
        }

        if (renumbered > 0)
        {
            notes.Add($"{renumbered} stanza number(s) reassigned; the deck repeats or reverses them");
        }

        return sections;
    }

    // ---------- patterns ----------

    /// <summary>
    /// "1-30", "121-150": hyperlink buttons along the bottom of a few decks (tineret 42,
    /// companioni 17) that jump to other hymns. They are on the slide, but they are
    /// navigation, not lyrics, and would otherwise be projected under the refrain.
    /// </summary>
    [GeneratedRegex(@"^\d{1,3}\s*-\s*\d{1,3}$")]
    private static partial Regex NavigationLabel();

    /// <summary>
    /// "(continuare - 1)", "(continuare – 2)", "continuare 1 .", "CONTINUARE1." at the
    /// start of a line. Needs the full word, so lyrics like "Continuu-am de luptat"
    /// (hymn 787) are left alone.
    /// </summary>
    [GeneratedRegex(@"^\(?\s*continuare\s*[-–—]?\s*(\d{1,3})\s*\)?\s*\.?\s*", RegexOptions.IgnoreCase)]
    private static partial Regex ContinuationMarker();

    /// <summary>
    /// The footer of the 2013 decks (737-920): "845/920" and "IMNURI CREȘTINE 2013", small and grey at the
    /// bottom of every slide. Read as lyrics, they were projected as the last two lines of every stanza.
    /// </summary>
    [GeneratedRegex(@"^(?:\d{1,3}\s*/\s*\d{3}|IMNURI CREȘTINE(?:\s+\d{4})?)$")]
    private static partial Regex Footer();

    /// <summary>A lyric line that ends in the refrain's label.</summary>
    [GeneratedRegex(@"^(.*\S)\s+(refren\s*:)$", RegexOptions.IgnoreCase)]
    private static partial Regex RefrainLabelAtLineEnd();

    /// <summary>"1.", "12)" or "1 ." (814) at the start of a line, with or without a following space.</summary>
    [GeneratedRegex(@"^(\d{1,3})\s?[.)]\s*")]
    private static partial Regex NumberedLine();

    /// <summary>A line that is nothing but a number - some decks title a hymn that way.</summary>
    [GeneratedRegex(@"^\d{1,3}\s*$")]
    private static partial Regex BareNumber();

    /// <summary>
    /// "Refren:", "Refren :", "REFREN:" - including the six decks that run the label
    /// straight into the first line - or "Refren" alone on its line.
    /// <para>
    /// The colon is required unless the label is the whole line, because "Refrenul" and
    /// "Corul" are ordinary Romanian words that begin lyric lines. Matching them as labels
    /// silently splits a stanza in two. Every label spelling in the library satisfies this.
    /// </para>
    /// <para>
    /// The 2013 decks (737-920) write "R." ("R:" in 869), and hymn 713 ends on a "Refren final:".
    /// </para>
    /// </summary>
    [GeneratedRegex(@"^(?:refren(?:ul)?(?:\s+final)?\s*(?::\s*|$)|(?-i:R)\s?[.:]\s*)", RegexOptions.IgnoreCase)]
    private static partial Regex RefrainLabel();

    [GeneratedRegex(@"^\s*imnul\s+\d+\s*", RegexOptions.IgnoreCase)]
    private static partial Regex ImnulTitle();

    [GeneratedRegex(@"^0*(\d+)")]
    private static partial Regex LeadingDigits();

    [GeneratedRegex(@"\d+")]
    private static partial Regex Digits();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
