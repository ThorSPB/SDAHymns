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
        PositionChanged += (_, _) => SDAHymns.Desktop.Services.DisplayHost.WindowMoved();

#if DEBUG
        this.AttachDevTools();
#endif

        Opened += OnOpened;
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        AddHandler(TextInputEvent, OnTextInput, RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, OnKeypadPress, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerPressedEvent, OnKeypadPressed, RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(Button.ClickEvent, OnAnyClick, RoutingStrategies.Bubble, handledEventsToo: true);
        Header.PointerPressed += Drag;
        CompactHeader.PointerPressed += Drag;
        Bar.PointerPressed += Drag;
        // The compact remote's slots (D33): the one used last is the one the keypad types into.
        OpeningSlot.GotFocus += (_, _) => { if (ViewModel is { } vm) { vm.ClosingFocused = false; } };
        ClosingSlot.GotFocus += (_, _) => { if (ViewModel is { } vm) { vm.ClosingFocused = true; } };
        // The side panel is as tall as the remote, never the other way round.
        Frame.SizeChanged += (_, e) =>
        {
            SideFrame.Height = e.NewSize.Height;
            UpdateRegionSoon();
        };
        AddHandler(PointerPressedEvent, OnAnyPress, RoutingStrategies.Tunnel);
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

    public IServiceProvider? Services => _services;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (ViewModel is { } vm)
        {
            vm.FieldReleased += ReleaseField;
            // Normal ↔ compact: the window is laid out again around the new width, the corner kept.
            vm.CompactChanged += () => Dispatcher.UIThread.Post(() =>
            {
                PlaceEnvelope(FrameCorner());
                UpdateRegionSoon();
            }, DispatcherPriority.Loaded);
            vm.MenuFits = MenuFits;
            var waiting = vm.QueueWaiting;
            vm.PropertyChanged += (_, args) =>
            {
                switch (args.PropertyName)
                {
                    // what the Alt+Tab picture shows: the hymn and slide on screen, the number typed
                    case nameof(RemoteWidgetViewModel.LiveLine) or nameof(RemoteWidgetViewModel.StatusText) or nameof(RemoteWidgetViewModel.Input):
                        _altTab?.Changed();
                        break;
                    case nameof(RemoteWidgetViewModel.SearchInPlace) when vm.SearchInPlace:
                        // The results take the card, transport and keypad's place: exactly their height.
                        SearchPanel.Height = Normal.Bounds.Height;
                        break;
                    case nameof(RemoteWidgetViewModel.IsSideOpen):
                        SideMoved(vm.IsSideOpen);
                        break;
                    case nameof(RemoteWidgetViewModel.QueueWaiting):
                        if (vm.QueueWaiting > waiting)
                        {
                            PopBadge();
                        }

                        waiting = vm.QueueWaiting;
                        break;
                }
            };
        }
    }

    /// <summary>Opened again after the remote was hidden (closed while the main window was open): set up once only.</summary>
    private bool _setUp;

    private async void OnOpened(object? sender, EventArgs e)
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        if (_setUp)
        {
            FocusField();
            return;
        }

        _setUp = true;

        await vm.InitializeAsync();
        ApplyScale(place: false);
        vm.ScaleChanged += () => ApplyScale(place: true);

        // The bottom-right corner, right above the taskbar, unless the remote was moved (D13, D15).
        _anchorRight = vm.Settings.AnchorRight;
        _anchorBottom = vm.Settings.AnchorBottom;
        PlaceEnvelope(vm.Settings.PositionX is { } x && vm.Settings.PositionY is { } y
            ? new PixelPoint((int)x, (int)y)
            : DefaultCorner());
        Screens.Changed += (_, _) => Dispatcher.UIThread.Post(() => PlaceEnvelope(FrameCorner()));

        // Alt+Tab shows the remote as it is, not its mostly empty window (D37).
        _altTab = AltTabPicture.Attach(this, AltTabPart);

        // Shown once it is in its place (it opens hidden: see the frame's Opacity in the XAML).
        Dispatcher.UIThread.Post(() => Frame.Opacity = 1, DispatcherPriority.Render);
        Dispatcher.UIThread.Post(WarmUp, DispatcherPriority.Background);
        Dispatcher.UIThread.Post(UpdateCover.Done, DispatcherPriority.Background);   // after an update: its window may go
        if (DisplayHost.FourByThree(vm.Settings.AspectMode, Screens) is { } fourByThree)
        {
            vm.Presentation.IsAspectRatio43 = fourByThree;
        }

        vm.ProjectorShape = () => DisplayHost.FourByThree("auto", Screens);

        // Idle: the field has the keyboard (SPEC board 01).
        FocusField();

        // A recorded test run on a real desktop (SDAHYMNS_DRIVE): off in normal use.
        _ = Diagnostics.DevDriver.RunAsync(this, vm);
    }

    // ------------------------------------------------------------------ keyboard

    private TextBox ActiveField => ViewModel switch
    {
        { IsCollapsed: true } => BarInput,
        { IsCompact: true, CompactSingle: true } => SingleField,
        { IsCompact: true } vm => vm.ClosingFocused ? ClosingSlot : OpeningSlot,
        _ => Input,
    };

    // The strip's hover preview (D30): the segment nearest the pointer, so the 1-2 px gaps between segments
    // never count as leaving (moving along the strip used to flash the live slide in every gap).
    private void Strip_PointerMoved(object? sender, PointerEventArgs e)
    {
        if (ViewModel is not { } vm || sender is not Control strip)
        {
            return;
        }

        var x = e.GetPosition(strip).X;
        Button? nearest = null;
        var best = double.MaxValue;
        var segments = strip.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("seg")).ToList();
        foreach (var segment in segments)
        {
            if (segment.TranslatePoint(default, strip) is not { } at)
            {
                continue;
            }

            var distance = x < at.X ? at.X - x : x > at.X + segment.Bounds.Width ? x - at.X - segment.Bounds.Width : 0;
            if (distance < best)
            {
                best = distance;
                nearest = segment;
            }
        }

        foreach (var segment in segments)
        {
            segment.Classes.Set("peek", ReferenceEquals(segment, nearest));
        }

        vm.PreviewSegment(nearest?.DataContext as StripSegment);
    }

    private void Strip_PointerExited(object? sender, PointerEventArgs e)
    {
        if (sender is Control strip)
        {
            foreach (var segment in strip.GetVisualDescendants().OfType<Button>())
            {
                segment.Classes.Set("peek", false);
            }
        }

        ViewModel?.PreviewSegment(null);
    }

    /// <summary>The field's selection and caret as a keypad press began.</summary>
    private (TextBox Field, int Start, int End, int Caret)? _beforeKeypad;

    /// <summary>
    /// A press on a keypad key: the key never takes the keyboard, but Avalonia hands it to the nearest
    /// focusable ancestor (the remote's frame) when the press reaches the key, which cleared the field's
    /// selection and blinked its ring. On the way down the field's state is noted; on the way back up (focus
    /// has moved by then) the field gets the keyboard back with that state, inside the same press, before
    /// anything is drawn.
    /// </summary>
    private void OnKeypadPress(object? sender, PointerPressedEventArgs e)
    {
        _beforeKeypad = null;
        if (e.Source is Visual source && source.GetSelfAndVisualAncestors().OfType<Button>().FirstOrDefault() is { } key
            && key.Classes.Contains("key") && ActiveField is { IsFocused: true } field)
        {
            _beforeKeypad = (field, field.SelectionStart, field.SelectionEnd, field.CaretIndex);
        }
    }

    private void OnKeypadPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_beforeKeypad is not { } before)
        {
            return;
        }

        _beforeKeypad = null;
        if (!before.Field.IsFocused)
        {
            before.Field.Focus();
        }

        before.Field.SelectionStart = before.Start;
        before.Field.SelectionEnd = before.End;
        if (before.Start == before.End)
        {
            before.Field.CaretIndex = before.Caret;
        }
    }

    private bool Typing => Input.IsFocused || BarInput.IsFocused || OpeningSlot.IsFocused || ClosingSlot.IsFocused || SingleField.IsFocused;

    /// <summary>
    /// Keys that would do nothing in the field drive the slides of a show that is open (D36): the arrows and
    /// Space with the field empty (or, in a compact slot, holding its hymn). Coming back to the remote with
    /// Alt+Tab puts the keyboard in the field, and Space there did nothing (the church, 9 December 2026).
    /// </summary>
    private bool DrivesFromField(RemoteWidgetViewModel vm, Key key) =>
        vm.IsLive && !vm.IsSearching && key is Key.Space or Key.Left or Key.Right or Key.Up or Key.Down
        && (OpeningSlot.IsFocused || ClosingSlot.IsFocused || string.IsNullOrEmpty(ActiveField.Text));

    public void FocusField() => FocusField(keepCaret: false);

    /// <summary>The field takes the keyboard; the caret goes to the end unless it was just placed.</summary>
    private void FocusField(bool keepCaret)
    {
        Dispatcher.UIThread.Post(() =>
        {
            var field = ActiveField;
            field.Focus();
            if (!keepCaret)
            {
                field.CaretIndex = field.Text?.Length ?? 0;
            }
        }, DispatcherPriority.Loaded);
    }

    /// <summary>
    /// A digit (keypad or keyboard) goes into the field like typing into it: it replaces a selection,
    /// else it goes in at the caret. Letters being searched are replaced by the number.
    /// </summary>
    private void TypeDigits(string digits)
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        var field = ActiveField;
        var text = vm.IsSearching ? "" : field.Text ?? "";
        var (start, end) = vm.IsSearching ? (0, 0) : Selection(field, text.Length);
        field.Text = text[..start] + digits + text[end..];
        field.CaretIndex = start + digits.Length;
        field.ClearSelection();
        if (!Typing)
        {
            FocusField(keepCaret: true);
        }
    }

    /// <summary>The keypad's ⌫: the selection, else the digit before the caret.</summary>
    private void DeleteBack()
    {
        var field = ActiveField;
        var text = field.Text ?? "";
        var (start, end) = Selection(field, text.Length);
        if (start == end)
        {
            if (start == 0)
            {
                return;
            }

            start--;
        }

        field.Text = text[..start] + text[end..];
        field.CaretIndex = start;
        field.ClearSelection();
    }

    private static (int Start, int End) Selection(TextBox field, int length)
    {
        var a = Math.Clamp(Math.Min(field.SelectionStart, field.SelectionEnd), 0, length);
        var b = Math.Clamp(Math.Max(field.SelectionStart, field.SelectionEnd), 0, length);
        if (a == b)
        {
            a = b = Math.Clamp(field.CaretIndex, 0, length);
        }

        return (a, b);
    }

    private void PadDigit_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string digit })
        {
            TypeDigits(digit);
        }
    }

    private void PadBack_Click(object? sender, RoutedEventArgs e) => DeleteBack();

    private void ReleaseField() => Root.Focus();

    private void OnTextInput(object? sender, TextInputEventArgs e)
    {
        if (Typing || ViewModel is not { } vm || string.IsNullOrEmpty(e.Text))
        {
            return;
        }

        // Digits typed anywhere go into the number (at its caret); other text is shortcuts (handled as keys).
        if (e.Text.All(char.IsAsciiDigit))
        {
            TypeDigits(e.Text);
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

        // The queue's undo (D32), when the field does not have the keyboard (there Ctrl Z is the field's own).
        if (e.Key is Key.Z or Key.Y && e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Source is not TextBox)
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

        if (e.Key == Key.Escape && (vm.IsMenuOpen || vm.IsBookPickerOpen || vm.IsHistoryOpen))
        {
            vm.IsMenuOpen = vm.IsBookPickerOpen = vm.IsHistoryOpen = false;
            e.Handled = true;
            return;
        }

        // The book overlay has the keys while it is open: ← → choose, Enter picks.
        if (vm.IsBookPickerOpen && e.KeyModifiers == KeyModifiers.None && e.Key is Key.Left or Key.Right or Key.Enter)
        {
            if (e.Key == Key.Enter)
            {
                vm.PickHighlightedBook();
            }
            else
            {
                vm.MoveBookHighlight(e.Key == Key.Left ? -1 : 1);
            }

            e.Handled = true;
            return;
        }

        var action = _services?.GetService<IHotKeyManager>() is { } keys
            ? Settings.ShortcutKeys.Action(keys, e, ViewModels.Settings.ShortcutScope.Remote)
            : null;

        if (Typing && vm.ShowsCompact && !vm.CompactSingle)
        {
            // A slot: Enter puts the title found into it, or shows its hymn; Esc gives up the search.
            switch (e.Key)
            {
                case Key.Enter when e.KeyModifiers == KeyModifiers.None:
                    if (vm.IsSearching)
                    {
                        _ = vm.PickIntoSlotAsync();
                    }
                    else
                    {
                        Run(vm.ClosingFocused ? vm.ShowClosingCommand : vm.ShowOpeningCommand);
                    }

                    e.Handled = true;
                    return;
                case Key.Escape:
                    vm.CancelSlotEdit();
                    ReleaseField();
                    e.Handled = true;
                    return;
                case Key.Tab when e.KeyModifiers == KeyModifiers.None:
                    (vm.ClosingFocused ? OpeningSlot : ClosingSlot).Focus();
                    e.Handled = true;
                    return;
            }
        }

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

            // In the field only shortcuts with a modifier, F-keys and a clicker's Page Down / Page Up act;
            // other plain keys type. (Page keys used to stay in the field: a clicker press did nothing.)
            if (e.KeyModifiers == KeyModifiers.None && e.Key is not ((>= Key.F1 and <= Key.F24) or Key.PageDown or Key.PageUp)
                && !DrivesFromField(vm, e.Key))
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
            "ToggleQueue" => Run(vm.ToggleQueueCommand),
            "BookPicker" => Run(vm.ToggleBookPickerCommand),
            "ShowHistory" => Run(vm.ToggleHistoryCommand),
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

    // ------------------------------------------------------------------ the book overlay, the sheet, the opener

    private void BookTile_PointerEntered(object? sender, PointerEventArgs e)
    {
        if (ViewModel is { } vm && (sender as Control)?.DataContext is BookItem book)
        {
            vm.BookHighlight = book;
        }
    }

    private void BookTile_PointerExited(object? sender, PointerEventArgs e)
    {
        if (ViewModel is { } vm && (sender as Control)?.DataContext == vm.BookHighlight)
        {
            vm.BookHighlight = null;
        }
    }

    /// <summary>A click on the dimmed body closes the menu sheet.</summary>
    private void Dimmer_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (ViewModel is { } vm)
        {
            vm.IsMenuOpen = false;
            e.Handled = true;
        }
    }

    /// <summary>
    /// A click anywhere outside the book overlay (and its chips) closes it, and still does what it does. A chip
    /// toggles it itself: closed here first, its click opened it again (the compact chip did, 2026-12-06).
    /// </summary>
    private void OnAnyPress(object? sender, PointerPressedEventArgs e)
    {
        if (ViewModel is { IsBookPickerOpen: true } vm && e.Source is Visual source
            && !BookOverlay.IsVisualAncestorOf(source) && source != BookOverlay
            && !BookChip.IsVisualAncestorOf(source) && source != BookChip
            && !CompactBookChip.IsVisualAncestorOf(source) && source != CompactBookChip)
        {
            vm.IsBookPickerOpen = false;
        }
    }

    /// <summary>A hymn was queued: the opener's count pops (160 ms) and stays accent for 1.2 s.</summary>
    private void PopBadge()
    {
        OpenerBadge.Classes.Set("fresh", true);
        // Keyframes animate a ScaleTransform's scale through the control that wears it.
        OpenerBadge.RenderTransform = new Avalonia.Media.ScaleTransform(1, 1);
        Avalonia.Animation.KeyFrame At(double cue, double value) => new()
        {
            Cue = new Avalonia.Animation.Cue(cue),
            Setters =
            {
                new Avalonia.Styling.Setter(Avalonia.Media.ScaleTransform.ScaleXProperty, value),
                new Avalonia.Styling.Setter(Avalonia.Media.ScaleTransform.ScaleYProperty, value),
            },
        };
        var pop = new Avalonia.Animation.Animation
        {
            Duration = SDAHymns.Desktop.Styles.Motion.Base,
            Easing = SDAHymns.Desktop.Styles.Motion.EaseOut,
            Children = { At(0, 1), At(0.5, 1.15), At(1, 1) },
        };
        _ = pop.RunAsync(OpenerBadge);
        _badgeFresh?.Dispose();
        _badgeFresh = DispatcherTimer.RunOnce(() => OpenerBadge.Classes.Set("fresh", false), TimeSpan.FromMilliseconds(1200));
    }

    private IDisposable? _badgeFresh;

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
    public static readonly Thickness ShadowMargin = new(8);

    /// <summary>How far the remote sits from the screen's edge and the taskbar by default (SPEC §6: 6 px).</summary>
    private const double EdgeGap = 6;

    /// <summary>Between the remote and its side panel.</summary>
    private const double SideGap = 6;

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
        var (left, top, right, bottom) = (Px(ShadowMargin.Left * _zoom), Px(ShadowMargin.Top * _zoom), Px(ShadowMargin.Right * _zoom), Px(ShadowMargin.Bottom * _zoom));

        // The remote is never taller than the screen it is on (its own size is before the scale, D35).
        Frame.MaxHeight = Math.Max(200, (area.Height / scale - 2 * EdgeGap) / _zoom);
        var frameWidth = Px(MaxFrameWidth * _zoom);
        var frameHeight = Px(Frame.MaxHeight * _zoom);
        var width = frameWidth + left + right;
        var height = frameHeight + top + bottom;

        // Keep the anchored corner where the whole frame fits on the screen when it is at its biggest.
        var cx = _anchorRight
            ? Math.Clamp(corner.X, area.X + Px(Main.Width * _zoom), area.Right)
            : Math.Clamp(corner.X, area.X, area.Right - Px(Main.Width * _zoom));
        var cy = _anchorBottom
            ? Math.Clamp(corner.Y, area.Y + frameHeight, area.Bottom)
            : Math.Clamp(corner.Y, area.Y, area.Bottom - frameHeight);
        var x = _anchorRight ? cx + right - width : cx - left;
        var y = _anchorBottom ? cy + bottom - height : cy - top;

        // The frame sits in the window's anchored corner; the side panel opens towards the middle of
        // the screen, from behind the remote.
        Assembly.HorizontalAlignment = Scaler.HorizontalAlignment = _anchorRight ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        Assembly.VerticalAlignment = Scaler.VerticalAlignment = _anchorBottom ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        Frame.VerticalAlignment = SideFrame.VerticalAlignment = Assembly.VerticalAlignment;
        Grid.SetColumn(SideFrame, _anchorRight ? 0 : 2);
        SideFrame.Margin = _anchorRight ? new Thickness(0, 0, SideGap, 0) : new Thickness(SideGap, 0, 0, 0);
        Reveal.SetFrom(SideFrame, _anchorRight ? "translateX(24px)" : "translateX(-24px)");
        if (ViewModel is { } vm)
        {
            vm.SideOnLeft = _anchorRight;
        }

        WindowBounds.Set(this, new PixelRect(x, y, width, height));
        Diagnostics.DevDriver.Note($"envelope {x},{y} {width}x{height} corner {cx},{cy}");
        UpdateRegionSoon();
    }

    /// <summary>The widest the remote gets: its side panel beside it.</summary>
    private double MaxFrameWidth => SideFrame.Width + SideGap + Main.Width;

    /// <summary>Mărimea telecomenzii (D35): 1 = 100 %. Everything inside the scaler is drawn this much smaller.</summary>
    private double _zoom = 1;

    private void ApplyScale(bool place)
    {
        _zoom = Math.Clamp((ViewModel?.Settings.Scale ?? 100) / 100.0, 0.5, 1);
        Scaler.LayoutTransform = Math.Abs(_zoom - 1) < 0.001 ? null : new Avalonia.Media.ScaleTransform(_zoom, _zoom);
        if (place)
        {
            Dispatcher.UIThread.Post(() =>
            {
                PlaceEnvelope(FrameCorner());
                UpdateRegionSoon();
            }, DispatcherPriority.Loaded);
        }
    }

    /// <summary>The frame's anchored corner on the screen, as it is now.</summary>
    private PixelPoint FrameCorner()
    {
        var frame = FrameOnScreen();
        return new PixelPoint(_anchorRight ? frame.Right : frame.X, _anchorBottom ? frame.Bottom : frame.Y);
    }

    /// <summary>The frame's rectangle in screen pixels.</summary>
    private PixelRect FrameOnScreen()
    {
        var b = InWindow(Frame);
        var scale = RenderScaling;
        return new PixelRect(
            Position.X + (int)Math.Round(b.X * scale), Position.Y + (int)Math.Round(b.Y * scale),
            (int)Math.Round(b.Width * scale), (int)Math.Round(b.Height * scale));
    }

    /// <summary>A control's rectangle in the window (DIP).</summary>
    private Rect InWindow(Control control) =>
        control.TranslatePoint(default, this) is { } at ? new Rect(at, control.Bounds.Size * _zoom) : control.Bounds;

    /// <summary>
    /// Where a control is laid out in the window, ignoring its own render transform: the side panel
    /// slides in from 24 px towards the remote, and its region must cover where it ends up, not where
    /// it happens to be drawn when the slide starts (that cut its left 16 px off for good).
    /// </summary>
    private Rect LaidOutInWindow(Control control) =>
        control.GetVisualParent() is Visual parent && parent.TranslatePoint(control.Bounds.Position, this) is { } at
            ? new Rect(at, control.Bounds.Size * _zoom)
            : control.Bounds;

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

    private bool InThisWindow(Control moving) => ReferenceEquals(moving.GetVisualRoot(), this);

    private bool Animating => Frame.GetVisualDescendants().OfType<ISizeAnimation>().Any(d => d.IsAnimating);

    /// <summary>A drawer starts to move: the region takes in where the frame is going, before it goes.</summary>
    private void OnDrawerMoving(Control drawer)
    {
        if (InThisWindow(drawer))
        {
            UpdateRegionSoon(moving: true);
        }
    }

    /// <summary>A drawer stopped: once nothing moves, the region fits the frame again.</summary>
    private void OnDrawerSettled(Control drawer)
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

        var now = InWindow(Frame);
        var rect = now;
        if (animating)
        {
            var target = FrameTarget().Deflate(Frame.Margin);
            var x = _anchorRight ? now.Right - target.Width : now.X;
            var y = _anchorBottom ? now.Bottom - target.Height : now.Y;
            rect = now.Union(new Rect(x, y, target.Width, target.Height));
        }

        // The side panel, while open and until it has slid back behind the remote.
        if (ViewModel?.IsSideOpen == true || DateTime.UtcNow < _sideClosingUntil)
        {
            rect = rect.Union(LaidOutInWindow(SideFrame));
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
            WindowBounds.SetRegion(this, region);
            _altTab?.Changed();
            Diagnostics.DevDriver.Note($"region {region.X},{region.Y} {region.Width}x{region.Height}");
        }
    }

    private DateTime _sideClosingUntil;

    /// <summary>The side panel opens: the region takes it in first; it closes: the region lets it go once it has slid away.</summary>
    private void SideMoved(bool open)
    {
        if (open)
        {
            UpdateRegionSoon(moving: true);
            return;
        }

        var slide = TimeSpan.FromMilliseconds(Reveal.GetCloseMs(SideFrame) + 30);
        _sideClosingUntil = DateTime.UtcNow + slide;
        DispatcherTimer.RunOnce(() => UpdateRegionSoon(), slide + TimeSpan.FromMilliseconds(10));
    }

    /// <summary>
    /// Whether the remote, grown by the ⋯ menu, still fits its screen (otherwise the menu opens as a
    /// sheet over the body, SPEC §6 Menu). Asked by the view model just before the menu opens.
    /// </summary>
    private bool MenuFits()
    {
        var screen = Screens.ScreenFromVisual(this) ?? Screens.Primary;
        if (screen is null || MenuPush.Child is not Control menu)
        {
            return true;
        }

        var scale = RenderScaling;
        menu.Measure(new Size(Main.Width, double.PositiveInfinity));
        Diagnostics.DevDriver.Note($"menu {menu.DesiredSize.Height:0.#} tall");
        var frame = FrameOnScreen();
        var grown = frame.Height + menu.DesiredSize.Height * scale * _zoom;
        var gap = EdgeGap * scale;
        var area = screen.WorkingArea;
        var fits = _anchorBottom ? frame.Bottom - grown >= area.Y + gap : frame.Y + grown <= area.Bottom - gap;
        if (!fits)
        {
            // As a sheet the menu covers the body; if the body is shorter, its rows scroll.
            SheetScroll.MaxHeight = Math.Max(120, BodyFlow.Bounds.Height);
        }

        return fits;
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
            return Frame.DesiredSize * _zoom;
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

        // The overlays float at opacity 0 until opened (and so does what is inside them): draw them once too.
        foreach (var overlay in new Control[] { BookOverlay, SideFrame, Bar })
        {
            var hidden = overlay.GetSelfAndVisualDescendants().OfType<Visual>().Where(v => v.Opacity == 0).ToList();
            foreach (var v in hidden)
            {
                v.Opacity = 1;
            }

            try
            {
                var size = overlay.Bounds.Size;
                if (size.Width >= 1 && size.Height >= 1)
                {
                    using var bitmap = new Avalonia.Media.Imaging.RenderTargetBitmap(
                        new PixelSize((int)Math.Ceiling(size.Width * RenderScaling), (int)Math.Ceiling(size.Height * RenderScaling)),
                        new Vector(96 * RenderScaling, 96 * RenderScaling));
                    bitmap.Render(overlay);
                }
            }
            finally
            {
                foreach (var v in hidden)
                {
                    v.Opacity = 0;
                }
            }
        }

        Diagnostics.DevDriver.Note($"warmed up in {System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds:0.0} ms");
    }

    private void InvalidateDrawerPaths()
    {
        foreach (var drawer in Frame.GetVisualDescendants().OfType<ISizeAnimation>().OfType<Visual>())
        {
            for (Visual? v = drawer; v is not null && !ReferenceEquals(v, Envelope); v = v.GetVisualParent())
            {
                (v as Layoutable)?.InvalidateMeasure();
            }
        }
    }

    private AltTabPicture? _altTab;

    /// <summary>What Alt+Tab shows of this window: the remote, with its side panel while that is open.</summary>
    internal Rect AltTabPart() => LaidOutInWindow(ViewModel?.IsSideOpen == true ? Assembly : Frame);

    /// <summary>Repornește on the update chip: at once, or after asking while the projector is open (SPEC §6).</summary>
    private void UpdateRestart_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Control chip && ViewModel?.Update is { IsReady: true } update)
        {
            Controls.RestartConfirm.Ask(chip, update, ViewModel?.IsDisplayOpen == true, Root);
        }
    }

    private void Minimize_Click(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    /// <summary>
    /// ×: with the main window open only the remote goes (it comes back from the main window's title
    /// bar or Ctrl M); alone, it ends the app. Ieșire and Ctrl Q always end it (D16).
    /// </summary>
    private void Close_Click(object? sender, RoutedEventArgs e) => Close();

    private bool _quitting;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty)
        {
            App.RaiseRemoteShown(IsVisible);
        }
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (!_quitting && App.HasAppWindow
            && e.CloseReason is not (WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown))
        {
            e.Cancel = true;
            Hide();
            return;
        }

        base.OnClosing(e);
    }

    private void OpenApp_Click(object? sender, RoutedEventArgs e) => OpenApp();

    private void Shortcuts_Click(object? sender, RoutedEventArgs e) => OpenShortcuts();

    private void Quit_Click(object? sender, RoutedEventArgs e) => Quit();

    private void Quit()
    {
        _quitting = true;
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
