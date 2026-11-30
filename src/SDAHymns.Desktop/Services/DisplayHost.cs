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

        // The projector: the screen chosen in Setări › Esențiale, else the one that is not the primary.
        var projector = window.Screens.All.FirstOrDefault(s => Bounds(s) == PreferredScreen)
            ?? window.Screens.All.FirstOrDefault(s => !s.IsPrimary);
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

    /// <summary>The screen the user picked ("x,y,w,h"); set from their preferences.</summary>
    public static string? PreferredScreen { get; set; }

    public static string Bounds(Avalonia.Platform.Screen screen) =>
        $"{screen.Bounds.X},{screen.Bounds.Y},{screen.Bounds.Width},{screen.Bounds.Height}";

    /// <summary>
    /// The format to project in: the user's choice, or with "auto" the projector's own shape
    /// (4:3 when it is closer to 4:3 than to 16:9). Null when it cannot tell.
    /// </summary>
    public static bool? FourByThree(string aspectMode, Avalonia.Controls.Screens screens)
    {
        if (aspectMode is "4:3" or "16:9")
        {
            return aspectMode == "4:3";
        }

        var projector = screens.All.FirstOrDefault(s => Bounds(s) == PreferredScreen) ?? screens.All.FirstOrDefault(s => !s.IsPrimary);
        if (projector is null)
        {
            return null;
        }

        var aspect = projector.Bounds.Width / (double)Math.Max(1, projector.Bounds.Height);
        return Math.Abs(aspect - 4.0 / 3) < Math.Abs(aspect - 16.0 / 9);
    }

    /// <summary>The window, for tools that capture it (the headless renderer).</summary>
    public Window? Window => _window;
}
