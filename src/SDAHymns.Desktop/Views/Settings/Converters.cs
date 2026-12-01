using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace SDAHymns.Desktop.Views.Settings;

/// <summary>An icon named by a view model ("Icon.ArrowDown") as its geometry from Styles/Icons.axaml.</summary>
public sealed class IconByKey : IValueConverter
{
    public static readonly IconByKey Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string key && Application.Current?.TryGetResource(key, null, out var geometry) == true ? geometry as Geometry : null;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>A "#RRGGBB" text as a brush (colour swatches); an invalid one is transparent.</summary>
public sealed class HexToBrush : IValueConverter
{
    public static readonly HexToBrush Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string hex && Color.TryParse(hex, out var color) ? new SolidColorBrush(color) : Brushes.Transparent;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>True when a value reads as the parameter: <c>Classes.on="{Binding Weight, Converter={x:Static s:IsEqual.To}, ConverterParameter=Bold}"</c>.</summary>
public sealed class IsEqual : IValueConverter
{
    public static readonly IsEqual To = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        string.Equals(value?.ToString(), parameter?.ToString(), StringComparison.OrdinalIgnoreCase);

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>A profile's font name as the projector draws it (Georgia falls back to the bundled Gelasio).</summary>
public sealed class ProjectionFont : IValueConverter
{
    public static readonly ProjectionFont Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Rendering.ProjectionFonts.Resolve(value as string);

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>"Normal", "Medium", "SemiBold", "Bold" as a font weight.</summary>
public sealed class WeightOf : IValueConverter
{
    public static readonly WeightOf Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        (value as string)?.ToLowerInvariant() switch
        {
            "bold" => FontWeight.Bold,
            "semibold" => FontWeight.SemiBold,
            "medium" => FontWeight.Medium,
            _ => FontWeight.Normal,
        };

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
