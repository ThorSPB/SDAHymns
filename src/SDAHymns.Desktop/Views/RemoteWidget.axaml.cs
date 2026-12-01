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
        Expanded.SizeChanged += (_, e) => SideQueue.Height = e.NewSize.Height;
        AddHandler(PointerPressedEvent, OnGripPressed, RoutingStrategies.Tunnel);
        AddHandler(DragDrop.DragOverEvent, OnQueueDragOver);
        AddHandler(DragDrop.DropEvent, OnQueueDrop);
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

        // The bottom-right corner, right above the taskbar, unless the remote was moved (D13).
        Position = vm.Settings.PositionX is { } x && vm.Settings.PositionY is { } y
            ? new PixelPoint((int)x, (int)y)
            : DefaultPosition();
        if (DisplayHost.FourByThree(vm.Settings.AspectMode, Screens) is { } fourByThree)
        {
            vm.Presentation.IsAspectRatio43 = fourByThree;
        }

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

    // ------------------------------------------------------------------ queue: drag to reorder

    private const string QueueItemFormat = "sdahymns/queue-item";

    private async void OnGripPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source is not Visual source || source.FindAncestorOfType<Border>(includeSelf: true) is not { } grip
            || !grip.Classes.Contains("grip") || grip.DataContext is not QueueItem item
            || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        var data = new DataObject();
        data.Set(QueueItemFormat, item);
        await DragDrop.DoDragDrop(e, data, DragDropEffects.Move);
    }

    private static QueueItem? RowUnder(DragEventArgs e) =>
        (e.Source as Visual)?.FindAncestorOfType<Grid>(includeSelf: true) is { } row && row.Classes.Contains("queue-row")
            ? row.DataContext as QueueItem
            : null;

    private void OnQueueDragOver(object? sender, DragEventArgs e) =>
        e.DragEffects = e.Data.Contains(QueueItemFormat) && RowUnder(e) is not null ? DragDropEffects.Move : DragDropEffects.None;

    private void OnQueueDrop(object? sender, DragEventArgs e)
    {
        if (ViewModel is { } vm && e.Data.Get(QueueItemFormat) is QueueItem dragged && RowUnder(e) is { } target && target != dragged)
        {
            vm.Queue.Move(dragged, vm.Queue.Items.IndexOf(target) - vm.Queue.Items.IndexOf(dragged));
        }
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

    private void OnPositionChanged(object? sender, PixelPointEventArgs e)
    {
        if (!_moving)
        {
            ViewModel?.UpdatePosition(e.Point.X, e.Point.Y);
        }
    }

    /// <summary>
    /// The remote grows towards the middle of the screen: in the lower half upwards, in the right
    /// half to the left, so it never runs off an edge and, in its corner, its bottom-right stays put
    /// while drawers open and close.
    /// </summary>
    private void OnRootSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (e.PreviousSize.Height <= 0 || Screens.ScreenFromWindow(this) is not { } screen)
        {
            return;
        }

        var area = screen.WorkingArea;
        var x = Position.X;
        var y = Position.Y;
        if (e.HeightChanged && Position.Y + e.PreviousSize.Height * RenderScaling / 2 > area.Y + area.Height / 2)
        {
            y = Math.Max(area.Y, y - (int)Math.Round((e.NewSize.Height - e.PreviousSize.Height) * RenderScaling));
        }

        if (e.WidthChanged && Position.X + e.PreviousSize.Width * RenderScaling / 2 > area.X + area.Width / 2)
        {
            x = Math.Max(area.X, x - (int)Math.Round((e.NewSize.Width - e.PreviousSize.Width) * RenderScaling));
        }

        if (x != Position.X || y != Position.Y)
        {
            _moving = true;
            Position = new PixelPoint(x, y);
            _moving = false;
        }
    }

    /// <summary>The window is being moved to follow a size change, not by the user.</summary>
    private bool _moving;

    private PixelPoint DefaultPosition()
    {
        if (Screens.Primary is not { } screen)
        {
            return new PixelPoint(100, 100);
        }

        var area = screen.WorkingArea;
        var width = (int)(Bounds.Width * RenderScaling);
        var height = (int)(Bounds.Height * RenderScaling);
        var gap = (int)(12 * RenderScaling);
        return new PixelPoint(area.X + area.Width - width - gap, area.Y + area.Height - height - gap);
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
