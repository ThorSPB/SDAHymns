using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using SDAHymns.Desktop.ViewModels;

namespace SDAHymns.Desktop.Views;

/// <summary>
/// The main window's keys (design SPEC §9): the presentation keys always drive the live hymn;
/// ↑ ↓ in the list move the preview; Enter shows it; Ctrl+Enter queues it; Ctrl 1–5 previews a
/// recent hymn; Ctrl F searches; Ctrl D favourites; F5 opens or closes the display.
/// </summary>
public partial class AppWindow : Window
{
    private IServiceProvider? _services;

    public AppWindow()
    {
        InitializeComponent();
#if DEBUG
        this.AttachDevTools();
#endif
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, OnSideButton, RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, OnGripPressed, RoutingStrategies.Tunnel);
        AddHandler(DragDrop.DragOverEvent, OnQueueDragOver);
        AddHandler(DragDrop.DropEvent, OnQueueDrop);
        TitleBar.PointerPressed += OnTitleBarPressed;
        TitleBar.DoubleTapped += (_, e) =>
        {
            if (!IsOnButton(e.Source))
            {
                ToggleMaximized();
            }
        };
        PropertyChanged += (_, e) =>
        {
            if (e.Property == WindowStateProperty)
            {
                MaximizeIcon.IsVisible = WindowState != WindowState.Maximized;
                RestoreIcon.IsVisible = WindowState == WindowState.Maximized;
            }
        };
        Opened += async (_, _) =>
        {
            if (DataContext is AppShellViewModel vm)
            {
                await vm.InitializeAsync();
            }
        };
    }

    private AppShellViewModel? ViewModel => DataContext as AppShellViewModel;

    public IServiceProvider? Services => _services;

    public void SetServiceProvider(IServiceProvider services)
    {
        _services = services;
        if (services.GetService<SettingsViewModel>() is { } settings)
        {
            SettingsHost.Content = new SettingsView { DataContext = settings };
        }
    }

    // ------------------------------------------------------------------ the window: drag, buttons

    private static bool IsOnButton(object? source) =>
        source is Button || (source as Visual)?.FindAncestorOfType<Button>() is not null || source is TextBox;

    private void OnTitleBarPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!IsOnButton(e.Source) && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && e.ClickCount == 1)
        {
            BeginMoveDrag(e);
        }
    }

    private void ToggleMaximized() =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void Minimize_Click(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Maximize_Click(object? sender, RoutedEventArgs e) => ToggleMaximized();

    private void Close_Click(object? sender, RoutedEventArgs e) => Close();

    /// <summary>The mouse's side buttons go back and forward, as in a browser or Explorer.</summary>
    private void OnSideButton(object? sender, PointerPressedEventArgs e)
    {
        var point = e.GetCurrentPoint(this).Properties;
        if (ViewModel is not { } vm)
        {
            return;
        }

        if (point.IsXButton1Pressed)
        {
            vm.GoBack();
            e.Handled = true;
        }
        else if (point.IsXButton2Pressed)
        {
            vm.GoForward();
            e.Handled = true;
        }
    }

    // ------------------------------------------------------------------ the queue: drag to reorder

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

    private void HymnList_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (HymnList.SelectedItem is HymnRow row && ViewModel is { } vm)
        {
            vm.SelectCommand.Execute(row);
        }
    }

    private void ResultList_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        switch (ResultList.SelectedItem)
        {
            case ResultRow row:
                vm.SelectResultCommand.Execute(row);
                break;
            case ResultHeader when e.RemovedItems.Count > 0:
                // Headers are not results: keep the selection where it was.
                ResultList.SelectedItem = e.RemovedItems[0];
                break;
        }
    }

    private void ClearSearch_Click(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is { } vm)
        {
            vm.Query = "";
        }

        Search.Focus();
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        if (!vm.IsLibrary)
        {
            if (e.KeyModifiers.HasFlag(KeyModifiers.Alt) && e.Key is Key.Left or Key.Right)
            {
                if (e.Key == Key.Left)
                {
                    vm.GoBack();
                }
                else
                {
                    vm.GoForward();
                }

                e.Handled = true;
            }

            return;
        }

        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        var inSearch = Search.IsFocused;

        // Alt ← → : back and forward.
        if (e.KeyModifiers.HasFlag(KeyModifiers.Alt) && e.Key is Key.Left or Key.Right)
        {
            if (e.Key == Key.Left)
            {
                vm.GoBack();
            }
            else
            {
                vm.GoForward();
            }

            e.Handled = true;
            return;
        }

        // Renaming a kept queue: Enter keeps the name, Esc lets it go.
        if (e.Source is TextBox { DataContext: KeptQueue kept } && e.Key is Key.Enter or Key.Escape)
        {
            if (e.Key == Key.Enter)
            {
                vm.CommitRenameCommand.Execute(kept);
            }
            else
            {
                vm.CancelRenameCommand.Execute(kept);
            }

            e.Handled = true;
            return;
        }

        if (ctrl)
        {
            e.Handled = e.Key switch
            {
                Key.F => Do(() =>
                {
                    Search.Focus();
                    Search.SelectAll();
                }),
                Key.Enter => Run(vm.AddToQueueCommand),
                Key.D => Run(vm.ToggleFavoriteCommand),
                >= Key.D1 and <= Key.D5 => Do(() => _ = vm.PreviewRecentAsync(e.Key - Key.D1)),
                _ => false,
            };
            return;
        }

        switch (e.Key)
        {
            case Key.F5:
                e.Handled = Run(vm.ToggleDisplayCommand);
                return;
            case Key.Enter:
                // Enter shows the preview; on the live hymn it is the next slide.
                e.Handled = vm.ShowOnScreenCommand.CanExecute(null) ? Run(vm.ShowOnScreenCommand) : Do(vm.Live.NextVerse);
                return;
            case Key.Escape when inSearch:
                vm.Query = "";
                HymnList.Focus();
                e.Handled = true;
                return;
            case Key.Down when inSearch:
                // From the search field the arrows walk the results.
                var list = vm.IsSearching ? ResultList : HymnList;
                list.Focus();
                list.SelectedIndex = Math.Max(0, list.SelectedIndex);
                e.Handled = true;
                return;
        }

        if (inSearch)
        {
            return;
        }

        e.Handled = e.Key switch
        {
            Key.Right or Key.PageDown or Key.Space => Do(vm.Live.NextVerse),
            Key.Left or Key.PageUp or Key.Back => Do(vm.Live.PreviousVerse),
            Key.B => Run(vm.ToggleBlankCommand),
            Key.N => Run(vm.StartNextQueuedCommand),
            Key.Escape => Do(() =>
            {
                if (vm.IsLive)
                {
                    vm.ToggleDisplayCommand.Execute(null);
                }
            }),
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
}
