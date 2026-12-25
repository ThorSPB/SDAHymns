using System.Globalization;
using System.Resources;

namespace SDAHymns.Desktop.Localization;

/// <summary>
/// The app's user-facing strings. Romanian is the default (the neutral resources); English
/// is Strings.en.resx. Every string a user can read goes through here (docs/DECISIONS.md D4).
/// </summary>
public static class Strings
{
    private static readonly ResourceManager Resources =
        new("SDAHymns.Desktop.Localization.Strings", typeof(Strings).Assembly);

    /// <summary>The languages the UI offers, by culture name.</summary>
    public static readonly IReadOnlyList<string> Languages = ["ro", "en"];

    /// <summary>The language in use: "ro" or "en".</summary>
    public static string Language => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "en" ? "en" : "ro";

    /// <summary>Switches the UI language; anything else than a known one falls back to Romanian.</summary>
    public static void Use(string? language)
    {
        var culture = CultureInfo.GetCultureInfo(Languages.Contains(language ?? "") ? language! : "ro");
        if (Equals(CultureInfo.CurrentUICulture, culture) && Equals(CultureInfo.DefaultThreadCurrentUICulture, culture))
        {
            return;
        }

        CultureInfo.DefaultThreadCurrentUICulture = culture;
        CultureInfo.CurrentUICulture = culture;
        LanguageSource.Instance.Bump();
        LanguageChanged?.Invoke();
    }

    /// <summary>The language changed: view models re-word what they computed (labels bound with {l:Str} follow by themselves).</summary>
    public static event Action? LanguageChanged;

    public static string Get(string key) =>
        Resources.GetString(key, CultureInfo.CurrentUICulture) ?? key;

    /// <summary>A string with its <c>{name}</c> placeholders filled: <c>Format("hymn.stanzas", ("n", 5))</c>.</summary>
    public static string Format(string key, params (string Name, object? Value)[] values)
    {
        var text = Get(key);
        foreach (var (name, value) in values)
        {
            text = text.Replace("{" + name + "}", Convert.ToString(value, CultureInfo.CurrentCulture));
        }

        return text;
    }

    /// <summary>The end slide's line, worded like PowerPoint's (D3).</summary>
    public static string EndOfShow => Get(nameof(EndOfShow));

    public static string RefrainLabel => Get(nameof(RefrainLabel));

    /// <summary>
    /// A count with its noun, Romanian style: "1 imn", "12 imnuri", "920 de imnuri" (from 20 on,
    /// and on round hundreds, Romanian puts "de" before the noun). Keys: <c>{key}.one|few|many</c>.
    /// </summary>
    public static string Count(string key, int n)
    {
        var form = n == 1 ? "one" : n > 0 && (n % 100 == 0 || n % 100 >= 20) ? "many" : "few";
        return Format($"{key}.{form}", ("n", n));
    }

    /// <summary>"5 strofe", "1 strofă".</summary>
    public static string Stanzas(int count) =>
        count == 1 ? Get("hymn.stanza1") : Format("hymn.stanzas", ("n", count));
}
