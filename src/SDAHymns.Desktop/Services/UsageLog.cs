using Microsoft.Extensions.DependencyInjection;
using SDAHymns.Core.Data;
using SDAHymns.Core.Data.Models;

namespace SDAHymns.Desktop.Services;

/// <summary>
/// What was projected and for how long (D21): one UsageStatistics row per hymn shown on the
/// projectors, written when it comes up and given its duration when it goes, so a service can be
/// looked back on (and rendered again) afterwards. Each write has its own database context.
/// </summary>
public sealed class UsageLog(IServiceScopeFactory scopes)
{
    public async Task<int?> StartAsync(int hymnId, DateTime at)
    {
        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<HymnsContext>();
            var row = new UsageStatistic { HymnId = hymnId, UsedAt = at };
            db.UsageStatistics.Add(row);
            await db.SaveChangesAsync();
            return row.Id;
        }
        catch (Exception ex)
        {
            ErrorLog.Write("usage log", ex);
            return null;
        }
    }

    public async Task FinishAsync(int id, TimeSpan shown)
    {
        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<HymnsContext>();
            if (await db.UsageStatistics.FindAsync(id) is { } row)
            {
                row.DisplayDurationSeconds = (int)Math.Round(shown.TotalSeconds);
                await db.SaveChangesAsync();
            }
        }
        catch (Exception ex)
        {
            ErrorLog.Write("usage log", ex);
        }
    }
}
