namespace SDAHymns.Core.Models;

/// <summary>
/// Settings for the compact remote control widget window.
/// Stores position, lock state, and display preferences.
/// </summary>
public class RemoteWidgetSettings
{
    /// <summary>Where the widget was moved to; null = the default corner (bottom right, above the taskbar).</summary>
    public double? PositionX { get; set; }

    public double? PositionY { get; set; }

    /// <summary>The widget stays where it is: in the bottom-right corner by default (D13).</summary>
    public bool IsLocked { get; set; } = true;

    /// <summary>Above every other window (off by default, D13).</summary>
    public bool AlwaysOnTop { get; set; }

    /// <summary>Which defaults these preferences have been brought up to; see <see cref="Upgrade"/>.</summary>
    public int PrefsVersion { get; set; }

    /// <summary>Debug: how the queue opens when the number pad is off - "expand" (downwards) or "side" (to the left).</summary>
    public string QueueLayout { get; set; } = "expand";

    /// <summary>
    /// Brings preferences saved by an older version to the current defaults. Version 2 (D13): the
    /// remote locked in its corner and not on top - the first versions defaulted to the opposite.
    /// </summary>
    public bool Upgrade()
    {
        if (PrefsVersion >= 2)
        {
            return false;
        }

        IsLocked = true;
        AlwaysOnTop = false;
        PositionX = PositionY = null;
        PrefsVersion = 2;
        return true;
    }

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

    /// <summary>Continuă cu următorul imn: the end slide names the queue's next hymn and a press shows it (D7; off by default, D13).</summary>
    public bool QueueGoesOn { get; set; }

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

    /// <summary>Unused since D13: the advanced settings are always listed.</summary>
    public bool AdvancedSettings { get; set; }

    /// <summary>The main window's sidebar folded to icons.</summary>
    public bool SidebarCollapsed { get; set; }

    /// <summary>The main window's list folded away.</summary>
    public bool ListCollapsed { get; set; }

    /// <summary>The screens the show is projected on, full screen, all mirroring one show ("x,y,w,h" each).</summary>
    public List<string> ProjectorScreens { get; set; } = [];

    /// <summary>Also a projector in a window of its own (for OBS or a stream), like OBS's windowed projector.</summary>
    public bool ProjectorWindow { get; set; }
}
