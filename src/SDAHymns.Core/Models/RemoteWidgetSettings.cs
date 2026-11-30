namespace SDAHymns.Core.Models;

/// <summary>
/// Settings for the compact remote control widget window.
/// Stores position, lock state, and display preferences.
/// </summary>
public class RemoteWidgetSettings
{
    /// <summary>
    /// X position of the widget window. NaN = use default position.
    /// </summary>
    public double PositionX { get; set; } = double.NaN;

    /// <summary>
    /// Y position of the widget window. NaN = use default position.
    /// </summary>
    public double PositionY { get; set; } = double.NaN;

    /// <summary>
    /// Whether the widget position is locked (cannot be dragged).
    /// </summary>
    public bool IsLocked { get; set; } = false;

    /// <summary>
    /// Whether the widget should stay on top of all other windows.
    /// </summary>
    public bool AlwaysOnTop { get; set; } = true;

    /// <summary>
    /// Whether to show the number pad for hymn input.
    /// </summary>
    public bool ShowNumberPad { get; set; } = true;

    /// <summary>
    /// The last hymn number loaded in the widget.
    /// </summary>
    public int LastHymnNumber { get; set; } = 0;

    /// <summary>The hymn book the remote's field looks numbers up in (a category slug).</summary>
    public string Book { get; set; } = "crestine";

    /// <summary>Whether the "Acum pe ecran" card shows; off, the header carries the live line.</summary>
    public bool ShowCard { get; set; } = true;

    /// <summary>Whether the remote is collapsed to its one-line bar.</summary>
    public bool IsCollapsed { get; set; } = false;

    /// <summary>Continuă cu următorul imn: the end slide names the queue's next hymn and a press shows it (D7).</summary>
    public bool QueueAutoContinue { get; set; } = true;

    // ------------------------------------------------------------------ app-wide preferences
    // (the settings page's Esențiale; kept here so one JSON holds the user's UI choices)

    /// <summary>The biggest size per slide instead of one size for the whole hymn (D6; default off).</summary>
    public bool TextSizePerSlide { get; set; }

    /// <summary>Never bigger than <see cref="TextCeiling"/> px (D6; off by default).</summary>
    public bool TextCeilingOn { get; set; }

    public int TextCeiling { get; set; } = 96;

    /// <summary>The screen the display opens on (its bounds, "x,y,w,h"); null = the first screen that is not the primary one.</summary>
    public string? ProjectorScreen { get; set; }

    /// <summary>"auto" (from the projector's shape), "16:9" or "4:3".</summary>
    public string AspectMode { get; set; } = "auto";

    /// <summary>The UI language: "ro" (the default, D4) or "en".</summary>
    public string Language { get; set; } = "ro";

    /// <summary>Setări avansate: profiles, queue, shortcuts, audio (D8; off by default).</summary>
    public bool AdvancedSettings { get; set; }
}
