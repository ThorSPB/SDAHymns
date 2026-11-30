using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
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
        if (ViewModel is not { } vm || !vm.IsLibrary)
        {
            return;
        }

        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        var inSearch = Search.IsFocused;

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
