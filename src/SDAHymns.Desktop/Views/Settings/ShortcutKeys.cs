using Avalonia.Input;
using SDAHymns.Core.Services;
using SDAHymns.Desktop.ViewModels.Settings;
using KeyGesture = SDAHymns.Core.Services.KeyGesture;

namespace SDAHymns.Desktop.Views.Settings;

/// <summary>
/// Avalonia key presses in <see cref="IHotKeyManager"/>'s terms, so the windows act on the one
/// table Setări › Scurtături edits (design SPEC §9).
/// </summary>
public static class ShortcutKeys
{
    /// <summary>The key's name and its modifiers as the manager stores them ("F", "Ctrl"; "Space", "Shift").</summary>
    public static (string Key, string Modifiers) Read(KeyEventArgs e) => (KeyNames.Canonical(e.Key.ToString()), Modifiers(e.KeyModifiers));

    /// <summary>"Alt+Ctrl+Shift": the order <see cref="KeyGesture.Parse"/> writes them in.</summary>
    public static string Modifiers(KeyModifiers modifiers)
    {
        var names = new List<string>(4);
        if (modifiers.HasFlag(KeyModifiers.Alt))
        {
            names.Add("Alt");
        }

        if (modifiers.HasFlag(KeyModifiers.Control))
        {
            names.Add("Ctrl");
        }

        if (modifiers.HasFlag(KeyModifiers.Meta))
        {
            names.Add("Meta");
        }

        if (modifiers.HasFlag(KeyModifiers.Shift))
        {
            names.Add("Shift");
        }

        return string.Join("+", names);
    }

    /// <summary>
    /// The action a key press runs in a window (<see cref="ShortcutScope.Remote"/> or
    /// <see cref="ShortcutScope.App"/>), or null when the table has none there. Action ids: see
    /// <see cref="ShortcutTable.Rows"/>.
    /// </summary>
    public static string? Action(IHotKeyManager keys, KeyEventArgs e, ShortcutScope window)
    {
        var (key, modifiers) = Read(e);
        return Action(keys, new KeyGesture(key, modifiers), window);
    }

    public static string? Action(IHotKeyManager keys, KeyGesture gesture, ShortcutScope window) =>
        keys.GetAllHotKeys()
            .Where(kv => ShortcutTable.Same(kv.Value, gesture) && ShortcutTable.Overlap(ShortcutTable.ScopeOf(kv.Key), window))
            .Select(kv => kv.Key)
            .FirstOrDefault();
}
