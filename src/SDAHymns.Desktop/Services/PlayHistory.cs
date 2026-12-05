using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SDAHymns.Core.Data;
using SDAHymns.Desktop.Localization;

namespace SDAHymns.Desktop.Services;

/// <summary>A hymn put on screen: when, and how long it stayed (0 while it is still on).</summary>
public sealed record PlayedHymn(int UsageId, int HymnId, int Number, string Title, string Book, DateTime At, int Seconds);

/// <summary>The hymns of one service, in the order they were sung.</summary>
public sealed record PlayedService(DateTime Start, DateTime End, IReadOnlyList<PlayedHymn> Hymns);

/// <summary>
/// Istoric (D31; the design's round 6): every hymn put on screen, from the usage log (D21), grouped by
/// service. A gap of 90 minutes or more between one hymn leaving the screen and the next starts a new
/// service; the newest service comes first, its hymns in the order they were sung; the same hymn shown again
/// straight after is one row. Kept for a year.
/// </summary>
public sealed class PlayHistory(IServiceScopeFactory scopes)
{
    public static readonly TimeSpan ServiceGap = TimeSpan.FromMinutes(90);

    public static readonly TimeSpan KeepFor = TimeSpan.FromDays(365);

    /// <summary>Every hymn shown in the last year, grouped by service.</summary>
    public async Task<IReadOnlyList<PlayedService>> LoadAsync()
    {
        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<HymnsContext>();
            var since = DateTime.Now - KeepFor;
            var rows = await db.UsageStatistics.AsNoTracking()
                .Where(u => u.UsedAt >= since)
                .OrderBy(u => u.UsedAt)
                .Select(u => new PlayedHymn(u.Id, u.HymnId, u.Hymn.Number, u.Hymn.Title, u.Hymn.Category.Slug, u.UsedAt, u.DisplayDurationSeconds))
                .ToListAsync();
            return Group(rows);
        }
        catch (Exception ex)
        {
            ErrorLog.Write("history", ex);
            return [];
        }
    }

    /// <summary>Drops what is older than a year (at start).</summary>
    public async Task PruneAsync()
    {
        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<HymnsContext>();
            var before = DateTime.Now - KeepFor;
            await db.UsageStatistics.Where(u => u.UsedAt < before).ExecuteDeleteAsync();
        }
        catch (Exception ex)
        {
            ErrorLog.Write("history", ex);
        }
    }

    /// <summary>Groups hymns (in any order) into services, newest service first.</summary>
    public static IReadOnlyList<PlayedService> Group(IEnumerable<PlayedHymn> played)
    {
        var services = new List<PlayedService>();
        var current = new List<PlayedHymn>();
        var end = DateTime.MinValue;
        foreach (var hymn in played.OrderBy(p => p.At))
        {
            if (current.Count > 0 && hymn.At - end >= ServiceGap)
            {
                services.Add(new PlayedService(current[0].At, end, current));
                current = [];
            }

            // The same hymn put up again straight after (the display closed and opened again) is one row: its
            // first time, the time it stayed in all, and on screen still if its last showing is.
            if (current.Count > 0 && current[^1].HymnId == hymn.HymnId)
            {
                var first = current[^1];
                current[^1] = first with { UsageId = hymn.UsageId, Seconds = hymn.Seconds <= 0 ? 0 : first.Seconds + hymn.Seconds };
            }
            else
            {
                current.Add(hymn);
            }

            var left = hymn.At.AddSeconds(Math.Max(0, hymn.Seconds));
            end = left > end ? left : end;
        }

        if (current.Count > 0)
        {
            services.Add(new PlayedService(current[0].At, end, current));
        }

        services.Reverse();
        return services;
    }

    /// <summary>"Azi · Sâmbătă 5 dec", "Ieri · Vineri 4 dec", then "Joi 3 dec".</summary>
    public static string DayLabel(DateTime day, DateTime today)
    {
        var culture = CultureInfo.CurrentUICulture;
        var text = day.ToString(day.Year == today.Year ? "dddd d MMM" : "dddd d MMM yyyy", culture).Replace(".", "", StringComparison.Ordinal);
        text = char.ToUpper(text[0], culture) + text[1..];
        return day.Date == today.Date ? $"{Strings.Get("history.today")} · {text}"
            : day.Date == today.Date.AddDays(-1) ? $"{Strings.Get("history.yesterday")} · {text}"
            : text;
    }

    /// <summary>"19:05–19:52 · 3 imnuri".</summary>
    public static string Span(PlayedService service) =>
        $"{service.Start:HH:mm}–{service.End:HH:mm} · {Strings.Count("count.hymns", service.Hymns.Count)}";

    /// <summary>"4 min", "&lt; 1 min"; empty while it is still on screen.</summary>
    public static string Duration(int seconds) => seconds <= 0 ? ""
        : seconds < 60 ? Strings.Get("history.lessThanMinute")
        : Strings.Format("history.minutes", ("m", (int)Math.Round(seconds / 60.0)));

    /// <summary>The list one service copies to the clipboard: "381 Cine-i gata?" per line.</summary>
    public static string AsText(PlayedService service) =>
        string.Join(Environment.NewLine, service.Hymns.Select(h => $"{h.Number.ToString(CultureInfo.InvariantCulture)} {h.Title}"));
}
