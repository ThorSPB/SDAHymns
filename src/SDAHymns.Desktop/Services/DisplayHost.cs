using Avalonia.Controls;
using Avalonia.Threading;
using SDAHymns.Desktop.ViewModels;
using SDAHymns.Desktop.Views;

namespace SDAHymns.Desktop.Services;

/// <summary>
/// Owns the display windows. One show, projected on every screen chosen in Setări (full screen,
/// all mirroring the same slide, as OBS's full-screen projectors do) and, when asked, in a window
/// of its own for OBS or a stream (D13). Whichever window moves a slide, every projector follows.
/// </summary>
public sealed class DisplayHost : IDisplayHost
{
    private readonly MainWindowViewModel _presentation;
    private readonly List<Window> _windows = [];

    public DisplayHost(MainWindowViewModel presentation)
    {
        _presentation = presentation;

        // The show ends itself: a press on the end slide, Esc, the end slide's timer (D3).
        _presentation.DisplayWindowCloseRequested += Close;
    }

    public bool IsOpen => _windows.Count > 0;

    public event Action? IsOpenChanged;

    /// <summary>The screens chosen ("x,y,w,h" each); empty = the first screen that is not the primary one.</summary>
    public static IReadOnlyList<string> PreferredScreens { get; set; } = [];

    /// <summary>
    /// "auto" (each projector window lays the slide out for its own screen's shape), or "4:3" /
    /// "16:9" for every screen, for a projector that reports the wrong shape (D19).
    /// </summary>
    public static string AspectMode
    {
        get => _aspectMode;
        set
        {
            if (_aspectMode != value)
            {
                _aspectMode = value;
                AspectModeChanged?.Invoke();
            }
        }
    }

    private static string _aspectMode = "auto";

    /// <summary>The format changed: open projector windows lay the slide out again.</summary>
    public static event Action? AspectModeChanged;

    /// <summary>Also a windowed projector.</summary>
    public static bool WindowedProjector { get; set; }

    /// <summary>Kept for the first chosen screen (older callers).</summary>
    public static string? PreferredScreen
    {
        get => PreferredScreens.FirstOrDefault();
        set => PreferredScreens = value is null ? [] : [value];
    }

    public static string Bounds(Avalonia.Platform.Screen screen) =>
        $"{screen.Bounds.X},{screen.Bounds.Y},{screen.Bounds.Width},{screen.Bounds.Height}";

    public void Open()
    {
        if (_windows.Count > 0)
        {
            return;
        }

        var probe = new DisplayWindow();
        var screens = probe.Screens.All;
        var targets = screens.Where(s => PreferredScreens.Contains(Bounds(s))).ToList();
        if (targets.Count == 0)
        {
            // Nothing chosen (or the chosen screen is gone): the screen that is not the primary,
            // else the primary - a laptop alone still shows the slide.
            targets = [screens.FirstOrDefault(s => !s.IsPrimary) ?? screens.FirstOrDefault()!];
            targets.RemoveAll(s => s is null);
        }

        foreach (var screen in targets)
        {
            var window = screen == targets[0] ? probe : new DisplayWindow();
            window.FullScreenTarget = true;
            window.DataContext = _presentation;
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Position = screen.Bounds.Position;
            Track(window);
            window.Show();
            window.WindowState = WindowState.FullScreen;
        }

        if (targets.Count == 0)
        {
            Track(probe);
            probe.DataContext = _presentation;
            probe.Show();
        }

        if (WindowedProjector)
        {
            var window = new DisplayWindow
            {
                DataContext = _presentation,
                Width = 960,
                Height = 540,
                Title = Localization.Strings.Get("app.name") + " · " + Localization.Strings.Get("settings.projectorWindow"),
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
            };
            Track(window);
            window.Show();
        }

        _presentation.IsDisplayWindowOpen = true;
        IsOpenChanged?.Invoke();
    }

    private void Track(Window window)
    {
        _windows.Add(window);
        window.Closed += (_, _) =>
        {
            _windows.Remove(window);
            if (_windows.Count == 0)
            {
                _presentation.IsDisplayWindowOpen = false;
                IsOpenChanged?.Invoke();
            }
        };
    }

    public void Close()
    {
        foreach (var window in _windows.ToList())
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

        var projector = screens.All.FirstOrDefault(s => PreferredScreens.Contains(Bounds(s))) ?? screens.All.FirstOrDefault(s => !s.IsPrimary);
        if (projector is null)
        {
            return null;
        }

        var aspect = projector.Bounds.Width / (double)Math.Max(1, projector.Bounds.Height);
        return Math.Abs(aspect - 4.0 / 3) < Math.Abs(aspect - 16.0 / 9);
    }

    /// <summary>The first projector, for tools that capture it (the headless renderer).</summary>
    public Window? Window => _windows.FirstOrDefault();
}
