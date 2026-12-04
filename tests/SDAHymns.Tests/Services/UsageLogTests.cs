using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SDAHymns.Core.Data;
using SDAHymns.Core.Data.Models;
using SDAHymns.Desktop.Services;
using Xunit;

namespace SDAHymns.Tests.Services;

/// <summary>The history of what was projected (D21).</summary>
public class UsageLogTests
{
    [Fact]
    public async Task A_shown_hymn_gets_a_row_and_then_its_duration()
    {
        var services = new ServiceCollection();
        var name = Guid.NewGuid().ToString();
        services.AddDbContext<HymnsContext>(o => o.UseInMemoryDatabase(name));
        var provider = services.BuildServiceProvider();
        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HymnsContext>();
            db.Hymns.Add(new Hymn { Id = 386, Number = 386, Title = "Veniți, căci vreau a spune!", CategoryId = 1 });
            await db.SaveChangesAsync();
        }

        var log = new UsageLog(provider.GetRequiredService<IServiceScopeFactory>());
        var at = new DateTime(2026, 12, 4, 19, 40, 0);
        var id = await log.StartAsync(386, at);
        await log.FinishAsync(id!.Value, TimeSpan.FromSeconds(212.4));

        using var check = provider.CreateScope();
        var row = check.ServiceProvider.GetRequiredService<HymnsContext>().UsageStatistics.Single();
        row.HymnId.Should().Be(386);
        row.UsedAt.Should().Be(at);
        row.DisplayDurationSeconds.Should().Be(212);
    }
}
