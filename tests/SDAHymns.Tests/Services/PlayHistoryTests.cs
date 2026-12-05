using System.Globalization;
using FluentAssertions;
using SDAHymns.Desktop.Localization;
using SDAHymns.Desktop.Services;
using SDAHymns.Desktop.ViewModels;

namespace SDAHymns.Tests.Services;

/// <summary>Istoric (D31): services split by a 90-minute gap, newest first, sung order inside.</summary>
public class PlayHistoryTests
{
    private static readonly DateTime Saturday = new(2026, 12, 5, 10, 0, 0);

    private static PlayedHymn At(DateTime at, int number, int seconds = 240, string title = "Imn") =>
        new(number, number, number, title, "crestine", at, seconds);

    [Fact]
    public void A_gap_of_90_minutes_starts_a_new_service_newest_first()
    {
        var friday = Saturday.AddDays(-1).AddHours(9);   // Friday 19:00
        var services = PlayHistory.Group([
            At(Saturday.AddMinutes(31), 471), At(friday, 159), At(Saturday, 381), At(friday.AddMinutes(15), 333),
        ]);

        services.Should().HaveCount(2);
        services[0].Hymns.Select(h => h.Number).Should().Equal(381, 471);
        services[1].Hymns.Select(h => h.Number).Should().Equal(159, 333);
        services[0].End.Should().Be(Saturday.AddMinutes(35));
    }

    [Fact]
    public void The_gap_counts_from_when_the_last_hymn_left_the_screen()
    {
        // 381 stayed 60 minutes: 471, 100 minutes after it went up, is 40 minutes after it came down
        var services = PlayHistory.Group([At(Saturday, 381, seconds: 3600), At(Saturday.AddMinutes(100), 471)]);

        services.Should().ContainSingle();
    }

    [Fact]
    public void The_same_hymn_shown_again_straight_after_is_one_row()
    {
        // the church, 5 Dec: 247 put up seven times in 20 minutes
        var services = PlayHistory.Group([At(Saturday, 247, 181), At(Saturday.AddMinutes(5), 247, 7), At(Saturday.AddMinutes(9), 303, 60),
            At(Saturday.AddMinutes(12), 247, 40)]);

        services[0].Hymns.Select(h => (h.Number, h.Seconds)).Should().Equal((247, 188), (303, 60), (247, 40));
    }

    [Fact]
    public void Durations_read_in_minutes()
    {
        Strings.Use("ro");
        PlayHistory.Duration(0).Should().BeEmpty("it is still on screen");
        PlayHistory.Duration(40).Should().Be("< 1 min");
        PlayHistory.Duration(250).Should().Be("4 min");
    }

    [Fact]
    public void Days_are_today_yesterday_then_the_date()
    {
        Strings.Use("ro");
        PlayHistory.DayLabel(Saturday, Saturday).Should().StartWith("Azi · Sâmbătă 5 dec");
        PlayHistory.DayLabel(Saturday.AddDays(-1), Saturday).Should().StartWith("Ieri · ");
        PlayHistory.DayLabel(Saturday.AddDays(-7), Saturday).Should().StartWith("Sâmbătă 28 nov");
    }

    [Fact]
    public void A_query_keeps_the_matching_hymns_and_their_services_only()
    {
        Strings.Use("ro");
        var services = PlayHistory.Group([
            At(Saturday, 381, title: "Cine-i gata?"), At(Saturday.AddMinutes(10), 24, title: "Măriți pe Isus prin cântare"),
            At(Saturday.AddDays(-1), 333, title: "Când Domnul Hristos"),
        ]);

        var byTitle = HistoryList.Build(services, "mariti", Saturday);
        byTitle.OfType<HistoryRow>().Select(r => r.Number).Should().Equal(24);
        byTitle.OfType<HistoryHeader>().Should().ContainSingle();

        HistoryList.Build(services, "33", Saturday).OfType<HistoryRow>().Select(r => r.Number).Should().Equal(333);
        HistoryList.Build(services, "", Saturday).Should().HaveCount(5, "two headers and three hymns");
    }

    [Fact]
    public void The_hymn_on_screen_is_its_newest_row_still_on()
    {
        var services = PlayHistory.Group([At(Saturday, 24), At(Saturday.AddMinutes(20), 471), At(Saturday.AddMinutes(30), 24, seconds: 0)]);
        var items = HistoryList.Build(services, null, Saturday);

        HistoryList.MarkLive(items, 24);

        items.OfType<HistoryRow>().Where(r => r.IsLive).Select(r => r.Played.At).Should().Equal(Saturday.AddMinutes(30));
    }
}
