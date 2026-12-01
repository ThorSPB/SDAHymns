using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace SDAHymns.Desktop.Controls;

/// <summary>
/// A hymn book's colour (design SPEC §2): <c>{Binding Book.Slug, Converter={x:Static c:BookTone.Fill}}</c>.
/// Creștine stays neutral; the others are their colour, a soft fill, and the colour at 55 % for borders.
/// </summary>
public sealed class BookTone : IValueConverter
{
    public static readonly BookTone Fill = new("fill");
    public static readonly BookTone Text = new("text");
    public static readonly BookTone Border = new("border");
    public static readonly BookTone Dot = new("dot");

    private readonly string _part;

    private BookTone(string part) => _part = part;

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var slug = value as string;
        var tone = slug is null or "crestine" ? null : "Brush.Book" + char.ToUpperInvariant(slug[0]) + slug[1..];
        return _part switch
        {
            "fill" => Find(tone is null ? "Brush.Hover" : tone + "Soft"),
            "text" => Find(tone ?? "Brush.Text"),
            "border" => tone is null ? Brushes.Transparent : Faded(Find(tone), 0.55),
            _ => tone is null ? Brushes.Transparent : Find(tone),
        };
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();

    private static IBrush Find(string key) =>
        Application.Current?.TryFindResource(key, out var found) == true && found is IBrush brush ? brush : Brushes.Transparent;

    private static IBrush Faded(IBrush brush, double opacity) =>
        brush is ISolidColorBrush solid ? new SolidColorBrush(solid.Color, opacity) : brush;
}

/// <summary>A hymn book's icon: <c>{Binding Slug, Converter={x:Static c:BookIcon.Instance}}</c>.</summary>
public sealed class BookIcon : IValueConverter
{
    public static readonly BookIcon Instance = new();

    /// <summary>Creștine a church, Companioni a tent, Exploratori a compass, Licurici sparks, Tineret a guitar (not a flame: it read as Tinder; SPEC §6).</summary>
    public static string KeyFor(string? slug) => slug switch
    {
        "companioni" => "Icon.Tent",
        "exploratori" => "Icon.Compass",
        "licurici" => "Icon.Sparkles",
        "tineret" => "Icon.Guitar",
        _ => "Icon.Church",
    };

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Application.Current?.TryFindResource(KeyFor(value as string), out var found) == true ? found : null;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Whether a book is Creștine (its tile is neutral, not coloured): <c>{x:Static c:IsSlug.Crestine}</c>.</summary>
public sealed class IsSlug(string slug) : IValueConverter
{
    public static readonly IsSlug Crestine = new("crestine");

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value as string == slug;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
