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
        UpdateNotice? update = null)
    {
        Update = update;
        _settingsPage = settings;
        _hymns = hymns;
        _search = search;
        _display = display;
        Live = live;
        Queue = queue;
        Live.PropertyChanged += OnLiveChanged;
        Queue.PropertyChanged += (_, _) => OnPropertyChanged(nameof(QueueNextText));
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
    private void ShowLibrary() => Tab = ShellTab.Library;

    [RelayCommand]
    private void ShowSettings() => Tab = ShellTab.Settings;

    // ------------------------------------------------------------------ sidebar

    public ObservableCollection<BookItem> Books { get; } = [];

    [ObservableProperty]
    private BookItem? _book;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBookView), nameof(IsFavoritesView), nameof(IsHistoryView), nameof(IsQueueView))]
    private LibraryView _view = LibraryView.Book;

    public bool IsBookView => View == LibraryView.Book;

    public bool IsFavoritesView => View == LibraryView.Favorites;

    public bool IsHistoryView => View == LibraryView.History;

    public bool IsQueueView => View == LibraryView.Queue;

    /// <summary>RECENTE: the last five hymns opened; Ctrl 1–5 previews them.</summary>
    public ObservableCollection<HymnRow> Recent { get; } = [];

    public bool HasRecent => Recent.Count > 0;

    [ObservableProperty]
    private int _favoriteCount;

    partial void OnBookChanged(BookItem? value)
    {
        foreach (var book in Books)
        {
            book.IsCurrent = book == value;
        }

        if (value is not null)
        {
            View = LibraryView.Book;
            _ = LoadListAsync();
        }
    }

    [RelayCommand]
    private void SelectBook(BookItem book) => Book = book;

    [RelayCommand]
    private async Task ShowFavoritesAsync()
    {
        View = LibraryView.Favorites;
        Query = "";
        await LoadListAsync();
    }

    [RelayCommand]
    private async Task ShowHistoryAsync()
    {
        View = LibraryView.History;
        Query = "";
        await LoadListAsync();
    }

    [RelayCommand]
    private void ShowQueueView()
    {
        View = LibraryView.Queue;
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

    public string ListCount => View == LibraryView.Queue
        ? Strings.Count("count.hymns", Queue.Count)
        : Strings.Count("count.hymns", Hymns.Count);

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
            var list = await Data(() => _search.GetRecentHymnsAsync(50));
            rows = list.Select(h => new HymnRow(h.Id, h.Number, h.Title, h.Category?.Slug ?? "crestine", BookShort(h.Category?.Slug), h.IsFavorite)).ToList();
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

    public bool IsSearching => !string.IsNullOrWhiteSpace(Query);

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

    /// <summary>"Imnuri creștine · 5 strofe + refren · 5 diapozitive".</summary>
    [ObservableProperty]
    private string _stageMeta = "";

    [RelayCommand]
    private Task Select(HymnRow row) => StageAsync(row.HymnId, row.Number, row.CategorySlug, null);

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

    private async Task StageAsync(int hymnId, int number, string slug, string? matchedLine)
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
        var start = matchedLine is null ? 0 : Math.Max(0, plan.FindIndex(s => s.Sections.Any(v => v.Content.Contains(matchedLine, StringComparison.Ordinal))));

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

    // ------------------------------------------------------------------ the live cluster

    public bool IsLive => (_display?.IsOpen ?? Live.IsDisplayWindowOpen) && Live.CurrentHymn is not null;

    public bool IsBlanked => IsLive && Live.IsBlanked;

    /// <summary>"ÎN DIRECT 3/7".</summary>
    [ObservableProperty]
    private string _liveStatus = "";

    /// <summary>"24 · Strofa 2 + refren".</summary>
    [ObservableProperty]
    private string _liveLine = "";

    public string QueueNextText => Queue.NextItem is { } next ? $"{next.Number} · {next.Title}" : "";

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
        OnPropertyChanged(nameof(IsLive));
        OnPropertyChanged(nameof(IsBlanked));
        OnPropertyChanged(nameof(IsFourByThree));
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
    }

    [RelayCommand(CanExecute = nameof(IsLive))]
    private void ToggleBlank() => Live.ToggleBlank();

    public bool IsFourByThree => Live.IsAspectRatio43;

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
