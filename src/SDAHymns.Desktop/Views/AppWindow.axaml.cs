using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using SDAHymns.Desktop.Controls;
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
        PositionChanged += (_, _) => SDAHymns.Desktop.Services.DisplayHost.WindowMoved();
#if DEBUG
        this.AttachDevTools();
#endif
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, OnSideButton, RoutingStrategies.Tunnel);
        ShowRemoteState(App.RemoteShown);
        App.RemoteShownChanged += ShowRemoteState;
        Closed += (_, _) => App.RemoteShownChanged -= ShowRemoteState;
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
                vm.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(AppShellViewModel.IsSidebarCollapsed))
                    {
                        FadeSidebar(vm.IsSidebarCollapsed);
                    }
                };
                await vm.InitializeAsync();
            }
        };
    }

    /// <summary>
    /// The sidebar folding (D29): its width animates for 200 ms (the XAML's transition); labels and counts fade out
    /// over the first 90 ms of a collapse and in over the last 90 ms of an expand, the dividers the other way round.
    /// The styles hold the end state, so rows made later (a new recent hymn) are right without an animation.
    /// </summary>
    private void FadeSidebar(bool collapsed)
    {
        var fade = TimeSpan.FromMilliseconds(90);
        var late = TimeSpan.FromMilliseconds(110);
        foreach (var control in Sidebar.GetVisualDescendants().OfType<Control>())
        {
            var label = control.Classes.Contains("wide");
            if (!label && !control.Classes.Contains("divider"))
            {
                continue;
            }

            var show = label ? !collapsed : collapsed;
            var animation = new Avalonia.Animation.Animation
            {
                Duration = fade,
                Delay = show ? late : TimeSpan.Zero,
                FillMode = Avalonia.Animation.FillMode.Backward,
                Children =
                {
                    new Avalonia.Animation.KeyFrame { Cue = new Avalonia.Animation.Cue(0), Setters = { new Avalonia.Styling.Setter(OpacityProperty, show ? 0.0 : 1.0) } },
                    new Avalonia.Animation.KeyFrame { Cue = new Avalonia.Animation.Cue(1), Setters = { new Avalonia.Styling.Setter(OpacityProperty, show ? 1.0 : 0.0) } },
                },
            };
            _ = animation.RunAsync(control);
        }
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

    /// <summary>Repornește on the update chip: at once, or after asking while the projector is open (SPEC §6).</summary>
    private void UpdateRestart_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Control chip && ViewModel?.Update is { IsReady: true } update)
        {
            Controls.RestartConfirm.Ask(chip, update, ViewModel?.IsDisplayOpen == true);
        }
    }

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

    private void HymnList_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (HymnList.SelectedItem is HymnRow row && ViewModel is { } vm)
        {
            vm.SelectCommand.Execute(row);
        }
    }

    private void HistoryList_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        switch (HistoryList.SelectedItem)
        {
            case HistoryRow row when ViewModel is { } vm:
                vm.SelectCommand.Execute(row.Row);
                break;
            case HistoryHeader when e.RemovedItems.Count > 0:
                // A service's header is not a hymn: keep the selection where it was.
                HistoryList.SelectedItem = e.RemovedItems[0];
                break;
            case HistoryHeader:
                HistoryList.SelectedItem = null;
                break;
        }
    }

    /// <summary>A service's ⋯ › Copiază lista: "381 Cine-i gata?" per line, on the clipboard.</summary>
    private async void CopyService_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is HistoryHeader header && Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(SDAHymns.Desktop.Services.PlayHistory.AsText(header.Service));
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
        if (Diagnostics.PerfProbe.Active)
        {
            Diagnostics.PerfProbe.Key(() => OnKeyDownCore(sender, e));
        }
        else
        {
            OnKeyDownCore(sender, e);
        }
    }

    private void OnKeyDownCore(object? sender, KeyEventArgs e)
    {
        // "Repornești acum?" open: its keys, or "later" (SPEC §6 Updates)
        if (Controls.RestartConfirm.TakesKey(e))
        {
            return;
        }

        if (ViewModel is not { } vm || ReorderDrag.IsRowKey(e))
        {
            return;
        }

        // The queue (D32): Ctrl Z undoes a removal, a move or a clear; Ctrl Y / Ctrl Shift Z redoes. A text field
        // keeps its own.
        if (vm.IsLibrary && e.Key is Key.Z or Key.Y && e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Source is not TextBox)
        {
            if (e.Key == Key.Y || e.KeyModifiers.HasFlag(KeyModifiers.Shift))
            {
                vm.Queue.Redo();
            }
            else
            {
                vm.UndoQueueCommand.Execute(null);
            }

            e.Handled = true;
            return;
        }

        if (!vm.IsLibrary)
        {
            // The look editor: Ctrl Z undoes, Ctrl Y / Ctrl Shift Z redoes (a text field keeps its own).
            if (e.Key is Key.Z or Key.Y && e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Source is not TextBox
                && Services?.GetService<SettingsViewModel>() is { IsProfilesPage: true }
                && Services.GetService<ViewModels.Settings.ProfilesViewModel>() is { } editor)
            {
                var redo = e.Key == Key.Y || e.KeyModifiers.HasFlag(KeyModifiers.Shift);
                var command = redo ? editor.RedoCommand : editor.UndoCommand;
                if (command.CanExecute(null))
                {
                    command.Execute(null);
                }

                e.Handled = true;
                return;
            }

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

            // Setări open while a hymn is on show: the keys that move the slides still do (D44).
            if (vm.IsLive && SlideKey(e) is { } forward)
            {
                if (forward)
                {
                    vm.Live.NextVerse();
                }
                else
                {
                    vm.Live.PreviousVerse();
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

        // Typing in the search field: Esc clears, ↓ walks into the results, other plain keys type.
        if (inSearch)
        {
            switch (e.Key)
            {
                case Key.Escape:
                    vm.Query = "";
                    HymnList.Focus();
                    e.Handled = true;
                    return;
                case Key.Down:
                    var list = vm.IsSearching ? ResultList : HymnList;
                    list.Focus();
                    list.SelectedIndex = Math.Max(0, list.SelectedIndex);
                    e.Handled = true;
                    return;
                case Key.Enter when !ctrl:
                    e.Handled = Run(vm.ShowOnScreenCommand);
                    return;
            }

            // Plain keys type, except F-keys, a clicker's Page Down / Page Up, and ← → while the field is
            // empty (nothing to move the caret through): those drive the slides. So does Space, with a show open.
            var drives = e.Key is (>= Key.F1 and <= Key.F24) or Key.PageDown or Key.PageUp
                || (string.IsNullOrEmpty(Search.Text) && (e.Key is Key.Left or Key.Right || (e.Key == Key.Space && vm.IsLive)));
            if (e.KeyModifiers == KeyModifiers.None && !drives)
            {
                return;
            }
        }

        // The one shortcut table (Setări › Scurtături) for everything else.
        var action = Services?.GetService<SDAHymns.Core.Services.IHotKeyManager>() is { } keys
            ? Settings.ShortcutKeys.Action(keys, e, ViewModels.Settings.ShortcutScope.App)
            : null;
        e.Handled = action switch
        {
            "NextVerse" or "NextVerseArrow" or "NextVersePage" => Do(vm.Live.NextVerse),
            "PreviousVerse" or "PreviousVerseArrow" or "PreviousVersePage" => Do(vm.Live.PreviousVerse),
            "FirstVerse" => Do(() => vm.Live.GoToSlide(0)),
            "LastVerse" => Do(() => vm.Live.GoToSlide(vm.Live.Slides.Count(st => st.Kind != SlideKind.End) - 1)),
            "BlankDisplay" => Run(vm.ToggleBlankCommand),
            "CloseDisplay" => Do(() =>
            {
                if (vm.IsLive)
                {
                    vm.ToggleDisplayCommand.Execute(null);
                }
            }),
            // Enter shows the preview; on the live hymn it is the next slide.
            "ShowHymn" => vm.ShowOnScreenCommand.CanExecute(null) ? Run(vm.ShowOnScreenCommand) : Do(vm.Live.NextVerse),
            "NextQueued" => Run(vm.StartNextQueuedCommand),
            "AddToQueue" => Run(vm.AddToQueueCommand),
            "FocusSearch" => Do(() =>
            {
                Search.Focus();
                Search.SelectAll();
            }),
            "ToggleFavorite" => Run(vm.ToggleFavoriteCommand),
            "LoadRecent1" => Do(() => _ = vm.PreviewRecentAsync(0)),
            "LoadRecent2" => Do(() => _ = vm.PreviewRecentAsync(1)),
            "LoadRecent3" => Do(() => _ = vm.PreviewRecentAsync(2)),
            "LoadRecent4" => Do(() => _ = vm.PreviewRecentAsync(3)),
            "LoadRecent5" => Do(() => _ = vm.PreviewRecentAsync(4)),
            "BookPicker" => Do(() => vm.IsSidebarCollapsed = false),
            "ShowHistory" => Run(vm.ShowHistoryCommand),
            "ToggleDisplay" => Run(vm.ToggleDisplayCommand),
            "SwitchWindow" => Do(FocusRemote),
            "OpenSettings" => Run(vm.ShowSettingsCommand),
            "ShowHelpOverlay" => Do(() =>
            {
                if (Services is { } services)
                {
                    Settings.SettingsPages.ShowKeyboardHelp(this, services);
                }
            }),
            "QuitApp" => Do(() => (Avalonia.Application.Current?.ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?.Shutdown()),
            _ => e.KeyModifiers == KeyModifiers.None && e.Key == Key.Back ? Do(vm.Live.PreviousVerse) : false,
        };
    }

    /// <summary>
    /// On the settings pages, whether this key moves the show: on (true), back (false), or not at all (null). A
    /// clicker's Page Down / Page Up always do; the other slide keys unless what has the keyboard uses them itself (a
    /// field, a list, a slider) or a shortcut is being recorded.
    /// </summary>
    private bool? SlideKey(KeyEventArgs e)
    {
        if (Services?.GetService<ViewModels.Settings.ShortcutsViewModel>() is { IsCapturing: true }
            || (e.Key is not (Key.PageDown or Key.PageUp) && FocusManager?.GetFocusedElement() is Visual focused
                && focused.GetSelfAndVisualAncestors().Any(v => v is TextBox or NumericUpDown or ComboBox or ComboBoxItem or ListBox or Slider)))
        {
            return null;
        }

        var action = Services?.GetService<SDAHymns.Core.Services.IHotKeyManager>() is { } keys
            ? Settings.ShortcutKeys.Action(keys, e, ViewModels.Settings.ShortcutScope.App)
            : null;
        return action switch
        {
            "NextVerse" or "NextVerseArrow" or "NextVersePage" => true,
            "PreviousVerse" or "PreviousVerseArrow" or "PreviousVersePage" => false,
            _ when e.KeyModifiers == KeyModifiers.None && e.Key is Key.Down or Key.Up => e.Key == Key.Down,
            _ => null,
        };
    }

    /// <summary>Ctrl M: back to the remote.</summary>
    /// <summary>Ctrl M and the title bar's remote button: the remote, shown again if it was closed (D16).</summary>
    private void FocusRemote()
    {
        if (_services is not null)
        {
            App.OpenRemote(_services);
        }
    }

    /// <summary>The title bar's remote button: opens the remote, or hides it when it is open.</summary>
    private void OpenRemote_Click(object? sender, RoutedEventArgs e)
    {
        if (_services is not null)
        {
            App.ToggleRemote(_services);
        }
    }

    /// <summary>The remote button is lit while the remote is on screen.</summary>
    private void ShowRemoteState(bool shown) => RemoteButton.Classes.Set("on", shown);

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
