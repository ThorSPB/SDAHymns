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
}
