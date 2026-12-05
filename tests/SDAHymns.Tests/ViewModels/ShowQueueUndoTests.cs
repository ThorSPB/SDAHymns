using FluentAssertions;
using Moq;
using SDAHymns.Core.Data.Models;
using SDAHymns.Core.Services;
using SDAHymns.Desktop.Localization;
using SDAHymns.Desktop.ViewModels;

namespace SDAHymns.Tests.ViewModels;

/// <summary>The queue's undo (D32): a removal, a move or a clear comes back with Ctrl Z, and goes again with Ctrl Y.</summary>
public class ShowQueueUndoTests
{
    private static ShowQueue Queue(out List<string?> said)
    {
        Strings.Use("ro");
        var display = new MainWindowViewModel(
            Mock.Of<IHymnDisplayService>(), Mock.Of<IUpdateService>(), Mock.Of<ISearchService>(),
            Mock.Of<IDisplayProfileService>(), Mock.Of<IAudioPlayerService>(), Mock.Of<ISettingsService>());
        var queue = new ShowQueue(display);
        var heard = new List<string?>();
        queue.Undoable += heard.Add;
        said = heard;
        foreach (var n in new[] { 24, 471, 386 })
        {
            queue.Add(new Hymn { Id = n, Number = n, Title = $"Imn {n}" });
        }

        return queue;
    }

    private static IEnumerable<int> Numbers(ShowQueue queue) => queue.Items.Select(i => i.Number);

    [Fact]
    public void A_removed_hymn_comes_back_in_its_place()
    {
        var queue = Queue(out var said);

        queue.Remove(queue.Items[1]);
        Numbers(queue).Should().Equal(24, 386);
        said[^1].Should().Be("471 a fost scos din coadă");

        queue.Undo();
        Numbers(queue).Should().Equal(24, 471, 386);
        queue.Redo();
        Numbers(queue).Should().Equal(24, 386);
    }

    [Fact]
    public async Task A_cleared_queue_comes_back_whole()
    {
        var queue = Queue(out var said);

        await queue.ClearAsync();
        queue.Items.Should().BeEmpty();
        said[^1].Should().Be("Coada a fost golită");

        queue.Undo();
        Numbers(queue).Should().Equal(24, 471, 386);
    }

    [Fact]
    public void A_move_is_undone_and_a_new_change_forgets_the_redo()
    {
        var queue = Queue(out _);

        queue.Move(queue.Items[0], 2);
        Numbers(queue).Should().Equal(471, 386, 24);
        queue.Undo();
        Numbers(queue).Should().Equal(24, 471, 386);

        queue.Add(new Hymn { Id = 1, Number = 1, Title = "Imn 1" });
        queue.CanRedo.Should().BeFalse();
        queue.Undo();
        Numbers(queue).Should().Equal(24, 471, 386);
    }
}

/// <summary>The compact remote's slots (D33): DESCHIDERE is the first hymn, ÎNCHIDERE stays last.</summary>
public class ShowQueueSlotTests
{
    private static Hymn H(int n) => new() { Id = n, Number = n, Title = $"Imn {n}" };

    private static ShowQueue Queue()
    {
        Strings.Use("ro");
        var display = new MainWindowViewModel(
            Mock.Of<IHymnDisplayService>(), Mock.Of<IUpdateService>(), Mock.Of<ISearchService>(),
            Mock.Of<IDisplayProfileService>(), Mock.Of<IAudioPlayerService>(), Mock.Of<ISettingsService>());
        return new ShowQueue(display);
    }

    [Fact]
    public void Hymns_added_any_other_way_go_between_the_opening_and_the_closing()
    {
        var queue = Queue();
        queue.SetOpening(H(24));
        queue.SetClosing(H(471));

        queue.Add(H(386));
        queue.Add(H(583));

        queue.Items.Select(i => i.Number).Should().Equal(24, 386, 583, 471);
        queue.OpeningItem!.Number.Should().Be(24);
        queue.ClosingItem!.Number.Should().Be(471);
        queue.BetweenCount.Should().Be(2);
    }

    [Fact]
    public void A_slot_typed_again_replaces_its_hymn_in_place()
    {
        var queue = Queue();
        queue.SetOpening(H(24));
        queue.Add(H(386));
        queue.SetClosing(H(471));

        queue.SetOpening(H(1));
        queue.SetClosing(H(2));

        queue.Items.Select(i => i.Number).Should().Equal(1, 386, 2);
    }

    [Fact]
    public void A_closing_hymn_alone_leaves_the_opening_empty_and_undo_keeps_the_pin()
    {
        var queue = Queue();
        queue.SetClosing(H(471));

        queue.OpeningItem.Should().BeNull();
        queue.SetOpening(H(24));
        queue.Items.Select(i => i.Number).Should().Equal(24, 471);

        queue.Remove(queue.ClosingItem!);
        queue.ClosingPinned.Should().BeFalse();
        queue.Undo();
        queue.ClosingPinned.Should().BeTrue();
        queue.ClosingItem!.Number.Should().Be(471);
    }
}
