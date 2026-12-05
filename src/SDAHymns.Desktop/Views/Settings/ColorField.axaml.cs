using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace SDAHymns.Desktop.Views.Settings;

/// <summary>A profile colour as "#RRGGBB": a palette of the usual projector colours, or any hex.</summary>
public partial class ColorField : UserControl
{
    public static readonly StyledProperty<string?> ValueProperty =
        AvaloniaProperty.Register<ColorField, string?>(nameof(Value), defaultBindingMode: BindingMode.TwoWay);

    /// <summary>
    /// White and black, the decks' gold and greys, the Modern captions, and a few backgrounds that
    /// read well behind white text.
    /// </summary>
    public static readonly string[] Swatches =
    [
        "#FFFFFF", "#EDEFF3", "#B8B8B8", "#9C9C9C", "#8C8C8C", "#4C525E", "#1A1A1A", "#000000",
        "#FFDD4B", "#FFD700", "#E8B84A", "#CDB07A", "#FFFF00", "#F5B83D", "#EF4452", "#EE7BC0",
        "#5EA8F2", "#5458E8", "#45C6B4", "#34C98B", "#B4D455", "#0B1A33", "#14213D", "#2A1A0E",
    ];

    public ColorField()
    {
        InitializeComponent();
        Palette.ItemsSource = Swatches;
        Swatch.Flyout!.Opened += (_, _) =>
        {
            Hex.Text = Value;
            _typed = false;
        };
        Hex.TextChanged += (_, _) => _typed = Hex.IsFocused;
    }

    /// <summary>
    /// The hex box holds text the user typed since the flyout opened. Only that is applied when it loses
    /// the focus. Otherwise a swatch click, which takes the focus from the box, was undone by the box
    /// applying the colour it was opened with: the look was marked changed and the colour stayed (D23).
    /// </summary>
    private bool _typed;

    public string? Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    private void Pick_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string hex })
        {
            _typed = false;
            Hex.Text = hex;
            Value = hex;
            Swatch.Flyout?.Hide();
        }
    }

    private void Hex_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key is Key.Enter)
        {
            Apply();
            Swatch.Flyout?.Hide();
            e.Handled = true;
        }
    }

    private void Hex_LostFocus(object? sender, RoutedEventArgs e)
    {
        if (_typed)
        {
            Apply();
        }
    }

    /// <summary>"ffdd4b", "#FD4" and "#FFDD4B" are the same colour; anything else is ignored.</summary>
    private void Apply()
    {
        var text = (Hex.Text ?? "").Trim();
        if (!text.StartsWith('#'))
        {
            text = "#" + text;
        }

        if (Color.TryParse(text, out var color))
        {
            Value = color.A == 255 ? $"#{color.R:X2}{color.G:X2}{color.B:X2}" : $"#{color.A:X2}{color.R:X2}{color.G:X2}{color.B:X2}";
        }

        _typed = false;
    }
}
