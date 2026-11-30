using Microsoft.EntityFrameworkCore;
using SDAHymns.Core.Data;
using SDAHymns.Core.Data.Models;

namespace SDAHymns.Core.Services;

public interface IHymnDisplayService
{
    Task<Hymn?> GetHymnByNumberAsync(int hymnNumber, string categorySlug);
    Task<List<Verse>> GetVersesForHymnAsync(int hymnId);
    Task UpdateAudioRecordingAsync(AudioRecording audioRecording);

    /// <summary>The hymn books in display order, with how many hymns each holds.</summary>
    Task<List<HymnBook>> GetBooksAsync();
}

/// <param name="Slug">"crestine", "tineret", …</param>
/// <param name="HighestNumber">The largest hymn number in the book, for "1–920".</param>
public sealed record HymnBook(string Slug, string Name, int Count, int HighestNumber);

public class HymnDisplayService : IHymnDisplayService
{
    private readonly HymnsContext _context;

    public HymnDisplayService(HymnsContext context)
    {
        _context = context;
    }

    public async Task<Hymn?> GetHymnByNumberAsync(int hymnNumber, string categorySlug)
    {
        return await _context.Hymns
            .Include(h => h.Category)
            .Include(h => h.Verses.OrderBy(v => v.DisplayOrder))
            .FirstOrDefaultAsync(h =>
                h.Number == hymnNumber &&
                h.Category.Slug == categorySlug);
    }

    public async Task<List<Verse>> GetVersesForHymnAsync(int hymnId)
    {
        return await _context.Verses
            .Where(v => v.HymnId == hymnId)
            .OrderBy(v => v.DisplayOrder)
            .ToListAsync();
    }

    public async Task UpdateAudioRecordingAsync(AudioRecording audioRecording)
    {
        _context.AudioRecordings.Update(audioRecording);
        await _context.SaveChangesAsync();
    }

    public async Task<List<HymnBook>> GetBooksAsync()
    {
        var books = await _context.HymnCategories
            .OrderBy(c => c.DisplayOrder)
            .Select(c => new { c.Slug, c.Name, Count = c.Hymns.Count, Highest = c.Hymns.Max(h => (int?)h.Number) ?? 0 })
            .ToListAsync();

        return books.Select(b => new HymnBook(b.Slug, b.Name, b.Count, b.Highest)).ToList();
    }
}
