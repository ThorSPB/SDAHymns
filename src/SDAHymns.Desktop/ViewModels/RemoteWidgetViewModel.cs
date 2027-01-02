using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SDAHymns.Core.Data.Models;
using SDAHymns.Core.Models;
using SDAHymns.Core.Services;
using SDAHymns.Core.Services.Search;
using SDAHymns.Desktop.Controls;
using SDAHymns.Desktop.Localization;
using SDAHymns.Desktop.Services;

namespace SDAHymns.Desktop.ViewModels;

/// <summary>What the projector is doing, as the remote reports it.</summary>
public enum RemoteStatus
{
    Off,
    Live,
    Blank,
    End,
}

/// <summary>What the line under the field says.</summary>
public enum HelperKind
{
    Idle,
    Match,
    NotFound,
    Results,
    Added,
}

/// <summary>The remote widget: the one field, the "Acum pe ecran" card, the transport and the pad (design SPEC §6).</summary>
/// <remarks>
/// The projector is sacred (SPEC §1): typing and searching never touch it. Only <see cref="Show"/>,
/// the transport and Close do. The slides themselves belong to the shared presentation
/// (<see cref="MainWindowViewModel"/>), which the display window renders; the remote sends it
/// presses and mirrors where it is, and keeps no counter of its own.
/// </remarks>
public partial class RemoteWidgetViewModel : ViewModelBase, IDisposable
{
    /// <summary>The width of the card's slide strip: the card's content width inside its border.</summary>
    public const double StripWidth = 270;

    private readonly IHymnDisplayService _hymns;
    private readonly ISearchService _search;
    private readonly ISettingsService _settings;
    private readonly IDisplayHost? _display;

    private readonly SemaphoreSlim _data = new(1, 1);   // one query at a time on this view model's context
    private int _lookup;            // the latest number lookup / search; older answers are dropped
    private CancellationTokenSource? _pendingSearch;
    private Hymn? _matched;

    public RemoteWidgetViewModel(
        IHymnDisplayService hymns,
        ISearchService search,
        ISettingsService settings,
        MainWindowViewModel presentation,
        ShowQueue queue,
        IDisplayHost? display = null,
        UpdateNotice? update = null,
        PlayHistory? history = null)
    {
        Update = update;
        PlayHistory = history;
        if (update is not null)
        {
            update.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(UpdateNotice.IsShown))
                {
                    OnPropertyChanged(nameof(HeaderShowsName));
                    OnPropertyChanged(nameof(NameSlotFree));
                    OnPropertyChanged(nameof(UpdateInName));
                    OnPropertyChanged(nameof(UpdateAsIcon));
                }
            };
        }
        _hymns = hymns;
        _search = search;
        _settings = settings;
        _display = display;
        DisplayHost.AspectModeChanged += () =>
        {
            OnPropertyChanged(nameof(AspectAuto));
            OnPropertyChanged(nameof(Aspect169));
            OnPropertyChanged(nameof(Aspect43));
            OnPropertyChanged(nameof(AspectLabel));
        };
        Presentation = presentation;
        Queue = queue;
        Queue.Undoable += ShowUndoLine;
        Queue.Changed += SyncSlots;
        Queue.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShowQueue.ClosingPinned) && Settings.ClosingPinned != Queue.ClosingPinned)
            {
                Settings.ClosingPinned = Queue.ClosingPinned;
                SaveSettings();
            }
        };
        Presentation.PropertyChanged += OnPresentationChanged;
        Queue.PropertyChanged += OnQueueChanged;
        Strings.LanguageChanged += OnLanguageChanged;
        if (_display is not null)
        {
            _display.IsOpenChanged += RefreshLive;
        }

        Settings = new RemoteWidgetSettings();
        RefreshLive();
    }

    /// <summary>The show the remote drives - the same one the display window renders.</summary>
    public MainWindowViewModel Presentation { get; }

    public RemoteWidgetSettings Settings { get; private set; }

    /// <summary>A downloaded update, when there is one.</summary>
    public UpdateNotice? Update { get; }

    /// <summary>The show's queue (D7), shared with the main window.</summary>
    public ShowQueue Queue { get; }

    /// <summary>The display is up: shown, or opened by <see cref="Show"/>. Tests without a host count a loaded hymn as shown.</summary>
    private bool DisplayIsOpen => _display?.IsOpen ?? Presentation.CurrentHymn is not null;

    /// <summary>The projector window is open (restarting would close it: the update chip asks first).</summary>
    public bool IsDisplayOpen => DisplayIsOpen;

    /// <summary>The language changed: re-word what this view model computed.</summary>
    private void OnLanguageChanged()
    {
        foreach (var book in Books)
        {
            book.Reword();
        }

        RefreshLive();
        OnPropertyChanged(nameof(LockTooltip));
        OnPropertyChanged(nameof(QueueStartText));
        _ = EvaluateAsync();
    }

    /// <summary>The settings are loaded: other windows may share <see cref="Settings"/>.</summary>
    public bool IsInitialized { get; private set; }

    private Task? _initializing;

    /// <summary>Loads once, whoever asks first (the remote's window, or the settings page).</summary>
    public Task InitializeAsync() => _initializing ??= LoadAsync();

    private async Task LoadAsync()
    {
        Settings = await _settings.LoadRemoteWidgetSettingsAsync();
        DisplayHost.PreferredScreens = Settings.ProjectorScreens.Count > 0
            ? Settings.ProjectorScreens
            : Settings.ProjectorScreen is { } one ? [one] : [];
        DisplayHost.WindowedProjector = Settings.ProjectorWindow;
        DisplayHost.ProjectorInAltTab = Settings.ProjectorInAltTab;
        DisplayHost.KeepOnTop = Settings.ProjectorOnTop;
        // Upgraded before anything is applied: the first start after an update used the old values (D36).
        if (Settings.Upgrade())
        {
            SaveSettings();
        }

        Rendering.TextSize.Set(Settings.EffectiveTextSizeMode, Settings.TextCeilingOn ? Settings.TextCeiling : 0);

        DisplayHost.AspectMode = Settings.AspectMode;
        OnPropertyChanged(nameof(AspectAuto));
        OnPropertyChanged(nameof(Aspect169));
        OnPropertyChanged(nameof(Aspect43));

        IsAlwaysOnTop = Settings.AlwaysOnTop;
        IsPositionLocked = Settings.IsLocked;
        ShowNumberPad = Settings.ShowNumberPad;
        ShowCard = Settings.ShowCard;
        IsCollapsed = Settings.IsCollapsed;
        Queue.ClosingPinned = Settings.ClosingPinned;
        _isCompact = Settings.IsCompact;
        OnPropertyChanged(nameof(IsCompact));
        OnPropertyChanged(nameof(ShowsCompact));
        OnPropertyChanged(nameof(ShowsFull));
        OnPropertyChanged(nameof(RemoteWidth));
        OnPropertyChanged(nameof(CompactSingle));
        OnPropertyChanged(nameof(CompactSlots));
        SyncSlots();

        var books = await Query(_hymns.GetBooksAsync);
        Books.Clear();
        foreach (var book in books.Where(b => b.Count > 0))
        {
            Books.Add(new BookItem(book));
        }

        Book = Books.FirstOrDefault(b => b.Slug == Settings.Book) ?? Books.FirstOrDefault();
        Queue.AutoContinue = Settings.QueueGoesOn;
        if (!Queue.HasItems)
        {
            await Queue.RestoreAsync();
        }

        IsInitialized = true;
    }

    // ------------------------------------------------------------------ the field

    /// <summary>What is typed: digits are a hymn number, anything with a letter is a search.</summary>
    [ObservableProperty]
    private string _input = "";

    public bool IsEmpty => string.IsNullOrWhiteSpace(Input);

    public bool IsNumber => !IsEmpty && Input.Trim().All(char.IsAsciiDigit);

    public bool IsSearching => !IsEmpty && !IsNumber;

    /// <summary>Lock tooltip: "Poziție fixată" / "Poziție liberă".</summary>
    public string LockTooltip => Strings.Get(IsPositionLocked ? "remote.lock.on" : "remote.lock.off");

    /// <summary>The typed number names a hymn in this book.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanShow))]
    [NotifyCanExecuteChangedFor(nameof(ShowCommand))]
    [NotifyCanExecuteChangedFor(nameof(AddToQueueCommand))]
    private bool _hasMatch;

    [ObservableProperty]
    private HelperKind _helper = HelperKind.Idle;

    /// <summary>The helper line: the hint, the matched title, the error or the result count.</summary>
    [ObservableProperty]
    private string _helperText = Strings.Get("remote.helper.idle");

    /// <summary>After a matched title: "· 5 strofe + refren".</summary>
    [ObservableProperty]
    private string _helperMeta = "";

    public bool CanShow => IsSearching ? SelectedResult is not null : HasMatch;

    public bool IsMatch => Helper == HelperKind.Match;

    public bool IsNotFound => Helper == HelperKind.NotFound;

    public bool IsPlainHelper => Helper is HelperKind.Idle or HelperKind.Results;

    /// <summary>"10 rezultate în Creștine": the side panel's heading while searching without the keypad.</summary>
    [ObservableProperty]
    private string _resultsText = "";

    public bool IsAdded => Helper == HelperKind.Added;

    partial void OnHelperChanged(HelperKind value)
    {
        OnPropertyChanged(nameof(IsMatch));
        OnPropertyChanged(nameof(IsNotFound));
        OnPropertyChanged(nameof(IsPlainHelper));
        OnPropertyChanged(nameof(IsAdded));
    }

    partial void OnInputChanged(string value)
    {
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(IsNumber));
        OnPropertyChanged(nameof(IsSearching));
        RaiseLayout();
        RaiseLayout();
        OnPropertyChanged(nameof(CanShow));
        ShowCommand.NotifyCanExecuteChanged();
        AddToQueueCommand.NotifyCanExecuteChanged();
        HasMatch = false;
        _matched = null;
        _ = EvaluateAsync();
    }

    private async Task EvaluateAsync()
    {
        var ticket = ++_lookup;
        _pendingSearch?.Cancel();

        if (IsEmpty)
        {
            Results.Clear();
            SelectedResult = null;
            SetHelper(HelperKind.Idle, Strings.Get("remote.helper.idle"));
            return;
        }

        if (IsNumber)
        {
            Results.Clear();
            SelectedResult = null;
            await LookUpNumberAsync(ticket);
            return;
        }

        var cancel = _pendingSearch = new CancellationTokenSource();
        try
        {
            await Task.Delay(SearchDelay, cancel.Token);
        }
        catch (TaskCanceledException)
        {
            return;
        }

        await SearchAsync(ticket);
    }

    /// <summary>Searches wait this long after the last key, so typing a word runs one search.</summary>
    public TimeSpan SearchDelay { get; set; } = TimeSpan.FromMilliseconds(120);

    private async Task LookUpNumberAsync(int ticket)
    {
        var book = Book;
        if (book is null || !int.TryParse(Input.Trim(), out var number))
        {
            return;
        }

        var hymn = number is > 0 && number <= book.HighestNumber
            ? await Query(() => _hymns.GetHymnByNumberAsync(number, book.Slug))
            : null;
        if (ticket != _lookup)
        {
            return;
        }

        if (hymn is null)
        {
            SetHelper(HelperKind.NotFound, Strings.Format("remote.helper.notFound",
                ("n", number), ("book", book.ShortName), ("max", book.HighestNumber)));
            return;
        }

        _matched = hymn;
        HasMatch = true;
        SetHelper(HelperKind.Match, hymn.Title, "· " + Describe(hymn.Verses));
    }

    private async Task<T> Query<T>(Func<Task<T>> query)
    {
        await _data.WaitAsync();
        try
        {
            return await query();
        }
        finally
        {
            _data.Release();
        }
    }

    /// <summary>"5 strofe + refren".</summary>
    private static string Describe(IEnumerable<Verse> verses)
    {
        var list = verses.ToList();
        var stanzas = list.Where(v => v.VerseNumber > 0 && !IsRefrain(v)).Select(v => v.VerseNumber).Distinct().Count();
        var text = Strings.Stanzas(stanzas);
        return list.Any(IsRefrain) ? $"{text} {Strings.Get("hymn.plusRefrain")}" : text;
    }

    private static bool IsRefrain(Verse verse) =>
        verse.Label is { } label && label.StartsWith("Refren", StringComparison.OrdinalIgnoreCase);

    private void SetHelper(HelperKind kind, string text, string meta = "")
    {
        Helper = kind;
        HelperText = text;
        HelperMeta = meta;
    }

    [RelayCommand]
    private void PadDigit(string digit)
    {
        if (IsSearching)
        {
            Input = "";
        }

        Input += digit;
    }

    [RelayCommand]
    private void PadBackspace()
    {
        if (Input.Length > 0)
        {
            Input = Input[..^1];
        }
    }

    [RelayCommand]
    private void ClearInput() => Input = "";

    /// <summary>Raised after Show: the field lets go of the keyboard, so keys drive the projector (SPEC §9).</summary>
    public event Action? FieldReleased;

    /// <summary>Shows the typed hymn, or the selected search result, on the projector.</summary>
    [RelayCommand(CanExecute = nameof(CanShow))]
    private async Task ShowAsync()
    {
        if (await TypedHymnAsync() is not { } hymn)
        {
            return;
        }

        await Queue.ShowAsync(hymn);
        _display?.Open();

        Settings.LastHymnNumber = hymn.Number;
        SaveSettings();

        Input = "";
        FieldReleased?.Invoke();
        RefreshLive();
    }

    /// <summary>The typed number's hymn, or the selected search result's.</summary>
    private async Task<Hymn?> TypedHymnAsync()
    {
        if (IsSearching && SelectedResult is { } row)
        {
            return await Query(() => _hymns.GetHymnByNumberAsync(row.Number, row.CategorySlug));
        }

        return HasMatch ? _matched : null;
    }

    /// <summary>+ or Ctrl+Enter: the hymn waits in the queue; the screen stays as it is (D7).</summary>
    [RelayCommand(CanExecute = nameof(CanShow))]
    private async Task AddToQueueAsync()
    {
        if (await TypedHymnAsync() is not { } hymn)
        {
            return;
        }

        Queue.Add(hymn);
        Input = "";
        var said = IsLive
            ? Strings.Format("remote.helper.added", ("n", hymn.Number), ("m", LiveNumber))
            : Strings.Format("remote.helper.addedOnly", ("n", hymn.Number));
        SetHelper(HelperKind.Added, said);
        _ = ExpireConfirmationAsync(said);
    }

    /// <summary>The confirmation is for the moment; the line goes back to its hint.</summary>
    private async Task ExpireConfirmationAsync(string said)
    {
        await Task.Delay(ConfirmationTime);
        if (Helper == HelperKind.Added && HelperText == said && IsEmpty)
        {
            SetHelper(HelperKind.Idle, Strings.Get("remote.helper.idle"));
        }
    }

    /// <summary>How long "471 adăugat în coadă" stays under the field.</summary>
    public TimeSpan ConfirmationTime { get; set; } = TimeSpan.FromSeconds(4);

    // ------------------------------------------------------------------ queue

    /// <summary>The queue is open: in the keypad's place, or in the side panel without the keypad.</summary>
    [ObservableProperty]
    private bool _isQueueOpen;

    /// <summary>The opener (header, Q) opens the queue whatever it holds; empty, it says how to add.</summary>
    [RelayCommand]
    private void ToggleQueue()
    {
        IsBookPickerOpen = false;
        IsQueueOpen = !IsQueueOpen;
    }

    partial void OnIsQueueOpenChanged(bool value)
    {
        if (value)
        {
            IsHistoryOpen = false;
        }

        RaiseLayout();
    }

    // ------------------------------------------------------------------ the queue's undo line (D32)

    /// <summary>"Coada a fost golită · ↶ Anulează": the queue panel's last row, for 8 s or until the next change.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUndoLine))]
    private string? _undoLine;

    public bool HasUndoLine => UndoLine is not null;

    private int _undoTicket;

    private async void ShowUndoLine(string? what)
    {
        UndoLine = what;
        if (what is null)
        {
            return;
        }

        var ticket = ++_undoTicket;
        await Task.Delay(TimeSpan.FromSeconds(8));
        if (ticket == _undoTicket)
        {
            UndoLine = null;
        }
    }

    [RelayCommand]
    private void UndoQueue()
    {
        Queue.Undo();
        UndoLine = null;
    }

    // ------------------------------------------------------------------ Istoric (D31)

    /// <summary>Loads the history; injected by the app (tests run without it).</summary>
    public PlayHistory? PlayHistory { get; set; }

    /// <summary>⋯ › Istoric (Ctrl H): the hymns put on screen, where the queue opens.</summary>
    [ObservableProperty]
    private bool _isHistoryOpen;

    public ObservableCollection<HistoryItem> HistoryItems { get; } = [];

    public bool HistoryIsEmpty => HistoryItems.Count == 0;

    private int? _historyLive;

    [RelayCommand]
    private async Task ToggleHistoryAsync()
    {
        IsBookPickerOpen = false;
        IsMenuOpen = false;
        IsHistoryOpen = !IsHistoryOpen;
        if (IsHistoryOpen)
        {
            await LoadHistoryAsync();
        }
    }

    partial void OnIsHistoryOpenChanged(bool value)
    {
        if (value)
        {
            IsQueueOpen = false;
        }

        RaiseLayout();
    }

    private async Task LoadHistoryAsync()
    {
        var played = PlayHistory is { } history ? await history.LoadAsync() : [];
        HistoryItems.Clear();
        foreach (var item in HistoryList.Build(played, null, DateTime.Now))
        {
            HistoryItems.Add(item);
        }

        HistoryList.MarkLive(HistoryItems, _historyLive);
        OnPropertyChanged(nameof(HistoryIsEmpty));
    }

    /// <summary>The hymn on screen changed: mark its row; an open history reloads (after the usage log's write).</summary>
    private void MarkHistoryLive(int? liveId)
    {
        HistoryList.MarkLive(HistoryItems, liveId);
        if (liveId == _historyLive)
        {
            return;
        }

        _historyLive = liveId;
        SyncSlots();   // the compact remote's PE ECRAN follows the hymn on screen (only when it changes: no work per slide)
        if (IsHistoryOpen)
        {
            _ = ReloadHistoryLaterAsync();
        }

        async Task ReloadHistoryLaterAsync()
        {
            await Task.Delay(400);
            if (IsHistoryOpen)
            {
                await LoadHistoryAsync();
            }
        }
    }

    /// <summary>▶ on a history row: that hymn on screen now.</summary>
    [RelayCommand]
    private async Task ShowPlayedAsync(HistoryRow row)
    {
        if (await Query(() => _hymns.GetHymnByNumberAsync(row.Number, row.Row.CategorySlug)) is not { } hymn)
        {
            return;
        }

        await Queue.ShowAsync(hymn);
        _display?.Open();
        FieldReleased?.Invoke();
        RefreshLive();
    }

    /// <summary>+ on a history row: that hymn at the end of the queue.</summary>
    [RelayCommand]
    private async Task QueuePlayedAsync(HistoryRow row)
    {
        if (await Query(() => _hymns.GetHymnByNumberAsync(row.Number, row.Row.CategorySlug)) is { } hymn)
        {
            Queue.Add(hymn);
        }
    }

    /// <summary>
    /// Where the open queue sits (SPEC §6, round 4): with the keypad it takes the keypad's place, at
    /// its height, so the remote keeps its size; without, a side panel slides out beside the remote.
    /// </summary>
    public bool PadQueue => IsQueueOpen && !PanelsBeside && !IsSearching;

    /// <summary>The history in the keypad's place, or in the side panel, like the queue (D31).</summary>
    public bool PadHistory => IsHistoryOpen && !PanelsBeside && !IsSearching;

    public bool SideHistory => IsHistoryOpen && PanelsBeside && !IsSearching;

    /// <summary>The side panel holds the queue.</summary>
    public bool SideQueue => IsQueueOpen && PanelsBeside && !IsSearching;

    /// <summary>
    /// The queue and the history open in the side panel, beside the remote (D34): always in the compact remote
    /// and without the keypad; with it, as Setări › Telecomanda says (beside by default: the keypad's place was
    /// too small for them, the operator, 2026-12-06).
    /// </summary>
    public bool PanelsBeside => IsCompact || !ShowNumberPad || Settings.PanelsBeside;

    public bool SideSearch => IsSearching && !ShowNumberPad && !IsCompact;

    public bool IsSideOpen => SideQueue || SideSearch || SideHistory;

    /// <summary>With the keypad the results take the card, transport and keypad's place (the same height).</summary>
    public bool SearchInPlace => IsSearching && ShowNumberPad;

    /// <summary>The card, the transport and the keypad's slot show (not replaced by the results).</summary>
    public bool ShowsNormal => !SearchInPlace;

    /// <summary>The number pad shows: on, and the queue is not in its place.</summary>
    public bool PadVisible => ShowNumberPad && !PadQueue && !PadHistory;

    /// <summary>The side panel comes out towards the middle of the screen; the window tells which way.</summary>
    [ObservableProperty]
    private bool _sideOnLeft = true;

    partial void OnSideOnLeftChanged(bool value) => RaiseLayout();

    // The opener's arrow says where the queue opens, and points back once it is open.
    public bool OpenerArrowOnLeft => PanelsBeside && SideOnLeft;

    public bool ArrowDown => !PanelsBeside && !IsQueueOpen;

    public bool ArrowUp => !PanelsBeside && IsQueueOpen;

    public bool ArrowLeft => PanelsBeside && SideOnLeft != IsQueueOpen;

    public bool ArrowRight => PanelsBeside && SideOnLeft == IsQueueOpen;

    /// <summary>Setări › Telecomanda › Mărimea telecomenzii (D35): the window scales everything in it evenly.</summary>
    public void SetScale(int percent)
    {
        Settings.Scale = Math.Clamp(percent, 50, 100);
        SaveSettings();
        ScaleChanged?.Invoke();
    }

    public event Action? ScaleChanged;

    /// <summary>Setări › Telecomanda › Coada și istoricul: beside the remote, or in the keypad's place (D34).</summary>
    public void SetPanelsBeside(bool beside)
    {
        Settings.PanelsBeside = beside;
        SaveSettings();
        RaiseLayout();
    }

    /// <summary>The hymns still waiting (not the live one, not those sung): the opener's badge.</summary>
    public int QueueWaiting => Queue.Items.Count(i => i.State is QueueState.Queued or QueueState.Next);

    public bool HasWaiting => QueueWaiting > 0;

    /// <summary>The opener's tooltip, first line: "Coada · 3 în așteptare", or how to add when nothing waits.</summary>
    public string OpenerTitle => HasWaiting
        ? Strings.Format("queue.opener", ("n", QueueWaiting))
        : Strings.Get("queue.openerEmpty");

    /// <summary>The second line: "Urmează 471 · Eu sunt un sol trimis".</summary>
    public string OpenerNext => HasWaiting && Queue.NextItem is { } next
        ? Strings.Format("queue.openerNext", ("n", next.Number), ("t", next.Title))
        : "";

    private void RaiseLayout()
    {
        OnPropertyChanged(nameof(PadQueue));
        OnPropertyChanged(nameof(SideQueue));
        OnPropertyChanged(nameof(PadHistory));
        OnPropertyChanged(nameof(SideHistory));
        OnPropertyChanged(nameof(PanelsBeside));
        OnPropertyChanged(nameof(CompactPadVisible));
        OnPropertyChanged(nameof(CompactSearching));
        OnPropertyChanged(nameof(SideSearch));
        OnPropertyChanged(nameof(IsSideOpen));
        OnPropertyChanged(nameof(SearchInPlace));
        OnPropertyChanged(nameof(ShowsNormal));
        OnPropertyChanged(nameof(PadVisible));
        OnPropertyChanged(nameof(OpenerArrowOnLeft));
        OnPropertyChanged(nameof(ArrowDown));
        OnPropertyChanged(nameof(ArrowUp));
        OnPropertyChanged(nameof(ArrowLeft));
        OnPropertyChanged(nameof(ArrowRight));
    }

    // ------------------------------------------------------------------ the drawers (⋯ menu, book picker)

    /// <summary>The ⋯ menu: a drawer under the header, not a floating box.</summary>
    [ObservableProperty]
    private bool _isMenuOpen;

    /// <summary>The book picker: a row of book icons under the field.</summary>
    [ObservableProperty]
    private bool _isBookPickerOpen;

    /// <summary>
    /// The menu covers the body as a sheet instead of pushing it: decided when it opens, by whether the
    /// grown remote still fits the screen (SPEC §6 Menu; the window answers through <see cref="MenuFits"/>).
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MenuPushOpen), nameof(MenuSheetOpen))]
    private bool _isMenuSheet;

    /// <summary>Would the remote, grown by the menu, fit on its screen? Set by the window.</summary>
    public Func<bool>? MenuFits { get; set; }

    /// <summary>The menu pushes the body down (the remote grows).</summary>
    public bool MenuPushOpen => IsMenuOpen && !IsMenuSheet;

    /// <summary>The menu covers the body (the remote keeps its height).</summary>
    public bool MenuSheetOpen => IsMenuOpen && IsMenuSheet;

    partial void OnIsMenuOpenChanged(bool value)
    {
        OnPropertyChanged(nameof(MenuPushOpen));
        OnPropertyChanged(nameof(MenuSheetOpen));
    }

    [RelayCommand]
    private void ToggleMenu()
    {
        IsBookPickerOpen = false;
        if (!IsMenuOpen)
        {
            IsMenuSheet = MenuFits?.Invoke() == false;
        }

        IsMenuOpen = !IsMenuOpen;
    }

    [RelayCommand]
    private void ToggleBookPicker()
    {
        IsMenuOpen = false;
        BookHighlight = null;
        IsBookPickerOpen = !IsBookPickerOpen;
    }

    /// <summary>The book the pointer or the arrow keys are on in the book overlay; null = the current one.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BookCaption), nameof(BookCaptionCount))]
    private BookItem? _bookHighlight;

    partial void OnBookHighlightChanged(BookItem? value)
    {
        foreach (var book in Books)
        {
            book.IsHighlighted = book == value;
        }
    }

    /// <summary>The book the overlay's caption names: the hovered one, else the current one.</summary>
    public BookItem? BookCaption => BookHighlight ?? Book;

    /// <summary>"83 de imnuri".</summary>
    public string BookCaptionCount => BookCaption is { } b ? Strings.Count("count.hymns", b.Count) : "";

    /// <summary>← → in the book overlay.</summary>
    public void MoveBookHighlight(int delta)
    {
        if (Books.Count == 0)
        {
            return;
        }

        var from = Books.IndexOf(BookHighlight ?? Book ?? Books[0]);
        BookHighlight = Books[(from + delta + Books.Count) % Books.Count];
    }

    /// <summary>Enter in the book overlay: the highlighted book, else it just closes.</summary>
    public void PickHighlightedBook()
    {
        if (BookHighlight is { } book)
        {
            SelectBook(book);
        }
        else
        {
            IsBookPickerOpen = false;
        }
    }

    /// <summary>The strip: "471 · Eu sunt un sol trimis".</summary>
    public string QueueNextText => Queue.NextItem is { } next ? $"{next.Number} · {next.Title}" : "";

    public string QueueCount => Queue.Count.ToString(CultureInfo.CurrentCulture);

    /// <summary>"Pornește 471".</summary>
    public string QueueStartText => Queue.NextItem is { } next ? Strings.Format("queue.startNext", ("n", next.Number)) : "";

    /// <summary>
    /// The next queued hymn will not start by itself - the display is closed, or the end slide with
    /// Continuă off - so the place that says what comes next becomes its button (SPEC §10).
    /// </summary>
    public bool StartNextOffered => Queue.NextItem is not null && (IsOff || OffersNext);

    /// <summary>"Pornește 471 · Eu sunt un sol trimis".</summary>
    public string StartNextText => Queue.NextItem is { } next
        ? Strings.Format("queue.startNextTitle", ("n", next.Number), ("t", next.Title))
        : "";

    /// <summary>
    /// Card off and the next queued hymn will not start by itself: the header's name slot is the
    /// ▶ Pornește 471 button (it shortens to fit), after the status dot when something is on screen.
    /// </summary>
    public bool HeaderStartsNext => !ShowCard && StartNextOffered;

    /// <summary>"471": the shortest form of the header's start button.</summary>
    public string QueueNextNumber => Queue.NextItem?.Number.ToString(CultureInfo.InvariantCulture) ?? "";

    /// <summary>The header's name slot is free (no live line, no start button): the name, or the update.</summary>
    public bool NameSlotFree => !ShowLiveInHeader && !HeaderStartsNext;

    /// <summary>Card off, nothing on screen, nothing waiting, no update: the header shows the app's name.</summary>
    public bool HeaderShowsName => NameSlotFree && !UpdateInName;

    /// <summary>An update found: it takes the name's place as a chip (SPEC §6 Updates)...</summary>
    public bool UpdateInName => NameSlotFree && Update?.IsShown == true;

    /// <summary>...or, when the live line or the start button holds that place, a 28-px icon left of the pin.</summary>
    public bool UpdateAsIcon => !NameSlotFree && Update?.IsShown == true;

    /// <summary>The hymn shown last, and its last slide on screen (for Reafișează after an accidental Esc).</summary>
    private Hymn? _lastHymn;
    private int _lastSlide;

    /// <summary>Nothing on screen and nothing waiting: the card offers the last hymn again.</summary>
    public bool OffersLast => IsOff && !StartNextOffered && _lastHymn is not null;

    /// <summary>"24 · Măriți pe Isus prin cântare".</summary>
    public string LastText => _lastHymn is { } h ? $"{h.Number} · {h.Title}" : "";

    /// <summary>Reafișează: the last hymn again, on the slide it was on.</summary>
    [RelayCommand]
    private async Task ReshowAsync()
    {
        if (_lastHymn is not { } hymn)
        {
            return;
        }

        var slide = _lastSlide;
        await Queue.ShowAsync(hymn);
        _display?.Open();
        Presentation.GoToSlide(Math.Min(slide, Math.Max(0, Presentation.Slides.Count(s => s.Kind != SlideKind.End) - 1)));
        FieldReleased?.Invoke();
        RefreshLive();
    }

    private void RaiseNextOffers()
    {
        OnPropertyChanged(nameof(StartNextOffered));
        OnPropertyChanged(nameof(StartNextText));
        OnPropertyChanged(nameof(HeaderStartsNext));
        OnPropertyChanged(nameof(HeaderShowsName));
        OnPropertyChanged(nameof(NameSlotFree));
        OnPropertyChanged(nameof(ShowLiveInHeader));
        OnPropertyChanged(nameof(UpdateInName));
        OnPropertyChanged(nameof(UpdateAsIcon));
        OnPropertyChanged(nameof(QueueNextNumber));
        OnPropertyChanged(nameof(OpenerTitle));
        OnPropertyChanged(nameof(OpenerNext));
        OnPropertyChanged(nameof(OffersLast));
        OnPropertyChanged(nameof(LastText));
        OnPropertyChanged(nameof(QueueWaiting));
        OnPropertyChanged(nameof(HasWaiting));
    }

    /// <summary>At the end slide the show goes on by itself: Next is the accent and says where it goes.</summary>
    public bool WillContinue => IsAtEnd && Queue.CanContinue;

    /// <summary>At the end slide with the queue waiting but not going on by itself: Pornește 471 (N).</summary>
    public bool OffersNext => IsAtEnd && !Queue.CanContinue && Queue.NextItem is not null;

    /// <summary>Next closes the display (the end slide, nothing to go on to).</summary>
    public bool NextCloses => IsAtEnd && !Queue.CanContinue;

    /// <summary>Next is the accent: it closes (nothing waiting) or goes on.</summary>
    public bool NextIsAccent => WillContinue || (IsAtEnd && !OffersNext);

    /// <summary>The strip is the accent at the end slide when something waits.</summary>
    public bool QueueStripIsAccent => WillContinue || OffersNext;

    /// <summary>Next's tooltip: "Următorul", "Continuă cu 471", "Închide ecranul".</summary>
    public string NextTooltip =>
        WillContinue && Queue.UpcomingHymn is { } n ? Strings.Format("remote.continueTo", ("n", n.Number))
        : NextCloses ? Strings.Get("remote.closeDisplay")
        : Strings.Get("remote.next");

    /// <summary>Previous's tooltip: "Înapoi la 24" on a first slide when a hymn came before.</summary>
    public string PreviousTooltip =>
        Queue.CanGoBack && Presentation.SlidePosition == 0 && Queue.Previous is { } p
            ? Strings.Format("remote.backTo", ("n", p.Number))
            : Strings.Get("remote.prev");

    [RelayCommand]
    private Task ShowQueued(QueueItem item) => ShowQueuedAsync(item);

    private async Task ShowQueuedAsync(QueueItem item)
    {
        await Queue.ShowAsync(item.Hymn);
        _display?.Open();
        IsQueueOpen = false;
        RefreshLive();
    }

    /// <summary>N, Pornește: the first hymn still waiting.</summary>
    [RelayCommand]
    private async Task ShowNextQueuedAsync()
    {
        if (Queue.NextItem is { } next)
        {
            await ShowQueuedAsync(next);
        }
    }

    [RelayCommand]
    private void MoveQueuedUp(QueueItem item) => Queue.Move(item, -1);

    [RelayCommand]
    private void MoveQueuedDown(QueueItem item) => Queue.Move(item, 1);

    /// <summary>A row dragged to another place in the queue.</summary>
    [RelayCommand]
    private void MoveQueuedTo(Controls.ReorderMove move)
    {
        if (move.Item is QueueItem item && Queue.Items.IndexOf(item) is var from and >= 0)
        {
            Queue.Move(item, move.To - from);
        }
    }

    [RelayCommand]
    private void RemoveQueued(QueueItem item)
    {
        Queue.Remove(item);
        if (!Queue.HasItems)
        {
            IsQueueOpen = false;
        }
    }

    [RelayCommand]
    private async Task ClearQueueAsync()
    {
        await Queue.ClearAsync();
        IsQueueOpen = false;
    }

    /// <summary>One switch for the whole app: the queue holds it, the remote remembers it (OnQueueChanged).</summary>
    [RelayCommand]
    private void ToggleAutoContinue() => Queue.AutoContinue = !Queue.AutoContinue;

    private void OnQueueChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Whichever window flipped it (the remote, the main window's queue, Setări), it is remembered.
        if (e.PropertyName == nameof(ShowQueue.AutoContinue) && Settings.QueueGoesOn != Queue.AutoContinue)
        {
            Settings.QueueGoesOn = Queue.AutoContinue;
            SaveSettings();
        }

        OnPropertyChanged(nameof(QueueNextText));
        OnPropertyChanged(nameof(QueueCount));
        OnPropertyChanged(nameof(QueueStartText));
        RaiseNextOffers();
        RefreshLive();
    }

    // ------------------------------------------------------------------ books

    public ObservableCollection<BookItem> Books { get; } = [];

    [ObservableProperty]
    private BookItem? _book;

    partial void OnBookChanged(BookItem? value)
    {
        OnPropertyChanged(nameof(BookCaption));
        OnPropertyChanged(nameof(BookCaptionCount));
        foreach (var book in Books)
        {
            book.IsCurrent = book == value;
        }

        if (value is not null && Settings.Book != value.Slug)
        {
            Settings.Book = value.Slug;
            SaveSettings();
        }

        _ = EvaluateAsync();
    }

    [RelayCommand]
    private void SelectBook(BookItem book)
    {
        Book = book;
        IsBookPickerOpen = false;
    }

    // ------------------------------------------------------------------ search

    /// <summary>Section headers and rows: TITLURI, then VERSURI.</summary>
    public ObservableCollection<ResultItem> Results { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanShow))]
    [NotifyCanExecuteChangedFor(nameof(ShowCommand))]
    [NotifyCanExecuteChangedFor(nameof(AddToQueueCommand))]
    private ResultRow? _selectedResult;

    partial void OnSelectedResultChanged(ResultRow? oldValue, ResultRow? newValue)
    {
        if (oldValue is not null)
        {
            oldValue.IsSelected = false;
        }

        if (newValue is not null)
        {
            newValue.IsSelected = true;
        }
    }

    private async Task SearchAsync(int ticket)
    {
        var book = Book;
        var query = Input;
        var found = await Query(() => _search.SearchAsync(query, book?.Slug));
        if (ticket != _lookup)
        {
            return;
        }

        Results.Clear();
        var rows = new List<ResultRow>();
        if (found.Titles.Count > 0)
        {
            Results.Add(new ResultHeader(Strings.Get("remote.section.titles"), found.Titles.Count));
            foreach (var hit in found.Titles)
            {
                var row = new ResultRow(hit.HymnId, hit.Number, hit.CategorySlug, Parts(hit.Title, query), null, null);
                rows.Add(row);
                Results.Add(row);
            }
        }

        if (found.Lyrics.Count > 0)
        {
            Results.Add(new ResultHeader(Strings.Get("remote.section.lyrics"), found.Lyrics.Count));
            foreach (var hit in found.Lyrics)
            {
                var row = new ResultRow(hit.HymnId, hit.Number, hit.CategorySlug, [new TextPart(hit.Title, false)], Parts(hit.Line, query), hit.Caption);
                rows.Add(row);
                Results.Add(row);
            }
        }

        SelectedResult = rows.FirstOrDefault();
        ResultsText = Strings.Format("remote.searchResultsIn", ("results", Strings.Count("count.results", rows.Count)), ("book", book?.ShortName ?? ""));
        OnPropertyChanged(nameof(CompactResultsText));
        SetHelper(HelperKind.Results, ResultsText);
    }

    /// <summary>The text cut where the query matched it.</summary>
    public static IReadOnlyList<TextPart> Parts(string text, string query)
    {
        var parts = new List<TextPart>();
        var at = 0;
        foreach (var (start, length) in SearchText.MatchedWords(text, query))
        {
            if (start > at)
            {
                parts.Add(new TextPart(text[at..start], false));
            }

            parts.Add(new TextPart(text.Substring(start, length), true));
            at = start + length;
        }

        if (at < text.Length)
        {
            parts.Add(new TextPart(text[at..], false));
        }

        return parts;
    }

    /// <summary>↑ ↓ in the results.</summary>
    public void MoveSelection(int delta)
    {
        var rows = Results.OfType<ResultRow>().ToList();
        if (rows.Count == 0)
        {
            return;
        }

        var index = SelectedResult is null ? -1 : rows.IndexOf(SelectedResult);
        SelectedResult = rows[Math.Clamp(index + delta, 0, rows.Count - 1)];
    }

    [RelayCommand]
    private void SelectResult(ResultRow row) => SelectedResult = row;

    // ------------------------------------------------------------------ the live card

    [ObservableProperty]
    private RemoteStatus _status = RemoteStatus.Off;

    [ObservableProperty]
    private string _statusText = Strings.Get("status.off");

    /// <summary>"3 / 7".</summary>
    [ObservableProperty]
    private string _positionText = "";

    /// <summary>The bar's second line says it in words: "În direct", "Ecran negru", "Sfârșit".</summary>
    [ObservableProperty]
    private string _barStatusText = "";

    [ObservableProperty]
    private string _liveNumber = "";

    [ObservableProperty]
    private string _liveTitle = "";

    [ObservableProperty]
    private IReadOnlyList<StripSegment> _segments = [];

    /// <summary>A strip segment is hovered: the card's slide row shows that slide (D30, round-6 hover preview).</summary>
    [ObservableProperty]
    private bool _isPreviewing;

    [ObservableProperty]
    private string _previewTag = "";

    [ObservableProperty]
    private string _previewText = "";

    /// <summary>
    /// The pointer is on a segment of the strip (null: it left). The card shows that slide's tag and first line
    /// as if it were on, and the next row says what a click does; the segment on screen previews nothing.
    /// </summary>
    public void PreviewSegment(StripSegment? segment)
    {
        var slides = Presentation.Slides;
        if (segment is null || segment.IsCurrent || segment.Position < 0 || segment.Position >= slides.Count)
        {
            IsPreviewing = false;
            return;
        }

        var stop = slides[segment.Position];
        PreviewTag = Tag(stop);
        PreviewText = stop.Kind switch
        {
            SlideKind.Title => Strings.Get("remote.card.titleNow"),
            SlideKind.End => Strings.Get("remote.card.endNow"),
            _ => FirstLine(stop),
        };
        IsPreviewing = true;
    }

    private (IReadOnlyList<SlideStop>? Slides, int Position, bool Blank) _stripKey;

    /// <summary>"STROFA 2 + REFREN".</summary>
    [ObservableProperty]
    private string _slideTag = "";

    /// <summary>The first line on screen, or what a title / end slide is.</summary>
    [ObservableProperty]
    private string _nowText = "";

    [ObservableProperty]
    private string _nextText = "";

    /// <summary>The next line is a warning: the next press closes the display.</summary>
    [ObservableProperty]
    private bool _nextIsWarning;

    /// <summary>The card's next line is the accent: the next press goes on to another hymn.</summary>
    [ObservableProperty]
    private bool _nextLineIsAccent;

    /// <summary>Without the card the header says it: "24 · Strofa 2 + refren".</summary>
    [ObservableProperty]
    private string _liveLine = "";

    /// <summary>"3/7".</summary>
    [ObservableProperty]
    private string _livePosition = "";

    public bool IsLive => Status != RemoteStatus.Off;

    /// <summary>A slide is on screen: live, not blanked, not the end slide.</summary>
    public bool IsShowing => Status == RemoteStatus.Live;

    public bool IsOff => Status == RemoteStatus.Off;

    public bool IsBlanked => Status == RemoteStatus.Blank;

    public bool IsAtEnd => Status == RemoteStatus.End;

    /// <summary>The header shows the live line instead of the app name: card off and something on screen.</summary>
    public bool ShowLiveInHeader => !ShowCard && IsLive && !HeaderStartsNext;

    partial void OnStatusChanged(RemoteStatus value)
    {
        RaiseNextOffers();
        OnPropertyChanged(nameof(IsLive));
        OnPropertyChanged(nameof(IsShowing));
        OnPropertyChanged(nameof(IsOff));
        OnPropertyChanged(nameof(IsBlanked));
        OnPropertyChanged(nameof(IsAtEnd));
        OnPropertyChanged(nameof(ShowLiveInHeader));
        OnPropertyChanged(nameof(HeaderShowsName));
        OnPropertyChanged(nameof(NameSlotFree));
    }

    private void OnPresentationChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainWindowViewModel.SlidePosition)
            or nameof(MainWindowViewModel.Slides)
            or nameof(MainWindowViewModel.IsBlanked)
            or nameof(MainWindowViewModel.IsOnEndingSlide)
            or nameof(MainWindowViewModel.IsTitleSlide)
            or nameof(MainWindowViewModel.CurrentHymn)
            or nameof(MainWindowViewModel.CanGoNext)
            or nameof(MainWindowViewModel.CanGoPrevious)
            or nameof(MainWindowViewModel.IsDisplayWindowOpen))
        {
            RefreshLive();
        }
    }

    private void RefreshLive()
    {
        var hymn = Presentation.CurrentHymn;
        var slides = Presentation.Slides;
        MarkHistoryLive(hymn is not null && slides.Count > 0 && DisplayIsOpen ? hymn.Id : null);
        if (hymn is null || slides.Count == 0 || !DisplayIsOpen)
        {
            Status = RemoteStatus.Off;
            RaiseNextOffers();
            StatusText = Strings.Get("status.off");
            Segments = [];
            _stripKey = default;
            IsPreviewing = false;
            LiveLine = LivePosition = PositionText = "";
            UpdateTransport();
            return;
        }

        var position = Math.Clamp(Presentation.SlidePosition, 0, slides.Count - 1);
        var stop = slides[position];

        // Remembered for Reafișează: the hymn, and the last slide of it that was not the end slide.
        _lastHymn = hymn;
        if (stop.Kind != SlideKind.End)
        {
            _lastSlide = position;
        }

        Status = Presentation.IsBlanked ? RemoteStatus.Blank
            : stop.Kind == SlideKind.End ? RemoteStatus.End
            : RemoteStatus.Live;
        StatusText = Strings.Get(Status switch
        {
            RemoteStatus.Blank => "status.blank",
            RemoteStatus.End => "status.end",
            _ => "status.live",
        });
        BarStatusText = Strings.Get(Status switch
        {
            RemoteStatus.Blank => "remote.bar.blank",
            RemoteStatus.End => "slide.name.end",
            _ => "remote.bar.live",
        });

        PositionText = $"{position + 1} / {slides.Count}";
        LivePosition = $"{position + 1}/{slides.Count}";
        LiveNumber = hymn.Number.ToString();
        LiveTitle = hymn.Title;
        LiveLine = $"{hymn.Number} · {Name(stop)}";
        SlideTag = Tag(stop);
        NowText = stop.Kind switch
        {
            SlideKind.Title => Strings.Get("remote.card.titleNow"),
            SlideKind.End => Strings.Get("remote.card.endNow"),
            _ => FirstLine(stop),
        };

        NextIsWarning = stop.Kind == SlideKind.End && !Queue.CanContinue && Queue.NextItem is null;
        NextLineIsAccent = stop.Kind == SlideKind.End && !NextIsWarning;
        var upcoming = Queue.UpcomingHymn?.Number;
        if (stop.Kind == SlideKind.End && upcoming is { } goingOn)
        {
            NowText = Strings.Get("remote.card.endNowNext");
            NextText = Strings.Format("remote.card.continueNext", ("n", goingOn));
        }
        else if (stop.Kind == SlideKind.End && Queue.NextItem is { } waiting)
        {
            NextText = Strings.Format("queue.endNext", ("n", waiting.Number));
        }
        else if (stop.Kind == SlideKind.End)
        {
            NextText = Strings.Get("remote.card.endNext");
        }
        else if (position + 1 >= slides.Count)
        {
            NextText = Strings.Get("remote.card.lastSlide");
        }
        else
        {
            var next = slides[position + 1];
            NextText = next.Kind != SlideKind.End ? $"{Lead(next)}  {FirstLine(next)}"
                : Queue.UpcomingHymn is { } then ? Strings.Format("remote.card.endThen", ("n", then.Number))
                : Strings.Get("slide.name.end");
        }

        // The strip again only when it would differ, and then only the segments that changed (D25): a press
        // reaches here once per changed property, and a new list rebuilt every button of the strip on
        // screen (5-8 MB of allocations a press on a long hymn). A segment whose state changed is replaced:
        // a new button, as before, so its colour changes at once (an update in place would fade it over
        // the buttons' 120 ms brush transition). One that only moved or resized keeps its button.
        var stripKey = (slides, position, Status == RemoteStatus.Blank);
        if (!Equals(stripKey, _stripKey))
        {
            var sameSlides = ReferenceEquals(_stripKey.Slides, slides);
            _stripKey = stripKey;
            var strip = Strip(slides, position, Status == RemoteStatus.Blank);
            if (sameSlides && Segments is ObservableCollection<StripSegment> shown && shown.Count == strip.Count)
            {
                for (var i = 0; i < strip.Count; i++)
                {
                    if (shown[i].SameButton(strip[i]))
                    {
                        shown[i].Width = strip[i].Width;
                    }
                    else
                    {
                        shown[i] = strip[i];
                    }
                }
            }
            else
            {
                Segments = new ObservableCollection<StripSegment>(strip);
            }
        }

        UpdateTransport();
    }


    /// <summary>"Strofa 2 + refren", "Refren", "Cont. 1", "Titlu", "Sfârșit".</summary>
    public static string SlideName(SlideStop stop) => Describe(stop, "slide.name.");

    /// <summary>"2.", "Refren", "(Cont. 1)".</summary>
    public static string SlideLead(SlideStop stop) => Lead(stop);

    private static string Name(SlideStop stop) => Describe(stop, "slide.name.");

    /// <summary>"STROFA 2 + REFREN", …</summary>
    private static string Tag(SlideStop stop) => Describe(stop, "slide.tag.");

    private static string Describe(SlideStop stop, string prefix)
    {
        if (stop.Kind == SlideKind.Title)
        {
            return Strings.Get(prefix + "title");
        }

        if (stop.Kind == SlideKind.End)
        {
            return Strings.Get(prefix + "end");
        }

        var first = stop.Sections[0];
        if (first.IsContinuation)
        {
            return Strings.Format(prefix + "cont", ("n", ContinuationNumber(first)));
        }

        if (IsRefrain(first))
        {
            return Strings.Get(prefix + "refrain");
        }

        return stop.Sections.Skip(1).Any(IsRefrain)
            ? Strings.Format(prefix + "stanzaRefrain", ("n", first.VerseNumber))
            : Strings.Format(prefix + "stanza", ("n", first.VerseNumber));
    }

    /// <summary>The N of "(continuare – N)"; 1 when the deck did not number it.</summary>
    private static int ContinuationNumber(Verse verse)
    {
        var digits = new string((verse.Label ?? "").Where(char.IsAsciiDigit).ToArray());
        return int.TryParse(digits, out var n) && n > 0 ? n : 1;
    }

    /// <summary>How the next line starts: "2.", "Refren", "(Cont. 1)".</summary>
    private static string Lead(SlideStop stop)
    {
        if (stop.Kind == SlideKind.Title)
        {
            return Strings.Get("slide.name.title");
        }

        var first = stop.Sections[0];
        if (first.IsContinuation)
        {
            return "(" + Strings.Format("slide.name.cont", ("n", ContinuationNumber(first))) + ")";
        }

        return IsRefrain(first) ? Strings.Get("slide.name.refrain") : $"{first.VerseNumber}.";
    }

    private static string FirstLine(SlideStop stop) =>
        stop.Sections.Count == 0 ? "" : stop.Sections[0].Content.Split('\n')[0].Trim();

    /// <summary>
    /// The strip: one segment per stop. A continuation is a half segment joined to its stanza;
    /// past 18 stops only the current one keeps its label and widens to carry it.
    /// </summary>
    public static IReadOnlyList<StripSegment> Strip(IReadOnlyList<SlideStop> slides, int current, bool blanked)
    {
        var dense = slides.Count > 18;
        var gap = dense ? 2.0 : 3.0;
        var units = slides.Select((s, i) => dense && i == current ? 2.6 : IsContinuationStop(s) ? 0.55 : s.Kind == SlideKind.End ? 0.8 : 1.0).ToList();
        var gaps = slides.Select((s, i) => i == 0 ? 0 : IsContinuationStop(s) ? 1 : gap).ToList();
        var unit = (StripWidth - gaps.Sum()) / units.Sum();

        return slides.Select((stop, i) =>
        {
            var kind = stop.Kind switch
            {
                SlideKind.Title => SegmentKind.Title,
                SlideKind.End => SegmentKind.End,
                _ when IsContinuationStop(stop) => SegmentKind.Continuation,
                _ when IsRefrain(stop.Sections[0]) => SegmentKind.Refrain,
                _ => SegmentKind.Stanza,
            };
            var label = kind switch
            {
                SegmentKind.Title => Strings.Get("remote.strip.title"),
                SegmentKind.Refrain => Strings.Get("remote.strip.refrain"),
                SegmentKind.Stanza => stop.Sections[0].VerseNumber.ToString(),
                _ => "",
            };
            if (dense && i != current)
            {
                label = "";
            }

            var joinsNext = i + 1 < slides.Count && IsContinuationStop(slides[i + 1]);
            return new StripSegment(i, kind, label, units[i] * unit, gaps[i], i == current, i < current, blanked && i == current, kind == SegmentKind.Continuation, joinsNext);
        }).ToList();
    }

    private static bool IsContinuationStop(SlideStop stop) =>
        stop.Kind == SlideKind.Lyrics && stop.Sections.Count > 0 && stop.Sections[0].IsContinuation;

    [RelayCommand]
    private void GoToSlide(StripSegment segment)
    {
        // the slide clicked is on screen now: the card goes back to showing what is on
        IsPreviewing = false;
        Presentation.GoToSlide(segment.Position);
    }

    // ------------------------------------------------------------------ transport

    [ObservableProperty]
    private bool _canGoPrevious;

    [ObservableProperty]
    private bool _canGoNext;

    private void UpdateTransport()
    {
        RaiseNextOffers();
        OnPropertyChanged(nameof(WillContinue));
        OnPropertyChanged(nameof(OffersNext));
        OnPropertyChanged(nameof(NextCloses));
        OnPropertyChanged(nameof(NextIsAccent));
        OnPropertyChanged(nameof(QueueStripIsAccent));
        OnPropertyChanged(nameof(NextTooltip));
        OnPropertyChanged(nameof(PreviousTooltip));
        var open = DisplayIsOpen && Presentation.CurrentHymn is not null;
        CanGoPrevious = open && Presentation.CanGoPrevious;
        CanGoNext = open && Presentation.CanGoNext;
        NextCommand.NotifyCanExecuteChanged();
        PreviousCommand.NotifyCanExecuteChanged();
        ToggleBlankCommand.NotifyCanExecuteChanged();
        CloseDisplayCommand.NotifyCanExecuteChanged();
        FirstSlideCommand.NotifyCanExecuteChanged();
        LastSlideCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanGoNext))]
    private void Next() => Presentation.NextVerse();

    [RelayCommand(CanExecute = nameof(CanGoPrevious))]
    private void Previous() => Presentation.PreviousVerse();

    [RelayCommand(CanExecute = nameof(IsLive))]
    private void ToggleBlank() => Presentation.ToggleBlank();

    [RelayCommand(CanExecute = nameof(IsLive))]
    private void FirstSlide() => Presentation.GoToSlide(0);

    [RelayCommand(CanExecute = nameof(IsLive))]
    private void LastSlide() => Presentation.GoToSlide(Presentation.Slides.Count(s => s.Kind != SlideKind.End) - 1);

    [RelayCommand(CanExecute = nameof(IsLive))]
    private void CloseDisplay()
    {
        Presentation.CloseDisplay();
        _display?.Close();
    }

    // ------------------------------------------------------------------ window options (⋯ menu)

    [ObservableProperty]
    private bool _isAlwaysOnTop;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LockTooltip))]
    private bool _isPositionLocked = true;

    [ObservableProperty]
    private bool _showNumberPad = true;

    partial void OnShowNumberPadChanged(bool value) => RaiseLayout();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowLiveInHeader), nameof(HeaderStartsNext), nameof(HeaderShowsName), nameof(NameSlotFree), nameof(UpdateInName), nameof(UpdateAsIcon))]
    private bool _showCard = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsCompact), nameof(RemoteWidth))]
    private bool _isCollapsed;

    [RelayCommand]
    private void ToggleAlwaysOnTop()
    {
        IsAlwaysOnTop = !IsAlwaysOnTop;
        Settings.AlwaysOnTop = IsAlwaysOnTop;
        SaveSettings();
    }

    [RelayCommand]
    private void ToggleLockPosition()
    {
        IsPositionLocked = !IsPositionLocked;
        Settings.IsLocked = IsPositionLocked;
        SaveSettings();
    }

    [RelayCommand]
    private void ToggleNumberPad()
    {
        ShowNumberPad = !ShowNumberPad;
        Settings.ShowNumberPad = ShowNumberPad;
        SaveSettings();
    }

    [RelayCommand]
    private void ToggleCard()
    {
        ShowCard = !ShowCard;
        Settings.ShowCard = ShowCard;
        SaveSettings();
    }

    [RelayCommand]
    private void ToggleCollapsed() => SetCollapsed(!IsCollapsed);

    public void SetCollapsed(bool collapsed)
    {
        IsCollapsed = collapsed;
        Settings.IsCollapsed = collapsed;
        SaveSettings();
    }

    public string AspectLabel => Presentation.IsAspectRatio43 ? "4:3" : "16:9";

    /// <summary>⋯ › Verifică ecranele (D20): the check drawn on every projector.</summary>
    public bool IsScreenCheck => DisplayHost.ScreenCheck;

    private bool _displayOpenedForCheck;

    /// <summary>
    /// Turns the screen check on or off. On with the display closed, it opens the projectors to show
    /// the test card; off, it closes them again if it opened them and nothing has been shown since.
    /// </summary>
    [RelayCommand]
    private void ToggleScreenCheck()
    {
        DisplayHost.ScreenCheck = !DisplayHost.ScreenCheck;
        if (DisplayHost.ScreenCheck && _display is { IsOpen: false } closed)
        {
            closed.Open();
            _displayOpenedForCheck = true;
        }
        else if (!DisplayHost.ScreenCheck && _displayOpenedForCheck && Presentation.CurrentHymn is null)
        {
            _display?.Close();
        }

        if (!DisplayHost.ScreenCheck)
        {
            _displayOpenedForCheck = false;
        }

        OnPropertyChanged(nameof(IsScreenCheck));
    }

    /// <summary>⋯ › Format: Auto (each screen its own shape, D19), or 16:9 / 4:3 for every screen.</summary>
    public bool AspectAuto => DisplayHost.AspectMode is not ("4:3" or "16:9");

    public bool Aspect169 => DisplayHost.AspectMode == "16:9";

    public bool Aspect43 => DisplayHost.AspectMode == "4:3";

    /// <summary>The first projector's shape (4:3 or not), from the view's screens: for the previews in Auto.</summary>
    public Func<bool?>? ProjectorShape { get; set; }

    /// <summary>Auto | 16:9 | 4:3 in the menu, kept (the settings page offers the same).</summary>
    [RelayCommand]
    private void SetAspect(string aspect)
    {
        Settings.AspectMode = aspect;
        DisplayHost.AspectMode = aspect;
        Presentation.IsAspectRatio43 = aspect switch
        {
            "4:3" => true,
            "16:9" => false,
            _ => ProjectorShape?.Invoke() ?? Presentation.IsAspectRatio43,
        };
        OnPropertyChanged(nameof(AspectLabel));
        OnPropertyChanged(nameof(AspectAuto));
        OnPropertyChanged(nameof(Aspect169));
        OnPropertyChanged(nameof(Aspect43));
        SaveSettings();
    }

    [RelayCommand]
    private void ToggleAspect()
    {
        Presentation.IsAspectRatio43 = !Presentation.IsAspectRatio43;
        OnPropertyChanged(nameof(AspectLabel));
    }

    private async void SaveSettings()
    {
        try
        {
            await _settings.SaveRemoteWidgetSettingsAsync(Settings);
        }
        catch (Exception)
        {
            // Window options are a convenience; failing to remember one must not break the show.
        }
    }

    public void Dispose()
    {
        Presentation.PropertyChanged -= OnPresentationChanged;
        Queue.PropertyChanged -= OnQueueChanged;
        if (_display is not null)
        {
            _display.IsOpenChanged -= RefreshLive;
        }

        _pendingSearch?.Cancel();
        _pendingSearch?.Dispose();
        _data.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>Back to the default corner (unlocking and locking again keeps a moved remote where it is).</summary>
    public void ForgetPosition()
    {
        Settings.PositionX = Settings.PositionY = null;
        SaveSettings();
    }

    /// <summary>Where the remote was moved to: its anchored corner (screen pixels) and which corner that is.</summary>
    public void UpdatePosition(double x, double y, bool anchorRight = true, bool anchorBottom = true)
    {
        if (!Settings.IsLocked)
        {
            Settings.PositionX = x;
            Settings.PositionY = y;
            Settings.AnchorRight = anchorRight;
            Settings.AnchorBottom = anchorBottom;
            SaveSettings();
        }
    }
}

/// <summary>A hymn book in the picker.</summary>
public sealed partial class BookItem : ObservableObject
{
    public BookItem(HymnBook book)
    {
        Slug = book.Slug;

        Count = book.Count;
        HighestNumber = book.HighestNumber;
        _dbName = book.Name;
    }

    private readonly string _dbName;

    public string Slug { get; }

    /// <summary>"Imnuri creștine".</summary>
    public string Name => Strings.Get("app.book." + Slug) is var full && full != "app.book." + Slug ? full : _dbName;

    /// <summary>"Creștine": the chip's label.</summary>
    public string ShortName => Strings.Get("remote.book." + Slug) is var s && s != "remote.book." + Slug ? s : _dbName;

    /// <summary>The language changed.</summary>
    public void Reword()
    {
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(ShortName));
    }

    /// <summary>Under the pointer or the arrow keys in the book overlay.</summary>
    [ObservableProperty]
    private bool _isHighlighted;

    public int Count { get; }

    public int HighestNumber { get; }

    /// <summary>Creștine stays neutral; the other books have a colour (SPEC §2).</summary>
    public bool HasTone => Slug != "crestine";

    [ObservableProperty]
    private bool _isCurrent;
}

/// <summary>A line of the results list: a section header or a hymn.</summary>
public abstract class ResultItem : ObservableObject;

public sealed class ResultHeader(string label, int count) : ResultItem
{
    public string Label { get; } = label;

    public string Count { get; } = "· " + count;
}

/// <param name="LineParts">For a lyrics hit: the matching line, cut where it matched.</param>
/// <param name="Caption">The line's section: "1.", "Refren".</param>
public sealed partial class ResultRow(int hymnId, int number, string categorySlug, IReadOnlyList<TextPart> titleParts, IReadOnlyList<TextPart>? lineParts, string? caption) : ResultItem
{
    public int HymnId { get; } = hymnId;

    public int Number { get; } = number;

    public string CategorySlug { get; } = categorySlug;

    public IReadOnlyList<TextPart> TitleParts { get; } = titleParts;

    public IReadOnlyList<TextPart>? LineParts { get; } = lineParts;

    public string? Caption { get; } = caption;

    public bool IsLyrics => LineParts is not null;

    /// <summary>For a lyrics hit, the line as written: the main window previews the slide that holds it.</summary>
    public string? MatchedLine { get; init; }

    [ObservableProperty]
    private bool _isSelected;
}

public enum SegmentKind
{
    Title,
    Stanza,
    Refrain,
    Continuation,
    End,
}

/// <param name="Position">The stop it stands for (<see cref="MainWindowViewModel.GoToSlide"/>).</param>
/// <param name="Gap">The space before it: 1 px when it continues the segment before.</param>
/// <param name="JoinsNext">The next segment continues this one: square right corners.</param>
public sealed partial class StripSegment(int position, SegmentKind kind, string label, double width, double gap, bool isCurrent, bool isPast, bool isBlanked, bool joinsPrevious, bool joinsNext) : ObservableObject
{
    public int Position { get; } = position;

    public SegmentKind Kind { get; } = kind;

    public string Label { get; } = label;

    /// <summary>
    /// The one thing that changes on a segment that stays (D25): a dense strip's widths all shift when the
    /// current stop's share does. A width has no transition, so it changes at once, as before.
    /// </summary>
    [ObservableProperty]
    private double _width = width;

    public double Gap { get; } = gap;

    public bool IsCurrent { get; } = isCurrent;

    public bool IsPast { get; } = isPast;

    public bool IsBlanked { get; } = isBlanked;

    public bool JoinsPrevious { get; } = joinsPrevious;

    public bool JoinsNext { get; } = joinsNext;

    public bool IsEnd => Kind == SegmentKind.End;

    public bool IsDot => Kind == SegmentKind.Continuation && !IsCurrent;

    /// <summary>Everything but the width is the same: the button on screen can stay.</summary>
    public bool SameButton(StripSegment other) =>
        Position == other.Position && Kind == other.Kind && Label == other.Label && Gap == other.Gap
        && IsCurrent == other.IsCurrent && IsPast == other.IsPast && IsBlanked == other.IsBlanked
        && JoinsPrevious == other.JoinsPrevious && JoinsNext == other.JoinsNext;
}
