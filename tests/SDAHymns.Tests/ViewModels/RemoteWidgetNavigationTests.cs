using FluentAssertions;
using Moq;
using SDAHymns.Core.Data.Models;
using SDAHymns.Core.Models;
using SDAHymns.Core.Services;
using SDAHymns.Core.Services.Search;
using SDAHymns.Desktop.Localization;
using SDAHymns.Desktop.Services;
using SDAHymns.Desktop.ViewModels;

namespace SDAHymns.Tests.ViewModels;

/// <summary>
/// The remote widget is how hymns are shown almost every time: its Next/Previous must walk
/// exactly the slides the display walks, and typing must never touch the screen.
/// </summary>
public class RemoteWidgetNavigationTests
{
    public RemoteWidgetNavigationTests() => Strings.Use("ro");

    private static List<Verse> TheVerses =>
    [
        new() { HymnId = 1, VerseNumber = 1, DisplayOrder = 1, Content = "Stanza one\nsecond line" },
        new() { HymnId = 1, VerseNumber = 0, DisplayOrder = 2, Content = "Refrain", Label = "Refren" },
        new() { HymnId = 1, VerseNumber = 2, DisplayOrder = 3, Content = "Stanza two" },
        new() { HymnId = 1, VerseNumber = 0, DisplayOrder = 4, Content = "Stanza two goes on", Label = "(continuare – 1)", IsContinuation = true },
    ];

    private static Hymn TheHymn => new()
    {
        Id = 1,
        Number = 24,
        Title = "Măriți pe Isus prin cântare",
        Category = new HymnCategory { Name = "Imnuri creștine", Slug = "crestine" },
        Verses = TheVerses,
    };

    /// <summary>Opens and closes like <see cref="DisplayHost"/>, including when the show ends itself.</summary>
    private sealed class FakeDisplay : IDisplayHost
    {
        public FakeDisplay(MainWindowViewModel presentation) => presentation.DisplayWindowCloseRequested += Close;

        public bool IsOpen { get; private set; }

        public event Action? IsOpenChanged;

        public void Open()
        {
            IsOpen = true;
            IsOpenChanged?.Invoke();
        }

        public void Close()
        {
            IsOpen = false;
            IsOpenChanged?.Invoke();
        }
    }

    private static Hymn Other(int id, int number, string title) => new()
    {
        Id = id,
        Number = number,
        Title = title,
        Category = new HymnCategory { Name = "Imnuri creștine", Slug = "crestine" },
        Verses = [new() { HymnId = id, VerseNumber = 1, DisplayOrder = 1, Content = title + " stanza" }],
    };

    private static async Task<(RemoteWidgetViewModel Remote, MainWindowViewModel Display, FakeDisplay Screen, Mock<ISearchService> Search)> Create(
        bool titleSlide = true, bool endingSlide = true, bool followDeck = true, List<Verse>? verses = null)
    {
        var hymns = new Mock<IHymnDisplayService>();
        hymns.Setup(s => s.GetHymnByNumberAsync(24, It.IsAny<string>())).ReturnsAsync(TheHymn);
        hymns.Setup(s => s.GetVersesForHymnAsync(1)).ReturnsAsync(verses ?? TheVerses);
        hymns.Setup(s => s.GetHymnByNumberAsync(471, It.IsAny<string>())).ReturnsAsync(Other(2, 471, "Eu sunt un sol trimis"));
        hymns.Setup(s => s.GetVersesForHymnAsync(2)).ReturnsAsync(Other(2, 471, "Eu sunt un sol trimis").Verses.ToList());
        hymns.Setup(s => s.GetHymnByNumberAsync(583, It.IsAny<string>())).ReturnsAsync(Other(3, 583, "Iată, vine Mirele"));
        hymns.Setup(s => s.GetVersesForHymnAsync(3)).ReturnsAsync(Other(3, 583, "Iată, vine Mirele").Verses.ToList());
        hymns.Setup(s => s.GetBooksAsync()).ReturnsAsync([new HymnBook("crestine", "Imnuri creștine", 920, 920), new HymnBook("tineret", "Imnuri tineret", 69, 69)]);
        var profiles = new Mock<IDisplayProfileService>();
        profiles.Setup(s => s.GetAllProfilesAsync()).ReturnsAsync([]);
        var settings = new Mock<ISettingsService>();
        settings.Setup(s => s.LoadRemoteWidgetSettingsAsync()).ReturnsAsync(new RemoteWidgetSettings());
        var search = new Mock<ISearchService>();

        var display = new MainWindowViewModel(
            hymns.Object, Mock.Of<IUpdateService>(), Mock.Of<ISearchService>(),
            profiles.Object, Mock.Of<IAudioPlayerService>(), Mock.Of<ISettingsService>())
        {
            ActiveProfile = new DisplayProfile { Name = "Test", ShowHymnTitle = titleSlide, EnableBlackEndingSlide = endingSlide, EndingSlideAutoCloseDuration = 0, FollowDeckSlides = followDeck },
        };

        var screen = new FakeDisplay(display);
        var queue = new ShowQueue(display);
        var remote = new RemoteWidgetViewModel(hymns.Object, search.Object, settings.Object, display, queue, screen) { SearchDelay = TimeSpan.Zero };
        await remote.InitializeAsync();
        return (remote, display, screen, search);
    }

    private static async Task Show(RemoteWidgetViewModel remote, string number = "24")
    {
        remote.Input = number;
        await remote.ShowCommand.ExecuteAsync(null);
    }

    [Fact]
    public async Task Auto_continue_is_one_switch_for_the_remote_and_the_main_window()
    {
        var (remote, display, _, search) = await Create();
        search.Setup(s => s.GetRecentHymnsAsync(It.IsAny<int>())).ReturnsAsync([]);
        search.Setup(s => s.GetFavoriteHymnsAsync()).ReturnsAsync([]);
        var shell = new AppShellViewModel(Mock.Of<IHymnDisplayService>(), search.Object, display, remote.Queue);
        var told = new List<string?>();
        shell.PropertyChanged += (_, e) => told.Add(e.PropertyName);

        remote.ToggleAutoContinueCommand.Execute(null);

        shell.AutoContinue.Should().BeTrue();
        told.Should().Contain(nameof(AppShellViewModel.AutoContinue), "the main window's switch moves with the remote's");
        remote.Settings.QueueGoesOn.Should().BeTrue("the choice is remembered whichever window made it");

        shell.AutoContinue = false;

        remote.Queue.AutoContinue.Should().BeFalse();
        remote.Settings.QueueGoesOn.Should().BeFalse();
    }

    [Fact]
    public async Task Typing_a_number_names_the_hymn_and_never_touches_the_screen()
    {
        var (remote, display, screen, _) = await Create();

        remote.Input = "24";

        remote.HasMatch.Should().BeTrue();
        remote.HelperText.Should().Be("Măriți pe Isus prin cântare");
        remote.HelperMeta.Should().Be("· 2 strofe + refren");
        display.CurrentHymn.Should().BeNull("typing is not showing (SPEC §1)");
        screen.IsOpen.Should().BeFalse();
    }

    [Fact]
    public async Task A_number_the_book_does_not_have_says_so()
    {
        var (remote, _, _, _) = await Create();

        remote.Input = "999";

        remote.IsNotFound.Should().BeTrue();
        remote.HelperText.Should().Be("Nu există imnul 999 în Creștine (1–920)");
        remote.ShowCommand.CanExecute(null).Should().BeFalse();
    }

    [Fact]
    public async Task Show_opens_the_display_on_the_title_slide_and_lets_go_of_the_field()
    {
        var (remote, display, screen, _) = await Create();
        var released = false;
        remote.FieldReleased += () => released = true;

        await Show(remote);

        screen.IsOpen.Should().BeTrue();
        display.IsTitleSlide.Should().BeTrue();
        remote.Input.Should().BeEmpty();
        released.Should().BeTrue();
        remote.Status.Should().Be(RemoteStatus.Live);
        remote.SlideTag.Should().Be("TITLU");
        remote.PositionText.Should().Be("1 / 6", "title, four screens of lyrics, the end slide");
    }

    /// <summary>The regression: the remote's own counter skipped straight past stanza 1.</summary>
    [Fact]
    public async Task Next_from_the_title_slide_shows_stanza_one()
    {
        var (remote, display, _, _) = await Create();
        await Show(remote);

        remote.NextCommand.Execute(null);

        display.CurrentVerseContent.Should().Be("Stanza one\nsecond line");
        remote.SlideTag.Should().Be("STROFA 1");
        remote.NowText.Should().Be("Stanza one");
        remote.NextText.Should().Be("Refren  Refrain");
    }

    [Fact]
    public async Task The_remote_walks_every_slide_in_order_then_the_end_slide_then_closes()
    {
        var (remote, display, screen, _) = await Create();
        await Show(remote);

        var seen = new List<string>();
        while (remote.NextCommand.CanExecute(null) && !remote.IsAtEnd)
        {
            remote.NextCommand.Execute(null);
            seen.Add(remote.LiveLine);
        }

        seen.Should().Equal("24 · Strofa 1", "24 · Refren", "24 · Strofa 2", "24 · Cont. 1", "24 · Sfârșit");
        remote.NextIsWarning.Should().BeTrue();
        remote.NextText.Should().Be("Următoarea apăsare închide ecranul");

        remote.NextCommand.Execute(null);

        display.IsDisplayWindowOpen.Should().BeFalse();
        remote.Status.Should().Be(RemoteStatus.Off);
    }

    [Fact]
    public async Task Previous_from_stanza_one_returns_to_the_title()
    {
        var (remote, display, _, _) = await Create();
        await Show(remote);
        remote.NextCommand.Execute(null);

        remote.PreviousCommand.Execute(null);

        display.IsTitleSlide.Should().BeTrue();
        remote.CanGoPrevious.Should().BeFalse();
    }

    [Fact]
    public async Task Without_a_title_slide_the_remote_opens_on_stanza_one()
    {
        var (remote, display, _, _) = await Create(titleSlide: false);

        await Show(remote);

        display.CurrentVerseContent.Should().StartWith("Stanza one");
        remote.Segments.Select(s => s.Label).Should().Equal("1", "R", "2", "", "");
    }

    [Fact]
    public async Task The_strip_has_a_segment_per_stop_and_a_continuation_joins_its_stanza()
    {
        var (remote, _, _, _) = await Create();
        await Show(remote);

        var strip = remote.Segments;

        strip.Select(s => s.Kind).Should().Equal(SegmentKind.Title, SegmentKind.Stanza, SegmentKind.Refrain, SegmentKind.Stanza, SegmentKind.Continuation, SegmentKind.End);
        strip.Select(s => s.Label).Should().Equal("T", "1", "R", "2", "", "");
        strip[3].JoinsNext.Should().BeTrue();
        strip[4].JoinsPrevious.Should().BeTrue();
        strip[4].Width.Should().BeLessThan(strip[3].Width);
        strip.Sum(s => s.Width + s.Gap).Should().BeApproximately(RemoteWidgetViewModel.StripWidth, 0.01);
        strip[0].IsCurrent.Should().BeTrue();
    }

    [Fact]
    public async Task A_press_updates_the_strip_in_place()
    {
        var (remote, _, _, _) = await Create();
        await Show(remote);
        var strip = remote.Segments;
        var untouched = strip[4];

        remote.NextCommand.Execute(null);

        remote.Segments.Should().BeSameAs(strip);
        strip[0].IsPast.Should().BeTrue();
        strip[1].IsCurrent.Should().BeTrue();
        strip[4].Should().BeSameAs(untouched);
    }

    [Fact]
    public async Task A_stanza_and_its_refrain_on_one_deck_slide_are_one_stop()
    {
        var verses = TheVerses;
        verses[1].IsInline = true;   // the deck put the refrain on stanza 1's slide
        var (remote, _, _, _) = await Create(verses: verses);
        await Show(remote);

        remote.NextCommand.Execute(null);

        remote.SlideTag.Should().Be("STROFA 1 + REFREN");
        remote.LiveLine.Should().Be("24 · Strofa 1 + refren");
    }

    [Fact]
    public async Task A_segment_jumps_to_its_slide()
    {
        var (remote, display, _, _) = await Create();
        await Show(remote);

        remote.GoToSlideCommand.Execute(remote.Segments[3]);

        display.CurrentVerseContent.Should().Be("Stanza two");
        remote.Segments[3].IsCurrent.Should().BeTrue();
        remote.Segments[1].IsPast.Should().BeTrue();
    }

    [Fact]
    public async Task Blank_keeps_the_display_open_and_the_next_press_only_brings_the_slide_back()
    {
        var (remote, display, screen, _) = await Create();
        await Show(remote);
        remote.NextCommand.Execute(null);

        remote.ToggleBlankCommand.Execute(null);

        remote.Status.Should().Be(RemoteStatus.Blank);
        screen.IsOpen.Should().BeTrue();

        remote.NextCommand.Execute(null);

        display.IsBlanked.Should().BeFalse();
        display.CurrentVerseContent.Should().StartWith("Stanza one", "a press on a blank screen never skips a slide");
    }

    [Fact]
    public async Task Esc_closes_the_display_and_rewinds()
    {
        var (remote, display, screen, _) = await Create();
        await Show(remote);
        remote.NextCommand.Execute(null);

        remote.CloseDisplayCommand.Execute(null);

        screen.IsOpen.Should().BeFalse();
        remote.Status.Should().Be(RemoteStatus.Off);
        remote.NextCommand.CanExecute(null).Should().BeFalse();
    }

    [Fact]
    public async Task Letters_search_titles_then_lyrics_and_the_first_hit_is_selected()
    {
        var (remote, _, _, search) = await Create();
        search.Setup(s => s.SearchAsync("cantati", "crestine")).ReturnsAsync(new SearchResults(
            [],
            [new TitleHit(16, 16, "Cântați mărire-n cor", "crestine", MatchTier.StartsWith, false)],
            [new LyricHit(1, 24, "Măriți pe Isus prin cântare", "crestine", "Cântați toți iubirea-I cea mare", "1.", MatchTier.InOrder, false)]));

        remote.Input = "cantati";
        await Task.Yield();

        remote.IsSearching.Should().BeTrue();
        remote.Results.OfType<ResultHeader>().Select(h => h.Label).Should().Equal("TITLURI", "VERSURI");
        var rows = remote.Results.OfType<ResultRow>().ToList();
        rows.Select(r => r.Number).Should().Equal(16, 24);
        remote.SelectedResult.Should().Be(rows[0]);
        rows[1].LineParts!.Where(p => p.IsMatch).Select(p => p.Text).Should().Equal("Cântați");
        remote.HelperText.Should().Be("2 rezultate în Creștine");

        remote.MoveSelection(1);

        remote.SelectedResult.Should().Be(rows[1]);
        rows[0].IsSelected.Should().BeFalse();
        rows[1].IsSelected.Should().BeTrue();
    }

    [Fact]
    public async Task Enter_on_a_lyrics_result_shows_that_hymn()
    {
        var (remote, display, _, search) = await Create();
        search.Setup(s => s.SearchAsync("iubirea", "crestine")).ReturnsAsync(new SearchResults(
            [], [], [new LyricHit(1, 24, "Măriți pe Isus prin cântare", "crestine", "Cântați toți iubirea-I cea mare", "1.", MatchTier.InOrder, false)]));
        remote.Input = "iubirea";
        await Task.Yield();

        await remote.ShowCommand.ExecuteAsync(null);

        display.CurrentHymn!.Number.Should().Be(24);
        remote.IsSearching.Should().BeFalse();
    }

    [Fact]
    public async Task The_book_picker_changes_where_numbers_are_looked_up()
    {
        var (remote, _, _, _) = await Create();

        remote.SelectBookCommand.Execute(remote.Books[1]);
        remote.Input = "99";

        remote.HelperText.Should().Be("Nu există imnul 99 în Tineret (1–69)");
        remote.Books[1].IsCurrent.Should().BeTrue();
        remote.Settings.Book.Should().Be("tineret");
    }

    // ------------------------------------------------------------------ the queue (D7)

    private static async Task Queue(RemoteWidgetViewModel remote, string number)
    {
        remote.Input = number;
        await remote.AddToQueueCommand.ExecuteAsync(null);
    }

    /// <summary>Queues the hymns and starts the queue (its first hymn on screen, ACUM).</summary>
    private static async Task StartQueue(RemoteWidgetViewModel remote, params string[] numbers)
    {
        foreach (var number in numbers)
        {
            await Queue(remote, number);
        }

        await remote.ShowNextQueuedCommand.ExecuteAsync(null);
    }

    [Fact]
    public async Task A_hymn_shown_by_itself_ends_like_PowerPoint_even_with_auto_continue_on()
    {
        var (remote, display, _, _) = await Create();
        remote.Queue.AutoContinue = true;
        await Queue(remote, "471");
        await Show(remote);

        PressUntilEnd(remote);

        remote.Queue.CanContinue.Should().BeFalse("24 was typed and shown, not started from the queue");
        display.EndSlideText.Should().Be(Strings.EndOfShow);
        remote.OffersNext.Should().BeTrue("the card offers ▶ Pornește 471 instead");
    }

    private static void PressUntilEnd(RemoteWidgetViewModel remote)
    {
        for (var i = 0; i < 20 && !remote.IsAtEnd; i++)
        {
            remote.NextCommand.Execute(null);
        }
    }

    [Fact]
    public async Task Adding_to_the_queue_never_touches_the_screen()
    {
        var (remote, display, _, _) = await Create();
        await Show(remote);

        await Queue(remote, "471");

        display.CurrentHymn!.Number.Should().Be(24);
        remote.Queue.Items.Select(i => i.Number).Should().Equal([24, 471], "24 joined the empty queue when it was shown (D26)");
        remote.Queue.Items[0].State.Should().Be(QueueState.Now);
        remote.Queue.Items[1].State.Should().Be(QueueState.Next);
        remote.HelperText.Should().Be("471 e în coadă · 24 rămâne pe ecran");
        remote.Input.Should().BeEmpty();
        remote.QueueNextText.Should().Be("471 · Eu sunt un sol trimis");
    }

    [Fact]
    public async Task Enter_with_nothing_waiting_shows_now_and_the_hymn_joins_the_queue()
    {
        var (remote, display, _, _) = await Create();
        await Show(remote);

        await Show(remote, "471");

        display.CurrentHymn!.Number.Should().Be(471);
        remote.Queue.Items.Select(i => (i.Number, i.State)).Should().Equal((24, QueueState.Sung), (471, QueueState.Now));
    }

    [Fact]
    public async Task A_hymn_added_while_a_shown_hymn_plays_follows_it_back_to_back()
    {
        var (remote, display, _, _) = await Create();
        remote.Queue.AutoContinue = true;
        await Show(remote);
        await Queue(remote, "471");

        PressUntilEnd(remote);

        remote.Queue.CanContinue.Should().BeTrue("24 joined the queue when it was shown, so 471 comes next");
        remote.NextCommand.Execute(null);
        await Task.Yield();
        display.CurrentHymn!.Number.Should().Be(471);
    }

    [Fact]
    public async Task A_hymn_typed_beside_a_waiting_queue_does_not_join_it()
    {
        var (remote, _, _, _) = await Create();
        await Queue(remote, "471");

        await Show(remote);

        remote.Queue.Items.Select(i => i.Number).Should().Equal(471);
    }

    [Fact]
    public async Task The_end_slide_names_the_next_hymn_and_the_press_shows_its_title()
    {
        var (remote, display, screen, _) = await Create();
        remote.Queue.AutoContinue = true;
        await StartQueue(remote, "24", "471");

        PressUntilEnd(remote);

        display.EndSlideText.Should().Be("Urmează: 471 · Eu sunt un sol trimis — apăsați pentru a continua.");
        remote.WillContinue.Should().BeTrue();
        remote.NextCloses.Should().BeFalse();
        remote.NextText.Should().Be("471 · următoarea apăsare îl afișează");

        remote.NextCommand.Execute(null);
        await Task.Yield();

        screen.IsOpen.Should().BeTrue();
        display.CurrentHymn!.Number.Should().Be(471);
        display.IsTitleSlide.Should().BeTrue();
        remote.Queue.Items[1].State.Should().Be(QueueState.Now);
    }

    [Fact]
    public async Task Back_on_a_title_slide_returns_to_the_last_screen_of_the_hymn_before()
    {
        var (remote, display, _, _) = await Create();
        remote.Queue.AutoContinue = true;
        await StartQueue(remote, "24", "471");
        PressUntilEnd(remote);
        remote.NextCommand.Execute(null);
        await Task.Yield();

        remote.PreviousTooltip.Should().Be("Înapoi la 24");
        remote.PreviousCommand.Execute(null);
        await Task.Yield();

        display.CurrentHymn!.Number.Should().Be(24);
        display.CurrentVerseContent.Should().Be("Stanza two goes on", "the last screen of lyrics, not the end slide");

        PressUntilEnd(remote);
        remote.NextCommand.Execute(null);
        await Task.Yield();

        display.CurrentHymn!.Number.Should().Be(471, "Next walks forward again");
    }

    [Fact]
    public async Task With_auto_continue_off_the_end_slide_closes_and_N_starts_the_next()
    {
        var (remote, display, screen, _) = await Create();
        await Show(remote);
        await Queue(remote, "471");
        remote.Queue.AutoContinue.Should().BeFalse("going on by itself is off by default (D13)");

        PressUntilEnd(remote);

        display.EndSlideText.Should().Be(Strings.EndOfShow);
        remote.OffersNext.Should().BeTrue();
        remote.NextCloses.Should().BeTrue();
        remote.NextText.Should().Be("Urmează din coadă: 471 · apasă N");

        await remote.ShowNextQueuedCommand.ExecuteAsync(null);

        display.CurrentHymn!.Number.Should().Be(471);
        screen.IsOpen.Should().BeTrue();
    }

    [Fact]
    public async Task Closing_the_display_drops_the_trail_but_keeps_the_queue()
    {
        var (remote, _, _, _) = await Create();
        remote.Queue.AutoContinue = true;
        await StartQueue(remote, "24", "471");
        await Queue(remote, "583");
        PressUntilEnd(remote);
        remote.NextCommand.Execute(null);
        await Task.Yield();

        remote.CloseDisplayCommand.Execute(null);

        remote.Queue.CanGoBack.Should().BeFalse();
        remote.Queue.Items.Select(i => i.State).Should().Equal([QueueState.Sung, QueueState.Sung, QueueState.Next], "24 and 471 were sung; 583 still waits");
    }

    [Fact]
    public async Task A_queue_with_nothing_left_empties_itself_when_the_display_closes()
    {
        var (remote, _, _, _) = await Create();
        remote.Queue.AutoContinue = true;
        await StartQueue(remote, "24", "471");
        PressUntilEnd(remote);
        remote.NextCommand.Execute(null);
        await Task.Yield();

        remote.CloseDisplayCommand.Execute(null);
        await Task.Yield();

        remote.Queue.HasItems.Should().BeFalse("a finished queue is kept in the history, not on screen");
    }

    [Fact]
    public async Task A_queued_hymn_can_be_shown_out_of_order()
    {
        var (remote, display, _, _) = await Create();
        await Queue(remote, "471");
        await Queue(remote, "583");

        await remote.ShowQueuedCommand.ExecuteAsync(remote.Queue.Items[1]);

        display.CurrentHymn!.Number.Should().Be(583);
        remote.Queue.Items.Select(i => i.State).Should().Equal(QueueState.Next, QueueState.Now);
    }

    [Fact]
    public async Task Queued_hymns_move_and_go()
    {
        var (remote, _, _, _) = await Create();
        await Queue(remote, "471");
        await Queue(remote, "583");

        remote.MoveQueuedUpCommand.Execute(remote.Queue.Items[1]);

        remote.Queue.Items.Select(i => i.Number).Should().Equal(583, 471);
        remote.Queue.Items[0].State.Should().Be(QueueState.Next);

        remote.RemoveQueuedCommand.Execute(remote.Queue.Items[0]);

        remote.Queue.Items.Select(i => i.Number).Should().Equal(471);
    }

    // ------------------------------------------------------------------ the compact remote (D33)

    private static async Task Settle(RemoteWidgetViewModel remote)
    {
        // the slot's lookup and its (zero) delay run as continuations
        for (var i = 0; i < 20; i++)
        {
            await Task.Yield();
            await Task.Delay(5);
        }
    }

    [Fact]
    public async Task Numbers_typed_in_the_compact_slots_become_the_queues_first_and_last_hymns()
    {
        var (remote, _, _, _) = await Create();
        remote.SlotDelay = TimeSpan.Zero;
        remote.IsCompact = true;

        remote.OpeningText = "24";
        await Settle(remote);
        remote.ClosingText = "471";
        await Settle(remote);

        remote.Queue.Items.Select(i => i.Number).Should().Equal(24, 471);
        remote.Queue.ClosingPinned.Should().BeTrue();
        remote.OpeningTitle.Should().Be(TheHymn.Title);
        remote.ClosingTitle.Should().Be("Eu sunt un sol trimis");

        // a hymn added the normal way goes between them
        remote.Input = "583";
        await Settle(remote);
        await remote.AddToQueueCommand.ExecuteAsync(null);
        remote.Queue.Items.Select(i => i.Number).Should().Equal(24, 583, 471);
        remote.HasBetween.Should().BeTrue();
        remote.BetweenText.Should().Be("+1");
    }

    [Fact]
    public async Task The_slot_buttons_show_their_hymn_and_reset_empties_both()
    {
        var (remote, display, screen, _) = await Create();
        remote.SlotDelay = TimeSpan.Zero;
        remote.IsCompact = true;
        remote.OpeningText = "24";
        await Settle(remote);
        remote.ClosingText = "471";
        await Settle(remote);

        await remote.ShowClosingCommand.ExecuteAsync(null);

        screen.IsOpen.Should().BeTrue();
        display.CurrentHymn!.Number.Should().Be(471);
        remote.ClosingIsLive.Should().BeTrue();

        await remote.ResetSlotsCommand.ExecuteAsync(null);
        remote.Queue.Items.Should().BeEmpty();
        remote.OpeningText.Should().BeEmpty();
        remote.ClosingText.Should().BeEmpty();
        remote.Queue.Undo();
        remote.OpeningText.Should().Be("24");
        remote.ClosingText.Should().Be("471");
    }

    [Fact]
    public async Task A_number_that_is_not_a_hymn_does_not_touch_the_queue()
    {
        var (remote, _, _, _) = await Create();
        remote.SlotDelay = TimeSpan.Zero;
        remote.IsCompact = true;

        remote.OpeningText = "24471";
        await Settle(remote);

        remote.Queue.Items.Should().BeEmpty();
        remote.OpeningTitle.Should().Be("—");
    }
}
