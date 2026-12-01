using SDAHymns.Core.Services;

namespace SDAHymns.Desktop.ViewModels.Settings;

/// <summary>How a key reads on a chip: text, an arrow icon, or both ("Ctrl ↓").</summary>
/// <param name="Text">The chip's text ("Ctrl F", "PgDn"); empty for a bare arrow.</param>
/// <param name="Icon">"Icon.ArrowDown" for arrow keys, else null.</param>
public sealed record KeyFace(string Text, string? Icon);

/// <summary>
/// Key names as <see cref="IHotKeyManager"/> stores them (Avalonia's <c>Key</c> names) and as the
/// design's key chips show them (SPEC §5: "Ctrl F", "Shift Space", "PgDn", arrows as icons).
/// </summary>
public static class KeyNames
{
    /// <summary>
    /// One name per key: Avalonia's <c>Key</c> has two names for some keys (Return/Enter,
    /// Next/PageDown), and which one <c>ToString</c> returns is not defined.
    /// </summary>
    public static string Canonical(string key) => key switch
    {
        "Return" => "Enter",
        "Next" => "PageDown",
        "Prior" => "PageUp",
        "Capital" => "CapsLock",
        "Snapshot" => "PrintScreen",
        _ => key,
    };

    /// <summary>Modifier keys alone never make a shortcut.</summary>
    public static bool IsModifier(string key) => key is "LeftCtrl" or "RightCtrl" or "LeftShift" or "RightShift"
        or "LeftAlt" or "RightAlt" or "LWin" or "RWin" or "System" or "None";

    /// <summary>Digits type the hymn number (SPEC §9), so a bare digit is never a shortcut.</summary>
    public static bool IsBareDigit(KeyGesture gesture) =>
        string.IsNullOrEmpty(gesture.Modifiers)
        && (gesture.Key is { Length: 2 } k && k[0] == 'D' && char.IsAsciiDigit(k[1])
            || gesture.Key.StartsWith("NumPad", StringComparison.Ordinal));

    /// <summary>"Ctrl F", "Shift Space", "Ctrl+Enter", "PgDn"; arrows become icons.</summary>
    public static KeyFace Face(KeyGesture gesture)
    {
        var (text, icon) = KeyText(Canonical(gesture.Key));
        var modifiers = string.Join(" ", gesture.Modifiers
            .Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(m => m == "Meta" ? "Win" : m));
        if (modifiers.Length == 0)
        {
            return new KeyFace(text, icon);
        }

        // The design writes "Ctrl+Enter" but "Ctrl F" (boards 08, 10).
        var joined = text.Length == 0 ? modifiers : modifiers + (text == "Enter" ? "+" : " ") + text;
        return new KeyFace(joined, icon);
    }

    /// <summary>The words for a gesture in a sentence ("Ctrl+B este deja …").</summary>
    public static string Words(KeyGesture gesture)
    {
        var key = Canonical(gesture.Key) switch
        {
            "Left" => "←",
            "Right" => "→",
            "Up" => "↑",
            "Down" => "↓",
            var other => KeyText(other).Text,
        };
        var modifiers = gesture.Modifiers.Replace("Meta", "Win", StringComparison.Ordinal);
        return modifiers.Length == 0 ? key : modifiers + "+" + key;
    }

    private static (string Text, string? Icon) KeyText(string key) => key switch
    {
        "Left" => ("", "Icon.ArrowLeft"),
        "Right" => ("", "Icon.ArrowRight"),
        "Up" => ("", "Icon.ArrowUp"),
        "Down" => ("", "Icon.ArrowDown"),
        "PageDown" => ("PgDn", null),
        "PageUp" => ("PgUp", null),
        "Escape" => ("Esc", null),
        "Back" => ("Backspace", null),
        "Delete" => ("Del", null),
        "Insert" => ("Ins", null),
        "OemComma" => (",", null),
        "OemPeriod" => (".", null),
        "OemMinus" => ("-", null),
        "OemPlus" => ("+", null),
        "OemQuestion" => ("/", null),
        "OemSemicolon" => (";", null),
        "OemQuotes" => ("'", null),
        "OemOpenBrackets" => ("[", null),
        "OemCloseBrackets" => ("]", null),
        "OemPipe" => ("\\", null),
        "OemTilde" => ("`", null),
        { Length: 2 } d when d[0] == 'D' && char.IsAsciiDigit(d[1]) => (d[1..], null),
        _ when key.StartsWith("NumPad", StringComparison.Ordinal) => ("Num " + key[6..], null),
        _ => (key, null),
    };
}
