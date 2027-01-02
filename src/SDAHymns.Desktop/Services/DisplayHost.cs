using Avalonia;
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

        // On top of the other programs (D43): at every slide, and as the app's own windows come and go.
        _presentation.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MainWindowViewModel.SlidePosition) or nameof(MainWindowViewModel.IsBlanked))
            {
                BringForwardSoon("slide");
            }
        };
        KeepOnTopChanged += PinEach;
        OwnWindowMoved += PinEach;
        WindowBase.IsActiveProperty.Changed.AddClassHandler<WindowBase>((_, _) => PinEach());
    }

    /// <summary>The screen ("x,y,w,h") each full-screen projector window is on.</summary>
    private readonly Dictionary<Window, string> _screenOf = [];

    private Window? _windowed;

    /// <summary>The chosen screens or the windowed projector changed.</summary>
    private static event Action? ScreensChanged;

    public bool IsOpen => _windows.Count > 0;

    /// <summary>Setări › Proiectoare: one projector window stays in Alt+Tab (off by default, D37).</summary>
    public static bool ProjectorInAltTab { get; set; }

    /// <summary>
    /// Setări › Proiectoare: the full-screen projectors stay above the other programs while a show is open (D43; on by
    /// default). Off, one that got hidden still comes forward at every slide.
    /// </summary>
    public static bool KeepOnTop
    {
        get => _keepOnTop;
        set
        {
            if (_keepOnTop != value)
            {
                _keepOnTop = value;
                KeepOnTopChanged?.Invoke();
            }
        }
    }

    private static bool _keepOnTop = true;

    private static event Action? KeepOnTopChanged;

    private static event Action? OwnWindowMoved;

    /// <summary>The remote or the main window moved, maybe onto a projector's screen or off it.</summary>
    public static void WindowMoved() => OwnWindowMoved?.Invoke();

    /// <summary>A projector was hidden by another program and was brought forward: what hid it, and when it was seen ("slide", "opened").</summary>
    public event Action<Window, string, string>? Uncovered;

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

        _closing = false;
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
        window.TargetScreen = screen.Bounds;
        window.DataContext = _presentation;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Position = screen.Bounds.Position;
        _screenOf[window] = Bounds(screen);
        window.Closed += (_, _) => _screenOf.Remove(window);
        Track(window);
        _opening = true;
        try
        {
            window.Show();
            window.WindowState = WindowState.FullScreen;
        }
        finally
        {
            _opening = false;
        }

        if (!listed)
        {
            WindowBounds.LeaveAltTab(window, screen.Bounds.Position);
        }

        // Opened while another program has the keyboard, it is under all of that program's windows.
        PinEach();
        window.FillScreen();
        BringForwardSoon("opened");
    }

    /// <summary>
    /// Whether a projector on <paramref name="screen"/> stays above everything: never over the remote or the main
    /// window, which could then not be reached (a laptop alone, or the remote on the projector's screen).
    /// </summary>
    public static bool StaysOnTop(bool keepOnTop, string screen, IEnumerable<string> ownWindowScreens) =>
        keepOnTop && !ownWindowScreens.Contains(screen);

    /// <summary>
    /// A projector is being shown and is not full screen yet: its place among the windows is left alone until it is (D44).
    /// </summary>
    private bool _opening;

    private void PinEach()
    {
        // macOS gives a full-screen window a space of its own, where nothing covers it.
        if (_opening || _screenOf.Count == 0 || OperatingSystem.IsMacOS())
        {
            return;
        }

        var own = (Application.Current?.ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?
            .Windows.Where(w => w is not DisplayWindow && w.IsVisible && w.WindowState != WindowState.Minimized)
            .Select(w => w.Screens.ScreenFromWindow(w)).OfType<Avalonia.Platform.Screen>().Select(Bounds).ToHashSet() ?? [];
        var changed = false;
        foreach (var (window, screen) in _screenOf)
        {
            var pinned = StaysOnTop(KeepOnTop, screen, own);
            if (window.Topmost != pinned)
            {
                window.Topmost = pinned;
                Diagnostics.DevDriver.Note($"projector {screen} on top: {pinned}");
                changed |= pinned;
            }
        }

        // Made topmost right under the window that has the keyboard, it can stay there: looked at once more.
        if (changed)
        {
            BringForwardSoon("pinned");
        }
    }

    private bool _bringing;

    /// <summary>The show is ending, which also moves the slide: nothing comes forward for that.</summary>
    private bool _closing;

    /// <summary>Once per change, after the press that made it: one slide change raises several notices.</summary>
    private void BringForwardSoon(string when)
    {
        if (_bringing || _closing || _screenOf.Count == 0)
        {
            return;
        }

        _bringing = true;
        Dispatcher.UIThread.Post(() =>
        {
            _bringing = false;
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            foreach (var window in _screenOf.Keys.ToList())
            {
                if (!_closing && window.IsVisible && WindowOrder.Uncover(window) is { } cover)
                {
                    Uncovered?.Invoke(window, cover, when);
                }
            }

            Diagnostics.DevDriver.Note($"looked over the projectors ({when}) in {System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds:0.00} ms");
        });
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
        _closing = _windows.Count > 0;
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
