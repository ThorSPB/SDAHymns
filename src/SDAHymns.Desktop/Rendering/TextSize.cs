namespace SDAHymns.Desktop.Rendering;

/// <summary>
/// The user's text-size choices (D6), applied over every profile: one size per hymn (default) or
/// the biggest per slide, and an optional ceiling. Set from the settings page; every slide view
/// refits when they change.
/// </summary>
public static class TextSize
{
    public static bool PerSlide { get; private set; }

    /// <summary>The user's ceiling in px; 0 = none.</summary>
    public static int Ceiling { get; private set; }

    public static event Action? Changed;

    public static void Set(bool perSlide, int ceiling)
    {
        if (perSlide == PerSlide && ceiling == Ceiling)
        {
            return;
        }

        PerSlide = perSlide;
        Ceiling = Math.Max(0, ceiling);
        Changed?.Invoke();
    }

    /// <summary>One size for the hymn unless the user or the profile asks per slide.</summary>
    public static bool UniformFor(SDAHymns.Core.Data.Models.DisplayProfile profile) => !PerSlide && profile.UniformSizePerHymn;

    /// <summary>The lower of the user's ceiling and the profile's; 0 = none.</summary>
    public static int CeilingFor(SDAHymns.Core.Data.Models.DisplayProfile profile) =>
        (Ceiling, profile.MaxFontSize) switch
        {
            (0, var p) => p,
            (var u, 0) => u,
            (var u, var p) => Math.Min(u, p),
        };
}
