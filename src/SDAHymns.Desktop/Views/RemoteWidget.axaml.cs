using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using SDAHymns.Core.Services;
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
        PositionChanged += OnPositionChanged;
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        AddHandler(TextInputEvent, OnTextInput, RoutingStrategies.Tunnel);
        AddHandler(Button.ClickEvent, OnAnyClick, RoutingStrategies.Bubble, handledEventsToo: true);
        Header.PointerPressed += Drag;
        Bar.PointerPressed += Drag;
        Root.SizeChanged += OnRootSizeChanged;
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

        Position = !double.IsNaN(vm.Settings.PositionX) && !double.IsNaN(vm.Settings.PositionY)
            ? new PixelPoint((int)vm.Settings.PositionX, (int)vm.Settings.PositionY)
            : DefaultPosition();

        // Idle: the field has the keyboard (SPEC board 01).
        FocusField();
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

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);

        if (ctrl)
        {
            e.Handled = e.Key switch
            {
                Key.Enter => Run(vm.AddToQueueCommand),
                Key.F => Do(FocusField),
                Key.B => Do(() => BookChip.Flyout?.ShowAt(BookChip)),
                Key.Down => Do(() => vm.SetCollapsed(true)),
                Key.Up => Do(() => vm.SetCollapsed(false)),
                Key.M => Do(OpenApp),
                Key.Q => Do(Quit),
                _ => false,
            };
            return;
        }

        if (e.Key == Key.F1)
        {
            e.Handled = Do(OpenShortcuts);
            return;
        }

        if (Typing)
        {
            switch (e.Key)
            {
                case Key.Enter:
                    if (vm.ShowCommand.CanExecute(null))
                    {
                        vm.ShowCommand.Execute(null);
                    }

                    e.Handled = true;
                    break;
                case Key.Escape:
                    vm.Input = "";
                    ReleaseField();
                    e.Handled = true;
                    break;
                case Key.Down when vm.IsSearching:
                    vm.MoveSelection(1);
                    e.Handled = true;
                    break;
                case Key.Up when vm.IsSearching:
                    vm.MoveSelection(-1);
                    e.Handled = true;
                    break;
            }

            return;
        }

        // The field is let go: the keys drive the projector.
        e.Handled = e.Key switch
        {
            Key.Space when shift => Run(vm.PreviousCommand),
            Key.Enter or Key.Space or Key.Right or Key.Down or Key.PageDown => Run(vm.NextCommand),
            Key.Back or Key.Left or Key.Up or Key.PageUp => Run(vm.PreviousCommand),
            Key.Home => Run(vm.FirstSlideCommand),
            Key.End => Run(vm.LastSlideCommand),
            Key.B => Run(vm.ToggleBlankCommand),
            Key.N => Run(vm.ShowNextQueuedCommand),
            Key.Escape => Run(vm.CloseDisplayCommand),
            _ => false,
        };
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

    private void Book_Click(object? sender, RoutedEventArgs e)
    {
        BookChip.Flyout?.Hide();
        FocusField();
    }

    // ------------------------------------------------------------------ window

    private void Drag(object? sender, PointerPressedEventArgs e)
    {
        if (ViewModel?.IsPositionLocked == false && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed
            && e.Source is not Button && (e.Source as Visual)?.FindAncestorOfType<Button>() is null)
        {
            BeginMoveDrag(e);
        }
    }

    private void OnPositionChanged(object? sender, PixelPointEventArgs e) =>
        ViewModel?.UpdatePosition(e.Point.X, e.Point.Y);

    /// <summary>In the lower half of the screen the window grows upwards, so it never runs off the bottom.</summary>
    private void OnRootSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (!e.HeightChanged || e.PreviousSize.Height <= 0 || Screens.ScreenFromWindow(this) is not { } screen)
        {
            return;
        }

        var area = screen.WorkingArea;
        if (Position.Y + e.PreviousSize.Height * RenderScaling / 2 > area.Y + area.Height / 2)
        {
            var delta = (int)Math.Round((e.NewSize.Height - e.PreviousSize.Height) * RenderScaling);
            Position = new PixelPoint(Position.X, Math.Max(area.Y, Position.Y - delta));
        }
    }

    private PixelPoint DefaultPosition()
    {
        if (Screens.Primary is not { } screen)
        {
            return new PixelPoint(100, 100);
        }

        var area = screen.WorkingArea;
        var width = (int)(Width * RenderScaling);
        var height = (int)(Bounds.Height * RenderScaling);
        return new PixelPoint(area.X + area.Width - width - 20, area.Y + area.Height - height - 20);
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

        var mainWindow = new MainWindow(_services.GetRequiredService<IHotKeyManager>())
        {
            DataContext = _services.GetRequiredService<MainWindowViewModel>(),
        };
        mainWindow.SetServiceProvider(_services);
        mainWindow.Show();
    }

    private void OpenShortcuts()
    {
        if (_services is null)
        {
            return;
        }

        var window = new ShortcutsWindow
        {
            DataContext = ActivatorUtilities.CreateInstance<ShortcutsWindowViewModel>(_services),
        };
        window.Show(this);
    }
}
