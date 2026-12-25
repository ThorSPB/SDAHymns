using Avalonia.Controls;
using Avalonia.Threading;
using SDAHymns.Desktop.Controls;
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

        // Choosing the screens in Setări applies to an open show at once (D20).
        ScreensChanged += () => Dispatcher.UIThread.Post(Reconcile);
    }

    /// <summary>The screen ("x,y,w,h") each full-screen projector window is on.</summary>
    private readonly Dictionary<Window, string> _screenOf = [];

    private Window? _windowed;

    /// <summary>The chosen screens or the windowed projector changed.</summary>
    private static event Action? ScreensChanged;

    public bool IsOpen => _windows.Count > 0;

    /// <summary>Setări › Proiectoare: one projector window stays in Alt+Tab (off by default, D37).</summary>
    public static bool ProjectorInAltTab { get; set; }

    /// <summary>The projector windows open now.</summary>
    public IReadOnlyList<Window> Windows => _windows;

    public event Action? IsOpenChanged;

    /// <summary>The screens chosen ("x,y,w,h" each); empty = the first screen that is not the primary one.</summary>
    public static IReadOnlyList<string> PreferredScreens
    {
        get => _preferredScreens;
        set
        {
            var changed = !_preferredScreens.SequenceEqual(value);
            _preferredScreens = value;
            if (changed)
            {
                ScreensChanged?.Invoke();
            }
        }
    }

    private static IReadOnlyList<string> _preferredScreens = [];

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

    /// <summary>
    /// Screen check (D20): every projector window draws its picture's edge, the safe area, the text's
    /// box and their sizes over the slide, and a test card when no hymn is on show.
    /// </summary>
    public static bool ScreenCheck
    {
        get => _screenCheck;
        set
        {
            if (_screenCheck != value)
            {
                _screenCheck = value;
                ScreenCheckChanged?.Invoke();
            }
        }
    }

    private static bool _screenCheck;

    public static event Action? ScreenCheckChanged;

    /// <summary>Also a windowed projector.</summary>
    public static bool WindowedProjector
    {
        get => _windowedProjector;
        set
        {
            if (_windowedProjector != value)
            {
                _windowedProjector = value;
                ScreensChanged?.Invoke();
            }
        }
    }

    private static bool _windowedProjector;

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
        var targets = TargetScreens(probe.Screens);

        foreach (var screen in targets)
        {
            OpenOn(screen, screen == targets[0] ? probe : null);
        }

        if (targets.Count == 0)
        {
            Track(probe);
            probe.DataContext = _presentation;
            probe.Show();
        }

        if (WindowedProjector)
        {
            OpenWindowed();
        }

        _presentation.IsDisplayWindowOpen = true;
        IsOpenChanged?.Invoke();
    }

    /// <summary>
    /// The screens the show goes full screen on: the chosen ones; with none chosen (or the chosen ones
    /// gone), the screen that is not the primary, else the primary - a laptop alone still shows it.
    /// </summary>
    private static List<Avalonia.Platform.Screen> TargetScreens(Avalonia.Controls.Screens screens)
    {
        var targets = screens.All.Where(s => PreferredScreens.Contains(Bounds(s))).ToList();
        if (targets.Count == 0 && (screens.All.FirstOrDefault(s => !s.IsPrimary) ?? screens.All.FirstOrDefault()) is { } fallback)
        {
            targets.Add(fallback);
        }

        return targets;
    }

    /// <summary>A full-screen projector window on <paramref name="screen"/>.</summary>
    private void OpenOn(Avalonia.Platform.Screen screen, DisplayWindow? window)
    {
        window ??= new DisplayWindow();

        // Not in Alt+Tab or the taskbar (D37): the remote and the main window drive the show. Setări can keep
        // the first one in.
        var listed = ProjectorInAltTab && _screenOf.Count == 0;
        window.ShowInTaskbar = listed;
        window.FullScreenTarget = true;
        window.DataContext = _presentation;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Position = screen.Bounds.Position;
        _screenOf[window] = Bounds(screen);
        window.Closed += (_, _) => _screenOf.Remove(window);
        Track(window);
        window.Show();
        window.WindowState = WindowState.FullScreen;
        if (!listed)
        {
            WindowBounds.LeaveAltTab(window);
        }
    }

    /// <summary>The projector in a window of its own (for OBS or a stream).</summary>
    private void OpenWindowed()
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
        _windowed = window;
        window.Closed += (_, _) => _windowed = null;
    }

    /// <summary>
    /// The show is open and the chosen screens changed: windows open on the newly chosen screens first
    /// (so the show is never without one), then close on those no longer chosen; the windowed
    /// projector follows its setting. The slide on show stays where it is.
    /// </summary>
    private void Reconcile()
    {
        if (_windows.Count == 0 || _windows[0].Screens is not { } screens)
        {
            return;
        }

        var targets = TargetScreens(screens);
        foreach (var screen in targets.Where(s => !_screenOf.ContainsValue(Bounds(s))))
        {
            OpenOn(screen, null);
        }

        if (WindowedProjector && _windowed is null)
        {
            OpenWindowed();
        }

        var keep = targets.Select(Bounds).ToHashSet();
        foreach (var (window, bounds) in _screenOf.ToList())
        {
            if (!keep.Contains(bounds) && _windows.Count > 1)
            {
                window.Close();
            }
        }

        if (!WindowedProjector && _windowed is { } windowed && _windows.Count > 1)
        {
            windowed.Close();
        }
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

        // The screen the show opens on (D26): the chosen one, else a second screen, else the only one. With
        // one screen this used to find none, and the shared 4:3 flag kept its old value (true by default):
        // the main window's preview was laid out 4:3 on a 16:9 screen, bigger than with 16:9 forced.
        if (TargetScreens(screens).FirstOrDefault() is not { } projector)
        {
            return null;
        }

        var aspect = projector.Bounds.Width / (double)Math.Max(1, projector.Bounds.Height);
        return Math.Abs(aspect - 4.0 / 3) < Math.Abs(aspect - 16.0 / 9);
    }

    /// <summary>The first projector, for tools that capture it (the headless renderer).</summary>
    public Window? Window => _windows.FirstOrDefault();
}
