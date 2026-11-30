using System.Globalization;
using System.Text;

namespace SDAHymns.Core.Services.Search;

/// <summary>
/// Folds text into the form search compares: lowercase, no diacritics (both Romanian
/// spellings - ş/ș, ţ/ț), punctuation as spaces, single spaces.
/// </summary>
/// <remarks>
/// Case and diacritics never decide whether something matches (docs/DECISIONS.md D5): a
/// congregation member types "mariti", the hymn says "Măriți". They only decide ranking,
/// through <see cref="ContainsExactForm"/>.
/// </remarks>
public static class SearchText
{
    public static string Fold(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var decomposed = text.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        var lastWasSpace = true;

        foreach (var c in decomposed)
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(c);
            if (category == UnicodeCategory.NonSpacingMark)
            {
                continue;   // ă â î ș ț ş ţ -> a a i s t s t
            }

            if (char.IsLetterOrDigit(c))
            {
                builder.Append(char.ToLowerInvariant(c));
                lastWasSpace = false;
            }
            else if (!lastWasSpace)
            {
                builder.Append(' ');   // punctuation and whitespace both separate words
                lastWasSpace = true;
            }
        }

        return builder.ToString().TrimEnd();
    }

    /// <summary>
    /// The words of <paramref name="text"/> that a query matched, as (start, length) in the text as
    /// written: a word matches by the same rule search uses (a start of the word, or a typo in a
    /// longer one). Lists use it to show why a result is there.
    /// </summary>
    public static IReadOnlyList<(int Start, int Length)> MatchedWords(string text, string query)
    {
        var wanted = Words(Fold(query));
        var found = new List<(int, int)>();
        if (wanted.Length == 0 || string.IsNullOrEmpty(text))
        {
            return found;
        }

        for (var i = 0; i < text.Length;)
        {
            if (!char.IsLetterOrDigit(text[i]))
            {
                i++;
                continue;
            }

            var start = i;
            while (i < text.Length && (char.IsLetterOrDigit(text[i]) || CharUnicodeInfo.GetUnicodeCategory(text[i]) == UnicodeCategory.NonSpacingMark))
            {
                i++;
            }

            var word = Fold(text[start..i]);
            foreach (var w in wanted)
            {
                if (HymnSearchEngine.CloseEnough(word, w))
                {
                    found.Add((start, i - start));
                    break;
                }
            }
        }

        return found;
    }

    public static string[] Words(string folded) =>
        folded.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>
    /// True when the query appears exactly as typed - case and diacritics included, spacing
    /// and punctuation ignored. A query typed with capitals or ș ranks its exact matches first.
    /// </summary>
    public static bool ContainsExactForm(string text, string query)
    {
        static string Squash(string s) =>
            new(s.Normalize(NormalizationForm.FormC).Where(char.IsLetterOrDigit).ToArray());

        var q = Squash(query);
        return q.Length > 0 && Squash(text).Contains(q, StringComparison.Ordinal);
    }

    /// <summary>Optimal string alignment distance (Damerau-Levenshtein with adjacent swaps).</summary>
    public static int Distance(string a, string b, int max)
    {
        if (Math.Abs(a.Length - b.Length) > max)
        {
            return max + 1;
        }

        var d = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++)
        {
            d[i, 0] = i;
        }

        for (var j = 0; j <= b.Length; j++)
        {
            d[0, j] = j;
        }

        for (var i = 1; i <= a.Length; i++)
        {
            var rowMin = int.MaxValue;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                var value = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                {
                    value = Math.Min(value, d[i - 2, j - 2] + 1);
                }

                d[i, j] = value;
                rowMin = Math.Min(rowMin, value);
            }

            if (rowMin > max)
            {
                return max + 1;
            }
        }

        return d[a.Length, b.Length];
    }
}
