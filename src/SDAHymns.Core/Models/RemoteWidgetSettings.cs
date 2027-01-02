namespace SDAHymns.Core.Models;

/// <summary>
/// Settings for the compact remote control widget window.
/// Stores position, lock state, and display preferences.
/// </summary>
public class RemoteWidgetSettings
{
    /// <summary>
    /// Where the remote was moved to: the screen position (pixels) of its anchored corner, the one
    /// that stays put while it grows (see <see cref="AnchorRight"/>, <see cref="AnchorBottom"/>).
    /// Null = the default corner (bottom right, above the taskbar).
    /// </summary>
    public double? PositionX { get; set; }

    public double? PositionY { get; set; }

    /// <summary>The remote grows to the left (its right edge stays put); false = to the right.</summary>
    public bool AnchorRight { get; set; } = true;

    /// <summary>The remote grows upwards (its bottom edge stays put); false = downwards.</summary>
    public bool AnchorBottom { get; set; } = true;

    /// <summary>The widget stays where it is: in the bottom-right corner by default (D13).</summary>
    public bool IsLocked { get; set; } = true;

    /// <summary>Above every other window (off by default, D13).</summary>
    public bool AlwaysOnTop { get; set; }

    /// <summary>Which defaults these preferences have been brought up to; see <see cref="Upgrade"/>.</summary>
    public int PrefsVersion { get; set; }

    /// <summary>
    /// Brings preferences saved by an older version to the current defaults. Version 2 (D13): the
    /// remote locked in its corner and not on top - the first versions defaulted to the opposite.
    /// Version 3 (D15): the position is the remote's anchored corner, no longer its window's corner,
    /// so an older position is dropped (back to the default corner). Version 4 (D19): the format goes
    /// back to Automat, which now suits each screen.
    /// </summary>
    public bool Upgrade()
    {
        if (PrefsVersion >= 6)
        {
            return false;
        }

        if (PrefsVersion >= 4)
        {
            if (PrefsVersion < 5)
            {
                UpgradeTo5();
            }

            UpgradeTo6();
            return true;
        }

        if (PrefsVersion < 3)
        {
            if (PrefsVersion < 2)
            {
                IsLocked = true;
                AlwaysOnTop = false;
            }

            PositionX = PositionY = null;
            AnchorRight = AnchorBottom = true;
        }

        // Version 4 (D19): "Automat" now lays the slide out for each screen's own shape. A forced
        // 4:3 or 16:9 was the only way to suit one projector before, and it put black bars on every
        // screen of the other shape, so it goes back to Automat once.
        AspectMode = "auto";
        UpgradeTo5();
        UpgradeTo6();
        return true;
    }

    /// <summary>
    /// Version 5 (D26): "Niciodată mai mare de" on at 86 px, the operator's starting point after the church
    /// test (he will tune it); set once over whatever was there.
    /// </summary>
    private void UpgradeTo5()
    {
        TextCeilingOn = true;
        TextCeiling = 86;
        PrefsVersion = 5;
    }

    /// <summary>
    /// Version 6 (D36): the remote at 90 % unless a smaller size was chosen (the operator's pick after three
    /// weeks of services), and the ceiling back on once for everyone: the settings page switched it off by itself
    /// with Echilibrat, and it stayed off after going back to Per imn, where it looks like a choice.
    /// </summary>
    private void UpgradeTo6()
    {
        if (Scale >= 100)
        {
            Scale = 90;
        }

        TextCeilingOn = true;
        PrefsVersion = 6;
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

    /// <summary>The compact remote (D33): the old Imnuri AZS face, two slots and a keypad.</summary>
    public bool IsCompact { get; set; }

    /// <summary>The compact remote with one plain field, which never touches the queue, instead of two slots (D36).</summary>
    public bool CompactSingle { get; set; }

    /// <summary>The queue's last hymn is the closing one (ÎNCHIDERE), kept last (D33).</summary>
    public bool ClosingPinned { get; set; }

    /// <summary>The queue and the history open beside the remote (true, the default) or in the keypad's place (D34).</summary>
    public bool PanelsBeside { get; set; } = true;

    /// <summary>The remote's scale in percent (100, 90, 80, 70): everything in it, evenly (D35; 90 since D36).</summary>
    public int Scale { get; set; } = 90;

    /// <summary>Continuă cu următorul imn: the end slide names the queue's next hymn and a press shows it (D7; off by default, D13).</summary>
    public bool QueueGoesOn { get; set; }

    // ------------------------------------------------------------------ app-wide preferences
    // (the settings page's Esențiale; kept here so one JSON holds the user's UI choices)

    /// <summary>The biggest size per slide instead of one size for the whole hymn (D6; default off).</summary>
    public bool TextSizePerSlide { get; set; }

    /// <summary>
    /// "dev" or "stable" when chosen in Setări › Despre (D22); null = the channel this install was
    /// packed for (a dev Setup installs a dev app).
    /// </summary>
    public string? UpdateChannel { get; set; }

    /// <summary>The installed version when <see cref="UpdateChannel"/> was chosen.</summary>
    public string? UpdateChannelChosenAt { get; set; }

    /// <summary>
    /// The channel to ask at start, and whether the choice is still worth keeping (D22). A choice is
    /// a request: done once the install is on that channel (dropped); pending while the version is the
    /// one it was made on (the switch's download is not installed yet: ask that channel); and void once
    /// something else was installed since (a dev or stable Setup: the install's channel wins).
    /// </summary>
    public (string? Ask, bool Keep) ResolveUpdateChannel(string installedChannel, string? installedVersion) =>
        UpdateChannel is not { } wanted ? (null, false)
        : wanted == installedChannel ? (null, false)
        : UpdateChannelChosenAt is { } at && at == installedVersion ? (wanted, true)
        : (null, false);

    /// <summary>"hymn", "balanced" or "slide" (D21); null = from <see cref="TextSizePerSlide"/>.</summary>
    public string? TextSizeMode { get; set; }

    /// <summary>The text-size mode in effect.</summary>
    public string EffectiveTextSizeMode => TextSizeMode ?? (TextSizePerSlide ? "slide" : "hymn");

    /// <summary>Never bigger than <see cref="TextCeiling"/> px (D6; on at 86 px by default since D26).</summary>
    public bool TextCeilingOn { get; set; } = true;

    public int TextCeiling { get; set; } = 86;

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

    /// <summary>The first projector stays in Alt+Tab and the taskbar; off, only the remote and the main window are there (D37).</summary>
    public bool ProjectorInAltTab { get; set; }

    /// <summary>The projectors stay above the other programs while a show is open (D43; on by default).</summary>
    public bool ProjectorOnTop { get; set; } = true;
}
