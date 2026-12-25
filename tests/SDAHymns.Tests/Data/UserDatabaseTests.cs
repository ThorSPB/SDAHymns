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

    // ---------- damaged, and repaired (D39) ----------

    private string User => Path.Combine(DataDirectory, "hymns.db");

    private void Favourite()
    {
        using var context = Open(User);
        context.Hymns.Single(h => h.Number == 24).IsFavorite = true;
        context.SaveChanges();
    }

    private bool IsFavourite()
    {
        using var context = Open(User);
        return context.Hymns.Single(h => h.Number == 24).IsFavorite;
    }

    /// <summary>What a power cut or a bad disk leaves: a header that looks right and pages that are not.</summary>
    private static void Damage(string path)
    {
        var bytes = File.ReadAllBytes(path);
        new Random(3).NextBytes(bytes.AsSpan(4096, Math.Min(bytes.Length - 4096, 200_000)));
        File.WriteAllBytes(path, bytes);
    }

    [Theory]
    [InlineData("pages")]
    [InlineData("junk")]
    [InlineData("empty")]
    public void A_damaged_database_is_replaced_by_the_last_starts_copy(string how)
    {
        Ship();
        UserDatabase.Prepare(Shipped, DataDirectory);
        Favourite();
        UserDatabase.Prepare(Shipped, DataDirectory);   // this start's copy has the favourite
        switch (how)
        {
            case "pages": Damage(User); break;
            case "junk": File.WriteAllText(User, "not a database at all, and long enough to be looked at as one"); break;
            default: File.WriteAllBytes(User, []); break;
        }

        var said = new List<string>();
        UserDatabase.Prepare(Shipped, DataDirectory, said.Add);

        IsFavourite().Should().BeTrue("the settings, favourites and history come back");
        said.Should().ContainSingle().Which.Should().Contain("last start's copy");
        Directory.GetFiles(DataDirectory, "hymns.damaged-*.db").Should().ContainSingle("it is kept, for whoever wants to look");
        UserDatabase.Prepare(Shipped, DataDirectory, said.Add);
        said.Should().HaveCount(1, "it is sound again");
        IsFavourite().Should().BeTrue();
    }

    [Fact]
    public void With_its_copy_damaged_too_the_shipped_hymns_take_their_place()
    {
        Ship();
        UserDatabase.Prepare(Shipped, DataDirectory);
        UserDatabase.Prepare(Shipped, DataDirectory);
        Damage(User);
        Damage(User + ".bak");

        UserDatabase.Prepare(Shipped, DataDirectory);

        using var context = Open(User);
        context.Hymns.Count().Should().Be(2);
        context.Verses.Single(v => v.Hymn.Number == 24).Content.Should().Be("Cântați toți iubirea-I cea mare");
    }

    /// <summary>A second app, a virus scan, a backup program: busy is not damaged.</summary>
    [Fact]
    public void A_database_that_is_busy_is_never_thrown_away()
    {
        Ship();
        UserDatabase.Prepare(Shipped, DataDirectory);
        Favourite();
        using (var other = new SqliteConnection($"Data Source={User};Pooling=False;Default Timeout=1"))
        {
            other.Open();
            using var command = other.CreateCommand();
            command.CommandText = "BEGIN EXCLUSIVE";
            command.ExecuteNonQuery();

            var act = () => UserDatabase.Prepare(Shipped, DataDirectory);
            act.Should().Throw<SqliteException>();
        }

        Directory.GetFiles(DataDirectory, "hymns.damaged-*").Should().BeEmpty();
        IsFavourite().Should().BeTrue();
    }

    [Fact]
    public void A_repair_puts_every_hymn_in_again_and_keeps_what_is_the_users()
    {
        Ship();
        UserDatabase.Prepare(Shipped, DataDirectory);
        Favourite();
        using (var context = Open(User))
        {
            context.Verses.RemoveRange(context.Verses.Where(v => v.Hymn.Number == 24));
            context.Hymns.Remove(context.Hymns.Single(h => h.Number == 471));
            context.SaveChanges();
        }

        UserDatabase.Prepare(Shipped, DataDirectory);
        using (var context = Open(User))
        {
            context.Hymns.Count().Should().Be(1, "nothing new was shipped, so an ordinary start leaves it");
        }

        UserDatabase.AskRepair(DataDirectory);
        UserDatabase.Prepare(Shipped, DataDirectory);

        using (var context = Open(User))
        {
            context.Hymns.Count().Should().Be(2);
            context.Verses.Single(v => v.Hymn.Number == 24).Content.Should().Be("Cântați toți iubirea-I cea mare");
        }

        IsFavourite().Should().BeTrue();
        File.Exists(Path.Combine(DataDirectory, "repair")).Should().BeFalse("once is enough");
    }
}
