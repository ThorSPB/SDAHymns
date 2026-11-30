using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using SDAHymns.Core.Data;
using SDAHymns.Core.Data.Models;
using SDAHymns.Core.Services;

namespace SDAHymns.Tests.Services;

/// <summary>Queues are kept by themselves, named by date; a renamed one is saved (D7).</summary>
public class QueueStoreTests
{
    private static HymnsContext Context()
    {
        var context = new HymnsContext(new DbContextOptionsBuilder<HymnsContext>()
            .UseInMemoryDatabase($"queues-{Guid.NewGuid()}").Options);
        var book = new HymnCategory { Name = "Imnuri creștine", Slug = "crestine" };
        context.HymnCategories.Add(book);
        for (var n = 1; n <= 3; n++)
        {
            context.Hymns.Add(new Hymn { Id = n, Number = n * 10, Title = $"Imnul {n * 10}", Category = book });
        }

        context.SaveChanges();
        return context;
    }

    [Fact]
    public async Task The_queue_in_use_comes_back_in_order()
    {
        using var context = Context();
        var store = new QueueStore(context);

        var id = await store.SaveCurrentAsync(null, [3, 1], "Sâmbătă 28 nov, 10:14");
        var (current, hymns) = await store.LoadCurrentAsync();

        current.Should().Be(id);
        hymns.Select(h => h.Number).Should().Equal(30, 10);
    }

    [Fact]
    public async Task Saving_again_replaces_the_items_of_the_same_queue()
    {
        using var context = Context();
        var store = new QueueStore(context);
        var id = await store.SaveCurrentAsync(null, [1], "a");

        var again = await store.SaveCurrentAsync(id, [1, 2], "ignored");

        again.Should().Be(id);
        (await store.ListAsync(automatic: true)).Should().ContainSingle().Which.Count.Should().Be(2);
    }

    [Fact]
    public async Task An_empty_queue_is_not_kept()
    {
        using var context = Context();
        var store = new QueueStore(context);

        (await store.SaveCurrentAsync(null, [], "a")).Should().BeNull();
        (await store.ListAsync(automatic: true)).Should().BeEmpty();
    }

    [Fact]
    public async Task Clearing_keeps_the_queue_in_the_history_and_the_next_one_starts_fresh()
    {
        using var context = Context();
        var store = new QueueStore(context);
        var first = await store.SaveCurrentAsync(null, [1, 2], "first");

        await store.ReleaseCurrentAsync(first);
        var second = await store.SaveCurrentAsync(null, [3], "second");

        second.Should().NotBe(first);
        (await store.ListAsync(automatic: true)).Select(q => q.Name).Should().BeEquivalentTo("first", "second");
        (await store.LoadCurrentAsync()).Id.Should().Be(second);
    }

    [Fact]
    public async Task Renaming_moves_a_queue_to_the_saved_ones()
    {
        using var context = Context();
        var store = new QueueStore(context);
        var id = await store.SaveCurrentAsync(null, [1], "Sâmbătă 28 nov, 10:14");

        await store.RenameAsync(id!.Value, "  Botez  ");

        (await store.ListAsync(automatic: false)).Should().ContainSingle().Which.Name.Should().Be("Botez");
        (await store.ListAsync(automatic: true)).Should().BeEmpty();
    }
}
