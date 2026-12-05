using Avalonia.Input;
using FluentAssertions;
using SDAHymns.Desktop.Services;

namespace SDAHymns.Tests.Services;

public class PressLogTests
{
    [Fact]
    public void A_line_is_local_time_kind_and_tab_separated_fields()
    {
        var line = PressLog.Line(new DateTime(2026, 12, 6, 10, 41, 3, 512), "press", "key=PageDown", "shown=18.7");

        line.Should().Be("2026-12-06 10:41:03.512\tpress\tkey=PageDown\tshown=18.7");
    }

    [Fact]
    public void Percentiles_are_nearest_rank()
    {
        double[] sorted = [10, 20, 30, 40, 100];

        PressLog.Percentile(sorted, 0.5).Should().Be(30);
        PressLog.Percentile(sorted, 0.95).Should().Be(100);
        PressLog.Percentile([], 0.5).Should().BeNull();
    }

    [Theory]
    [InlineData(Key.D5, KeyModifiers.None, true)]
    [InlineData(Key.NumPad7, KeyModifiers.None, true)]
    [InlineData(Key.A, KeyModifiers.Shift, true)]
    [InlineData(Key.PageDown, KeyModifiers.None, false)]
    [InlineData(Key.Space, KeyModifiers.None, false)]
    [InlineData(Key.Back, KeyModifiers.None, false)]
    [InlineData(Key.Z, KeyModifiers.Control, false)]
    public void Typing_keys_are_told_from_keys_that_drive_the_show(Key key, KeyModifiers modifiers, bool typing)
    {
        PressLog.IsTyping(new KeyEventArgs { Key = key, KeyModifiers = modifiers }).Should().Be(typing);
    }
}
