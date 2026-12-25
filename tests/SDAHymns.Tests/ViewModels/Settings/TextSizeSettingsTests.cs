using FluentAssertions;
using Moq;
using SDAHymns.Core.Data.Models;
using SDAHymns.Core.Models;
using SDAHymns.Core.Services;
using SDAHymns.Desktop.Rendering;
using SDAHymns.Desktop.ViewModels;

namespace SDAHymns.Tests.ViewModels.Settings;

public class TextSizeSettingsTests
{
    /// <summary>
    /// The church, December 2026: every start with Echilibrat on, opening the main window (which loads this
    /// page) switched "Niciodată mai mare de 86" off and saved that (D36).
    /// </summary>
    [Theory]
    [InlineData("hymn", 86)]
    [InlineData("hymn", 74)]
    [InlineData("balanced", 86)]
    [InlineData("slide", 86)]
    public async Task Opening_the_settings_page_keeps_the_saved_ceiling(string mode, int ceiling)
    {
        var prefs = new RemoteWidgetSettings { PrefsVersion = 6, TextSizeMode = mode, TextCeilingOn = true, TextCeiling = ceiling };
        var store = new Mock<ISettingsService>();
        store.Setup(s => s.LoadRemoteWidgetSettingsAsync()).ReturnsAsync(prefs);
        var profiles = new Mock<IDisplayProfileService>();
        profiles.Setup(p => p.GetAllProfilesAsync()).ReturnsAsync([]);
        var hymns = Mock.Of<IHymnDisplayService>();
        var live = new MainWindowViewModel(hymns, Mock.Of<IUpdateService>(), Mock.Of<ISearchService>(), profiles.Object, Mock.Of<IAudioPlayerService>(), store.Object);
        var page = new SettingsViewModel(store.Object, profiles.Object, hymns, live);

        await page.InitializeAsync();

        prefs.TextCeilingOn.Should().BeTrue();
        prefs.TextCeiling.Should().Be(ceiling, "per hymn, any limit but 86 went back to 86");
        page.Ceiling.Should().Be(ceiling);
        page.CeilingOn.Should().BeTrue();
        page.SizeMode.Should().Be(mode);

        page.CeilingOn = false;
        prefs.TextCeilingOn.Should().BeFalse("a change by hand is still saved");
        store.Verify(s => s.SaveRemoteWidgetSettingsAsync(prefs), Times.Once);
        TextSize.Set("hymn", 0);
    }
}
