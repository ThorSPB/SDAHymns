namespace SDAHymns.Core.Services.Search;

/// <summary>How well a title or a lyric line matched; lower is better.</summary>
public enum MatchTier
{
    /// <summary>The whole text is the query.</summary>
    Exact = 0,

    /// <summary>The text starts with the query.</summary>
    StartsWith = 1,

    /// <summary>The query's words appear in order (each a start of a word), or the query is inside the text.</summary>
    InOrder = 2,

    /// <summary>All the query's words appear, in any order.</summary>
    AllWords = 3,

    /// <summary>All words appear allowing a typo in the longer ones.</summary>
    Typo = 4,
}

/// <summary>One hymn as search sees it.</summary>
/// <param name="Lines">Every lyric line, with the caption of its section ("1.", "Refren").</param>
public sealed record SearchDocument(int HymnId, int Number, string Title, string CategorySlug, IReadOnlyList<SearchLine> Lines);

public sealed record SearchLine(string Text, string? Caption);

public sealed record TitleHit(int HymnId, int Number, string Title, string CategorySlug, MatchTier Tier, bool ExactForm);

/// <param name="Line">The matching lyric line, as written.</param>
/// <param name="Caption">The section it is in: "1.", "Refren", …</param>
public sealed record LyricHit(int HymnId, int Number, string Title, string CategorySlug, string Line, string? Caption, MatchTier Tier, bool ExactForm);

/// <param name="ByNumber">Hymns whose number is the query, when it is all digits.</param>
public sealed record SearchResults(IReadOnlyList<TitleHit> ByNumber, IReadOnlyList<TitleHit> Titles, IReadOnlyList<LyricHit> Lyrics)
{
    public static readonly SearchResults Empty = new([], [], []);
}

/// <summary>
/// Finds hymns by number, title or lyrics, forgiving everything a person would forgive
/// (docs/DECISIONS.md D5): case, diacritics, punctuation, word order, a typo.
/// </summary>
/// <remarks>
/// Results come in two sections - titles, then lyrics (a hymn already found by its title is
/// not repeated there) - each ranked by <see cref="MatchTier"/>, then by whether the query
/// appears exactly as typed, then by hymn number. The index is built once: the library is
/// small (~1,250 hymns, ~25,000 lines) and only changes on import.
/// </remarks>
public sealed class HymnSearchEngine
{
    /// <summary>Words shorter than this must match exactly; longer ones may carry a typo.</summary>
    private const int TypoMinLength = 4;

    private readonly IReadOnlyList<Indexed> _documents;

    public HymnSearchEngine(IEnumerable<SearchDocument> documents)
    {
        _documents = documents.Select(d => new Indexed(
            d,
            Folded.Of(d.Title),
            d.Lines.Select(l => (l, Folded.Of(l.Text))).ToList())).ToList();
    }

    public SearchResults Search(string query, string? categorySlug = null, int limitPerSection = 50)
    {
        var raw = query?.Trim() ?? string.Empty;
        var q = Folded.Of(raw);
        if (q.Text.Length == 0)
        {
            return SearchResults.Empty;
        }

        var scope = _documents.Where(d => categorySlug is null || d.Document.CategorySlug == categorySlug).ToList();

        var byNumber = raw.All(char.IsDigit) && int.TryParse(raw, out var number)
            ? scope.Where(d => d.Document.Number == number)
                   .Select(d => Hit(d, MatchTier.Exact, exactForm: true)).ToList()
            : [];

        var titles = new List<TitleHit>();
        foreach (var doc in scope)
        {
            if (Match(doc.Title, q) is { } tier)
            {
                titles.Add(Hit(doc, tier, SearchText.ContainsExactForm(doc.Document.Title, raw)));
            }
        }

        var titled = titles.Select(t => t.HymnId).Concat(byNumber.Select(t => t.HymnId)).ToHashSet();
        var lyrics = new List<LyricHit>();
        foreach (var doc in scope.Where(d => !titled.Contains(d.Document.HymnId)))
        {
            LyricHit? best = null;
            foreach (var (line, folded) in doc.Lines)
            {
                if (Match(folded, q) is not { } tier)
                {
                    continue;
                }

                var candidate = new LyricHit(doc.Document.HymnId, doc.Document.Number, doc.Document.Title,
                    doc.Document.CategorySlug, line.Text, line.Caption, tier, SearchText.ContainsExactForm(line.Text, raw));
                if (best is null || Rank(candidate) < Rank(best))
                {
                    best = candidate;
                }
            }

            if (best is not null)
            {
                lyrics.Add(best);
            }
        }

        return new SearchResults(
            byNumber,
            titles.OrderBy(t => t.Tier).ThenBy(t => !t.ExactForm).ThenBy(t => t.Number).Take(limitPerSection).ToList(),
            lyrics.OrderBy(l => l.Tier).ThenBy(l => !l.ExactForm).ThenBy(l => l.Number).Take(limitPerSection).ToList());
    }

    /// <summary>Tier first, then exact form: lower is better.</summary>
    private static int Rank(LyricHit hit) => (int)hit.Tier * 2 + (hit.ExactForm ? 0 : 1);

    private static TitleHit Hit(Indexed doc, MatchTier tier, bool exactForm) =>
        new(doc.Document.HymnId, doc.Document.Number, doc.Document.Title, doc.Document.CategorySlug, tier, exactForm);

    /// <summary>The best tier at which <paramref name="target"/> matches the query, or null.</summary>
    internal static MatchTier? Match(Folded target, Folded query)
    {
        if (target.Text.Length == 0)
        {
            return null;
        }

        if (target.Text == query.Text)
        {
            return MatchTier.Exact;
        }

        if (target.Text.StartsWith(query.Text, StringComparison.Ordinal))
        {
            return MatchTier.StartsWith;
        }

        if (target.Text.Contains(query.Text, StringComparison.Ordinal) || InOrder(target.Words, query.Words))
        {
            return MatchTier.InOrder;
        }

        if (query.Words.All(w => target.Words.Any(t => t.StartsWith(w, StringComparison.Ordinal))))
        {
            return MatchTier.AllWords;
        }

        if (query.Words.Any(w => w.Length >= TypoMinLength)
            && query.Words.All(w => target.Words.Any(t => CloseEnough(t, w))))
        {
            return MatchTier.Typo;
        }

        return null;
    }

    /// <summary>Each query word starts a target word, in the query's order.</summary>
    private static bool InOrder(string[] target, string[] query)
    {
        var at = 0;
        foreach (var word in query)
        {
            while (at < target.Length && !target[at].StartsWith(word, StringComparison.Ordinal))
            {
                at++;
            }

            if (at == target.Length)
            {
                return false;
            }

            at++;
        }

        return true;
    }

    /// <summary>
    /// A word matches when it starts the target word, or - if it is long enough - is one
    /// edit away from the target word or from the target's start of the same length
    /// ("isu" types on, "cantare"/"cnatare" swaps, "marti" misses a letter).
    /// </summary>
    internal static bool CloseEnough(string target, string word)
    {
        if (target.StartsWith(word, StringComparison.Ordinal))
        {
            return true;
        }

        if (word.Length < TypoMinLength)
        {
            return false;
        }

        var allowed = word.Length >= 8 ? 2 : 1;
        var prefix = target.Length > word.Length ? target[..word.Length] : target;
        return SearchText.Distance(prefix, word, allowed) <= allowed
            || SearchText.Distance(target, word, allowed) <= allowed;
    }

    internal sealed record Folded(string Text, string[] Words)
    {
        public static Folded Of(string? text)
        {
            var folded = SearchText.Fold(text);
            return new Folded(folded, SearchText.Words(folded));
        }
    }

    private sealed record Indexed(SearchDocument Document, Folded Title, IReadOnlyList<(SearchLine Line, Folded Folded)> Lines);
}
