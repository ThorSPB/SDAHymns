using FluentAssertions;
using SDAHymns.Desktop.Services;
using Xunit;

namespace SDAHymns.Tests.Services;

/// <summary>The beacon's version says "update" only when it is newer than the running one (D17).</summary>
public class UpdateBeaconTests
{
    [Theory]
    [InlineData("0.18.1", "0.18.0", true)]
    [InlineData("0.19.0", "0.18.9", true)]
    [InlineData("1.0.0", "0.99.99", true)]
    [InlineData("0.18.10", "0.18.9", true)] // numeric, not text order
    [InlineData("0.18.0", "0.18.0", false)]
    [InlineData("0.17.9", "0.18.0", false)]
    [InlineData("0.18.1-beta", "0.18.0", true)] // a pre-release suffix is ignored
    [InlineData(null, "0.18.0", false)] // the beacon did not answer
    [InlineData("0.18.1", null, false)] // a development build never updates
    [InlineData("garbage", "0.18.0", false)]
    [InlineData("0.21.1-dev.10", "0.21.1-dev.9", true)] // D22: dev builds in SemVer order
    [InlineData("0.21.1", "0.21.1-dev.9", true)]        // the release after its dev builds
    [InlineData("0.21.1-dev.1", "0.21.0", true)]
    [InlineData("0.21.0", "0.21.1-dev.1", false)]       // a dev app is not offered the older stable
    public void IsNewer(string? candidate, string? current, bool expected) =>
        UpdateBeacon.IsNewer(candidate, current).Should().Be(expected);
}
