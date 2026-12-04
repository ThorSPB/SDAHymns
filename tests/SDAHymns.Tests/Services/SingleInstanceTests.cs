using FluentAssertions;
using SDAHymns.Desktop.Services;

namespace SDAHymns.Tests.Services;

/// <summary>One app per data folder (D15).</summary>
public class SingleInstanceTests
{
    [Fact]
    public void The_same_data_folder_gives_the_same_key_whatever_its_spelling()
    {
        var folder = Path.Combine(Path.GetTempPath(), "SDAHymns-key-test");

        SingleInstance.Key(folder).Should().Be(SingleInstance.Key(folder.ToUpperInvariant() + Path.DirectorySeparatorChar + "."));
        SingleInstance.Key(folder).Should().NotBe(SingleInstance.Key(folder + "-other"), "a test run with its own data runs beside the real app");
    }

    [Fact]
    public async Task A_second_start_finds_the_first_one_and_hands_it_its_arguments()
    {
        var key = SingleInstance.Key(Path.Combine(Path.GetTempPath(), "SDAHymns-" + Guid.NewGuid()));
        var received = new TaskCompletionSource<string[]>();
        await SingleInstance.Listen(key, args => received.TrySetResult(args)).WaitAsync(TimeSpan.FromSeconds(10));

        SingleInstance.Signal(key, ["--advanced", "x y"]).Should().BeTrue();

        received.Task.Wait(TimeSpan.FromSeconds(5)).Should().BeTrue();
        received.Task.Result.Should().Equal("--advanced", "x y");
    }
}

/// <summary>Live drag to reorder (D15): where the dragged row lands, and how far the others step aside.</summary>
public class ReorderDragTests
{
    private static readonly double[] Tops = [0, 40, 80, 120];
    private static readonly double[] Heights = [40, 40, 40, 40];

    [Theory]
    [InlineData(0, 0, 0)]      // not moved
    [InlineData(0, 19, 0)]     // its bottom (59) has not reached the next row's middle (60)
    [InlineData(0, 21, 1)]     // covers half of the next row: they swap
    [InlineData(0, 80, 2)]     // dropped right on row 2
    [InlineData(0, 120, 3)]    // to the end
    [InlineData(3, 101, 3)]    // its top (101) is still below row 2's middle (100)
    [InlineData(3, 99, 2)]     // its top passed row 2's middle: they swap (as 0 → 1 at 21 px)
    [InlineData(3, 40, 1)]     // dropped right on row 1
    [InlineData(3, 0, 0)]      // to the top
    public void A_row_takes_the_place_of_every_row_it_covers_half_of(int from, double draggedTop, int expected)
    {
        SDAHymns.Desktop.Controls.ReorderDrag.TargetIndex(Tops, Heights, from, draggedTop).Should().Be(expected);
    }

    [Fact]
    public void Rows_between_the_old_and_new_place_step_aside_by_the_dragged_rows_height()
    {
        // Row 0 dragged down to 2: rows 1 and 2 move up, 3 stays.
        SDAHymns.Desktop.Controls.ReorderDrag.ShiftFor(1, 0, 2, 40).Should().Be(-40);
        SDAHymns.Desktop.Controls.ReorderDrag.ShiftFor(2, 0, 2, 40).Should().Be(-40);
        SDAHymns.Desktop.Controls.ReorderDrag.ShiftFor(3, 0, 2, 40).Should().Be(0);

        // Row 3 dragged up to 1: rows 1 and 2 move down, 0 stays.
        SDAHymns.Desktop.Controls.ReorderDrag.ShiftFor(1, 3, 1, 40).Should().Be(40);
        SDAHymns.Desktop.Controls.ReorderDrag.ShiftFor(0, 3, 1, 40).Should().Be(0);
    }
}
