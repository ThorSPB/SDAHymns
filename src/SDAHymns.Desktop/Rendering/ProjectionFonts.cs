using Avalonia.Media;

namespace SDAHymns.Desktop.Rendering;

/// <summary>
/// Turns a profile's font name into a font Avalonia can draw, with the bundled fonts as
/// fallbacks so a preset looks the same on any machine.
/// </summary>
/// <remarks>
/// The decks are set in Georgia (docs/DECISIONS.md D2), which ships with Windows and macOS
/// but may not be redistributed. Gelasio is metric-compatible with it - same widths, so the
/// same line breaks and the same fitted size - and is bundled (OFL) for machines without it.
/// </remarks>
public static class ProjectionFonts
{
    private const string Assets = "avares://SDAHymns.Desktop/Assets/Fonts";

    public const string Gelasio = $"{Assets}/Gelasio#Gelasio";
    public const string AtkinsonHyperlegibleNext = $"{Assets}/AtkinsonHyperlegibleNext#Atkinson Hyperlegible Next";

    /// <summary>Fonts the app ships, by the name a profile stores.</summary>
    public static readonly IReadOnlyDictionary<string, string> Bundled = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["Gelasio"] = Gelasio,
        ["Atkinson Hyperlegible Next"] = AtkinsonHyperlegibleNext,
    };

    public static FontFamily Resolve(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return new FontFamily($"Georgia, {Gelasio}");
        }

        if (Bundled.TryGetValue(name, out var bundled))
        {
            return new FontFamily(bundled);
        }

        // A system font, falling back to Gelasio where the machine lacks it.
        return new FontFamily(name.Equals("Georgia", StringComparison.OrdinalIgnoreCase)
            ? $"Georgia, {Gelasio}"
            : $"{name}, {Gelasio}");
    }
}
