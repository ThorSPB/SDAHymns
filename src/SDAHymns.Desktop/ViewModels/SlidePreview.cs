using CommunityToolkit.Mvvm.ComponentModel;
using SDAHymns.Core.Data.Models;
using SDAHymns.Desktop.Localization;

namespace SDAHymns.Desktop.ViewModels;

/// <summary>
/// One slide of a hymn, drawn without a show: the main window's preview and its thumbnails.
/// It walks the same stops as the live show (<see cref="SlidePlan"/>), so a preview is exactly
/// what Afișează pe ecran will put up.
/// </summary>
public sealed partial class SlidePreview : ObservableObject, ISlideSource
{
    public SlidePreview(Hymn hymn, List<Verse> verses, DisplayProfile? profile, bool fourByThree, int position = 0)
    {
        CurrentHymn = hymn;
        Verses = verses;
        ActiveProfile = profile;
        DisplayWidth = fourByThree ? 1440 : 1920;
        Slides = SlidePlan.Build(verses, profile);
        _position = Math.Clamp(position, 0, Math.Max(0, Slides.Count - 1));
    }

    public DisplayProfile? ActiveProfile { get; }

    public Hymn? CurrentHymn { get; }

    public List<Verse> Verses { get; }

    public IReadOnlyList<SlideStop> Slides { get; }

    public IReadOnlyList<IReadOnlyList<Verse>> Screens =>
        Slides.Where(s => s.Kind == SlideKind.Lyrics).Select(s => s.Sections).ToList();

    /// <summary>Which stop of <see cref="Slides"/> is drawn.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Stop), nameof(CurrentScreen), nameof(CurrentVerseContent), nameof(CurrentVerseLabel),
        nameof(ShowTitleSlide), nameof(ShowVerseContent), nameof(IsOnEndingSlide))]
    private int _position;

    private SlideStop? Stop => Slides.Count == 0 ? null : Slides[Math.Clamp(Position, 0, Slides.Count - 1)];

    public IReadOnlyList<Verse> CurrentScreen => Stop is { Kind: SlideKind.Lyrics } stop ? stop.Sections : [];

    public string? CurrentVerseContent => CurrentScreen.FirstOrDefault()?.Content;

    public string? CurrentVerseLabel => CurrentScreen.FirstOrDefault() is { } first
        ? first.Label ?? (first.VerseNumber > 0 && !first.IsContinuation ? $"{first.VerseNumber}." : null)
        : null;

    public string? HymnTitle => CurrentHymn is null ? null : $"{CurrentHymn.Number}. {CurrentHymn.Title}";

    public bool ShowTitleSlide => Stop?.Kind == SlideKind.Title;

    public bool ShowVerseContent => Stop?.Kind == SlideKind.Lyrics;

    public bool IsOnEndingSlide => Stop?.Kind == SlideKind.End;

    public string EndSlideText => Strings.EndOfShow;

    public double DisplayWidth { get; }

    public double DisplayHeight => 1080;
}

/// <summary>
/// The stops of a show for a hymn in a profile: the title slide (when the profile has one), a
/// screen per deck slide (or per section, when the profile does not follow the deck), the end
/// slide (when it has one). Shared by the live show and the previews.
/// </summary>
public static class SlidePlan
{
    public static List<SlideStop> Build(IReadOnlyList<Verse> verses, DisplayProfile? profile)
    {
        var stops = new List<SlideStop>();
        if (verses.Count == 0)
        {
            return stops;
        }

        if (profile?.ShowHymnTitle ?? true)
        {
            stops.Add(new SlideStop(SlideKind.Title, 0, []));
        }

        var follow = profile?.FollowDeckSlides ?? true;
        for (var start = 0; start < verses.Count;)
        {
            var end = start + 1;
            while (follow && end < verses.Count && verses[end].IsInline)
            {
                end++;
            }

            stops.Add(new SlideStop(SlideKind.Lyrics, start, verses.Skip(start).Take(end - start).ToList()));
            start = end;
        }

        if (profile?.EnableBlackEndingSlide == true)
        {
            stops.Add(new SlideStop(SlideKind.End, verses.Count, []));
        }

        return stops;
    }
}
