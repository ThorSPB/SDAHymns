using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using SDAHymns.Core.Data.Models;
using SDAHymns.Desktop.Services;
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

        // The slide is laid out for this window's own screen (D19): with Automat its shape, so a
        // 4:3 projector and a 16:9 TV showing the same hymn each fill their screen.
        DisplayHost.AspectModeChanged += FitCanvas;
        Closed += (_, _) => DisplayHost.AspectModeChanged -= FitCanvas;

        // The screen check draws over every projector window while it is on (D20).
        Check.Slide = Slide;
        Check.IsVisible = DisplayHost.ScreenCheck;
        void ShowCheck() => Check.IsVisible = DisplayHost.ScreenCheck;
        DisplayHost.ScreenCheckChanged += ShowCheck;
        Closed += (_, _) => DisplayHost.ScreenCheckChanged -= ShowCheck;

        // Clicks drive the show like PowerPoint's (D15): left = next, right = back.
        // Windows changes its scaling, at once and later: its size in the app's units has to follow (D44).
        ScalingChanged += (_, _) =>
        {
            Diagnostics.DevDriver.Note($"projector scaling {RenderScaling:0.##}, {ClientSize.Width:0}x{ClientSize.Height:0}, {WindowState}");
            Avalonia.Threading.Dispatcher.UIThread.Post(FillScreen, Avalonia.Threading.DispatcherPriority.Send);
        };
        Activated += (_, _) => _activatedAt = System.Diagnostics.Stopwatch.GetTimestamp();
        PointerPressed += OnPointerPressed;
    }

    private long _activatedAt;

    /// <summary>
    /// The slide's canvas width (its height is 1080) for a screen of this shape: 1440 for a forced
    /// 4:3, 1920 for a forced 16:9, else the screen's own shape (1080 × width / height, kept between
    /// square and 2.5:1), so the slide fills it without black bars (D19).
    /// </summary>
    public static double CanvasWidthFor(double width, double height, string aspectMode) => aspectMode switch
    {
        "4:3" => 1440,
        "16:9" => 1920,
        _ => Math.Round(1080 * Math.Clamp(width / Math.Max(1, height), 1.0, 2.5)),
    };

    /// <summary>
    /// Opened to go full screen on a projector: its size before that (a normal window's) says
    /// nothing about the screen, so the slide is laid out only once it is full screen.
    /// </summary>
    public bool FullScreenTarget { get; set; }

    /// <summary>The screen it is full screen on, in pixels.</summary>
    public PixelRect? TargetScreen { get; set; }

    /// <summary>Full screen: fills its screen, with the picture laid out for it (D44).</summary>
    public void FillScreen()
    {
        if (TargetScreen is { } screen && IsVisible && WindowState == WindowState.FullScreen)
        {
            Controls.WindowBounds.Fill(this, screen);
        }
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        FitCanvas();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == WindowStateProperty)
        {
            FitCanvas();
        }
    }

    /// <summary>Lays the slide out for the window's shape now (full screen: its screen's).</summary>
    private void FitCanvas()
    {
        var size = ClientSize;
        if (size.Width < 50 || size.Height < 50 || (FullScreenTarget && WindowState != WindowState.FullScreen))
        {
            return;
        }

        var width = CanvasWidthFor(size.Width, size.Height, DisplayHost.AspectMode);
        if (Math.Abs(Slide.CanvasWidth - width) > 0.5)
        {
            Slide.CanvasWidth = width;
            Diagnostics.DevDriver.Note($"display canvas {width:0}x1080 for a {size.Width:0}x{size.Height:0} window");
        }
    }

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
        if (Diagnostics.PerfProbe.Active)
        {
            Diagnostics.PerfProbe.Key(() => DisplayWindowKeyDownCore(sender, e));
        }
        else
        {
            DisplayWindowKeyDownCore(sender, e);
        }
    }

    private void DisplayWindowKeyDownCore(object? sender, KeyEventArgs e)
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
