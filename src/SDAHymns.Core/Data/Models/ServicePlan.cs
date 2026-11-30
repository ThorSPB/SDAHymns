namespace SDAHymns.Core.Data.Models;

public class ServicePlan
{
    public int Id { get; set; }

    public required string Name { get; set; }  // "Sabbath Morning - Dec 3"
    public string? Description { get; set; }
    public DateTime? ServiceDate { get; set; }

    // Navigation
    public ICollection<ServicePlanItem> Items { get; set; } = new List<ServicePlanItem>();

    // Status
    public bool IsActive { get; set; } = false;  // The queue in use now (one at a time)

    /// <summary>
    /// Kept by itself and named by its date (the queue history); renaming one makes it a saved
    /// queue, apart from the automatic ones (docs/DECISIONS.md D7).
    /// </summary>
    public bool IsAutomatic { get; set; } = true;

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
