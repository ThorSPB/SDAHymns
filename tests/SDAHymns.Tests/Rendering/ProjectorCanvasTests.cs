using FluentAssertions;
using SDAHymns.Desktop.Views;
using Xunit;

namespace SDAHymns.Tests.Rendering;

/// <summary>Each projector window lays the slide out for its own screen (D19).</summary>
public class ProjectorCanvasTests
{
    [Theory]
    [InlineData(1600, 1200, 1440)] // the church's 4:3 projector
    [InlineData(1024, 768, 1440)]
    [InlineData(3840, 2160, 1920)] // its 4K TV
    [InlineData(1280, 720, 1920)]  // the same TV in Windows' scaled pixels
    [InlineData(1920, 1200, 1728)] // 16:10
    [InlineData(1280, 1024, 1350)] // 5:4
    [InlineData(2560, 1080, 2560)] // 21:9
    public void Automat_fits_the_screens_own_shape(double width, double height, double canvas) =>
        DisplayWindow.CanvasWidthFor(width, height, "auto").Should().Be(canvas);

    [Theory]
    [InlineData("4:3", 1440)]
    [InlineData("16:9", 1920)]
    public void A_forced_format_applies_to_every_screen(string mode, double canvas)
    {
        DisplayWindow.CanvasWidthFor(1600, 1200, mode).Should().Be(canvas);
        DisplayWindow.CanvasWidthFor(3840, 2160, mode).Should().Be(canvas);
    }

    [Theory]
    [InlineData(500, 1000, 1080)]  // a portrait screen: never narrower than square
    [InlineData(5000, 1000, 2700)] // never wider than 2.5:1
    public void Odd_shapes_are_kept_within_reason(double width, double height, double canvas) =>
        DisplayWindow.CanvasWidthFor(width, height, "auto").Should().Be(canvas);
}
