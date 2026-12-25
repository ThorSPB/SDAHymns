using FluentAssertions;
using Moq;
using SDAHymns.Core.Data.Models;
using SDAHymns.Core.Models;
using SDAHymns.Core.Services;
using SDAHymns.Desktop.Localization;
using SDAHymns.Desktop.ViewModels;

namespace SDAHymns.Tests.ViewModels;

/// <summary>The main window's navigation: the sidebar, back and forward (D13).</summary>
public class AppShellTests
{
    public AppShellTests() => Strings.Use("ro");

    private static async Task<AppShellViewModel> Create()
    {
        var hymns = new Mock<IHymnDisplayService>();
        hymns.Setup(s => s.GetBooksAsync()).ReturnsAsync([
            new HymnBook("crestine", "Imnuri crestine", 920, 920),
            new HymnBook("tineret", "Imnuri tineret", 69, 69),
        ]);
        hymns.Setup(s => s.GetHymnListAsync(It.IsAny<string>())).ReturnsAsync((string slug) =>
            [new HymnListItem(slug == "crestine" ? 1 : 2, 1, "Imnul 1", slug, 3, false, false)]);
        var search = new Mock<ISearchService>();
        search.Setup(s => s.GetRecentHymnsAsync(It.IsAny<int>())).ReturnsAsync([]);
        search.Setup(s => s.GetFavoriteHymnsAsync()).ReturnsAsync([]);
        var profiles = new Mock<IDisplayProfileService>();
        profiles.Setup(s => s.GetAllProfilesAsync()).ReturnsAsync([]);
        var live = new MainWindowViewModel(hymns.Object, Mock.Of<IUpdateService>(), search.Object, profiles.Object,
            Mock.Of<IAudioPlayerService>(), Mock.Of<ISettingsService>());
        var shell = new AppShellViewModel(hymns.Object, search.Object, live, new ShowQueue(live)) { SearchDelay = TimeSpan.Zero };
        await shell.InitializeAsync();
        return shell;
    }

    [Fact]
    public async Task A_book_is_highlighted_only_while_its_hymns_are_the_list()
    {
        var shell = await Create();

        shell.Books[0].IsCurrent.Should().BeTrue();
        shell.ShowQueueViewCommand.Execute(null);

        shell.Books.Should().OnlyContain(b => !b.IsCurrent, "Coadă is selected, not the book");
        shell.IsQueueView.Should().BeTrue();
    }

    [Fact]
    public async Task Choosing_the_same_book_again_comes_back_to_it()
    {
        var shell = await Create();
        shell.ShowQueueViewCommand.Execute(null);

        shell.SelectBookCommand.Execute(shell.Books[0]);

        shell.IsBookView.Should().BeTrue();
        shell.Books[0].IsCurrent.Should().BeTrue();
    }

    [Fact]
    public async Task Choosing_a_book_with_the_list_folded_unfolds_it()
    {
        var shell = await Create();
        shell.ToggleListCommand.Execute(null);
        shell.IsListCollapsed.Should().BeTrue();

        shell.SelectBookCommand.Execute(shell.Books[0]);

        shell.IsListCollapsed.Should().BeFalse("a click on a book shows its hymns, even the book already open");
        shell.IsBookView.Should().BeTrue();
    }

    [Fact]
    public async Task Back_and_forward_walk_the_places_visited()
    {
        var shell = await Create();
        shell.SelectBookCommand.Execute(shell.Books[1]);
        await shell.ShowFavoritesCommand.ExecuteAsync(null);
        shell.ShowSettingsCommand.Execute(null);

        shell.GoBack();
        shell.IsFavoritesView.Should().BeTrue();
        shell.IsLibrary.Should().BeTrue();

        shell.GoBack();
        shell.IsBookView.Should().BeTrue();
        shell.Book!.Slug.Should().Be("tineret");

        shell.GoForward();
        shell.IsFavoritesView.Should().BeTrue();
        shell.CanGoForward.Should().BeTrue();
    }

    [Fact]
    public async Task The_gear_goes_back_to_where_you_were()
    {
        var shell = await Create();
        shell.ShowQueueViewCommand.Execute(null);
        shell.ShowSettingsCommand.Execute(null);

        shell.ShowSettingsCommand.Execute(null);

        shell.IsLibrary.Should().BeTrue();
        shell.IsQueueView.Should().BeTrue();
    }

    [Fact]
    public async Task The_panels_fold()
    {
        var shell = await Create();

        shell.ToggleSidebarCommand.Execute(null);
        shell.ToggleListCommand.Execute(null);

        shell.SidebarWidth.Should().Be(56);
        shell.ListWidth.Should().Be(0);
    }
}

/// <summary>Preferences saved by older versions are brought to today's defaults once (D13).</summary>
public class RemotePreferencesTests
{
    [Fact]
    public void Old_preferences_get_the_remote_locked_in_its_corner_and_not_on_top()
    {
        var old = new RemoteWidgetSettings { IsLocked = false, AlwaysOnTop = true, PositionX = 40, PositionY = 50, PrefsVersion = 0 };

        old.Upgrade().Should().BeTrue();

        old.IsLocked.Should().BeTrue();
        old.AlwaysOnTop.Should().BeFalse();
        old.PositionX.Should().BeNull("the remote goes back to the bottom-right corner");
    }

    [Fact]
    public void Upgraded_preferences_are_left_alone()
    {
        var prefs = new RemoteWidgetSettings { PrefsVersion = 6, IsLocked = false, AlwaysOnTop = true, PositionX = 900, PositionY = 700, AspectMode = "4:3", TextCeilingOn = false };

        prefs.Upgrade().Should().BeFalse();

        prefs.AspectMode.Should().Be("4:3", "chosen after the upgrade: kept");
        prefs.TextCeilingOn.Should().BeFalse("turned off after the upgrade: kept");
        prefs.IsLocked.Should().BeFalse("the user unlocked it after the upgrade");
        prefs.AlwaysOnTop.Should().BeTrue();
        prefs.PositionX.Should().Be(900);
    }

    [Fact]
    public void Version_3_goes_back_to_Automat_and_keeps_everything_else()
    {
        // D19: a forced 4:3 suited the church's projector and put black bars on its 16:9 TV;
        // Automat now gives each screen its own shape.
        var prefs = new RemoteWidgetSettings { PrefsVersion = 3, AspectMode = "4:3", PositionX = 1904, PositionY = 1026, IsLocked = false };

        prefs.Upgrade().Should().BeTrue();

        prefs.AspectMode.Should().Be("auto");
        prefs.PositionX.Should().Be(1904, "version 3 positions are already the remote's corner");
        prefs.IsLocked.Should().BeFalse();
        prefs.PrefsVersion.Should().Be(6);
    }

    [Fact]
    public void Version_4_turns_the_ceiling_on_at_86_once()
    {
        var prefs = new RemoteWidgetSettings { PrefsVersion = 4, TextCeilingOn = false, TextCeiling = 84, AspectMode = "16:9" };

        prefs.Upgrade().Should().BeTrue();

        prefs.TextCeilingOn.Should().BeTrue();
        prefs.TextCeiling.Should().Be(86);
        prefs.AspectMode.Should().Be("16:9", "chosen after version 4: kept");
        prefs.Upgrade().Should().BeFalse();
    }

    /// <summary>D36: 90 % after three weeks of services, unless a smaller size was chosen.</summary>
    [Theory]
    [InlineData(100, 90)]
    [InlineData(80, 80)]
    public void Version_5_gets_the_remote_at_90_percent_once(int saved, int now)
    {
        var prefs = new RemoteWidgetSettings { PrefsVersion = 5, Scale = saved };

        prefs.Upgrade().Should().BeTrue();

        prefs.Scale.Should().Be(now);
        prefs.Upgrade().Should().BeFalse();
        new RemoteWidgetSettings().Scale.Should().Be(90);
    }

    /// <summary>The settings page switched the ceiling off by itself with Echilibrat, and it stayed off in any mode after.</summary>
    [Theory]
    [InlineData("balanced")]
    [InlineData("hymn")]
    public void Version_5_gets_back_a_ceiling_the_app_itself_switched_off(string mode)
    {
        var prefs = new RemoteWidgetSettings { PrefsVersion = 5, TextSizeMode = mode, TextCeilingOn = false };

        prefs.Upgrade();

        prefs.TextCeilingOn.Should().BeTrue();
        prefs.TextSizeMode.Should().Be(mode);

        prefs.TextCeilingOn = false;
        prefs.Upgrade();
        prefs.TextCeilingOn.Should().BeFalse("switched off after the upgrade: kept");
    }

    [Fact]
    public void A_window_position_from_version_2_is_dropped_but_the_choices_stay()
    {
        var prefs = new RemoteWidgetSettings { PrefsVersion = 2, IsLocked = false, AlwaysOnTop = true, PositionX = 40, PositionY = 50, AnchorBottom = false };

        prefs.Upgrade().Should().BeTrue();

        prefs.PositionX.Should().BeNull("it was the window's corner; now it is the remote's");
        prefs.AnchorBottom.Should().BeTrue();
        prefs.IsLocked.Should().BeFalse();
        prefs.AlwaysOnTop.Should().BeTrue();
    }

    [Fact]
    public void Queues_do_not_go_on_by_themselves_unless_asked()
    {
        new RemoteWidgetSettings().QueueGoesOn.Should().BeFalse();
    }

    [Fact]
    public void Preferences_survive_a_round_trip_through_json()
    {
        var prefs = new RemoteWidgetSettings { ProjectorScreens = ["0,0,1920,1080", "1920,0,1024,768"], ProjectorWindow = true };

        var back = System.Text.Json.JsonSerializer.Deserialize<RemoteWidgetSettings>(System.Text.Json.JsonSerializer.Serialize(prefs))!;

        back.ProjectorScreens.Should().Equal("0,0,1920,1080", "1920,0,1024,768");
        back.ProjectorWindow.Should().BeTrue();
        back.PositionX.Should().BeNull();
    }
}
