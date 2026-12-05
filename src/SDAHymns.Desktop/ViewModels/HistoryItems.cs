using CommunityToolkit.Mvvm.ComponentModel;
using SDAHymns.Core.Services.Search;
using SDAHymns.Desktop.Services;

namespace SDAHymns.Desktop.ViewModels;

/// <summary>A row of Istoric (D31): a service's header or one hymn of it.</summary>
public abstract class HistoryItem : ObservableObject;

/// <summary>"Azi" on the left; "10:02–10:58 · 4 imnuri" and ⋯ on the right.</summary>
public sealed class HistoryHeader(PlayedService service, string label, string span) : HistoryItem
{
    public PlayedService Service { get; } = service;

    public string Label { get; } = label;

    public string Span { get; } = span;
}

/// <summary>"10:09 · 24 · Măriți pe Isus prin cântare · 4 min", or ÎN DIRECT for the hymn on screen.</summary>
public sealed partial class HistoryRow(PlayedHymn played) : HistoryItem
{
    public PlayedHymn Played { get; } = played;

    /// <summary>The row as the rest of the app knows a hymn (to stage, show or queue it).</summary>
    public HymnRow Row { get; } = new(played.HymnId, played.Number, played.Title, played.Book, "", false);

    public string Time => Played.At.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);

    public int Number => Played.Number;

    public string Title => Played.Title;

    public string Duration => PlayHistory.Duration(Played.Seconds);

    /// <summary>The hymn on screen now: the newest row of it that has not left the screen.</summary>
    [ObservableProperty]
    private bool _isLive;
}

public static class HistoryList
{
    /// <summary>
    /// The services as rows, newest first, with a header each; with a query, only the hymns whose number starts
    /// with it or whose title holds it (case, diacritics and punctuation folded), and only services left with any.
    /// </summary>
    public static List<HistoryItem> Build(IReadOnlyList<PlayedService> services, string? query, DateTime today)
    {
        var folded = SearchText.Fold(query).Trim();
        var digits = query?.Trim() ?? "";
        bool Matches(PlayedHymn h) => folded.Length == 0
            || (digits.All(char.IsDigit) && h.Number.ToString(System.Globalization.CultureInfo.InvariantCulture).StartsWith(digits, StringComparison.Ordinal))
            || SearchText.Fold(h.Title).Contains(folded, StringComparison.Ordinal);

        var items = new List<HistoryItem>();
        foreach (var service in services)
        {
            var hymns = service.Hymns.Where(Matches).ToList();
            if (hymns.Count == 0)
            {
                continue;
            }

            items.Add(new HistoryHeader(service, PlayHistory.DayLabel(service.Start, today), PlayHistory.Span(service)));
            items.AddRange(hymns.Select(h => new HistoryRow(h)));
        }

        return items;
    }

    /// <summary>Marks the hymn on screen: the newest row of the live hymn still on screen (no duration yet).</summary>
    public static void MarkLive(IEnumerable<HistoryItem> items, int? liveHymnId)
    {
        var rows = items.OfType<HistoryRow>().ToList();
        var live = liveHymnId is { } id
            ? rows.Where(r => r.Played.HymnId == id && r.Played.Seconds <= 0).MaxBy(r => r.Played.At)
            : null;
        foreach (var row in rows)
        {
            row.IsLive = ReferenceEquals(row, live);
        }
    }
}
