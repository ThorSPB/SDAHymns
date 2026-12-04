namespace SDAHymns.Desktop.Rendering;

/// <summary>
/// The user's text-size choices (D6, D21), applied over every profile:
/// <list type="bullet">
/// <item>"hymn": one size for the whole hymn, the largest every slide fits;</item>
/// <item>"balanced": that size, and up to <see cref="BalancedGrowth"/> more on a slide with room
/// (a 4-line refrain after 8-line stanzas grows instead of keeping their size);</item>
/// <item>"slide": each slide as large as it fits.</item>
/// </list>
/// And an optional ceiling. Set from the settings page; every slide view refits when they change.
/// </summary>
public static class TextSize
{
    /// <summary>How much larger than the hymn's size a slide with room may be in "balanced".</summary>
    public const double BalancedGrowth = 0.25;

    public static string Mode { get; private set; } = "hymn";

    /// <summary>Each slide as large as it fits.</summary>
    public static bool PerSlide => Mode == "slide";

    public static bool Balanced => Mode == "balanced";

    /// <summary>The user's ceiling in px; 0 = none.</summary>
    public static int Ceiling { get; private set; }

    public static event Action? Changed;

    public static void Set(string mode, int ceiling)
    {
        mode = mode is "slide" or "balanced" ? mode : "hymn";
        if (mode == Mode && ceiling == Ceiling)
        {
            return;
        }

        Mode = mode;
        Ceiling = Math.Max(0, ceiling);
        Changed?.Invoke();
    }

    /// <summary>Kept for callers that only know per hymn / per slide.</summary>
    public static void Set(bool perSlide, int ceiling) => Set(perSlide ? "slide" : "hymn", ceiling);

    /// <summary>One size for the hymn unless the user or the profile asks per slide.</summary>
    public static bool UniformFor(SDAHymns.Core.Data.Models.DisplayProfile profile) => !PerSlide && profile.UniformSizePerHymn;

    /// <summary>The size depends on the slide on show: per slide, or balanced over a uniform profile.</summary>
    public static bool VariesFor(SDAHymns.Core.Data.Models.DisplayProfile profile) => !UniformFor(profile) || Balanced;

    /// <summary>The lower of the user's ceiling and the profile's; 0 = none.</summary>
    public static int CeilingFor(SDAHymns.Core.Data.Models.DisplayProfile profile) =>
        (Ceiling, profile.MaxFontSize) switch
        {
            (0, var p) => p,
            (var u, 0) => u,
            (var u, var p) => Math.Min(u, p),
        };
}
