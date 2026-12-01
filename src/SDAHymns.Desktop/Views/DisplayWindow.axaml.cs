using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using SDAHymns.Core.Data.Models;
using SDAHymns.Desktop.ViewModels;

namespace SDAHymns.Desktop.Views;

public partial class DisplayWindow : Window
{
    public DisplayWindow()
    {
        InitializeComponent();

        // Add keyboard shortcuts for presentation control (PowerPoint-style)
        KeyDown += DisplayWindow_KeyDown;

        // Subscribe to DataContext changes to hook up close event
        DataContextChanged += DisplayWindow_DataContextChanged;

        // Clicks drive the show like PowerPoint's (D15): left = next, right = back.
        Activated += (_, _) => _activatedAt = System.Diagnostics.Stopwatch.GetTimestamp();
        PointerPressed += OnPointerPressed;
    }

    private long _activatedAt;

    /// <summary>
    /// Left click: the next slide; right click: the previous one. Only in the window you are in: a
    /// click that brings the window to the front (it had been in the background) only does that, and
    /// the next click acts. Windows activates the window just before passing on the click that did
    /// it, so a press within a moment of activation is that click.
    /// </summary>
    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        var justActivated = System.Diagnostics.Stopwatch.GetElapsedTime(_activatedAt) < TimeSpan.FromMilliseconds(150);
        if (!IsActive || justActivated)
        {
            return;
        }

        var kind = e.GetCurrentPoint(this).Properties.PointerUpdateKind;
        var command = kind switch
        {
            PointerUpdateKind.LeftButtonPressed => viewModel.NextVerseCommand,
            PointerUpdateKind.RightButtonPressed => viewModel.PreviousVerseCommand,
            _ => null,
        };

        if (command?.CanExecute(null) == true)
        {
            command.Execute(null);
            e.Handled = true;
        }
    }

    private void DisplayWindow_DataContextChanged(object? sender, EventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel)
        {
            // Subscribe to auto-close event
            viewModel.DisplayWindowCloseRequested += OnDisplayWindowCloseRequested;
        }
    }

    private void OnDisplayWindowCloseRequested()
    {
        // Close the window from UI thread
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (IsVisible)
            {
                Close();
            }
        });
    }

    protected override void OnClosed(EventArgs e)
    {
        // Unsubscribe from events to prevent memory leaks
        if (DataContext is MainWindowViewModel viewModel)
        {
            viewModel.DisplayWindowCloseRequested -= OnDisplayWindowCloseRequested;
        }

        base.OnClosed(e);
    }

    private void DisplayWindow_KeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel)
            return;

        switch (e.Key)
        {
            // Next verse: Space, Right Arrow, Down Arrow, Page Down, Enter
            case Key.Space:
            case Key.Right:
            case Key.Down:
            case Key.PageDown:
            case Key.Enter:
                if (viewModel.NextVerseCommand.CanExecute(null))
                {
                    viewModel.NextVerseCommand.Execute(null);
                    e.Handled = true;
                }
                break;

            // Previous verse: Left Arrow, Up Arrow, Page Up, Backspace
            case Key.Left:
            case Key.Up:
            case Key.PageUp:
            case Key.Back:
                if (viewModel.PreviousVerseCommand.CanExecute(null))
                {
                    viewModel.PreviousVerseCommand.Execute(null);
                    e.Handled = true;
                }
                break;

            // Blank keeps the window, black; Esc ends the show (D3).
            case Key.B:
                viewModel.ToggleBlank();
                e.Handled = true;
                break;
            case Key.Escape:
                viewModel.CloseDisplay();
                e.Handled = true;
                break;
        }
    }

    /// <summary>
    /// Applies a display profile. The slide follows its view model's active profile on its
    /// own; this stays for callers that set one explicitly.
    /// </summary>
    public void ApplyProfile(DisplayProfile profile)
    {
        if (profile != null)
        {
            Slide.ApplyProfile(profile);
        }
    }
}
