using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SDAHymns.Core.Data;
using SDAHymns.Core.Data.Models;

namespace SDAHymns.Tests.Data;

/// <summary>
/// An update replaces the app folder; the user's settings, favourites and queues must survive it,
/// and the shipped hymns must still reach them (D11).
/// </summary>
public sealed class UserDatabaseTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"sdahymns-userdb-{Guid.NewGuid():N}");

    public UserDatabaseTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_root, recursive: true);
    }

    private string Shipped => Path.Combine(_root, "app", "hymns.db");

    private string DataDirectory => Path.Combine(_root, "data");

    private static HymnsContext Open(string path) =>
        new(new DbContextOptionsBuilder<HymnsContext>().UseSqlite($"Data Source={path};Pooling=False").Options);

    /// <summary>A shipped database: two hymns in Creștine, as an import would leave it.</summary>
    private void Ship(string title24 = "Măriți pe Isus prin cântare", string verse = "Cântați toți iubirea-I cea mare", bool withNewHymn = false)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Shipped)!);
        if (File.Exists(Shipped))
        {
            File.Delete(Shipped);
        }

        using var context = Open(Shipped);
        context.Database.Migrate();
        var book = context.HymnCategories.Single(c => c.Slug == "crestine");
        var now = DateTime.UtcNow;
        var hymns = new List<Hymn>
        {
            new() { Number = 24, Title = title24, Category = book, CreatedAt = now, UpdatedAt = now },
            new() { Number = 471, Title = "Eu sunt un sol trimis", Category = book, CreatedAt = now, UpdatedAt = now },
        };
        if (withNewHymn)
        {
            // A re-import inserts in another order: ids differ from the user's copy.
            hymns.Insert(0, new Hymn { Number = 920, Title = "Imnul nou", Category = book, CreatedAt = now, UpdatedAt = now });
        }

        context.Hymns.AddRange(hymns);
        context.SaveChanges();
        foreach (var hymn in hymns)
        {
            context.Verses.Add(new Verse { HymnId = hymn.Id, VerseNumber = 1, DisplayOrder = 1, Content = hymn.Number == 24 ? verse : hymn.Title, CreatedAt = now, UpdatedAt = now });
        }

        context.SaveChanges();
    }

    [Fact]
    public void The_first_start_copies_the_shipped_database_to_the_data_folder()
    {
        Ship();

        var path = UserDatabase.Prepare(Shipped, DataDirectory);

        path.Should().Be(Path.Combine(DataDirectory, "hymns.db"));
        using var context = Open(path);
        context.Hymns.Count().Should().Be(2);
    }

    [Fact]
    public void An_update_keeps_the_users_data_and_brings_the_new_hymns()
    {
        Ship();
        var path = UserDatabase.Prepare(Shipped, DataDirectory);
        int hymn24;
        using (var context = Open(path))
        {
            var hymn = context.Hymns.Single(h => h.Number == 24);
            hymn24 = hymn.Id;
            hymn.IsFavorite = true;
            hymn.AccessCount = 7;
            context.ServicePlans.Add(new ServicePlan
            {
                Name = "Sâmbătă",
                IsActive = true,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow,
                Items = [new ServicePlanItem { HymnId = hymn.Id, DisplayOrder = 0, CreatedAt = DateTime.UtcNow }],
            });
            context.AppSettings.Single().RemoteWidgetSettingsJson = "{\"Book\":\"tineret\"}";
            context.SaveChanges();
        }

        // The next release: a corrected title, a corrected verse, a new hymn, ids reshuffled.
        Ship(title24: "Măriți pe Isus prin cântare!", verse: "Cântați toți iubirea-I cea mare,", withNewHymn: true);
        UserDatabase.Prepare(Shipped, DataDirectory);

        using (var context = Open(path))
        {
            var hymn = context.Hymns.Include(h => h.Verses).Single(h => h.Number == 24);
            hymn.Id.Should().Be(hymn24, "what points at a hymn keeps pointing at it");
            hymn.Title.Should().Be("Măriți pe Isus prin cântare!");
            hymn.Verses.Should().ContainSingle().Which.Content.Should().Be("Cântați toți iubirea-I cea mare,");
            hymn.IsFavorite.Should().BeTrue();
            hymn.AccessCount.Should().Be(7);
            context.Hymns.Should().Contain(h => h.Number == 920);
            context.ServicePlanItems.Single().HymnId.Should().Be(hymn24);
            context.AppSettings.Single().RemoteWidgetSettingsJson.Should().Be("{\"Book\":\"tineret\"}");
        }

        File.Exists(path + ".bak").Should().BeTrue("the copy is backed up before it is touched");
    }

    [Fact]
    public void An_unchanged_shipped_database_leaves_the_users_copy_alone()
    {
        Ship();
        var path = UserDatabase.Prepare(Shipped, DataDirectory);
        using (var context = Open(path))
        {
            context.Verses.First().Content = "edited by hand";
            context.SaveChanges();
        }

        UserDatabase.Prepare(Shipped, DataDirectory);

        using var check = Open(path);
        check.Verses.First().Content.Should().Be("edited by hand", "nothing new was shipped, so nothing is merged");
    }
}
