using FluentAssertions;
using Moq;
using SDAHymns.Core.Data.Models;
using SDAHymns.Core.Services;
using SDAHymns.Desktop.ViewModels;

namespace SDAHymns.Tests.ViewModels;

/// <summary>
/// The remote widget is how hymns are shown almost every time, so its Next/Previous must
/// walk exactly the slides the display walks.
/// </summary>
public class RemoteWidgetNavigationTests
{
    private static Hymn TheHymn => new() { Id = 1, Number = 24, Title = "Măriți pe Isus prin cântare" };

    private static List<Verse> TheVerses =>
    [
        new() { HymnId = 1, VerseNumber = 1, DisplayOrder = 1, Content = "Stanza one" },
        new() { HymnId = 1, VerseNumber = 0, DisplayOrder = 2, Content = "Refrain", Label = "Refren" },
        new() { HymnId = 1, VerseNumber = 2, DisplayOrder = 3, Content = "Stanza two" },
    ];

    private static (RemoteWidgetViewModel Remote, MainWindowViewModel Display) Create(bool titleSlide = true, bool endingSlide = false)
    {
        var hymns = new Mock<IHymnDisplayService>();
        hymns.Setup(s => s.GetHymnByNumberAsync(24, It.IsAny<string>())).ReturnsAsync(TheHymn);
        hymns.Setup(s => s.GetVersesForHymnAsync(1)).ReturnsAsync(TheVerses);
        var profiles = new Mock<IDisplayProfileService>();
        profiles.Setup(s => s.GetAllProfilesAsync()).ReturnsAsync([]);

        var display = new MainWindowViewModel(
            hymns.Object, Mock.Of<IUpdateService>(), Mock.Of<ISearchService>(),
            profiles.Object, Mock.Of<IAudioPlayerService>(), Mock.Of<ISettingsService>())
        {
            ActiveProfile = new DisplayProfile { Name = "Test", ShowHymnTitle = titleSlide, EnableBlackEndingSlide = endingSlide },
        };

        var remote = new RemoteWidgetViewModel(hymns.Object, Mock.Of<ISettingsService>()) { Presentation = display };
        return (remote, display);
    }

    private static async Task Load(RemoteWidgetViewModel remote)
    {
        remote.HymnNumberInput = "24";
        await remote.LoadHymnCommand.ExecuteAsync(null);
    }

    [Fact]
    public async Task Loading_from_the_remote_opens_the_hymn_on_its_title_slide()
    {
        var (remote, display) = Create();

        await Load(remote);

        display.IsTitleSlide.Should().BeTrue();
        remote.VerseIndicator.Should().Be("Title");
    }

    /// <summary>The regression: the remote's own counter skipped straight past stanza 1.</summary>
    [Fact]
    public async Task Next_from_the_title_slide_shows_stanza_one()
    {
        var (remote, display) = Create();
        await Load(remote);

        remote.NextVerseCommand.Execute(null);

        display.CurrentVerseContent.Should().Be("Stanza one");
        display.CurrentVerseLabel.Should().Be("1.");
    }

    [Fact]
    public async Task The_remote_walks_every_slide_in_order()
    {
        var (remote, display) = Create();
        await Load(remote);

        var seen = new List<string?>();
        while (remote.NextVerseCommand.CanExecute(null))
        {
            remote.NextVerseCommand.Execute(null);
            seen.Add(display.CurrentVerseContent);
        }

        seen.Should().Equal("Stanza one", "Refrain", "Stanza two");
    }

    [Fact]
    public async Task Previous_from_stanza_one_returns_to_the_title()
    {
        var (remote, display) = Create();
        await Load(remote);
        remote.NextVerseCommand.Execute(null);

        remote.PreviousVerseCommand.Execute(null);

        display.IsTitleSlide.Should().BeTrue();
        remote.CanNavigatePrevious.Should().BeFalse();
    }

    [Fact]
    public async Task The_remote_reaches_the_ending_slide_when_the_profile_has_one()
    {
        var (remote, display) = Create(endingSlide: true);
        await Load(remote);

        for (var i = 0; i < 4; i++)
        {
            remote.NextVerseCommand.Execute(null);
        }

        display.IsOnEndingSlide.Should().BeTrue();
        remote.CanNavigateNext.Should().BeTrue("Next on the end slide closes the display (D3)");
        remote.VerseIndicator.Should().Be("End");
    }

    [Fact]
    public async Task Without_a_title_slide_the_remote_opens_on_stanza_one()
    {
        var (remote, display) = Create(titleSlide: false);

        await Load(remote);

        display.CurrentVerseContent.Should().Be("Stanza one");
    }

    [Fact]
    public async Task Next_from_the_end_slide_closes_the_display_from_the_remote_too()
    {
        var (remote, display) = Create(endingSlide: true);
        await Load(remote);
        var closed = false;
        display.DisplayWindowCloseRequested += () => closed = true;

        for (var i = 0; i < 5; i++)
        {
            remote.NextVerseCommand.Execute(null);
        }

        closed.Should().BeTrue();
    }
}
