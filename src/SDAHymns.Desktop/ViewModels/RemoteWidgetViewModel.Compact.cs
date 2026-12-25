using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SDAHymns.Core.Data.Models;
using SDAHymns.Desktop.Localization;

namespace SDAHymns.Desktop.ViewModels;

/// <summary>
/// The compact remote (D33; the design's round 6): the old Imnuri AZS face, 196 wide. Two slots, DESCHIDERE and
/// ÎNCHIDERE, are the queue's first and last hymns (<see cref="ShowQueue.SetOpening"/>, <see cref="ShowQueue.SetClosing"/>);
/// a keypad types into the slot used last, letters in a slot search the titles in the keys' place, and one big
/// button per slot shows its hymn. Everything else (transport, blank, close, the live line) is the normal remote's.
/// </summary>
public partial class RemoteWidgetViewModel
{
    /// <summary>Setări › Telecomanda › Mărime: Compactă; the ⋯ tile switches it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsCompact), nameof(ShowsFull), nameof(RemoteWidth))]
    private bool _isCompact;

    /// <summary>The compact remote is what shows (the bar is the bar in both sizes).</summary>
    public bool ShowsCompact => IsCompact && !IsCollapsed;

    /// <summary>The normal remote's header and body show.</summary>
    public bool ShowsFull => !IsCompact;

    /// <summary>The remote's width: 196 compact, 320 normal and the bar.</summary>
    public double RemoteWidth => IsCompact && !IsCollapsed ? 196 : 320;

    // The keys' place in the compact remote: the keypad, or the titles found. The queue and the history open
    // beside the remote, never inside it (the operator, 2026-12-06; D34).
    public bool CompactPadVisible => IsCompact && !IsSearching;

    public bool CompactSearching => IsCompact && IsSearching;

    /// <summary>"6 rezultate".</summary>
    public string CompactResultsText => Strings.Format("remote.compact.results", ("n", Results.OfType<ResultRow>().Count()));

    /// <summary>A click on a title found: that hymn goes into the slot being typed in.</summary>
    [RelayCommand]
    private async Task PickResultIntoSlotAsync(ResultRow row)
    {
        if (CompactSingle)
        {
            Input = row.Number.ToString(CultureInfo.InvariantCulture);
            return;
        }

        SelectedResult = row;
        await PickIntoSlotAsync();
    }

    partial void OnIsCompactChanged(bool value)
    {
        Settings.IsCompact = value;
        SaveSettings();
        IsMenuOpen = false;
        IsQueueOpen = false;
        IsHistoryOpen = false;
        Input = "";
        SyncSlots();
        RaiseLayout();
        CompactChanged?.Invoke();
    }

    /// <summary>The window lays itself out again around the new width.</summary>
    public event Action? CompactChanged;

    /// <summary>
    /// One plain field instead of the two slots (D36): the normal remote's field in the compact face. What is
    /// typed is shown with ▶ or Enter and never becomes a queue slot, so nothing goes on by itself after it.
    /// </summary>
    public bool CompactSingle => Settings.CompactSingle;

    public bool CompactSlots => !CompactSingle;

    public void SetCompactSingle(bool single)
    {
        Settings.CompactSingle = single;
        SaveSettings();
        CancelSlotEdit();
        OnPropertyChanged(nameof(CompactSingle));
        OnPropertyChanged(nameof(CompactSlots));
        OnPropertyChanged(nameof(SlotSearchHint));
    }

    // ------------------------------------------------------------------ the two slots

    [ObservableProperty]
    private string _openingText = "";

    [ObservableProperty]
    private string _closingText = "";

    [ObservableProperty]
    private string _openingTitle = "";

    [ObservableProperty]
    private string _closingTitle = "";

    /// <summary>The slot used last: the keypad types into it, its label is accent.</summary>
    [ObservableProperty]
    private bool _closingFocused;

    private bool _syncing;
    private int _slotTicket;
    private bool? _pendingSlot;

    partial void OnOpeningTextChanged(string value) => SlotTyped(closing: false, value);

    partial void OnClosingTextChanged(string value) => SlotTyped(closing: true, value);

    /// <summary>
    /// A slot's text changed by hand: digits name the hymn (its title shows at once, the queue follows 600 ms
    /// after the last key); letters search the titles in the keys' place; empty empties the slot.
    /// </summary>
    private async void SlotTyped(bool closing, string text)
    {
        if (_syncing)
        {
            return;
        }

        ClosingFocused = closing;
        var typed = text.Trim();
        var ticket = ++_slotTicket;
        if (typed.Length > 0 && !typed.All(char.IsDigit))
        {
            _pendingSlot = null;
            Input = typed;
            return;
        }

        if (Input.Length > 0)
        {
            Input = "";
        }

        _pendingSlot = closing;
        Hymn? hymn = null;
        if (typed.Length > 0 && Book is { } book && int.TryParse(typed, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
        {
            hymn = number > 0 && number <= book.HighestNumber ? await Query(() => _hymns.GetHymnByNumberAsync(number, book.Slug)) : null;
        }

        if (ticket != _slotTicket)
        {
            return;
        }

        var title = hymn?.Title ?? (typed.Length > 0 ? "—" : "");
        if (closing)
        {
            ClosingTitle = title;
        }
        else
        {
            OpeningTitle = title;
        }

        await Task.Delay(SlotDelay);
        if (ticket != _slotTicket)
        {
            return;
        }

        _pendingSlot = null;
        if (hymn is not null || typed.Length == 0)
        {
            Commit(closing, hymn);
        }
    }

    /// <summary>How long a typed number waits before it goes into the queue (tests set it to zero).</summary>
    public TimeSpan SlotDelay { get; set; } = TimeSpan.FromMilliseconds(600);

    private void Commit(bool closing, Hymn? hymn)
    {
        if (closing)
        {
            Queue.SetClosing(hymn);
        }
        else
        {
            Queue.SetOpening(hymn);
        }
    }

    /// <summary>Enter on a search result in a slot: that hymn goes into the slot.</summary>
    public async Task PickIntoSlotAsync()
    {
        if (await TypedHymnAsync() is not { } hymn)
        {
            return;
        }

        var closing = ClosingFocused;
        ++_slotTicket;
        _pendingSlot = null;
        Input = "";
        Commit(closing, hymn);
        SyncSlots();
    }

    /// <summary>Esc in a slot: the search or the half-typed number is dropped; the slot shows its hymn again.</summary>
    public void CancelSlotEdit()
    {
        ++_slotTicket;
        _pendingSlot = null;
        Input = "";
        SyncSlots();
    }

    /// <summary>The slots follow the queue (a hymn added, moved, removed, undone), except one being typed into.</summary>
    private void SyncSlots()
    {
        _syncing = true;
        try
        {
            if (_pendingSlot != false && !(Input.Length > 0 && !ClosingFocused))
            {
                OpeningText = Queue.OpeningItem?.Number.ToString(CultureInfo.InvariantCulture) ?? "";
                OpeningTitle = Queue.OpeningItem?.Title ?? "";
            }

            if (_pendingSlot != true && !(Input.Length > 0 && ClosingFocused))
            {
                ClosingText = Queue.ClosingItem?.Number.ToString(CultureInfo.InvariantCulture) ?? "";
                ClosingTitle = Queue.ClosingItem?.Title ?? "";
            }
        }
        finally
        {
            _syncing = false;
        }

        OnPropertyChanged(nameof(OpeningIsLive));
        OnPropertyChanged(nameof(OpeningIsSung));
        OnPropertyChanged(nameof(OpeningIsNext));
        OnPropertyChanged(nameof(ClosingIsLive));
        OnPropertyChanged(nameof(ClosingIsSung));
        OnPropertyChanged(nameof(ClosingIsNext));
        OnPropertyChanged(nameof(HasBetween));
        OnPropertyChanged(nameof(BetweenText));
        OnPropertyChanged(nameof(CompactQueueText));
        OnPropertyChanged(nameof(OpeningButtonNumber));
        OnPropertyChanged(nameof(ClosingButtonNumber));
        ShowOpeningCommand.NotifyCanExecuteChanged();
        ShowClosingCommand.NotifyCanExecuteChanged();
    }

    public bool OpeningIsLive => Queue.OpeningItem?.IsNow == true && IsLive;

    public bool OpeningIsSung => Queue.OpeningItem?.IsSung == true;

    public bool OpeningIsNext => Queue.OpeningItem?.IsNext == true;

    public bool ClosingIsLive => Queue.ClosingItem?.IsNow == true && IsLive;

    public bool ClosingIsSung => Queue.ClosingItem?.IsSung == true;

    public bool ClosingIsNext => Queue.ClosingItem?.IsNext == true;

    /// <summary>The big buttons' numbers ("—" with an empty slot).</summary>
    public string OpeningButtonNumber => Queue.OpeningItem?.Number.ToString(CultureInfo.InvariantCulture) ?? "—";

    public string ClosingButtonNumber => Queue.ClosingItem?.Number.ToString(CultureInfo.InvariantCulture) ?? "—";

    /// <summary>"+2": hymns between the two slots; a click opens the queue.</summary>
    public bool HasBetween => Queue.BetweenCount > 0;

    public string BetweenText => $"+{Queue.BetweenCount}";

    /// <summary>⋯ › "Coada (4)" in the compact remote.</summary>
    public string CompactQueueText => Strings.Format("remote.compact.queue", ("n", Queue.Count));

    /// <summary>The old "Imn început": the opening hymn on screen now.</summary>
    [RelayCommand(CanExecute = nameof(HasOpening))]
    private Task ShowOpeningAsync() => ShowSlotAsync(Queue.OpeningItem);

    /// <summary>The old "Imn închidere".</summary>
    [RelayCommand(CanExecute = nameof(HasClosing))]
    private Task ShowClosingAsync() => ShowSlotAsync(Queue.ClosingItem);

    private bool HasOpening() => Queue.OpeningItem is not null;

    private bool HasClosing() => Queue.ClosingItem is not null;

    private async Task ShowSlotAsync(QueueItem? item)
    {
        if (item is null)
        {
            return;
        }

        await Queue.ShowAsync(item.Hymn);
        _display?.Open();
        FieldReleased?.Invoke();
        RefreshLive();
        SyncSlots();
    }

    /// <summary>Reset: both slots (the queue) empty; Ctrl Z brings them back.</summary>
    [RelayCommand]
    private async Task ResetSlotsAsync()
    {
        ++_slotTicket;
        _pendingSlot = null;
        Input = "";
        if (CompactSingle)
        {
            return;   // the field is all there is to reset; the queue is not its business
        }

        await Queue.ClearAsync();
        SyncSlots();
    }

    public string SlotSearchHint => Strings.Get(CompactSingle ? "remote.compact.searchHintSingle" : ClosingFocused ? "remote.compact.searchHint" : "remote.compact.searchHintOpening");

    partial void OnClosingFocusedChanged(bool value) => OnPropertyChanged(nameof(SlotSearchHint));
}
