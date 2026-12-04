using Avalonia;
using FluentAssertions;
using SDAHymns.Desktop.Controls;
using Xunit;

namespace SDAHymns.Tests.Rendering;

/// <summary>The screen check's label (D20): what the operator reads on the projector.</summary>
public class ScreenCheckTests
{
    [Fact]
    public void The_label_gives_the_screen_the_picture_the_margins_and_the_text()
    {
        var lines = ScreenCheckOverlay.Describe(
            new PixelSize(1600, 1200), 1.0, new Size(1440, 1080), "auto", new Thickness(120, 80, 120, 80), 89,
            (new Rect(160, 100, 1012, 854), 8));

        lines.Should().HaveCount(4);
        lines[0].Should().Contain("1600×1200").And.Contain("100 %");
        lines[1].Should().Contain("1440×1080");
        lines[2].Should().Contain("120").And.Contain("80");
        lines[3].Should().Contain("89 px").And.Contain("8").And.Contain("70 %").And.Contain("79 %");
    }

    [Fact]
    public void A_forced_format_is_named_and_no_text_means_no_text_line()
    {
        var lines = ScreenCheckOverlay.Describe(
            new PixelSize(3840, 2160), 3.0, new Size(1440, 1080), "4:3", new Thickness(120, 80, 120, 80), 89, null);

        lines.Should().HaveCount(3);
        lines[0].Should().Contain("3840×2160").And.Contain("300 %");
        lines[1].Should().Contain("4:3");
    }
}
