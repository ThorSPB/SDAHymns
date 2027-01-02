using Avalonia;
using FluentAssertions;
using SDAHymns.Core.Models;
using SDAHymns.Desktop.Services;
using static SDAHymns.Desktop.Controls.WindowOrder;

namespace SDAHymns.Tests.Services;

/// <summary>When a projector stays on top, and what counts as hiding it (D43).</summary>
public class ProjectorOnTopTests
{
    private static readonly PixelRect Tv = new(3520, 0, 3840, 2160);

    private static Above Other(PixelRect at, bool ours = false, bool clickThrough = false) => new(1, at, ours, false, clickThrough);

    [Fact]
    public void AnotherProgramOverTheWholeScreen_HidesIt() => CoverOf(Tv, [Other(Tv)]).Should().NotBeNull();

    [Fact]
    public void AProjectorOnAnotherScreen_DoesNot() => CoverOf(Tv, [Other(new PixelRect(1920, 0, 1600, 1200))]).Should().BeNull();

    [Fact]
    public void ANotificationInACorner_DoesNot() => CoverOf(Tv, [Other(new PixelRect(6400, 1800, 900, 300))]).Should().BeNull();

    [Fact]
    public void OurOwnWindow_DoesNot() => CoverOf(Tv, [Other(Tv, ours: true)]).Should().BeNull();

    [Fact]
    public void ASeeThroughOverlay_DoesNot_ButWhatIsAboveItDoes()
    {
        CoverOf(Tv, [Other(Tv, clickThrough: true)]).Should().BeNull();
        CoverOf(Tv, [Other(Tv, clickThrough: true), Other(Tv)]).Should().NotBeNull();
    }

    [Theory]
    [InlineData(true, "1920,0,1600,1200", true)]     // the remote on the operator's screen
    [InlineData(true, "0,0,1920,1080", false)]       // a laptop alone, or the remote moved there: it must stay reachable
    [InlineData(false, "1920,0,1600,1200", false)]   // switched off
    public void StaysOnTop_OnlyWhereNoneOfOurWindowsIs(bool keep, string projector, bool stays) =>
        DisplayHost.StaysOnTop(keep, projector, ["0,0,1920,1080"]).Should().Be(stays);

    [Fact]
    public void OnByDefault_AlsoForPreferencesSavedBefore() =>
        System.Text.Json.JsonSerializer.Deserialize<RemoteWidgetSettings>("""{"PrefsVersion":6}""")!.ProjectorOnTop.Should().BeTrue();
}
