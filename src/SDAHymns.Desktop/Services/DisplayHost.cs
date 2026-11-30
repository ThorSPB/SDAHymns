using Avalonia.Controls;
using Avalonia.Threading;
using SDAHymns.Desktop.ViewModels;
using SDAHymns.Desktop.Views;

namespace SDAHymns.Desktop.Services;

/// <summary>
/// Owns the one display window. It renders the shared presentation, so whichever window
/// moves a slide, the projector follows.
/// </summary>
public sealed class DisplayHost : IDisplayHost
{
    private readonly MainWindowViewModel _presentation;
    private DisplayWindow? _window;

    public DisplayHost(MainWindowViewModel presentation)
    {
        _presentation = presentation;

        // The show ends itself: a press on the end slide, Esc, the end slide's timer (D3).
        _presentation.DisplayWindowCloseRequested += Close;
    }

    public bool IsOpen => _window is not null;

    public event Action? IsOpenChanged;

    public void Open()
    {
        if (_window is not null)
        {
            return;
        }

        var window = new DisplayWindow
        {
            DataContext = _presentation,
            Width = _presentation.DisplayWidth,
            Height = _presentation.DisplayHeight,
            WindowStartupLocation = WindowStartupLocation.Manual,
        };

        // The projector is the monitor that is not the primary one.
        var projector = window.Screens.All.FirstOrDefault(s => !s.IsPrimary);
        if (projector is not null)
        {
            window.Position = projector.Bounds.Position;
        }

        window.Closed += (_, _) =>
        {
            _window = null;
            _presentation.IsDisplayWindowOpen = false;
            IsOpenChanged?.Invoke();
        };

        _window = window;
        window.Show();
        window.WindowState = WindowState.FullScreen;
        _presentation.IsDisplayWindowOpen = true;
        IsOpenChanged?.Invoke();
    }

    public void Close()
    {
        if (_window is { } window)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (window.IsVisible)
                {
                    window.Close();
                }
            });
        }
    }

    /// <summary>The window, for tools that capture it (the headless renderer).</summary>
    public Window? Window => _window;
}
