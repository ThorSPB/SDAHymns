using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using SDAHymns.Core.Services;
using SDAHymns.Desktop.Controls;
using SDAHymns.Desktop.Services;
using SDAHymns.Desktop.ViewModels;

namespace SDAHymns.Desktop.Views;

/// <summary>
/// The remote's window: who has the keyboard (design SPEC §9), dragging, and keeping the
/// bottom edge put when the height changes in the lower half of the screen.
/// </summary>
/// <remarks>
/// The field has the keyboard only while you are typing in it. Digits typed anywhere go to
/// it; with the field let go, the keys drive the projector (arrows, Space, Enter, B, Esc).
/// Show, Esc and the transport hand the keyboard back.
/// </remarks>
public partial class RemoteWidget : Window
{
    private IServiceProvider? _services;

    public RemoteWidget()
    {
        InitializeComponent();

#if DEBUG
        this.AttachDevTools();
#endif

        Opened += OnOpened;
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        AddHandler(TextInputEvent, OnTextInput, RoutingStrategies.Tunnel);
        AddHandler(Button.ClickEvent, OnAnyClick, RoutingStrategies.Bubble, handledEventsToo: true);
        Header.PointerPressed += Drag;
        Bar.PointerPressed += Drag;
        // The side panel is as tall as the remote, never the other way round.
        Main.SizeChanged += (_, e) => SideQueue.Height = e.NewSize.Height;
        Frame.SizeChanged += (_, _) => UpdateRegionSoon();
        Drawer.Moving += OnDrawerMoving;
        Drawer.Settled += OnDrawerSettled;
        Closed += (_, _) =>
        {
            Drawer.Moving -= OnDrawerMoving;
            Drawer.Settled -= OnDrawerSettled;
        };
    }

    private RemoteWidgetViewModel? ViewModel => DataContext as RemoteWidgetViewModel;

    public void SetServiceProvider(IServiceProvider services) => _services = services;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (ViewModel is { } vm)
        {
            vm.FieldReleased += ReleaseField;
            vm.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(RemoteWidgetViewModel.IsSearching) && vm.IsSearching)
                {
                    // Search takes the place of the card, transport and pad: same window height.
                    SearchPanel.Height = Math.Max(Normal.Bounds.Height, 300);
                }
            };
        }
    }

    private async void OnOpened(object? sender, EventArgs e)
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        await vm.InitializeAsync();

        // The bottom-right corner, right above the taskbar, unless the remote was moved (D13, D15).
        _anchorRight = vm.Settings.AnchorRight;
        _anchorBottom = vm.Settings.AnchorBottom;
        PlaceEnvelope(vm.Settings.PositionX is { } x && vm.Settings.PositionY is { } y
            ? new PixelPoint((int)x, (int)y)
            : DefaultCorner());
        Screens.Changed += (_, _) => Dispatcher.UIThread.Post(() => PlaceEnvelope(FrameCorner()));

        // Shown once it is in its place (it opens hidden: see the frame's Opacity in the XAML).
        Dispatcher.UIThread.Post(() => Frame.Opacity = 1, DispatcherPriority.Render);
        Dispatcher.UIThread.Post(WarmUp, DispatcherPriority.Background);
        if (DisplayHost.FourByThree(vm.Settings.AspectMode, Screens) is { } fourByThree)
        {
            vm.Presentation.IsAspectRatio43 = fourByThree;
        }

        // Idle: the field has the keyboard (SPEC board 01).
        FocusField();

        // A recorded test run on a real desktop (SDAHYMNS_DRIVE): off in normal use.
        _ = Diagnostics.DevDriver.RunAsync(this, vm);
    }

    // ------------------------------------------------------------------ keyboard

    private TextBox ActiveField => ViewModel?.IsCollapsed == true ? BarInput : Input;

    private bool Typing => Input.IsFocused || BarInput.IsFocused;

    public void FocusField()
    {
        Dispatcher.UIThread.Post(() =>
        {
            var field = ActiveField;
            field.Focus();
            field.CaretIndex = field.Text?.Length ?? 0;
        }, DispatcherPriority.Loaded);
    }

    private void ReleaseField() => Root.Focus();

    private void OnTextInput(object? sender, TextInputEventArgs e)
    {
        if (Typing || ViewModel is not { } vm || string.IsNullOrEmpty(e.Text))
        {
            return;
        }

        // Digits typed anywhere start a number; other text is shortcuts (handled as keys).
        if (e.Text.All(char.IsAsciiDigit))
        {
            vm.Input = vm.IsSearching ? e.Text : vm.Input + e.Text;
            FocusField();
        }

        e.Handled = true;
    }

    /// <summary>
    /// Keys, per SPEC §9, from the one shortcut table Setări › Scurtături edits. Typing in the field
    /// comes first (digits, letters, Enter shows, Esc clears, ↑ ↓ pick a result); with the field let
    /// go, the table's actions drive the projector, plus fixed aliases (↓ ↑ Backspace) it doesn't list.
    /// </summary>
    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        if (e.Key == Key.Escape && (vm.IsMenuOpen || vm.IsBookPickerOpen))
        {
            vm.IsMenuOpen = vm.IsBookPickerOpen = false;
            e.Handled = true;
            return;
        }

        var action = _services?.GetService<IHotKeyManager>() is { } keys
            ? Settings.ShortcutKeys.Action(keys, e, ViewModels.Settings.ShortcutScope.Remote)
            : null;

        if (Typing)
        {
            switch (e.Key)
            {
                case Key.Enter when e.KeyModifiers == KeyModifiers.None:
                    e.Handled = Run(vm.ShowCommand);
                    return;
                case Key.Escape:
                    vm.Input = "";
                    ReleaseField();
                    e.Handled = true;
                    return;
                case Key.Down when vm.IsSearching:
                    vm.MoveSelection(1);
                    e.Handled = true;
                    return;
                case Key.Up when vm.IsSearching:
                    vm.MoveSelection(-1);
                    e.Handled = true;
                    return;
            }

            // In the field only shortcuts with a modifier (or F-keys) act; plain keys type.
            if (e.KeyModifiers == KeyModifiers.None && e.Key is not (>= Key.F1 and <= Key.F24))
            {
                return;
            }
        }

        e.Handled = action switch
        {
            "NextVerse" or "NextVerseArrow" or "NextVersePage" => Run(vm.NextCommand),
            "ShowHymn" => Run(vm.NextCommand),   // Enter with the field let go: the next slide (at the end slide, close)
            "PreviousVerse" or "PreviousVerseArrow" or "PreviousVersePage" => Run(vm.PreviousCommand),
            "FirstVerse" => Run(vm.FirstSlideCommand),
            "LastVerse" => Run(vm.LastSlideCommand),
            "BlankDisplay" => Run(vm.ToggleBlankCommand),
            "CloseDisplay" => Run(vm.CloseDisplayCommand),
            "NextQueued" => Run(vm.ShowNextQueuedCommand),
            "AddToQueue" => Run(vm.AddToQueueCommand),
            "FocusField" => Do(FocusField),
            "CollapseRemote" => Do(() => vm.SetCollapsed(!vm.IsCollapsed)),
            "BookPicker" => Run(vm.ToggleBookPickerCommand),
            "ToggleDisplay" => Run(vm.IsLive ? vm.CloseDisplayCommand : vm.ShowCommand),
            "SwitchWindow" => Do(OpenApp),
            "OpenSettings" => Do(OpenSettings),
            "ShowHelpOverlay" => Do(OpenShortcuts),
            "QuitApp" => Do(Quit),
            _ => Typing ? false : e.Key switch
            {
                // Aliases the table doesn't carry: the arrows a remote clicker sends, Backspace.
                Key.Down => Run(vm.NextCommand),
                Key.Up or Key.Back => Run(vm.PreviousCommand),
                _ when e.Key == Key.Up && e.KeyModifiers == KeyModifiers.Control => Do(() => vm.SetCollapsed(false)),
                _ => false,
            },
        };

        if (!e.Handled && e.Key == Key.Up && e.KeyModifiers == KeyModifiers.Control)
        {
            vm.SetCollapsed(false);
            e.Handled = true;
        }
    }

    private void OpenSettings()
    {
        if (_services is null)
        {
            return;
        }

        var window = App.OpenAppWindow(_services);
        if (window.DataContext is AppShellViewModel shell && !shell.IsSettings)
        {
            shell.ShowSettingsCommand.Execute(null);
        }
    }

    private static bool Do(Action action)
    {
        action();
        return true;
    }

    private static bool Run(System.Windows.Input.ICommand command)
    {
        if (command.CanExecute(null))
        {
            command.Execute(null);
        }

        return true;
    }

    /// <summary>The card, the transport and the menus hand the keyboard back; the pad keeps it in the field.</summary>
    private void OnAnyClick(object? sender, RoutedEventArgs e)
    {
        if (e.Source is not Button button)
        {
            return;
        }

        if (button.Classes.Contains("key"))
        {
            FocusField();
        }
        else if (button.Classes.Contains("transport") || button.Classes.Contains("seg"))
        {
            ReleaseField();
        }
    }

    private void Result_DoubleTapped(object? sender, TappedEventArgs e)
    {
        if (ViewModel?.ShowCommand.CanExecute(null) == true)
        {
            ViewModel.ShowCommand.Execute(null);
        }
    }

    // ------------------------------------------------------------------ window

    private void Drag(object? sender, PointerPressedEventArgs e)
    {
        if (ViewModel?.IsPositionLocked == false && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed
            && e.Source is not Button && (e.Source as Visual)?.FindAncestorOfType<Button>() is null)
        {
            // Windows' move loop: returns when the button is let go. Then the remote takes the
            // corner that suits where it landed and is kept on its screen.
            BeginMoveDrag(e);
            Dispatcher.UIThread.Post(Landed);
        }
    }

    // ------------------------------------------------------------------ the envelope (D15)

    /// <summary>The transparent room around the frame for its drawn shadow.</summary>
    public static readonly Thickness ShadowMargin = new(14, 10, 14, 18);

    /// <summary>How far the remote sits from the screen's edge and the taskbar by default.</summary>
    private const double EdgeGap = 4;

    /// <summary>Which corner of the remote stays put while it grows (towards the middle of the screen).</summary>
    private bool _anchorBottom = true;
    private bool _anchorRight = true;
    private bool _regionPending;

    /// <summary>
    /// Lays the window out: as wide as the remote with its side queue, as tall as the working area,
    /// with the frame in the window's anchored corner at <paramref name="corner"/> (screen pixels),
    /// kept on the screen. The window then stays this size; only its region follows the frame.
    /// </summary>
    private void PlaceEnvelope(PixelPoint corner)
    {
        var screen = Screens.ScreenFromPoint(corner) ?? Screens.Primary;
        if (screen is null)
        {
            return;
        }

        var scale = screen.Scaling;
        var area = screen.WorkingArea;
        int Px(double dip) => (int)Math.Round(dip * scale, MidpointRounding.AwayFromZero);
        var (left, top, right, bottom) = (Px(ShadowMargin.Left), Px(ShadowMargin.Top), Px(ShadowMargin.Right), Px(ShadowMargin.Bottom));

        // The remote is never taller than the screen it is on.
        Frame.MaxHeight = Math.Max(200, area.Height / scale - 2 * EdgeGap);
        var frameWidth = Px(MaxFrameWidth);
        var frameHeight = Px(Frame.MaxHeight);
        var width = frameWidth + left + right;
        var height = frameHeight + top + bottom;

        // Keep the anchored corner where the whole frame fits on the screen when it is at its biggest.
        var cx = _anchorRight
            ? Math.Clamp(corner.X, area.X + Px(Main.Width + 2), area.Right)
            : Math.Clamp(corner.X, area.X, area.Right - Px(Main.Width + 2));
        var cy = _anchorBottom
            ? Math.Clamp(corner.Y, area.Y + frameHeight, area.Bottom)
            : Math.Clamp(corner.Y, area.Y, area.Bottom - frameHeight);
        var x = _anchorRight ? cx + right - width : cx - left;
        var y = _anchorBottom ? cy + bottom - height : cy - top;

        Frame.HorizontalAlignment = _anchorRight ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        Frame.VerticalAlignment = _anchorBottom ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        WindowBounds.Set(this, new PixelRect(x, y, width, height));
        Diagnostics.DevDriver.Note($"envelope {x},{y} {width}x{height} corner {cx},{cy}");
        UpdateRegionSoon();
    }

    /// <summary>The widest the remote gets: the side queue beside it.</summary>
    private double MaxFrameWidth => SideQueue.Width + Main.Width + Frame.BorderThickness.Left + Frame.BorderThickness.Right;

    /// <summary>The frame's anchored corner on the screen, as it is now.</summary>
    private PixelPoint FrameCorner()
    {
        var frame = FrameOnScreen();
        return new PixelPoint(_anchorRight ? frame.Right : frame.X, _anchorBottom ? frame.Bottom : frame.Y);
    }

    /// <summary>The frame's rectangle in screen pixels.</summary>
    private PixelRect FrameOnScreen()
    {
        var b = Frame.Bounds;
        var scale = RenderScaling;
        return new PixelRect(
            Position.X + (int)Math.Round(b.X * scale), Position.Y + (int)Math.Round(b.Y * scale),
            (int)Math.Round(b.Width * scale), (int)Math.Round(b.Height * scale));
    }

    /// <summary>
    /// After a drag: the remote grows towards the middle of the screen it landed on, so the corner
    /// nearest the screen's edges stays put; the window is laid out again around it and the corner
    /// saved.
    /// </summary>
    private void Landed()
    {
        var frame = FrameOnScreen();
        var screen = Screens.ScreenFromPoint(frame.Center) ?? Screens.Primary;
        if (screen is not null)
        {
            var area = screen.WorkingArea;
            _anchorRight = frame.Center.X > area.Center.X;
            _anchorBottom = frame.Center.Y > area.Center.Y;
        }

        var corner = new PixelPoint(_anchorRight ? frame.Right : frame.X, _anchorBottom ? frame.Bottom : frame.Y);
        PlaceEnvelope(corner);
        ViewModel?.UpdatePosition(FrameCorner().X, FrameCorner().Y, _anchorRight, _anchorBottom);
    }

    /// <summary>The bottom-right corner of the working area, the frame <see cref="EdgeGap"/> from its edges.</summary>
    private PixelPoint DefaultCorner()
    {
        if (Screens.Primary is not { } screen)
        {
            return new PixelPoint(800, 600);
        }

        _anchorRight = _anchorBottom = true;
        var gap = (int)Math.Round(EdgeGap * screen.Scaling);
        return new PixelPoint(screen.WorkingArea.Right - gap, screen.WorkingArea.Bottom - gap);
    }

    private bool InThisWindow(Drawer drawer) => ReferenceEquals(drawer.GetVisualRoot(), this);

    private bool Animating => Frame.GetVisualDescendants().OfType<Drawer>().Any(d => d.IsAnimating);

    /// <summary>A drawer starts to move: the region takes in where the frame is going, before it goes.</summary>
    private void OnDrawerMoving(Drawer drawer)
    {
        if (InThisWindow(drawer))
        {
            UpdateRegionSoon(moving: true);
        }
    }

    /// <summary>A drawer stopped: once nothing moves, the region fits the frame again.</summary>
    private void OnDrawerSettled(Drawer drawer)
    {
        if (InThisWindow(drawer))
        {
            UpdateRegionSoon();
        }
    }

    private bool _regionMoving;

    private void UpdateRegionSoon(bool moving = false)
    {
        _regionMoving |= moving;
        if (_regionPending)
        {
            return;
        }

        _regionPending = true;
        Dispatcher.UIThread.Post(() =>
        {
            _regionPending = false;
            var startOfMove = _regionMoving;
            _regionMoving = false;
            UpdateRegion(startOfMove);
        }, DispatcherPriority.Render);
    }

    /// <summary>
    /// The window shows and takes clicks only where the frame (and its shadow) is. When something
    /// starts to move, the region grows at once to take in where the frame will end (measured once,
    /// then); while it moves the region only ever grows, so no frame of the animation is cut off;
    /// when everything has settled it fits the frame exactly.
    /// </summary>
    private void UpdateRegion(bool startOfMove)
    {
        var animating = Animating;
        if (animating && !startOfMove)
        {
            return;
        }

        var now = Frame.Bounds;
        var rect = now;
        if (animating)
        {
            var measuring = System.Diagnostics.Stopwatch.GetTimestamp();
            var target = FrameTarget().Deflate(Frame.Margin);
            Diagnostics.DevDriver.Note($"target measured in {System.Diagnostics.Stopwatch.GetElapsedTime(measuring).TotalMilliseconds:0.0} ms");
            var x = _anchorRight ? now.Right - target.Width : now.X;
            var y = _anchorBottom ? now.Bottom - target.Height : now.Y;
            rect = now.Union(new Rect(x, y, target.Width, target.Height));
        }

        var scale = RenderScaling;
        rect = rect.Inflate(ShadowMargin);
        var region = new PixelRect(
            (int)Math.Floor(rect.X * scale), (int)Math.Floor(rect.Y * scale),
            (int)Math.Ceiling(rect.Width * scale) + 1, (int)Math.Ceiling(rect.Height * scale) + 1);
        if (animating && _region.Width > 0)
        {
            region = region.Union(_region);
        }

        if (region != _region)
        {
            _region = region;
            var setting = System.Diagnostics.Stopwatch.GetTimestamp();
            WindowBounds.SetRegion(this, region);
            Diagnostics.DevDriver.Note($"region {region.X},{region.Y} {region.Width}x{region.Height} set in {System.Diagnostics.Stopwatch.GetElapsedTime(setting).TotalMilliseconds:0.0} ms");
        }
    }

    private PixelRect _region;

    /// <summary>
    /// What the frame will measure once every drawer has finished, its margin (the shadow's room)
    /// included.
    /// </summary>
    private Size FrameTarget()
    {
        // A drawer's ancestors keep their cached sizes unless they are invalidated too (a StackPanel
        // measures its children with the same constraint every time), so the whole path from each
        // drawer up to the frame is invalidated, before and after.
        InvalidateDrawerPaths();
        Drawer.MeasureAtTarget = true;
        try
        {
            Frame.Measure(Size.Infinity);
            return Frame.DesiredSize;
        }
        finally
        {
            Drawer.MeasureAtTarget = false;
            InvalidateDrawerPaths();
        }
    }

    /// <summary>
    /// Pays every panel's first-time costs (laying out its templates, shaping and rasterising its
    /// text) once, invisibly, right after start. Otherwise they land on the first frames of each
    /// panel's first opening: measured 36-57 ms, three frames missed, the stutter the operator saw.
    /// </summary>
    private void WarmUp()
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        Drawer.MeasureAllOpen = true;
        try
        {
            InvalidateDrawerPaths();
            Frame.Measure(Size.Infinity);
        }
        finally
        {
            Drawer.MeasureAllOpen = false;
            InvalidateDrawerPaths();
        }

        foreach (var drawer in Frame.GetVisualDescendants().OfType<Drawer>().ToList())
        {
            if (drawer.Child is not { } child || drawer.IsOpen || child.DesiredSize.Width < 1 || child.DesiredSize.Height < 1)
            {
                continue;
            }

            var opacity = child.Opacity;
            child.Opacity = 1;
            try
            {
                var size = child.DesiredSize;
                child.Arrange(new Rect(size));
                using var bitmap = new Avalonia.Media.Imaging.RenderTargetBitmap(
                    new PixelSize((int)Math.Ceiling(size.Width * RenderScaling), (int)Math.Ceiling(size.Height * RenderScaling)),
                    new Vector(96 * RenderScaling, 96 * RenderScaling));
                bitmap.Render(child);
            }
            finally
            {
                child.Opacity = opacity;
                child.InvalidateArrange();
            }
        }

        Diagnostics.DevDriver.Note($"warmed up in {System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds:0.0} ms");
    }

    private void InvalidateDrawerPaths()
    {
        foreach (var drawer in Frame.GetVisualDescendants().OfType<Drawer>())
        {
            for (Visual? v = drawer; v is not null && !ReferenceEquals(v, Envelope); v = v.GetVisualParent())
            {
                (v as Layoutable)?.InvalidateMeasure();
            }
        }
    }

    private void Minimize_Click(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Close_Click(object? sender, RoutedEventArgs e) => Quit();

    private void OpenApp_Click(object? sender, RoutedEventArgs e) => OpenApp();

    private void Shortcuts_Click(object? sender, RoutedEventArgs e) => OpenShortcuts();

    private void Quit_Click(object? sender, RoutedEventArgs e) => Quit();

    private void Quit()
    {
        _services?.GetService<IDisplayHost>()?.Close();
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.Shutdown();
        }
        else
        {
            Close();
        }
    }

    private void OpenApp()
    {
        if (_services is null)
        {
            return;
        }

        App.OpenAppWindow(_services);
    }

    private void OpenShortcuts()
    {
        if (_services is not null)
        {
            Settings.SettingsPages.ShowKeyboardHelp(this, _services);
        }
    }
}
