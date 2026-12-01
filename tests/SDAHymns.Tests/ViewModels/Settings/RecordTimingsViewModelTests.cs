using System.Text.Json;
using FluentAssertions;
using Moq;
using SDAHymns.Core.Data.Models;
using SDAHymns.Core.Services;
using SDAHymns.Desktop.Localization;
using SDAHymns.Desktop.ViewModels;
using SDAHymns.Desktop.ViewModels.Settings;

namespace SDAHymns.Tests.ViewModels.Settings;

/// <summary>Record timings (design board 13): one timing per screen, the title at 0:00.</summary>
public sealed class RecordTimingsViewModelTests
{
    private readonly Mock<IAudioPlayerService> _player = new();
    private TimeSpan _now;

    public RecordTimingsViewModelTests()
    {
        Strings.Use("ro");
        _player.SetupGet(p => p.CurrentTime).Returns(() => _now);
        _player.SetupGet(p => p.IsLoaded).Returns(true);
        _player.SetupGet(p => p.TotalDuration).Returns(TimeSpan.FromSeconds(192));
        _player.Setup(p => p.PlayAsync()).Returns(Task.CompletedTask)
            .Callback(() => _player.Raise(p => p.StateChanged += null, _player.Object, PlaybackState.Playing));
    }

    private static Hymn Hymn => new() { Id = 24, Number = 24, Title = "Măriți pe Isus prin cântare" };

    /// <summary>24 as the deck has it: each stanza with its refrain on one slide.</summary>
    private static List<Verse> Verses =>
    [
        new() { VerseNumber = 1, DisplayOrder = 1, Content = "1" },
        new() { VerseNumber = 0, DisplayOrder = 2, Content = "R", Label = "Refren", IsInline = true },
        new() { VerseNumber = 2, DisplayOrder = 3, Content = "2" },
        new() { VerseNumber = 0, DisplayOrder = 4, Content = "R", Label = "Refren", IsInline = true },
        new() { VerseNumber = 3, DisplayOrder = 5, Content = "3" },
        new() { VerseNumber = 0, DisplayOrder = 6, Content = "R", Label = "Refren", IsInline = true },
    ];

    private RecordTimingsViewModel Create(string? json = null) =>
        new(_player.Object, Hymn, Verses, new AudioRecording { FilePath = "crestine/024.mp3", DurationSeconds = 192, TimingMapJson = json },
            "lib", new DisplayProfile { ShowHymnTitle = true, FollowDeckSlides = true });

    [Fact]
    public void Every_screen_gets_a_line_and_the_title_starts_at_zero()
    {
        using var vm = Create();

        vm.Rows.Select(r => r.Name).Should().Equal(
            Strings.Get("slide.name.title"),
            Strings.Format("slide.name.stanzaRefrain", ("n", 1)),
            Strings.Format("slide.name.stanzaRefrain", ("n", 2)),
            Strings.Format("slide.name.stanzaRefrain", ("n", 3)));
        vm.Rows.Select(r => r.Key).Should().Equal(0, 1, 3, 5);
        vm.Recorded.Should().ContainSingle().Which.Time.Should().Be(RecordTimingsViewModel.Clock(0, tenths: true));
        vm.TapDetail.Should().Be(Strings.Format("rec.tapNextOf", ("n", 2), ("k", 4)));
        vm.CanSave.Should().BeFalse();
    }

    [Fact]
    public async Task Space_marks_the_next_screen_at_the_recordings_time()
    {
        using var vm = Create();
        await vm.PlayPauseCommand.ExecuteAsync(null);

        _now = TimeSpan.FromSeconds(9.6);
        vm.TapCommand.Execute(null);
        _now = TimeSpan.FromSeconds(38.4);
        vm.TapCommand.Execute(null);

        vm.Recorded.Select(r => r.Seconds).Should().Equal(0, 9.6, 38.4);
        vm.Rows[2].IsLatest.Should().BeTrue();
        vm.Remaining.Should().Be(Strings.Count("rec.more", 1));
        JsonSerializer.Deserialize<Dictionary<string, double>>(vm.TimingMapJson())
            .Should().BeEquivalentTo(new Dictionary<string, double> { ["0"] = 0, ["1"] = 9.6, ["3"] = 38.4 });
    }

    [Fact]
    public async Task Nothing_is_marked_while_the_recording_is_not_playing()
    {
        using var vm = Create();

        vm.TapCommand.Execute(null);

        vm.Recorded.Should().ContainSingle("only the title");
        await Task.CompletedTask;
    }

    [Fact]
    public async Task A_timing_removed_is_marked_again_next()
    {
        using var vm = Create();
        await vm.PlayPauseCommand.ExecuteAsync(null);
        _now = TimeSpan.FromSeconds(10);
        vm.TapCommand.Execute(null);
        _now = TimeSpan.FromSeconds(40);
        vm.TapCommand.Execute(null);

        vm.RemoveCommand.Execute(vm.Rows[1]);

        vm.Next.Should().Be(vm.Rows[1]);
        _now = TimeSpan.FromSeconds(11);
        vm.TapCommand.Execute(null);
        vm.Rows[1].Seconds.Should().Be(11);
    }

    [Fact]
    public void Saved_timings_load_back_and_clear_all_keeps_the_title()
    {
        using var vm = Create("{\"0\":0,\"1\":9.6,\"3\":38.4}");

        vm.Recorded.Should().HaveCount(3);
        vm.ClearAllCommand.Execute(null);

        vm.Recorded.Should().ContainSingle().Which.IsTitle.Should().BeTrue();
    }

    [Fact]
    public void A_key_finds_its_screen_in_any_profiles_plan()
    {
        var deck = SlidePlan.Build(Verses, new DisplayProfile { ShowHymnTitle = true, FollowDeckSlides = true });
        var perSection = SlidePlan.Build(Verses, new DisplayProfile { ShowHymnTitle = false, FollowDeckSlides = false });

        RecordTimingsViewModel.StopFor(deck, 0).Should().Be(0);
        RecordTimingsViewModel.StopFor(deck, 3).Should().Be(2, "stanza 2 with its refrain is the third stop");
        RecordTimingsViewModel.StopFor(perSection, 0).Should().Be(-1, "no title slide in this profile");
        RecordTimingsViewModel.StopFor(perSection, 3).Should().Be(2, "stanza 2 on its own screen");
    }

    [Fact]
    public async Task A_missing_file_is_said_plainly()
    {
        _player.Setup(p => p.LoadAsync(It.IsAny<AudioRecording>(), It.IsAny<string>())).ThrowsAsync(new FileNotFoundException());
        using var vm = Create();

        (await vm.LoadAsync()).Should().BeFalse();

        vm.Error.Should().Be(Strings.Format("rec.missing", ("path", Path.Combine("lib", "crestine/024.mp3"))));
        vm.CanTap.Should().BeFalse();
    }
}
