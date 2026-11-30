using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using SDAHymns.Core.Data;
using SDAHymns.Core.Data.Models;
using SDAHymns.Core.Services.Search;

namespace SDAHymns.Core.Services;

public interface ISearchService
{
    Task<List<HymnSearchResult>> SearchHymnsAsync(string query, string? categorySlug = null);

    /// <summary>
    /// Number, title and lyrics search, sectioned and ranked (docs/DECISIONS.md D5): hymns
    /// whose number is the query, then title matches, then lyrics matches with their line.
    /// </summary>
    Task<SearchResults> SearchAsync(string query, string? categorySlug = null);
    Task<List<Hymn>> GetRecentHymnsAsync(int count = 10);
    Task<List<Hymn>> GetFavoriteHymnsAsync();
    Task AddToRecentAsync(int hymnId);
    Task ToggleFavoriteAsync(int hymnId);
}

public partial class HymnSearchResult : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
{
    public int Id { get; set; }
    public int Number { get; set; }
    public string Title { get; set; } = string.Empty;
    public string CategoryName { get; set; } = string.Empty;
    public string CategorySlug { get; set; } = string.Empty;

    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    private bool _isFavorite;

    public int VerseCount { get; set; }
}

public class SearchService : ISearchService
{
    private readonly HymnsContext _context;

    public SearchService(HymnsContext context)
    {
        _context = context;
    }

    /// <summary>
    /// The search index, built once per database from every hymn's title and lyric lines.
    /// Hymn text changes only on import (a separate process), so it is never rebuilt while
    /// the app runs.
    /// </summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Lazy<Task<HymnSearchEngine>>> Engines = new();

    private Task<HymnSearchEngine>? _ownEngine;

    private Task<HymnSearchEngine> EngineAsync()
    {
        // Shared per database file. A provider without one (the in-memory database tests
        // use) gets an index of its own, built from what this context holds.
        if (!_context.Database.IsRelational())
        {
            return _ownEngine ??= BuildEngineAsync();
        }

        var key = _context.Database.GetConnectionString() ?? "default";
        return Engines.GetOrAdd(key, _ => new Lazy<Task<HymnSearchEngine>>(BuildEngineAsync)).Value;
    }

    private async Task<HymnSearchEngine> BuildEngineAsync()
    {
        var hymns = await _context.Hymns
            .AsNoTracking()
            .Select(h => new
            {
                h.Id,
                h.Number,
                h.Title,
                Slug = h.Category.Slug,
                Verses = h.Verses.OrderBy(v => v.DisplayOrder)
                    .Select(v => new { v.Content, v.Label, v.VerseNumber, v.IsContinuation }).ToList(),
            })
            .ToListAsync();

        return new HymnSearchEngine(hymns.Select(h => new SearchDocument(
            h.Id, h.Number, h.Title, h.Slug,
            h.Verses.SelectMany(v => v.Content.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(line => new SearchLine(line.Trim(),
                    v.Label ?? (v.VerseNumber > 0 && !v.IsContinuation ? $"{v.VerseNumber}." : null))))
             .ToList())));
    }

    /// <summary>Drops the cached index, e.g. after an import in this process.</summary>
    public static void InvalidateIndex() => Engines.Clear();

    public async Task<SearchResults> SearchAsync(string query, string? categorySlug = null) =>
        (await EngineAsync()).Search(query, categorySlug);

    public async Task<List<HymnSearchResult>> SearchHymnsAsync(string query, string? categorySlug = null)
    {
        var hymnsQuery = _context.Hymns
            .Include(h => h.Category)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(categorySlug))
        {
            hymnsQuery = hymnsQuery.Where(h => h.Category.Slug == categorySlug);
        }

        var all = await hymnsQuery
            .OrderBy(h => h.Number)
            .Select(h => new HymnSearchResult
            {
                Id = h.Id,
                Number = h.Number,
                Title = h.Title,
                CategoryName = h.Category.Name,
                CategorySlug = h.Category.Slug,
                IsFavorite = h.IsFavorite,
                VerseCount = h.Verses.Count,
            })
            .ToListAsync();

        if (string.IsNullOrWhiteSpace(query))
        {
            return all;
        }

        // The list keeps its old shape: number matches, then titles, then hymns found by their
        // lyrics, in the engine's order.
        var results = await SearchAsync(query, categorySlug);
        var byId = all.ToDictionary(h => h.Id);
        return results.ByNumber.Select(t => t.HymnId)
            .Concat(results.Titles.Select(t => t.HymnId))
            .Concat(results.Lyrics.Select(l => l.HymnId))
            .Distinct()
            .Where(byId.ContainsKey)
            .Select(id => byId[id])
            .ToList();
    }

    public async Task<List<Hymn>> GetRecentHymnsAsync(int count = 10)
    {
        return await _context.Hymns
            .Include(h => h.Category)
            .Where(h => h.LastAccessedAt != null)
            .OrderByDescending(h => h.LastAccessedAt)
            .Take(count)
            .ToListAsync();
    }

    public async Task<List<Hymn>> GetFavoriteHymnsAsync()
    {
        return await _context.Hymns
            .Include(h => h.Category)
            .Where(h => h.IsFavorite)
            .OrderBy(h => h.Number)
            .ToListAsync();
    }

    public async Task AddToRecentAsync(int hymnId)
    {
        var hymn = await _context.Hymns.FindAsync(hymnId);
        if (hymn != null)
        {
            hymn.LastAccessedAt = DateTime.UtcNow;
            hymn.AccessCount++;
            await _context.SaveChangesAsync();
        }
    }

    public async Task ToggleFavoriteAsync(int hymnId)
    {
        var hymn = await _context.Hymns.FindAsync(hymnId);
        if (hymn != null)
        {
            hymn.IsFavorite = !hymn.IsFavorite;
            await _context.SaveChangesAsync();
        }
    }
}
