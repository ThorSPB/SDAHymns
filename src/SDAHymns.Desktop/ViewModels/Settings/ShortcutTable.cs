using SDAHymns.Core.Services;

namespace SDAHymns.Desktop.ViewModels.Settings;

/// <summary>Where a shortcut acts: in both windows, only in the remote, only in the main window.</summary>
public enum ShortcutScope
{
    Both,
    Remote,
    App,
}

/// <summary>
/// One line of the shortcut table (design SPEC §9, boards 08 and 10): a label and the
/// <see cref="IHotKeyManager"/> actions it shows, one key chip each. A row without actions shows
/// fixed keys (typing in the remote's field); a row with <see cref="FixedText"/> shows that
/// instead of its actions' keys and cannot be changed (Ctrl 1–5).
/// </summary>
public sealed record ShortcutRow(string Group, string LabelKey, IReadOnlyList<string> Actions, ShortcutScope Scope, IReadOnlyList<string>? FixedText = null)
{
    public bool IsEditable => Actions.Count > 0 && FixedText is null;
}

/// <summary>The design's one table for the remote and the main window, in its groups.</summary>
public static class ShortcutTable
{
    /// <summary>The groups in order, with their string keys.</summary>
    public static readonly IReadOnlyList<(string Id, string LabelKey)> Groups =
    [
        ("presentation", "keys.group.presentation"),
        ("remote", "keys.group.remote"),
        ("library", "keys.group.library"),
        ("windows", "keys.group.windows"),
    ];

    public static readonly IReadOnlyList<ShortcutRow> Rows =
    [
        new("presentation", "keys.next", ["NextVerse", "NextVerseArrow", "NextVersePage"], ShortcutScope.Both),
        new("presentation", "keys.prev", ["PreviousVerse", "PreviousVerseArrow", "PreviousVersePage"], ShortcutScope.Both),
        new("presentation", "keys.firstLast", ["FirstVerse", "LastVerse"], ShortcutScope.Both),
        new("presentation", "keys.blank", ["BlankDisplay"], ShortcutScope.Both),
        new("presentation", "keys.close", ["CloseDisplay"], ShortcutScope.Both),
        new("presentation", "keys.show", ["ShowHymn"], ShortcutScope.Both),
        new("presentation", "keys.nextHymn", ["NextQueued"], ShortcutScope.Both),
        new("presentation", "keys.addQueue", ["AddToQueue"], ShortcutScope.Both),

        new("remote", "keys.type", [], ShortcutScope.Remote, ["0–9", "A–Z"]),
        new("remote", "keys.focus", ["FocusField"], ShortcutScope.Remote),
        new("remote", "keys.clear", [], ShortcutScope.Remote, ["Esc"]),
        new("remote", "keys.collapse", ["CollapseRemote"], ShortcutScope.Remote),
        new("remote", "keys.queueToggle", ["ToggleQueue"], ShortcutScope.Remote),
        new("remote", "keys.queueMove", [], ShortcutScope.Both, ["Alt ↑ ↓"]),

        new("library", "keys.search", ["FocusSearch"], ShortcutScope.App),
        new("library", "keys.fav", ["ToggleFavorite"], ShortcutScope.App),
        new("library", "keys.recent", ["LoadRecent1", "LoadRecent2", "LoadRecent3", "LoadRecent4", "LoadRecent5"], ShortcutScope.App, ["Ctrl 1–5"]),
        new("library", "keys.book", ["BookPicker"], ShortcutScope.Both),
        new("library", "keys.history", ["ShowHistory"], ShortcutScope.Both),

        new("windows", "keys.display", ["ToggleDisplay"], ShortcutScope.Both),
        new("windows", "keys.switch", ["SwitchWindow"], ShortcutScope.Both),
        new("windows", "keys.settings", ["OpenSettings"], ShortcutScope.Both),
        new("windows", "keys.help", ["ShowHelpOverlay"], ShortcutScope.Both),
        new("windows", "keys.quit", ["QuitApp"], ShortcutScope.Both),
    ];

    /// <summary>The row an action is shown in.</summary>
    public static ShortcutRow? RowOf(string action) => Rows.FirstOrDefault(r => r.Actions.Contains(action));

    /// <summary>Where an action acts; actions outside the table act everywhere.</summary>
    public static ShortcutScope ScopeOf(string action) => RowOf(action)?.Scope ?? ShortcutScope.Both;

    /// <summary>Two actions can share keys only when they never act in the same window.</summary>
    public static bool Overlap(ShortcutScope a, ShortcutScope b) =>
        a == ShortcutScope.Both || b == ShortcutScope.Both || a == b;

    /// <summary>
    /// The action another one would clash with on <paramref name="gesture"/>: one that acts in a
    /// window <paramref name="action"/> acts in, on the same keys. Null when the keys are free there.
    /// </summary>
    public static string? ConflictOf(IHotKeyManager keys, string action, KeyGesture gesture)
    {
        var scope = ScopeOf(action);
        return keys.GetAllHotKeys()
            .Where(kv => kv.Key != action && Same(kv.Value, gesture) && Overlap(scope, ScopeOf(kv.Key)))
            .Select(kv => kv.Key)
            .FirstOrDefault();
    }

    public static bool Same(KeyGesture a, KeyGesture b) =>
        string.Equals(KeyNames.Canonical(a.Key), KeyNames.Canonical(b.Key), StringComparison.OrdinalIgnoreCase)
        && string.Equals(a.Modifiers, b.Modifiers, StringComparison.OrdinalIgnoreCase);
}
