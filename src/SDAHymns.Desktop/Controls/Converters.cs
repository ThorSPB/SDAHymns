using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;

namespace SDAHymns.Desktop.Controls;

/// <summary>A gap before an item: <c>Margin="{Binding Gap, Converter={x:Static c:Gap.Left}}"</c>.</summary>
public sealed class Gap : IValueConverter
{
    public static readonly Gap Left = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        new Thickness(value is double d ? d : 0, 0, 0, 0);

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>A result row: 60 high with its lyric line, 44 without (design SPEC §5).</summary>
public sealed class RowHeight : IValueConverter
{
    public static readonly RowHeight Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? 60.0 : 44.0;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
