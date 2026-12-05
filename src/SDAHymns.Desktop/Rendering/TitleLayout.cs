using System.Text.RegularExpressions;

namespace SDAHymns.Desktop.Rendering;

/// <param name="Lines">The title's lines; with the number inline, the first starts with it ("24. Măriți…").</param>
/// <param name="FontSize">One size for every line.</param>
/// <param name="Wrap">Even the floor could not fit the widest line: let the text wrap rather than overflow.</param>
public sealed record TitleLines(IReadOnlyList<string> Lines, double FontSize, bool Wrap);

/// <summary>
/// Where a title slide's title breaks (D28; the design's SPEC §8 "Title on several lines", `titleLayout` in
/// its slide.js). Before, the title was fitted on one line and wrapped by itself, wherever the width ran out
/// ("random" breaks, and long titles drawn small).
/// <list type="number">
/// <item>One line only while it fits at the full size; otherwise two lines, or three when that is at least
/// 15 % bigger and the title has five or more words.</item>
/// <item>Each break has a quality: after punctuation 1, before a dash or "(" 0.97, before a joining word or a
/// capitalised pronoun 0.93, any space 0.85, inside a name 0.7, after a dash 0.6; never inside "( )", right
/// after the number, or leaving a lone word of three letters or fewer.</item>
/// <item>A layout's score: its size (capped at <c>breakSize</c>) × its breaks' qualities × (0.6 + 0.4 × shortest ÷
/// longest line); lines more uneven than 40 % lose 20 % (a closing "(canon)" may stand alone). The design weighs
/// evenness 0.1; on the real fonts that broke "Când val / de durere mă poartă spre cer" (D28).</item>
/// <item>One size for every line, the largest at which the widest fits (with the lyrics' 0.97 safety), up to
/// <c>maxSize</c>. Breaks are chosen against the design's 96 px (<c>breakSize</c>) even where the app draws titles
/// up to 120: scored against 120, a bigger two-line layout beat the natural break.</item>
/// </list>
/// </summary>
public static partial class TitleLayout
{
    private const double ReferenceSize = 100;
    private const double Safety = 0.97;

    private static readonly HashSet<string> Joiners = new(StringComparer.Ordinal)
    {
        "și", "iar", "dar", "că", "ca", "când", "unde", "cum", "care", "ce", "de", "din", "pe", "în", "la", "spre", "cu",
        "pentru", "prin", "peste", "sau", "nici", "ori", "fără", "până",
    };

    private static readonly HashSet<string> Pronouns = new(StringComparer.Ordinal)
    {
        "Se", "Îl", "Te", "Ți", "Îi", "Tu", "El", "Lui", "Ție", "Tău", "Ta", "Său", "Sa", "Ne", "Le",
    };

    /// <summary>Lays a title out.</summary>
    /// <param name="number">"24." when the number starts the title's first line; null when it is drawn on its own.</param>
    /// <param name="title">The title.</param>
    /// <param name="width">The width the lines may take.</param>
    /// <param name="maxSize">The size a title grows to.</param>
    /// <param name="minSize">The floor; below it the text wraps.</param>
    /// <param name="regular">Measures the title as drawn.</param>
    /// <param name="bold">Measures the number as drawn (bold); only used with <paramref name="number"/>.</param>
    /// <param name="breakSize">One line while it fits at this size; the size breaks are scored against.</param>
    public static TitleLines Lay(string? number, string title, double width, double maxSize, double minSize, ITextMeasurer regular, ITextMeasurer bold, double breakSize = 96)
    {
        var text = number is null ? title.Trim() : $"{number} {title.Trim()}";
        var extra = number is null ? 0 : (bold.Width(number, ReferenceSize) - regular.Width(number, ReferenceSize)) / ReferenceSize;
        double Ems(string line, bool first) => regular.Width(line, ReferenceSize) / ReferenceSize + (first ? extra : 0);
        var maxWidth = width * Safety;
        TitleLines Out(IReadOnlyList<string> lines, double size) =>
            new(lines, Math.Floor(Math.Clamp(size, minSize, maxSize)), size < minSize);

        var one = maxWidth / Math.Max(Ems(text, true), 0.01);
        if (one >= breakSize)
        {
            return Out([text], one);
        }

        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var n = words.Length;
        var quality = new double[n];
        for (var i = 1; i < n; i++)
        {
            quality[i] = BreakQuality(words, i, number is not null);
        }

        Candidate? Evaluate(int[] cuts)
        {
            var bounds = new List<int> { 0 };
            bounds.AddRange(cuts);
            bounds.Add(n);
            var lines = new List<string>();
            var q = 1.0;
            for (var j = 0; j + 1 < bounds.Count; j++)
            {
                var lineWords = words[bounds[j]..bounds[j + 1]];
                if (lineWords.Length == 0 || (lineWords.Length == 1 && Letters(lineWords[0]) <= 3))
                {
                    return null;
                }

                lines.Add(string.Join(' ', lineWords));
            }

            foreach (var cut in cuts)
            {
                if (quality[cut] == 0)
                {
                    return null;
                }

                q *= quality[cut];
            }

            var widths = lines.Select((line, j) => Ems(line, j == 0)).ToList();
            var size = maxWidth / widths.Max();

            // A closing "( … )" may stand alone; otherwise the shortest line should be at least 40 % of the longest.
            var balanced = widths.Where((_, j) => !lines[j].StartsWith('(')).ToList();
            var ratio = balanced.Count > 1 ? balanced.Min() / balanced.Max() : 1;
            if (ratio < 0.4)
            {
                q *= 0.8;
            }

            return new Candidate(lines, size, Math.Min(size, breakSize) * q * (0.6 + 0.4 * ratio));
        }

        Candidate? best2 = null, best3 = null;
        for (var i = 1; i < n; i++)
        {
            if (Evaluate([i]) is { } c && (best2 is null || c.Score > best2.Score))
            {
                best2 = c;
            }
        }

        if (n >= 5)
        {
            for (var i = 1; i < n; i++)
            {
                for (var j = i + 1; j < n; j++)
                {
                    if (Evaluate([i, j]) is { } c && (best3 is null || c.Score > best3.Score))
                    {
                        best3 = c;
                    }
                }
            }
        }

        var pick = best2 ?? new Candidate([text], one, 0);
        if (best3 is not null && (best2 is null
            || (Math.Min(best3.Size, breakSize) >= 1.15 * Math.Min(best2.Size, breakSize) && best2.Size < breakSize * 0.85)))
        {
            pick = best3;
        }

        return Out(pick.Lines, pick.Size);
    }

    /// <summary>How good a break between words[i - 1] and words[i] is; 0 = never.</summary>
    public static double BreakQuality(IReadOnlyList<string> words, int i, bool numbered)
    {
        var prev = words[i - 1];
        var next = words[i];
        if (numbered && i == 1)
        {
            return 0;   // never right after "24."
        }

        var before = string.Join(' ', words.Take(i));
        if (before.Count(c => c == '(') > before.Count(c => c == ')'))
        {
            return 0;   // inside ( … )
        }

        if (prev is "–" or "—" or "-")
        {
            return 0.6;   // a dash does not end a line
        }

        if (EndsWithPause().IsMatch(prev))
        {
            return 1;   // after punctuation: the natural pause
        }

        if (next is "–" or "—" || next.StartsWith('('))
        {
            return 0.97;
        }

        if (Joiners.Contains(next.ToLowerInvariant()) || Pronouns.Contains(next))
        {
            return 0.93;   // a clause starts
        }

        if (char.IsUpper(prev[0]) && char.IsUpper(next[0]) && i > (numbered ? 2 : 1))
        {
            return 0.7;   // inside a name: "Domnul Hristos"
        }

        return 0.85;
    }

    private static int Letters(string word) => word.Count(char.IsLetter);

    [GeneratedRegex(@"([,;:!?]|\.\.\.|…)$")]
    private static partial Regex EndsWithPause();

    private sealed record Candidate(IReadOnlyList<string> Lines, double Size, double Score);
}
