using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace SDAHymns.Desktop.Views.Settings;

/// <summary>F1: the shortcuts at a glance (design board 10). Esc or F1 closes it.</summary>
public partial class KeyboardHelpWindow : Window
{
    public KeyboardHelpWindow()
    {
        InitializeComponent();
        Header.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed
                && (e.Source as Avalonia.Visual)?.FindAncestorOfType<Button>(includeSelf: true) is null)
            {
                BeginMoveDrag(e);
            }
        };
        KeyDown += (_, e) =>
        {
            if (e.Key is Key.Escape or Key.F1)
            {
                e.Handled = true;
                Close();
            }
        };
        Closed += (_, _) => (DataContext as IDisposable)?.Dispose();
    }

    /// <summary>"Schimbă scurtăturile": the owner opens Setări › Scurtături.</summary>
    public event Action? ChangeRequested;

    private void Close_Click(object? sender, RoutedEventArgs e) => Close();

    private void Change_Click(object? sender, RoutedEventArgs e)
    {
        Close();
        ChangeRequested?.Invoke();
    }
}
