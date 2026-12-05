using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SDAHymns.Core.Data.Models;
using SDAHymns.Core.Services;
using SDAHymns.Core.Services.Search;
using SDAHymns.Desktop.Localization;
using SDAHymns.Desktop.Services;

namespace SDAHymns.Desktop.ViewModels;

public enum ShellTab
{
    Library,
    Settings,
}

/// <summary>What the library's middle column lists.</summary>
public enum LibraryView
{
    Book,
    Favorites,
    History,
    Queue,
}

public enum ResultFilter
{
    All,
    Titles,
    Lyrics,
}

/// <summary>
/// The main window (design SPEC §7): the library, a preview stage that never touches the
/// projector, the live controls in the title bar, and the settings. The live show, the queue
/// and the display are the app's one show, shared with the remote (D10).
/// </summary>
public partial class AppShellViewModel : ViewModelBase
{
    private readonly IHymnDisplayService _hymns;
    private readonly ISearchService _search;
    private readonly IDisplayHost? _display;
    private readonly SettingsViewModel? _settingsPage;
    private readonly IQueueStore? _queues;
    private readonly SemaphoreSlim _data = new(1, 1);
    private CancellationTokenSource? _pendingSearch;
    private int _ticket;

    public AppShellViewModel(
        IHymnDisplayService hymns,
        ISearchService search,
        MainWindowViewModel live,
        ShowQueue queue,
        IDisplayHost? display = null,
        SettingsViewModel? settings = null,
        UpdateNotice? update = null,
        IQueueStore? queues = null,
        PlayHistory? history = null)
    {
        _queues = queues;
        PlayHistory = history;
        Strings.LanguageChanged += OnLanguageChanged;
        if (settings is not null)
        {
            settings.PageChanging += Remember;
        }
        Update = update;
        _settingsPage = settings;

        // The format is one choice for the whole app (D19): the remote's menu, this title bar and the
        // settings page all show whichever was chosen last.
        Services.DisplayHost.AspectModeChanged += () =>
        {
            OnPropertyChanged(nameof(AspectAuto));
            OnPropertyChanged(nameof(Aspect169));
            OnPropertyChanged(nameof(Aspect43));
            OnPropertyChanged(nameof(IsFourByThree));
            OnPropertyChanged(nameof(StageAspect));
        };
        _hymns = hymns;
        _search = search;
        _display = display;
        Live = live;
        Queue = queue;
        Queue.Undoable += ShowUndoToast;
        Live.PropertyChanged += OnLiveChanged;
        Queue.PropertyChanged += (_, e) =>
        {
            OnPropertyChanged(nameof(QueueNextText));
            OnPropertyChanged(nameof(StartIsPrimary));
            if (e.PropertyName == nameof(ShowQueue.AutoContinue))
            {
                // The remote's switch and this one are the same switch (D15).
                OnPropertyChanged(nameof(AutoContinue));
            }

            if (e.PropertyName == nameof(ShowQueue.HasItems))
            {
                _ = LoadKeptQueuesAsync();
            }

            if (e.PropertyName == nameof(ShowQueue.Count))
            {
                // the list's header ("Coadă 3 imnuri") follows the queue (it stayed at the old count after Golește)
                OnPropertyChanged(nameof(ListCount));
            }
        };
        if (_display is not null)
        {
            _display.IsOpenChanged += RefreshLive;
        }

        RefreshLive();
    }

    /// <summary>A downloaded update, when there is one.</summary>
    public UpdateNotice? Update { get; }

    /// <summary>The show on the projector.</summary>
    public MainWindowViewModel Live { get; }

    public ShowQueue Queue { get; }

    public async Task InitializeAsync()
    {
        var books = await Data(_hymns.GetBooksAsync);
        Books.Clear();
        foreach (var book in books.Where(b => b.Count > 0))
        {
            Books.Add(new BookItem(book));
        }

        await RefreshRecentAsync();
        Book = Books.FirstOrDefault();
        if (_settingsPage is not null)
        {
            await _settingsPage.InitializeAsync();
            IsSidebarCollapsed = _settingsPage.Prefs.SidebarCollapsed;
            IsListCollapsed = _settingsPage.Prefs.ListCollapsed;
        }

        await LoadKeptQueuesAsync();
    }

    private async Task<T> Data<T>(Func<Task<T>> query)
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

    // ------------------------------------------------------------------ tabs

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLibrary), nameof(IsSettings))]
    private ShellTab _tab = ShellTab.Library;

    public bool IsLibrary => Tab == ShellTab.Library;

    public bool IsSettings => Tab == ShellTab.Settings;

    [RelayCommand]
    private void ShowLibrary()
    {
        Remember();
        Tab = ShellTab.Library;
    }

    /// <summary>The gear: opens the settings, or goes back to where you were.</summary>
    [RelayCommand]
    private void ShowSettings()
    {
        if (IsSettings)
        {
            GoBack();
            return;
        }

        Remember();
        Tab = ShellTab.Settings;
    }

    // ------------------------------------------------------------------ back / forward (mouse side buttons, Alt ← →)

    /// <summary>Where the window was: the tab, the list's view and book, the settings page.</summary>
    private sealed record Place(ShellTab Tab, LibraryView View, string? Book, string? Page);

    private readonly List<Place> _back = [];
    private readonly List<Place> _forward = [];
    private bool _travelling;

    private Place Here() => new(Tab, View, Book?.Slug, _settingsPage?.Page);

    /// <summary>Called before every move: the place we leave goes on the back stack.</summary>
    private void Remember()
    {
        if (_travelling)
        {
            return;
        }

        var here = Here();
        if (_back.Count == 0 || _back[^1] != here)
        {
            _back.Add(here);
        }

        _forward.Clear();
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(CanGoForward));
    }

    public bool CanGoBack => _back.Count > 0;

    public bool CanGoForward => _forward.Count > 0;

    [RelayCommand]
    public void GoBack() => Travel(_back, _forward);

    [RelayCommand]
    public void GoForward() => Travel(_forward, _back);

    private void Travel(List<Place> from, List<Place> to)
    {
        if (from.Count == 0)
        {
            return;
        }

        var place = from[^1];
        from.RemoveAt(from.Count - 1);
        to.Add(Here());
        _travelling = true;
        try
        {
            Tab = place.Tab;
            if (_settingsPage is not null && place.Page is not null)
            {
                _settingsPage.Page = place.Page;
            }

            if (place.View == LibraryView.Book && Books.FirstOrDefault(b => b.Slug == place.Book) is { } book)
            {
                ShowBook(book);
            }
            else if (place.View != View)
            {
                View = place.View;
                _ = LoadListAsync();
            }
        }
        finally
        {
            _travelling = false;
        }

        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(CanGoForward));
    }

    /// <summary>The settings page is about to change: a step Back can return from.</summary>
    public void SettingsPageChanging() => Remember();

    // ------------------------------------------------------------------ collapsible panels

    /// <summary>The sidebar folds to a rail of icons.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SidebarWidth))]
    private bool _isSidebarCollapsed;

    public double SidebarWidth => IsSidebarCollapsed ? 56 : 232;

    /// <summary>The list folds away, and the stage takes the room.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ListWidth))]
    private bool _isListCollapsed;

    public double ListWidth => IsListCollapsed ? 0 : 368;

    [RelayCommand]
    private void ToggleSidebar()
    {
        IsSidebarCollapsed = !IsSidebarCollapsed;
        if (_settingsPage is not null)
        {
            _settingsPage.Prefs.SidebarCollapsed = IsSidebarCollapsed;
            _settingsPage.SavePrefs();
        }
    }

    [RelayCommand]
    private void ToggleList()
    {
        IsListCollapsed = !IsListCollapsed;
        if (_settingsPage is not null)
        {
            _settingsPage.Prefs.ListCollapsed = IsListCollapsed;
            _settingsPage.SavePrefs();
        }
    }

    // ------------------------------------------------------------------ sidebar

    public ObservableCollection<BookItem> Books { get; } = [];

    [ObservableProperty]
    private BookItem? _book;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBookView), nameof(IsFavoritesView), nameof(IsHistoryView), nameof(IsQueueView),
        nameof(IsSearching), nameof(SearchWatermark), nameof(ShowsHymnList), nameof(HistoryIsEmpty))]
    private LibraryView _view = LibraryView.Book;

    public bool IsBookView => View == LibraryView.Book;

    public bool IsFavoritesView => View == LibraryView.Favorites;

    public bool IsHistoryView => View == LibraryView.History;

    /// <summary>A book or the favourites: the plain hymn list (not the history, the queue or search results).</summary>
    public bool ShowsHymnList => !IsSearching && !IsQueueView && !IsHistoryView;

    public bool IsQueueView => View == LibraryView.Queue;

    /// <summary>RECENTE: the last five hymns opened; Ctrl 1–5 previews them.</summary>
    public ObservableCollection<HymnRow> Recent { get; } = [];

    public bool HasRecent => Recent.Count > 0;

    [ObservableProperty]
    private int _favoriteCount;

    partial void OnBookChanged(BookItem? value)
    {
        if (value is not null)
        {
            ShowBook(value);
        }
    }

    partial void OnViewChanged(LibraryView value) => MarkBooks();

    /// <summary>A book is highlighted only while its hymns are the list.</summary>
    private void MarkBooks()
    {
        foreach (var book in Books)
        {
            book.IsCurrent = View == LibraryView.Book && book == Book;
        }
    }

    private void ShowBook(BookItem book)
    {
        if (Book != book)
        {
            Book = book;   // comes back here through OnBookChanged
            return;
        }

        var changed = View != LibraryView.Book;
        View = LibraryView.Book;
        MarkBooks();
        if (changed || Hymns.Count == 0 || Hymns[0].CategorySlug != book.Slug)
        {
            Query = "";
            _ = LoadListAsync();
        }
    }

    [RelayCommand]
    private void SelectBook(BookItem book)
    {
        Remember();
        Tab = ShellTab.Library;
        ShowBook(book);

        // A book chosen with the hymn list folded away (the same book included) unfolds the list.
        if (IsListCollapsed)
        {
            ToggleList();
        }
    }

    [RelayCommand]
    private async Task ShowFavoritesAsync()
    {
        Remember();
        Tab = ShellTab.Library;
        View = LibraryView.Favorites;
        Query = "";
        await LoadListAsync();
    }

    [RelayCommand]
    private async Task ShowHistoryAsync()
    {
        Remember();
        Tab = ShellTab.Library;
        View = LibraryView.History;
        Query = "";
        await LoadListAsync();
    }

    [RelayCommand]
    private void ShowQueueView()
    {
        Remember();
        Tab = ShellTab.Library;
        View = LibraryView.Queue;
        _ = LoadKeptQueuesAsync();
        Query = "";
        OnPropertyChanged(nameof(ListTitle));
        OnPropertyChanged(nameof(ListCount));
    }

    private async Task RefreshRecentAsync()
    {
        var recent = await Data(() => _search.GetRecentHymnsAsync(5));
        var favorites = await Data(_search.GetFavoriteHymnsAsync);
        FavoriteCount = favorites.Count;
        Recent.Clear();
        var shortcut = 1;
        foreach (var hymn in recent)
        {
            Recent.Add(new HymnRow(hymn.Id, hymn.Number, hymn.Title, hymn.Category?.Slug ?? Book?.Slug ?? "crestine", (shortcut++).ToString(CultureInfo.InvariantCulture), hymn.IsFavorite));
        }

        OnPropertyChanged(nameof(HasRecent));
        MarkLive();
    }

    // ------------------------------------------------------------------ the list

    /// <summary>The book's hymns, the favourites or the history.</summary>
    public ObservableCollection<HymnRow> Hymns { get; } = [];

    public string ListTitle => View switch
    {
        LibraryView.Favorites => Strings.Get("app.side.favourites"),
        LibraryView.History => Strings.Get("app.side.history"),
        LibraryView.Queue => Strings.Get("queue.name"),
        _ => Book is null ? "" : Strings.Get("app.book." + Book.Slug),
    };

    public string ListCount => View switch
    {
        LibraryView.Queue => Strings.Count("count.hymns", Queue.Count),
        LibraryView.History => Strings.Get("history.sub"),
        _ => Strings.Count("count.hymns", Hymns.Count),
    };

    private async Task LoadListAsync()
    {
        var ticket = ++_ticket;
        List<HymnRow> rows;
        if (View == LibraryView.Book && Book is { } book)
        {
            var list = await Data(() => _hymns.GetHymnListAsync(book.Slug));
            rows = list.Select(h => new HymnRow(h.Id, h.Number, h.Title, h.CategorySlug, Meta(h.Stanzas, h.HasRefrain), h.IsFavorite)).ToList();
        }
        else if (View == LibraryView.Favorites)
        {
            var list = await Data(_search.GetFavoriteHymnsAsync);
            rows = list.Select(h => new HymnRow(h.Id, h.Number, h.Title, h.Category?.Slug ?? "crestine", BookShort(h.Category?.Slug), true)).ToList();
        }
        else if (View == LibraryView.History)
        {
            // Istoric has its own list, grouped by service (D31).
            rows = [];
            await LoadHistoryAsync();
        }
        else
        {
            rows = [];
        }

        if (ticket != _ticket)
        {
            return;
        }

        Hymns.Clear();
        foreach (var row in rows)
        {
            Hymns.Add(row);
        }

        MarkLive();
        OnPropertyChanged(nameof(ListTitle));
        OnPropertyChanged(nameof(ListCount));
    }

    private string BookShort(string? slug) => Books.FirstOrDefault(b => b.Slug == slug)?.ShortName ?? "";

    /// <summary>"3", "3 + R".</summary>
    private static string Meta(int stanzas, bool refrain) => refrain ? $"{stanzas} + R" : stanzas.ToString(CultureInfo.CurrentCulture);

    // ------------------------------------------------------------------ search

    [ObservableProperty]
    private string _query = "";

    /// <summary>A query searches the books, except in Istoric, where it filters the history (D31).</summary>
    public bool IsSearching => !IsHistoryView && !string.IsNullOrWhiteSpace(Query);

    public string SearchWatermark => Strings.Get(IsHistoryView ? "history.search" : "app.search.placeholder");

    // ------------------------------------------------------------------ the queue's undo (D32)

    /// <summary>"Coada a fost golită": the calm toast at the bottom right, 8 s, with Anulează · Ctrl Z.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUndoToast))]
    private string? _undoToast;

    public bool HasUndoToast => UndoToast is not null;

    private int _toastTicket;

    private async void ShowUndoToast(string? what)
    {
        UndoToast = what;
        if (what is null)
        {
            return;
        }

        var ticket = ++_toastTicket;
        await Task.Delay(TimeSpan.FromSeconds(8));
        if (ticket == _toastTicket)
        {
            UndoToast = null;
        }
    }

    [RelayCommand]
    private void UndoQueue()
    {
        Queue.Undo();
        UndoToast = null;
    }

    // ------------------------------------------------------------------ Istoric (D31)

    /// <summary>Loads the history; set by the app (tests run without it).</summary>
    public PlayHistory? PlayHistory { get; set; }

    private IReadOnlyList<PlayedService> _played = [];

    /// <summary>The history as rows: a header per service, its hymns under it.</summary>
    public ObservableCollection<HistoryItem> HistoryItems { get; } = [];

    public bool HistoryIsEmpty => IsHistoryView && HistoryItems.Count == 0;

    private async Task LoadHistoryAsync()
    {
        if (PlayHistory is { } history)
        {
            _played = await history.LoadAsync();
        }

        FillHistory();
    }

    private void FillHistory()
    {
        HistoryItems.Clear();
        foreach (var item in HistoryList.Build(_played, Query, DateTime.Now))
        {
            HistoryItems.Add(item);
        }

        MarkLive();
        OnPropertyChanged(nameof(HistoryIsEmpty));
    }

    /// <summary>A hymn went on or off the screen: the history has a new row or a duration (after its write).</summary>
    private async Task RefreshHistoryLaterAsync()
    {
        await Task.Delay(400);
        if (IsHistoryView)
        {
            await LoadHistoryAsync();
        }
    }

    /// <summary>▶ on a history row: that hymn, on screen now.</summary>
    [RelayCommand]
    private async Task ShowPlayedAsync(HistoryRow row)
    {
        await StageAsync(row.Row.HymnId, row.Number, row.Row.CategorySlug, null);
        if (ShowOnScreenCommand.CanExecute(null))
        {
            await ShowOnScreenAsync();
        }
    }

    /// <summary>+ on a history row: that hymn, at the end of the queue.</summary>
    [RelayCommand]
    private async Task QueuePlayedAsync(HistoryRow row)
    {
        if (await Data(() => _hymns.GetHymnByNumberAsync(row.Number, row.Row.CategorySlug)) is { } hymn)
        {
            Queue.Add(hymn);
        }
    }

    /// <summary>A service's ⋯ › Pune slujba în coadă: its hymns, in the order they were sung.</summary>
    [RelayCommand]
    private async Task QueueServiceAsync(HistoryHeader header)
    {
        foreach (var played in header.Service.Hymns)
        {
            if (await Data(() => _hymns.GetHymnByNumberAsync(played.Number, played.Book)) is { } hymn)
            {
                Queue.Add(hymn);
            }
        }
    }

    public ObservableCollection<ResultItem> Results { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAllFilter), nameof(IsTitlesFilter), nameof(IsLyricsFilter))]
    private ResultFilter _filter = ResultFilter.All;

    public bool IsAllFilter => Filter == ResultFilter.All;

    public bool IsTitlesFilter => Filter == ResultFilter.Titles;

    public bool IsLyricsFilter => Filter == ResultFilter.Lyrics;

    [ObservableProperty]
    private string _resultCountText = "";

    private SearchResults _lastResults = SearchResults.Empty;

    partial void OnQueryChanged(string value)
    {
        OnPropertyChanged(nameof(IsSearching));
        OnPropertyChanged(nameof(ShowsHymnList));
        if (IsHistoryView)
        {
            FillHistory();
            return;
        }

        _ = SearchAsync();
    }

    partial void OnFilterChanged(ResultFilter value) => FillResults();

    [RelayCommand]
    private void SetFilter(ResultFilter filter) => Filter = filter;

    private async Task SearchAsync()
    {
        var ticket = ++_ticket;
        _pendingSearch?.Cancel();
        if (!IsSearching)
        {
            Results.Clear();
            await LoadListAsync();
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

        var query = Query;
        // A number is a hymn of this book; words search the book's titles and lyrics.
        var found = await Data(() => _search.SearchAsync(query, Book?.Slug));
        if (ticket != _ticket)
        {
            return;
        }

        _lastResults = found;
        FillResults();
    }

    /// <summary>Searches wait this long after the last key.</summary>
    public TimeSpan SearchDelay { get; set; } = TimeSpan.FromMilliseconds(120);

    private void FillResults()
    {
        var query = Query;
        Results.Clear();
        var count = 0;
        var titles = _lastResults.ByNumber.Concat(_lastResults.Titles).ToList();
        if (Filter != ResultFilter.Lyrics && titles.Count > 0)
        {
            Results.Add(new ResultHeader(Strings.Get("remote.section.titles"), titles.Count));
            foreach (var hit in titles)
            {
                Results.Add(new ResultRow(hit.HymnId, hit.Number, hit.CategorySlug, RemoteWidgetViewModel.Parts(hit.Title, query), null, null));
                count++;
            }
        }

        if (Filter != ResultFilter.Titles && _lastResults.Lyrics.Count > 0)
        {
            Results.Add(new ResultHeader(Strings.Get("remote.section.lyrics"), _lastResults.Lyrics.Count));
            foreach (var hit in _lastResults.Lyrics)
            {
                Results.Add(new ResultRow(hit.HymnId, hit.Number, hit.CategorySlug, [new Controls.TextPart(hit.Title, false)], RemoteWidgetViewModel.Parts(hit.Line, query), hit.Caption)
                {
                    MatchedLine = hit.Line,
                });
                count++;
            }
        }

        ResultCountText = Strings.Count("count.results", count);
    }

    // ------------------------------------------------------------------ selecting = previewing

    /// <summary>The hymn on the stage: previewed, or live when it is the one on screen.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPreview))]
    private Hymn? _stageHymn;

    public bool HasPreview => StageHymn is not null;

    [ObservableProperty]
    private SlidePreview? _preview;

    /// <summary>The thumbnails: one per stop of the stage's hymn.</summary>
    public ObservableCollection<Thumbnail> Thumbnails { get; } = [];

    /// <summary>The stage shows the live show: the staged hymn is the one on screen.</summary>
    public bool StageIsLive => StageHymn is not null && IsLive && Live.CurrentHymn?.Id == StageHymn.Id;

    /// <summary>What the stage's slide view draws: the live show, or the preview.</summary>
    public ISlideSource? StageSource => StageIsLive ? Live : Preview;

    /// <summary>The preview frame's shape: the projector's (width ÷ height of the slide being shown).</summary>
    public double StageAspect => StageSource is { DisplayHeight: > 0 } source ? source.DisplayWidth / source.DisplayHeight : 16.0 / 9;

    public int StagePosition => StageIsLive ? Live.SlidePosition : Preview?.Position ?? 0;

    public int StageCount => StageIsLive ? Live.Slides.Count : Preview?.Slides.Count ?? 0;

    /// <summary>"Strofa 2 + refren".</summary>
    public string StageSlideName
    {
        get
        {
            var slides = StageIsLive ? Live.Slides : Preview?.Slides ?? [];
            return slides.Count == 0 ? "" : RemoteWidgetViewModel.SlideName(slides[Math.Clamp(StagePosition, 0, slides.Count - 1)]);
        }
    }

    /// <summary>"3 din 7".</summary>
    public string StageCounter => StageCount == 0 ? "" : Strings.Format("slide.position", ("i", StagePosition + 1), ("n", StageCount));

    /// <summary>"Imnuri creștine · 5 strofe + refren · 5 slide-uri".</summary>
    [ObservableProperty]
    private string _stageMeta = "";

    [RelayCommand]
    private Task Select(HymnRow row) => StageAsync(row.HymnId, row.Number, row.CategorySlug, null);

    /// <summary>The title bar's live hymn, clicked: it opens in the preview, at the slide on screen.</summary>
    [RelayCommand]
    private async Task PreviewLiveAsync()
    {
        if (Live.CurrentHymn is not { } hymn)
        {
            return;
        }

        Remember();
        Tab = ShellTab.Library;
        await StageAsync(hymn.Id, hymn.Number, hymn.Category?.Slug ?? Live.SelectedCategory ?? Book?.Slug ?? "crestine", null, Live.SlidePosition);
    }

    [RelayCommand]
    private Task SelectResult(ResultRow row)
    {
        foreach (var other in Results.OfType<ResultRow>())
        {
            other.IsSelected = other == row;
        }

        return StageAsync(row.HymnId, row.Number, row.CategorySlug, row.MatchedLine);
    }

    /// <summary>Ctrl 1–5: previews a recent hymn; Enter then shows it.</summary>
    public Task PreviewRecentAsync(int index) =>
        index >= 0 && index < Recent.Count ? Select(Recent[index]) : Task.CompletedTask;

    private async Task StageAsync(int hymnId, int number, string slug, string? matchedLine, int? atSlide = null)
    {
        foreach (var row in Hymns.Concat(Recent))
        {
            row.IsSelected = row.HymnId == hymnId;
        }

        var hymn = await Data(() => _hymns.GetHymnByNumberAsync(number, slug));
        if (hymn is null)
        {
            return;
        }

        var verses = hymn.Verses.OrderBy(v => v.DisplayOrder).ToList();
        var plan = SlidePlan.Build(verses, Live.ActiveProfile);
        // A lyrics hit previews the slide that matched.
        var start = atSlide is { } at && at >= 0 && at < plan.Count ? at
            : matchedLine is null ? 0 : Math.Max(0, plan.FindIndex(s => s.Sections.Any(v => v.Content.Contains(matchedLine, StringComparison.Ordinal))));

        StageHymn = hymn;
        Preview = new SlidePreview(hymn, verses, Live.ActiveProfile, Live.IsAspectRatio43, start);
        var stanzas = verses.Where(v => v.VerseNumber > 0 && !(v.Label?.StartsWith("Refren", StringComparison.OrdinalIgnoreCase) ?? false)).Select(v => v.VerseNumber).Distinct().Count();
        var refrain = verses.Any(v => v.Label?.StartsWith("Refren", StringComparison.OrdinalIgnoreCase) ?? false);
        StageMeta = string.Join(" · ",
            Strings.Get("app.book." + slug),
            Strings.Stanzas(stanzas) + (refrain ? " " + Strings.Get("hymn.plusRefrain") : ""),
            Strings.Count("count.slides", plan.Count(s => s.Kind == SlideKind.Lyrics)));
        RebuildThumbnails();
        RaiseStage();
    }

    private void RebuildThumbnails()
    {
        Thumbnails.Clear();
        if (StageHymn is null || Preview is null)
        {
            return;
        }

        var slides = Preview.Slides;
        for (var i = 0; i < slides.Count; i++)
        {
            if (slides[i].Kind == SlideKind.End)
            {
                continue;
            }

            var label = slides[i].Kind == SlideKind.Title ? Strings.Get("slide.name.title") : RemoteWidgetViewModel.SlideLead(slides[i]);
            Thumbnails.Add(new Thumbnail(i, label, new SlidePreview(StageHymn, Preview.Verses, Live.ActiveProfile, Live.IsAspectRatio43, i)));
        }

        MarkThumbnails();
    }

    private void MarkThumbnails()
    {
        foreach (var thumb in Thumbnails)
        {
            thumb.IsCurrent = thumb.Position == StagePosition;
            thumb.IsLive = StageIsLive && thumb.Position == Live.SlidePosition;
        }
    }

    private void RaiseStage()
    {
        OnPropertyChanged(nameof(StageIsLive));
        OnPropertyChanged(nameof(StageSource));
        OnPropertyChanged(nameof(StageAspect));
        OnPropertyChanged(nameof(StagePosition));
        OnPropertyChanged(nameof(StageCount));
        OnPropertyChanged(nameof(StageSlideName));
        OnPropertyChanged(nameof(StageCounter));
        StagePreviousCommand.NotifyCanExecuteChanged();
        StageNextCommand.NotifyCanExecuteChanged();
        ShowOnScreenCommand.NotifyCanExecuteChanged();
        AddToQueueCommand.NotifyCanExecuteChanged();
        ToggleFavoriteCommand.NotifyCanExecuteChanged();
        MarkThumbnails();
    }

    /// <summary>Anterior / Următorul under the stage: the live show when the stage is live, else the preview.</summary>
    [RelayCommand(CanExecute = nameof(CanStagePrevious))]
    private void StagePrevious()
    {
        if (StageIsLive)
        {
            Live.PreviousVerse();
        }
        else if (Preview is not null)
        {
            Preview.Position--;
        }

        RaiseStage();
    }

    private bool CanStagePrevious() => StageIsLive ? Live.CanGoPrevious : Preview is { Position: > 0 };

    [RelayCommand(CanExecute = nameof(CanStageNext))]
    private void StageNext()
    {
        if (StageIsLive)
        {
            Live.NextVerse();
        }
        else if (Preview is not null)
        {
            Preview.Position++;
        }

        RaiseStage();
    }

    private bool CanStageNext() => StageIsLive ? Live.CanGoNext : Preview is { } p && p.Position < p.Slides.Count - 1;

    [RelayCommand]
    private void GoToThumbnail(Thumbnail thumb)
    {
        if (StageIsLive)
        {
            Live.GoToSlide(thumb.Position);
        }
        else if (Preview is not null)
        {
            Preview.Position = thumb.Position;
        }

        RaiseStage();
    }

    // ------------------------------------------------------------------ to the projector

    /// <summary>Afișează pe ecran (Enter): the staged hymn goes up, on the slide the preview shows.</summary>
    [RelayCommand(CanExecute = nameof(CanShowOnScreen))]
    private async Task ShowOnScreenAsync()
    {
        if (StageHymn is not { } hymn || Preview is null)
        {
            return;
        }

        var position = Preview.Position;
        await Queue.ShowAsync(hymn);
        if (position > 0)
        {
            Live.GoToSlide(position);
        }

        _display?.Open();
        await Data(async () =>
        {
            await _search.AddToRecentAsync(hymn.Id);
            return true;
        });
        await RefreshRecentAsync();
        RaiseStage();
    }

    private bool CanShowOnScreen() => StageHymn is not null && !StageIsLive;

    [RelayCommand(CanExecute = nameof(HasPreview))]
    private void AddToQueue()
    {
        if (StageHymn is { } hymn)
        {
            Queue.Add(hymn);
        }
    }

    [RelayCommand(CanExecute = nameof(HasPreview))]
    private async Task ToggleFavoriteAsync()
    {
        if (StageHymn is not { } hymn)
        {
            return;
        }

        await Data(async () =>
        {
            await _search.ToggleFavoriteAsync(hymn.Id);
            return true;
        });
        hymn.IsFavorite = !hymn.IsFavorite;
        OnPropertyChanged(nameof(StageIsFavorite));
        foreach (var row in Hymns.Concat(Recent).Where(r => r.HymnId == hymn.Id))
        {
            row.IsFavorite = hymn.IsFavorite;
        }

        FavoriteCount += hymn.IsFavorite ? 1 : -1;
    }

    public bool StageIsFavorite => StageHymn?.IsFavorite == true;

    partial void OnStageHymnChanged(Hymn? value) => OnPropertyChanged(nameof(StageIsFavorite));

    // ------------------------------------------------------------------ the queue and the kept queues (D7)

    /// <summary>ISTORIC: every queue, kept by itself and named by its day and time.</summary>
    public ObservableCollection<KeptQueue> History { get; } = [];

    /// <summary>SALVATE: the queues given a name.</summary>
    public ObservableCollection<KeptQueue> Saved { get; } = [];

    public bool HasHistory => History.Count > 0;

    public bool HasSaved => Saved.Count > 0;

    private async Task LoadKeptQueuesAsync()
    {
        if (_queues is null)
        {
            return;
        }

        var history = await Data(() => _queues.ListAsync(automatic: true));
        var saved = await Data(() => _queues.ListAsync(automatic: false));
        Fill(History, history.Where(q => q.Id != Queue.PlanId));
        Fill(Saved, saved);
        OnPropertyChanged(nameof(HasHistory));
        OnPropertyChanged(nameof(HasSaved));

        static void Fill(ObservableCollection<KeptQueue> list, IEnumerable<QueueSummary> rows)
        {
            list.Clear();
            foreach (var row in rows)
            {
                list.Add(new KeptQueue(row));
            }
        }
    }

    /// <summary>Încarcă: the kept queue becomes the queue (the current one is already in ISTORIC).</summary>
    [RelayCommand]
    private async Task LoadKeptAsync(KeptQueue kept)
    {
        await Queue.LoadAsync(kept.Id, append: false);
        await LoadKeptQueuesAsync();
    }

    /// <summary>Adaugă la coada de acum.</summary>
    [RelayCommand]
    private async Task AppendKeptAsync(KeptQueue kept)
    {
        await Queue.LoadAsync(kept.Id, append: true);
        await LoadKeptQueuesAsync();
    }

    /// <summary>Redenumește…: typed in place; a name moves the queue to SALVATE.</summary>
    [RelayCommand]
    private void StartRename(KeptQueue kept)
    {
        foreach (var other in History.Concat(Saved))
        {
            other.IsRenaming = false;
        }

        kept.EditName = kept.Name;
        kept.IsRenaming = true;
    }

    [RelayCommand]
    private async Task CommitRenameAsync(KeptQueue kept)
    {
        kept.IsRenaming = false;
        if (_queues is null || string.IsNullOrWhiteSpace(kept.EditName) || kept.EditName.Trim() == kept.Name)
        {
            return;
        }

        await Data(async () =>
        {
            await _queues.RenameAsync(kept.Id, kept.EditName);
            return true;
        });
        await LoadKeptQueuesAsync();
    }

    [RelayCommand]
    private void CancelRename(KeptQueue kept) => kept.IsRenaming = false;

    [RelayCommand]
    private async Task DeleteKeptAsync(KeptQueue kept)
    {
        if (_queues is null)
        {
            return;
        }

        await Data(async () =>
        {
            await _queues.DeleteAsync(kept.Id);
            return true;
        });
        await LoadKeptQueuesAsync();
    }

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
    private void RemoveQueued(QueueItem item) => Queue.Remove(item);

    [RelayCommand]
    private void MoveQueuedUp(QueueItem item) => Queue.Move(item, -1);

    [RelayCommand]
    private void MoveQueuedDown(QueueItem item) => Queue.Move(item, 1);

    [RelayCommand]
    private async Task ClearQueueAsync()
    {
        await Queue.ClearAsync();
        await LoadKeptQueuesAsync();
    }

    /// <summary>Continuă cu următorul imn: the queue's one switch, shared with the remote and Setări.</summary>
    public bool AutoContinue
    {
        get => Queue.AutoContinue;
        set => Queue.AutoContinue = value;
    }

    // ------------------------------------------------------------------ the language changed: re-word what was computed

    private void OnLanguageChanged()
    {
        RefreshLive();
        OnPropertyChanged(nameof(ListTitle));
        OnPropertyChanged(nameof(ListCount));
        FillResults();
        if (StageHymn is { } hymn)
        {
            _ = StageAsync(hymn.Id, hymn.Number, hymn.Category?.Slug ?? Book?.Slug ?? "crestine", null);
        }

        foreach (var book in Books)
        {
            book.Reword();
        }

        _ = LoadKeptQueuesAsync();
    }

    // ------------------------------------------------------------------ the live cluster

    /// <summary>The projector window is open (restarting would close it: the update chip asks first).</summary>
    public bool IsDisplayOpen => _display?.IsOpen ?? Live.IsDisplayWindowOpen;

    public bool IsLive => (_display?.IsOpen ?? Live.IsDisplayWindowOpen) && Live.CurrentHymn is not null;

    public bool IsBlanked => IsLive && Live.IsBlanked;

    /// <summary>"ÎN DIRECT 3/7".</summary>
    [ObservableProperty]
    private string _liveStatus = "";

    /// <summary>"24 · Strofa 2 + refren".</summary>
    [ObservableProperty]
    private string _liveLine = "";

    public string QueueNextText => Queue.NextItem is { } next ? $"{next.Number} · {next.Title}" : "";

    /// <summary>
    /// Pornește is the accent when the next queued hymn will not start by itself: the display is closed,
    /// or the end slide with Continuă off (SPEC §10, as on the remote).
    /// </summary>
    public bool StartIsPrimary => Queue.NextItem is not null
        && (!IsLive || (Live.IsOnEndingSlide && !Queue.CanContinue));

    private void OnLiveChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainWindowViewModel.SlidePosition) or nameof(MainWindowViewModel.CurrentHymn)
            or nameof(MainWindowViewModel.IsBlanked) or nameof(MainWindowViewModel.IsOnEndingSlide)
            or nameof(MainWindowViewModel.IsTitleSlide) or nameof(MainWindowViewModel.IsDisplayWindowOpen)
            or nameof(MainWindowViewModel.IsAspectRatio43) or nameof(MainWindowViewModel.ActiveProfile))
        {
            RefreshLive();
        }
    }

    private void RefreshLive()
    {
        OnPropertyChanged(nameof(StartIsPrimary));
        OnPropertyChanged(nameof(IsLive));
        OnPropertyChanged(nameof(IsBlanked));
        OnPropertyChanged(nameof(IsFourByThree));
        OnPropertyChanged(nameof(StageAspect));
        var slides = Live.Slides;
        if (IsLive && slides.Count > 0 && Live.CurrentHymn is { } hymn)
        {
            var position = Math.Clamp(Live.SlidePosition, 0, slides.Count - 1);
            LiveStatus = $"{Strings.Get(Live.IsBlanked ? "status.blank" : slides[position].Kind == SlideKind.End ? "status.end" : "status.live")}  {position + 1}/{slides.Count}";
            LiveLine = $"{hymn.Number} · {RemoteWidgetViewModel.SlideName(slides[position])}";
        }
        else
        {
            LiveStatus = Strings.Get("status.off");
            LiveLine = "";
        }

        MarkLive();
        RaiseStage();
        ToggleBlankCommand.NotifyCanExecuteChanged();
    }

    /// <summary>The live hymn's row carries ÎN DIRECT.</summary>
    private void MarkLive()
    {
        var liveId = IsLive ? Live.CurrentHymn?.Id : null;
        foreach (var row in Hymns.Concat(Recent))
        {
            row.IsLive = row.HymnId == liveId;
        }

        HistoryList.MarkLive(HistoryItems, liveId);
        if (liveId != _historyLive)
        {
            _historyLive = liveId;
            _ = RefreshHistoryLaterAsync();
        }
    }

    private int? _historyLive;

    [RelayCommand(CanExecute = nameof(IsLive))]
    private void ToggleBlank() => Live.ToggleBlank();

    public bool IsFourByThree => Live.IsAspectRatio43;

    /// <summary>Auto | 16:9 | 4:3 in the title bar (D19): Auto lays each screen out in its own shape.</summary>
    public bool AspectAuto => Services.DisplayHost.AspectMode is not ("4:3" or "16:9");

    public bool Aspect169 => Services.DisplayHost.AspectMode == "16:9";

    public bool Aspect43 => Services.DisplayHost.AspectMode == "4:3";

    [RelayCommand]
    private void SetAspect(string aspect)
    {
        // Through the settings page, so the choice is kept.
        if (_settingsPage is not null)
        {
            _settingsPage.SetAspectCommand.Execute(aspect);
        }
        else
        {
            Live.IsAspectRatio43 = aspect == "4:3";
        }

        if (StageHymn is not null && Preview is not null)
        {
            Preview = new SlidePreview(StageHymn, Preview.Verses, Live.ActiveProfile, Live.IsAspectRatio43, Preview.Position);
            RebuildThumbnails();
        }

        RefreshLive();
    }

    /// <summary>Deschide ecranul (F5) / Închide ecranul.</summary>
    [RelayCommand]
    private void ToggleDisplay()
    {
        if (IsLive)
        {
            Live.CloseDisplay();
            _display?.Close();
        }
        else if (Live.CurrentHymn is not null)
        {
            _display?.Open();
        }
        else if (StageHymn is not null)
        {
            _ = ShowOnScreenAsync();
        }

        RefreshLive();
    }

    [RelayCommand]
    private Task StartNextQueuedAsync() => Queue.NextItem is { } next ? ShowQueuedAsync(next) : Task.CompletedTask;

    [RelayCommand]
    private async Task ShowQueuedAsync(QueueItem item)
    {
        await Queue.ShowAsync(item.Hymn);
        _display?.Open();
        RefreshLive();
    }
}

/// <summary>A kept queue in ISTORIC or SALVATE.</summary>
public sealed partial class KeptQueue(QueueSummary summary) : ObservableObject
{
    public int Id { get; } = summary.Id;

    public string Name { get; } = summary.Name;

    public bool IsAutomatic { get; } = summary.IsAutomatic;

    /// <summary>"5 imnuri".</summary>
    public string CountText { get; } = Strings.Count("count.hymns", summary.Count);

    [ObservableProperty]
    private bool _isRenaming;

    [ObservableProperty]
    private string _editName = "";
}

/// <summary>A hymn in the library's list or in RECENTE.</summary>
public sealed partial class HymnRow(int hymnId, int number, string title, string categorySlug, string meta, bool isFavorite) : ObservableObject
{
    public int HymnId { get; } = hymnId;

    public int Number { get; } = number;

    public string Title { get; } = title;

    public string CategorySlug { get; } = categorySlug;

    /// <summary>"3 + R" in a book; the book's name in favourites; the shortcut digit in RECENTE.</summary>
    public string Meta { get; } = meta;

    [ObservableProperty]
    private bool _isFavorite = isFavorite;

    [ObservableProperty]
    private bool _isLive;

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>A slide thumbnail under the stage.</summary>
public sealed partial class Thumbnail(int position, string label, SlidePreview slide) : ObservableObject
{
    public int Position { get; } = position;

    /// <summary>"Titlu", "1", "R", "(Cont. 1)".</summary>
    public string Label { get; } = label;

    public SlidePreview Slide { get; } = slide;

    [ObservableProperty]
    private bool _isCurrent;

    [ObservableProperty]
    private bool _isLive;
}
