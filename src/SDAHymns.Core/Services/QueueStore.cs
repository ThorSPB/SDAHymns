using Microsoft.EntityFrameworkCore;
using SDAHymns.Core.Data;
using SDAHymns.Core.Data.Models;

namespace SDAHymns.Core.Services;

/// <summary>A kept queue as the lists show it.</summary>
public sealed record QueueSummary(int Id, string Name, bool IsAutomatic, int Count, DateTime UpdatedAt);

/// <summary>
/// Keeps queues (docs/DECISIONS.md D7): the one in use is saved as it changes, every queue stays
/// in the history named by its date, and a renamed one becomes a saved queue. Stored as
/// <see cref="ServicePlan"/>s with ordered <see cref="ServicePlanItem"/>s.
/// </summary>
public interface IQueueStore
{
    /// <summary>The queue in use when the app last closed, in order; empty when there is none.</summary>
    Task<(int? Id, List<Hymn> Hymns)> LoadCurrentAsync();

    /// <summary>Saves the queue in use. With no id a new automatic queue starts, named <paramref name="newName"/>.</summary>
    /// <returns>The queue's id; null when an empty, unsaved queue stays unsaved.</returns>
    Task<int?> SaveCurrentAsync(int? id, IReadOnlyList<int> hymnIds, string newName);

    /// <summary>Lets go of the queue in use (Clear): it stays in the history if it held anything.</summary>
    Task ReleaseCurrentAsync(int? id);

    Task<List<QueueSummary>> ListAsync(bool automatic);

    Task<List<Hymn>> GetHymnsAsync(int id);

    /// <summary>Names a queue; a named queue is a saved one.</summary>
    Task RenameAsync(int id, string name);

    Task DeleteAsync(int id);
}

public sealed class QueueStore(HymnsContext context) : IQueueStore
{
    /// <summary>The history keeps this many automatic queues; saved ones are kept until deleted.</summary>
    public const int HistoryLength = 50;

    public async Task<(int? Id, List<Hymn> Hymns)> LoadCurrentAsync()
    {
        var current = await context.ServicePlans
            .Where(p => p.IsActive)
            .OrderByDescending(p => p.UpdatedAt)
            .FirstOrDefaultAsync();

        return current is null ? (null, []) : (current.Id, await GetHymnsAsync(current.Id));
    }

    public async Task<int?> SaveCurrentAsync(int? id, IReadOnlyList<int> hymnIds, string newName)
    {
        var now = DateTime.UtcNow;
        var plan = id is null ? null : await context.ServicePlans.Include(p => p.Items).FirstOrDefaultAsync(p => p.Id == id);
        if (plan is null)
        {
            if (hymnIds.Count == 0)
            {
                return null;
            }

            await foreach (var other in context.ServicePlans.Where(p => p.IsActive).AsAsyncEnumerable())
            {
                other.IsActive = false;
            }

            plan = new ServicePlan { Name = newName, IsAutomatic = true, IsActive = true, CreatedAt = now };
            context.ServicePlans.Add(plan);
        }

        context.ServicePlanItems.RemoveRange(plan.Items);
        plan.Items = hymnIds.Select((hymnId, order) => new ServicePlanItem { HymnId = hymnId, DisplayOrder = order, CreatedAt = now }).ToList();
        plan.UpdatedAt = now;
        await context.SaveChangesAsync();
        await TrimHistoryAsync();
        return plan.Id;
    }

    public async Task ReleaseCurrentAsync(int? id)
    {
        var plan = id is null ? null : await context.ServicePlans.Include(p => p.Items).FirstOrDefaultAsync(p => p.Id == id);
        if (plan is null)
        {
            return;
        }

        if (plan.Items.Count == 0 && plan.IsAutomatic)
        {
            context.ServicePlans.Remove(plan);
        }
        else
        {
            plan.IsActive = false;
        }

        await context.SaveChangesAsync();
    }

    public async Task<List<QueueSummary>> ListAsync(bool automatic) =>
        await context.ServicePlans
            .Where(p => p.IsAutomatic == automatic)
            .OrderByDescending(p => p.UpdatedAt)
            .Select(p => new QueueSummary(p.Id, p.Name, p.IsAutomatic, p.Items.Count, p.UpdatedAt))
            .ToListAsync();

    public async Task<List<Hymn>> GetHymnsAsync(int id) =>
        (await context.ServicePlanItems
            .Where(i => i.ServicePlanId == id)
            .Include(i => i.Hymn).ThenInclude(h => h.Category)
            .OrderBy(i => i.DisplayOrder)
            .ToListAsync())
        .Select(i => i.Hymn)
        .ToList();

    public async Task RenameAsync(int id, string name)
    {
        var plan = await context.ServicePlans.FindAsync(id);
        if (plan is null || string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        plan.Name = name.Trim();
        plan.IsAutomatic = false;
        plan.UpdatedAt = DateTime.UtcNow;
        await context.SaveChangesAsync();
    }

    public async Task DeleteAsync(int id)
    {
        var plan = await context.ServicePlans.FindAsync(id);
        if (plan is not null)
        {
            context.ServicePlans.Remove(plan);
            await context.SaveChangesAsync();
        }
    }

    private async Task TrimHistoryAsync()
    {
        var old = await context.ServicePlans
            .Where(p => p.IsAutomatic && !p.IsActive)
            .OrderByDescending(p => p.UpdatedAt)
            .Skip(HistoryLength)
            .ToListAsync();
        if (old.Count > 0)
        {
            context.ServicePlans.RemoveRange(old);
            await context.SaveChangesAsync();
        }
    }
}
