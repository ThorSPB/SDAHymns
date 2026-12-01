using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using SDAHymns.Desktop.ViewModels.Settings;

namespace SDAHymns.Desktop.Views.Settings;

/// <summary>
/// Setări › Scurtături. While a line waits for keys, every key press in the window goes to it
/// (tunnelling, so the field or the window's own shortcuts never see it).
/// </summary>
public partial class ShortcutsPage : UserControl
{
    private TopLevel? _top;

    public ShortcutsPage()
    {
        InitializeComponent();
        AttachedToVisualTree += (_, _) =>
        {
            _top = TopLevel.GetTopLevel(this);
            _top?.AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        };
        DetachedFromVisualTree += (_, _) =>
        {
            _top?.RemoveHandler(KeyDownEvent, OnKeyDown);
            _top = null;
            (DataContext as ShortcutsViewModel)?.CancelCapture();
        };
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is ShortcutsViewModel { IsCapturing: true } vm && IsEffectivelyVisible)
        {
            var (key, modifiers) = ShortcutKeys.Read(e);
            e.Handled = vm.Press(key, modifiers);
        }
    }
}
