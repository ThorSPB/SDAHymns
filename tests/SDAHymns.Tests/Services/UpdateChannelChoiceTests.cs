using FluentAssertions;
using SDAHymns.Core.Models;
using Xunit;

namespace SDAHymns.Tests.Services;

/// <summary>Setări › Despre › Canal de actualizări is a request, not a lock (D22).</summary>
public class UpdateChannelChoiceTests
{
    [Fact]
    public void Nothing_chosen_follows_the_install() =>
        new RemoteWidgetSettings().ResolveUpdateChannel("dev", "0.21.1-dev.45").Should().Be(((string?)null, false));

    [Fact]
    public void A_switch_on_its_way_keeps_asking_the_chosen_channel()
    {
        var prefs = new RemoteWidgetSettings { UpdateChannel = "stable", UpdateChannelChosenAt = "0.21.1-dev.45" };

        prefs.ResolveUpdateChannel("dev", "0.21.1-dev.45").Should().Be(("stable", true));
    }

    [Fact]
    public void A_switch_done_is_dropped()
    {
        var prefs = new RemoteWidgetSettings { UpdateChannel = "stable", UpdateChannelChosenAt = "0.21.1-dev.45" };

        prefs.ResolveUpdateChannel("stable", "0.21.0").Should().Be(((string?)null, false));
    }

    [Fact]
    public void A_setup_installed_since_wins()
    {
        // Back on stable, then a dev Setup installed by hand: the old "stable" must not pull it back.
        var prefs = new RemoteWidgetSettings { UpdateChannel = "stable", UpdateChannelChosenAt = "0.21.1-dev.45" };

        prefs.ResolveUpdateChannel("dev", "0.21.1-dev.47").Should().Be(((string?)null, false));
    }
}
