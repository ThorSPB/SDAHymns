using System.ComponentModel;
using SDAHymns.Core.Data.Models;

namespace SDAHymns.Desktop.ViewModels;

/// <summary>
/// What a <see cref="Views.SlideView"/> draws: one slide of a hymn in a profile. The live show
/// (<see cref="MainWindowViewModel"/>) is one; a preview or a thumbnail (<see cref="SlidePreview"/>)
/// is another, so the main window can show any slide without touching the projector.
/// </summary>
public interface ISlideSource : INotifyPropertyChanged
{
    DisplayProfile? ActiveProfile { get; }

    Hymn? CurrentHymn { get; }

    List<Verse> Verses { get; }

    /// <summary>Every screen of the hymn (for the one-size-per-hymn fit).</summary>
    IReadOnlyList<IReadOnlyList<Verse>> Screens { get; }

    /// <summary>The sections on the slide drawn now.</summary>
    IReadOnlyList<Verse> CurrentScreen { get; }

    string? CurrentVerseContent { get; }

    string? CurrentVerseLabel { get; }

    string? HymnTitle { get; }

    bool ShowTitleSlide { get; }

    bool ShowVerseContent { get; }

    bool IsOnEndingSlide { get; }

    string EndSlideText { get; }

    double DisplayWidth { get; }

    double DisplayHeight { get; }
}
