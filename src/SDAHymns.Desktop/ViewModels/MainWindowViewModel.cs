using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SDAHymns.Core.Data.Models;
using SDAHymns.Core.Services;
using Velopack;

namespace SDAHymns.Desktop.ViewModels;

public partial class MainWindowViewModel : ViewModelBase, IDisposable, ISlideSource
{
    private bool _disposed;
    private readonly IHymnDisplayService _hymnService;
    private readonly IUpdateService _updateService;
    private readonly ISearchService _searchService;
    private readonly IDisplayProfileService _profileService;
    private readonly IAudioPlayerService _audioPlayer;
    private readonly HymnSynchronizer _synchronizer;
    private readonly ISettingsService _settingsService;

    [ObservableProperty]
    private Hymn? _currentHymn;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(NextVerseCommand))]
    [NotifyCanExecuteChangedFor(nameof(PreviousVerseCommand))]
    private List<Verse> _verses = new();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(NextVerseCommand))]
    [NotifyCanExecuteChangedFor(nameof(PreviousVerseCommand))]
    private int _currentVerseIndex = 0;

    [ObservableProperty]
    private int _hymnNumber = 1;

    [ObservableProperty]
    private string _selectedCategory = "crestine";

    [ObservableProperty]
    private string _statusMessage = "Enter a hymn number and click Load";

    [ObservableProperty]
    private bool _isAspectRatio43;   // 16:9 until the projector's shape is known (D26; it was 4:3)

    [ObservableProperty]
    private bool _isDisplayWindowOpen = false;

    // Search properties
    [ObservableProperty]
    private string _searchQuery = string.Empty;

    [ObservableProperty]
    private System.Collections.ObjectModel.ObservableCollection<HymnSearchResult> _searchResults = new();

    [ObservableProperty]
    private HymnSearchResult? _selectedSearchResult;

    [ObservableProperty]
    private List<Hymn> _recentHymns = new();

    // Update notification properties
    [ObservableProperty]
    private bool _isUpdateAvailable = false;

    [ObservableProperty]
    private string? _latestVersion;

    [ObservableProperty]
    private bool _isDownloadingUpdate = false;

    [ObservableProperty]
    private int _downloadProgress = 0;

    private UpdateInfo? _pendingUpdate;

    // Profile properties
    [ObservableProperty]
    private List<DisplayProfile> _availableProfiles = new();

    [ObservableProperty]
    private DisplayProfile? _activeProfile;

    // Audio properties
    [ObservableProperty]
    private AudioRecording? _currentAudioRecording;

    [ObservableProperty]
    private bool _isAudioLoaded = false;

    [ObservableProperty]
    private double _audioPosition = 0;  // Seconds

    [ObservableProperty]
    private double _audioDuration = 0;  // Seconds

    [ObservableProperty]
    private double _audioVolume = 80;  // 0-100

    [ObservableProperty]
    private bool _autoAdvanceEnabled = false;

    [ObservableProperty]
    private string _playPauseIcon = "▶";

    [ObservableProperty]
    private string _playPauseTooltip = "Play";

    [ObservableProperty]
    private bool _isCountdownActive = false;

    [ObservableProperty]
    private int _countdownSeconds = 0;

    private AutoPlayCountdown? _countdown;

    // Enhanced slide formatting properties (Spec 018)
    [ObservableProperty]
    private bool _isOnEndingSlide = false;

    [ObservableProperty]
    private int _endingSlideCountdown = 0;

    private System.Timers.Timer? _endingSlideTimer;

    public string AudioTimeDisplay =>
        $"{FormatTime(AudioPosition)} / {FormatTime(AudioDuration)}";

    public MainWindowViewModel(IHymnDisplayService hymnService, IUpdateService updateService, ISearchService searchService, IDisplayProfileService profileService, IAudioPlayerService audioPlayer, ISettingsService settingsService)
    {
        _hymnService = hymnService;
        _updateService = updateService;
        _searchService = searchService;
        _profileService = profileService;
        _audioPlayer = audioPlayer;
        _settingsService = settingsService;
        _synchronizer = new HymnSynchronizer(_audioPlayer);

        // Subscribe to audio events
        _audioPlayer.PositionChanged += OnAudioPositionChanged;
        _audioPlayer.PlaybackEnded += OnAudioPlaybackEnded;
        _audioPlayer.StateChanged += OnAudioStateChanged;
        _synchronizer.VerseChangeRequested += OnSynchronizerVerseChangeRequested;

        // Initialize search results and recent hymns
        _ = InitializeAsync();
    }

    private async Task InitializeAsync()
    {
        try
        {
            // Load initial search results (all hymns in default category)
            await PerformSearchAsync();

            // Load recent hymns
            await LoadRecentHymnsAsync();

            // Load display profiles
            await LoadProfilesAsync();

            // The player starts at the saved "Volum implicit"; the slider shows the same.
            AudioVolume = Math.Clamp(await _settingsService.GetGlobalVolumeAsync() * 100, 0, 100);
        }
        catch (Exception ex)
        {
            StatusMessage = $"Initialization error: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task LoadProfilesAsync()
    {
        try
        {
            AvailableProfiles = await _profileService.GetAllProfilesAsync();
            ActiveProfile = await _profileService.GetActiveProfileAsync();
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error loading profiles: {ex.Message}";
        }
    }

    private bool _unsavedProfile;

    /// <summary>
    /// Shows a profile on the display without making it the saved active one: "Testează pe ecran"
    /// in the profile editor puts the unsaved draft up while the operator looks at the projector.
    /// </summary>
    public void ShowUnsavedProfile(DisplayProfile profile)
    {
        _unsavedProfile = true;
        try
        {
            ActiveProfile = profile;
        }
        finally
        {
            _unsavedProfile = false;
        }
    }

    partial void OnActiveProfileChanged(DisplayProfile? value)
    {
        if (value != null && !_unsavedProfile)
        {
            _ = SetActiveProfileAsync(value);
        }
    }

    private async Task SetActiveProfileAsync(DisplayProfile profile)
    {
        try
        {
            await _profileService.SetActiveProfileAsync(profile.Id);
            StatusMessage = $"Active profile: {profile.Name}";
            // TODO: Notify display window to refresh with new profile
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error setting active profile: {ex.Message}";
        }
    }

    public string DisplayWindowButtonLabel => IsDisplayWindowOpen ? "Hide Display" : "Show Display";

    // Display dimensions based on aspect ratio
    // The slide canvas. 4:3 keeps the height of 16:9, so sizes and margins mean the same
    // in both; it used to be 800x600, which made the same profile draw 2.4x larger in 4:3.
    public double DisplayWidth => IsAspectRatio43 ? 1440 : 1920;
    public double DisplayHeight => 1080;

    public string AspectRatioLabel => IsAspectRatio43 ? "4:3" : "16:9";

    public string VerseIndicator =>
        !Verses.Any() ? "No verses loaded"
        : IsTitleSlide ? "Title"
        : IsOnEndingSlide ? "End"
        : $"Verse {ScreenNumberOf(CurrentVerseIndex)} of {ScreenCount}";

    partial void OnIsAspectRatio43Changed(bool value)
    {
        OnPropertyChanged(nameof(DisplayWidth));
        OnPropertyChanged(nameof(DisplayHeight));
        OnPropertyChanged(nameof(AspectRatioLabel));
    }

    partial void OnIsDisplayWindowOpenChanged(bool value)
    {
        OnPropertyChanged(nameof(DisplayWindowButtonLabel));
        LogUsage();
    }

    partial void OnCurrentHymnChanged(Hymn? value) => LogUsage();

    /// <summary>Records what is projected (D21); set by the app (tests leave it unset).</summary>
    public Services.UsageLog? UsageLog { get; set; }

    private (int HymnId, DateTime Since, Task<int?> Row)? _logged;

    /// <summary>
    /// A hymn came up on the projectors, or went: its row gets its duration, and a new one starts for
    /// the hymn now on show (if any). The same hymn shown again later is a new row.
    /// </summary>
    private void LogUsage()
    {
        if (UsageLog is not { } log)
        {
            return;
        }

        var now = IsDisplayWindowOpen ? CurrentHymn?.Id : null;
        if (_logged is { } shown && shown.HymnId == now)
        {
            return;
        }

        if (_logged is { } ended)
        {
            var duration = DateTime.Now - ended.Since;
            _ = ended.Row.ContinueWith(async row =>
            {
                if (row.Result is { } id)
                {
                    await log.FinishAsync(id, duration);
                }
            }, TaskScheduler.Default).Unwrap();
        }

        _logged = now is { } hymnId ? (hymnId, DateTime.Now, log.StartAsync(hymnId, DateTime.Now)) : null;
    }

    partial void OnCurrentVerseIndexChanged(int value)
    {
        OnPropertyChanged(nameof(CurrentScreen));
        OnPropertyChanged(nameof(SlidePosition));
        // Moving to a stanza leaves the ending slide.
        if (IsOnEndingSlide)
        {
            IsOnEndingSlide = false;
            StopEndingSlideTimer();
        }

        OnPropertyChanged(nameof(CurrentVerseContent));
        OnPropertyChanged(nameof(CurrentVerseLabel));
        OnPropertyChanged(nameof(CanGoNext));
        OnPropertyChanged(nameof(CanGoPrevious));
        OnPropertyChanged(nameof(VerseIndicator));
        OnPropertyChanged(nameof(ShowTitleSlide));
        OnPropertyChanged(nameof(ShowVerseContent));
        OnPropertyChanged(nameof(IsOnFirstVerse));
    }

    partial void OnVersesChanged(List<Verse> value)
    {
        OnPropertyChanged(nameof(CurrentScreen));
        OnPropertyChanged(nameof(Screens));
        OnPropertyChanged(nameof(Slides));
        OnPropertyChanged(nameof(SlidePosition));
        // A new hymn never starts on the ending slide; LoadHymn decides the title slide.
        IsOnEndingSlide = false;
        StopEndingSlideTimer();

        OnPropertyChanged(nameof(CurrentVerseContent));
        OnPropertyChanged(nameof(CurrentVerseLabel));
        OnPropertyChanged(nameof(CanGoNext));
        OnPropertyChanged(nameof(CanGoPrevious));
        OnPropertyChanged(nameof(VerseIndicator));
        OnPropertyChanged(nameof(ShowTitleSlide));
        OnPropertyChanged(nameof(ShowVerseContent));
        OnPropertyChanged(nameof(IsOnFirstVerse));
    }

    public string? CurrentVerseContent => ShowVerseContent ? CurrentVerse?.Content : null;

    /// <summary>
    /// The caption above the lyrics: "Refren" for a refrain, "1." for a stanza, nothing
    /// for a stanza that carries on from the slide before.
    /// </summary>
    /// <remarks>
    /// Stanza numbers used to be part of the lyrics text, so they appeared on screen by
    /// accident. They are now a field of their own and have to be rendered deliberately,
    /// which is also what lets a profile turn them off.
    /// </remarks>
    public string? CurrentVerseLabel
    {
        get
        {
            if (!ShowVerseContent || CurrentVerse is null)
            {
                return null;
            }

            if (!string.IsNullOrEmpty(CurrentVerse.Label))
            {
                return CurrentVerse.Label;
            }

            return CurrentVerse.VerseNumber > 0 && !CurrentVerse.IsContinuation
                ? $"{CurrentVerse.VerseNumber}."
                : null;
        }
    }

    /// <summary>
    /// Whether a screen follows the deck's slides - a stanza and its refrain together when
    /// the deck put them on one slide - or shows every section on its own.
    /// </summary>
    /// <remarks>
    /// 540 slides in 152 decks hold two sections. Following the deck keeps the number of
    /// presses the same as with the PowerPoint, which the default must (docs/DECISIONS.md D2).
    /// </remarks>
    private bool FollowsDeckSlides => ActiveProfile?.FollowDeckSlides ?? true;

    /// <summary>The sections on screen now: the current one and any that share its deck slide.</summary>
    public IReadOnlyList<Verse> CurrentScreen
    {
        get
        {
            if (!ShowVerseContent || CurrentVerse is null)
            {
                return [];
            }

            var screen = new List<Verse> { Verses[CurrentVerseIndex] };
            for (var i = CurrentVerseIndex + 1; FollowsDeckSlides && i < Verses.Count && Verses[i].IsInline; i++)
            {
                screen.Add(Verses[i]);
            }

            return screen;
        }
    }

    /// <summary>
    /// Every screen of the hymn, as lists of sections, in order. Built once per hymn and look (D25:
    /// every press read it several times, each read a new list of lists).
    /// </summary>
    public IReadOnlyList<IReadOnlyList<Verse>> Screens
    {
        get
        {
            if (ReferenceEquals(_screensFor.Verses, Verses) && ReferenceEquals(_screensFor.Profile, ActiveProfile) && _screens is { } known)
            {
                return known;
            }

            var screens = new List<IReadOnlyList<Verse>>();
            for (var start = 0; start < Verses.Count; start = NextScreenStart(start) ?? Verses.Count)
            {
                var end = NextScreenStart(start) ?? Verses.Count;
                screens.Add(Verses.GetRange(start, end - start));
            }

            _screensFor = (Verses, ActiveProfile);
            _screens = screens;
            return screens;
        }
    }

    private (List<Verse>? Verses, DisplayProfile? Profile) _screensFor;
    private IReadOnlyList<IReadOnlyList<Verse>>? _screens;
    private (List<Verse>? Verses, DisplayProfile? Profile) _slidesFor;
    private IReadOnlyList<SlideStop>? _slides;

    private int ScreenStartOf(int index)
    {
        if (index <= 0 || index >= Verses.Count)
        {
            return Math.Max(0, Math.Min(index, Verses.Count - 1));
        }

        while (FollowsDeckSlides && index > 0 && Verses[index].IsInline)
        {
            index--;
        }

        return index;
    }

    private int? NextScreenStart(int index)
    {
        var next = index + 1;
        while (FollowsDeckSlides && next < Verses.Count && Verses[next].IsInline)
        {
            next++;
        }

        return next < Verses.Count ? next : null;
    }

    private int ScreenCount => Screens.Count;

    private int ScreenNumberOf(int index)
    {
        var start = ScreenStartOf(index);
        var number = 1;
        for (var i = 0; i < start; i = NextScreenStart(i) ?? Verses.Count)
        {
            number++;
        }

        return number;
    }

    private Verse? CurrentVerse =>
        Verses.Any() && CurrentVerseIndex >= 0 && CurrentVerseIndex < Verses.Count
            ? Verses[CurrentVerseIndex]
            : null;

    public string? HymnTitle => CurrentHymn != null
        ? $"{CurrentHymn.Number}. {CurrentHymn.Title}"
        : null;

    /// <summary>
    /// True while the opening slide - number and title, nothing else - is on screen.
    /// </summary>
    /// <remarks>
    /// Every deck in the library starts with a title slide and then shows lyrics alone.
    /// The display used to keep the title band up for the whole hymn, which is not what
    /// the congregation is used to seeing. A hymn moves Title -> stanzas -> (optional)
    /// black ending slide, and exactly one of those is on screen at a time.
    /// </remarks>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(NextVerseCommand))]
    [NotifyCanExecuteChangedFor(nameof(PreviousVerseCommand))]
    private bool _isTitleSlide;

    /// <summary>A profile can drop the title slide; the hymn then opens on stanza 1.</summary>
    private bool ShowsTitleSlide => ActiveProfile?.ShowHymnTitle ?? true;

    /// <summary>A profile can end on a black slide after the last stanza.</summary>
    private bool ShowsEndingSlide => ActiveProfile?.EnableBlackEndingSlide == true;

    partial void OnIsTitleSlideChanged(bool value) => RaiseSlideChanged();

    partial void OnIsOnEndingSlideChanged(bool value) => RaiseSlideChanged();

    private void RaiseSlideChanged()
    {
        OnPropertyChanged(nameof(CurrentScreen));
        OnPropertyChanged(nameof(SlidePosition));
        OnPropertyChanged(nameof(CurrentVerseContent));
        OnPropertyChanged(nameof(CurrentVerseLabel));
        OnPropertyChanged(nameof(VerseIndicator));
        OnPropertyChanged(nameof(ShowTitleSlide));
        OnPropertyChanged(nameof(ShowVerseContent));
        OnPropertyChanged(nameof(IsOnFirstVerse));
        OnPropertyChanged(nameof(CanGoNext));
        OnPropertyChanged(nameof(CanGoPrevious));
        NextVerseCommand.NotifyCanExecuteChanged();
        PreviousVerseCommand.NotifyCanExecuteChanged();
    }

    // Names the display window binds to.
    public bool ShowTitleSlide => IsTitleSlide;
    public bool ShowVerseContent => !IsTitleSlide && !IsOnEndingSlide;
    public bool IsOnFirstVerse => CurrentVerseIndex == 0 && !IsTitleSlide && !IsOnEndingSlide;

    /// <summary>
    /// On the end slide Next is still possible: it closes the display, as PowerPoint ends a
    /// show (docs/DECISIONS.md D3).
    /// </summary>
    public bool CanGoNext =>
        IsOnEndingSlide ||
        (IsTitleSlide ? Verses.Any() : NextScreenStart(CurrentVerseIndex) is not null || (ShowsEndingSlide && Verses.Any()));

    public bool CanGoPrevious =>
        IsOnEndingSlide || (!IsTitleSlide && (CurrentVerseIndex > 0 || ShowsTitleSlide))
        || (IsOnFirstSlide && Continuation?.CanGoBack == true);

    /// <summary>The hymn's first slide: its title slide, or stanza 1 without one.</summary>
    private bool IsOnFirstSlide =>
        Verses.Count > 0 && !IsOnEndingSlide && (IsTitleSlide || (!ShowsTitleSlide && CurrentVerseIndex == 0));

    /// <summary>
    /// The queue's hold on the show (D7): the end slide names the next hymn and a press goes on
    /// to it; Back on a first slide returns to the hymn before. Null = every hymn is a show of its own.
    /// </summary>
    public IShowContinuation? Continuation
    {
        get => _continuation;
        set
        {
            if (_continuation is not null)
            {
                _continuation.Changed -= OnContinuationChanged;
            }

            _continuation = value;
            if (_continuation is not null)
            {
                _continuation.Changed += OnContinuationChanged;
            }

            OnContinuationChanged();
        }
    }

    private IShowContinuation? _continuation;

    private void OnContinuationChanged()
    {
        OnPropertyChanged(nameof(EndSlideText));
        OnPropertyChanged(nameof(CanGoNext));
        OnPropertyChanged(nameof(CanGoPrevious));
        NextVerseCommand.NotifyCanExecuteChanged();
        PreviousVerseCommand.NotifyCanExecuteChanged();
    }

    /// <summary>The end slide's line: PowerPoint's, or the next hymn when the show goes on.</summary>
    public string EndSlideText => Continuation?.EndAnnouncement ?? SDAHymns.Desktop.Localization.Strings.EndOfShow;

    [RelayCommand]
    public async Task LoadHymnAsync()
    {
        try
        {
            StatusMessage = $"Loading hymn {HymnNumber} from {SelectedCategory}...";

            CurrentHymn = await _hymnService.GetHymnByNumberAsync(HymnNumber, SelectedCategory);

            if (CurrentHymn != null)
            {
                Verses = await _hymnService.GetVersesForHymnAsync(CurrentHymn.Id);
                CurrentVerseIndex = 0;
                IsTitleSlide = ShowsTitleSlide;

                OnPropertyChanged(nameof(CurrentVerseContent));
                OnPropertyChanged(nameof(CurrentVerseLabel));
                OnPropertyChanged(nameof(HymnTitle));
                OnPropertyChanged(nameof(CanGoNext));
                OnPropertyChanged(nameof(CanGoPrevious));
                OnPropertyChanged(nameof(VerseIndicator));

                StatusMessage = $"Loaded: {CurrentHymn.Title} ({Verses.Count} verses)";
            }
            else
            {
                StatusMessage = $"Hymn {HymnNumber} not found in {SelectedCategory}";
                Verses = new();
                CurrentHymn = null;

                OnPropertyChanged(nameof(CurrentVerseContent));
                OnPropertyChanged(nameof(CurrentVerseLabel));
                OnPropertyChanged(nameof(HymnTitle));
                OnPropertyChanged(nameof(CanGoNext));
                OnPropertyChanged(nameof(CanGoPrevious));
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error loading hymn: {ex.Message}";
        }
    }

    /// <summary>
    /// Load a hymn directly by hymn object and verse index (used by RemoteWidget)
    /// </summary>
    public async Task LoadHymnDirectlyAsync(Hymn hymn, int verseIndex = 0)
    {
        try
        {
            CurrentHymn = hymn;
            Verses = await _hymnService.GetVersesForHymnAsync(hymn.Id);
            CurrentVerseIndex = ScreenStartOf(Math.Min(verseIndex, Verses.Count - 1));

            // Opening a hymn starts at its title slide; asking for a particular stanza
            // goes straight there.
            IsTitleSlide = verseIndex == 0 && ShowsTitleSlide;

            OnPropertyChanged(nameof(CurrentVerseContent));
            OnPropertyChanged(nameof(CurrentVerseLabel));
            OnPropertyChanged(nameof(HymnTitle));
            OnPropertyChanged(nameof(CanGoNext));
            OnPropertyChanged(nameof(CanGoPrevious));
            OnPropertyChanged(nameof(VerseIndicator));

            StatusMessage = $"Loaded: {CurrentHymn.Title} ({Verses.Count} verses)";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error loading hymn: {ex.Message}";
        }
    }

    [RelayCommand(CanExecute = nameof(CanGoNext))]
    public void NextVerse()
    {
        if (!CanGoNext)
        {
            return;
        }

        if (IsBlanked)
        {
            IsBlanked = false;   // a press on a blanked screen brings the slide back, it never skips one
            return;
        }

        if (IsOnEndingSlide)
        {
            if (Continuation is { CanContinue: true } show)
            {
                StopEndingSlideTimer();
                show.Continue();
            }
            else
            {
                EndShow();
            }

            return;
        }

        if (IsTitleSlide)
        {
            IsTitleSlide = false;   // the title slide sits before stanza 1, not on it
            return;
        }

        if (NextScreenStart(CurrentVerseIndex) is not { } next)
        {
            IsOnEndingSlide = true;
            StartEndingSlideTimer();
            return;
        }

        CurrentVerseIndex = next;
    }

    [RelayCommand(CanExecute = nameof(CanGoPrevious))]
    public void PreviousVerse()
    {
        if (!CanGoPrevious)
        {
            return;
        }

        if (IsBlanked)
        {
            IsBlanked = false;
            return;
        }

        if (IsOnEndingSlide)
        {
            IsOnEndingSlide = false;
            StopEndingSlideTimer();
            return;
        }

        if (IsOnFirstSlide && Continuation is { CanGoBack: true } show)
        {
            show.GoBack();
            return;
        }

        if (CurrentVerseIndex == 0)
        {
            IsTitleSlide = true;
            return;
        }

        CurrentVerseIndex = ScreenStartOf(CurrentVerseIndex - 1);
    }

    // Search methods
    partial void OnSearchQueryChanged(string value)
    {
        _ = PerformSearchAsync();
    }

    partial void OnSelectedCategoryChanged(string value)
    {
        _ = PerformSearchAsync();
    }

    private async Task PerformSearchAsync()
    {
        try
        {
            List<HymnSearchResult> results;

            if (string.IsNullOrWhiteSpace(SearchQuery))
            {
                // Show all hymns in category or recent
                results = await _searchService.SearchHymnsAsync("", SelectedCategory);
            }
            else
            {
                results = await _searchService.SearchHymnsAsync(SearchQuery, SelectedCategory);
            }

            // Update ObservableCollection
            SearchResults.Clear();
            foreach (var result in results)
            {
                SearchResults.Add(result);
            }

            StatusMessage = $"Found {SearchResults.Count} hymns";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Search error: {ex.Message}";
        }
    }

    partial void OnSelectedSearchResultChanged(HymnSearchResult? value)
    {
        if (value != null)
        {
            _ = LoadAndDisplayHymnAsync(value.Number, value.CategorySlug);
        }
    }

    /// <summary>
    /// Unified helper method for loading and displaying a hymn
    /// </summary>
    private async Task LoadAndDisplayHymnAsync(int number, string categorySlug)
    {
        try
        {
            CurrentHymn = await _hymnService.GetHymnByNumberAsync(number, categorySlug);

            if (CurrentHymn != null)
            {
                Verses = await _hymnService.GetVersesForHymnAsync(CurrentHymn.Id);
                CurrentVerseIndex = 0;
                IsTitleSlide = ShowsTitleSlide;

                // Track recent access
                await _searchService.AddToRecentAsync(CurrentHymn.Id);
                await LoadRecentHymnsAsync();

                // Try to load audio if available
                await TryLoadAudioAsync();

                OnPropertyChanged(nameof(CurrentVerseContent));
                OnPropertyChanged(nameof(CurrentVerseLabel));
                OnPropertyChanged(nameof(HymnTitle));
                OnPropertyChanged(nameof(FavoriteIcon));
                StatusMessage = $"Loaded: {CurrentHymn.Number}. {CurrentHymn.Title}";
            }
            else
            {
                StatusMessage = $"Hymn {number} not found in {categorySlug}";
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error loading hymn: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task LoadRecentHymnsAsync()
    {
        try
        {
            RecentHymns = await _searchService.GetRecentHymnsAsync(5);
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error loading recent hymns: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task ToggleFavoriteAsync()
    {
        if (CurrentHymn != null)
        {
            try
            {
                await _searchService.ToggleFavoriteAsync(CurrentHymn.Id);
                CurrentHymn.IsFavorite = !CurrentHymn.IsFavorite;
                OnPropertyChanged(nameof(FavoriteIcon));

                // Update the favorite status in the search results list
                var searchResult = SearchResults.FirstOrDefault(r => r.Id == CurrentHymn.Id);
                if (searchResult != null)
                {
                    searchResult.IsFavorite = CurrentHymn.IsFavorite;
                }
            }
            catch (Exception ex)
            {
                StatusMessage = $"Error toggling favorite: {ex.Message}";
            }
        }
    }

    [RelayCommand]
    private async Task LoadHymnFromRecentAsync(Hymn hymn)
    {
        await LoadAndDisplayHymnAsync(hymn.Number, hymn.Category.Slug);
    }

    public string FavoriteIcon => CurrentHymn?.IsFavorite == true ? "⭐" : "☆";

    // Update notification methods
    public void ShowUpdateNotification(UpdateInfo updateInfo)
    {
        _pendingUpdate = updateInfo;
        LatestVersion = updateInfo.TargetFullRelease.Version.ToString();
        IsUpdateAvailable = true;
    }

    [RelayCommand]
    private async Task UpdateNowAsync()
    {
        if (_pendingUpdate == null)
            return;

        IsDownloadingUpdate = true;
        DownloadProgress = 0;

        var progress = new Progress<int>(p => DownloadProgress = p);
        var success = await _updateService.DownloadUpdatesAsync(_pendingUpdate, progress);

        if (success)
        {
            // Apply and restart
            _updateService.ApplyUpdatesAndRestart(_pendingUpdate);
        }
        else
        {
            // Show error - keep banner visible so user can retry
            StatusMessage = "Failed to download update. Please try again later.";
            IsDownloadingUpdate = false;
            // Note: Keep IsUpdateAvailable = true so the banner stays visible for retry
        }
    }

    [RelayCommand]
    private void DismissUpdate()
    {
        IsUpdateAvailable = false;
    }

    // Audio methods
    private string FormatTime(double seconds)
    {
        var ts = TimeSpan.FromSeconds(seconds);
        return $"{ts.Minutes:D2}:{ts.Seconds:D2}";
    }

    partial void OnAudioPositionChanged(double value)
    {
        OnPropertyChanged(nameof(AudioTimeDisplay));
    }

    partial void OnAudioDurationChanged(double value)
    {
        OnPropertyChanged(nameof(AudioTimeDisplay));
    }

    partial void OnAudioVolumeChanged(double value)
    {
        _audioPlayer.Volume = (float)(value / 100.0);
    }

    partial void OnAutoAdvanceEnabledChanged(bool value)
    {
        _synchronizer.SetEnabled(value);
    }

    private void OnAudioPositionChanged(object? sender, TimeSpan position)
    {
        AudioPosition = position.TotalSeconds;
    }

    private void OnAudioPlaybackEnded(object? sender, EventArgs e)
    {
        PlayPauseIcon = "▶";
        PlayPauseTooltip = "Play";
        AudioPosition = 0;
    }

    private void OnAudioStateChanged(object? sender, PlaybackState newState)
    {
        switch (newState)
        {
            case PlaybackState.Playing:
                PlayPauseIcon = "⏸";
                PlayPauseTooltip = "Pause";
                break;
            case PlaybackState.Paused:
            case PlaybackState.Stopped:
                PlayPauseIcon = "▶";
                PlayPauseTooltip = "Play";
                break;
        }
    }

    /// <summary>
    /// The recording reached a timing: go to that screen. Timings are saved one per screen (title
    /// "0", then the screen holding section k - 1, Record timings), so they fit any profile's slides.
    /// </summary>
    private void OnSynchronizerVerseChangeRequested(object? sender, int key)
    {
        var stop = Settings.RecordTimingsViewModel.StopFor(Slides, key);
        if (stop >= 0)
        {
            GoToSlide(stop);
        }
    }

    [RelayCommand]
    private async Task PlayPauseAudioAsync()
    {
        if (!IsAudioLoaded)
            return;

        try
        {
            if (_audioPlayer.PlaybackState == PlaybackState.Playing)
            {
                await _audioPlayer.PauseAsync();
            }
            else
            {
                await _audioPlayer.PlayAsync();
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"Audio error: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task StopAudioAsync()
    {
        if (!IsAudioLoaded)
            return;

        try
        {
            await _audioPlayer.StopAsync();
            AudioPosition = 0;
        }
        catch (Exception ex)
        {
            StatusMessage = $"Audio error: {ex.Message}";
        }
    }

    [RelayCommand]
    public async Task SaveAudioTimingsAsync(string timingMapJson)
    {
        if (CurrentAudioRecording == null)
            return;

        try
        {
            // Update the timing map
            CurrentAudioRecording.TimingMapJson = timingMapJson;

            // Save to database
            await _hymnService.UpdateAudioRecordingAsync(CurrentAudioRecording);

            // Reload timing map in synchronizer
            _synchronizer.LoadTimingMap(timingMapJson);

            StatusMessage = "Timings saved successfully";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error saving timings: {ex.Message}";
        }
    }

    [RelayCommand]
    private void CancelCountdown()
    {
        _countdown?.Cancel();
        IsCountdownActive = false;
        CountdownSeconds = 0;
        StatusMessage = "Auto-play cancelled";
    }

    private async Task StartAutoPlayCountdownAsync()
    {
        if (!IsAudioLoaded)
            return;

        try
        {
            // Get auto-play delay from settings
            var delaySeconds = await _settingsService.GetAutoPlayDelayAsync();

            // Initialize countdown if not already created
            if (_countdown == null)
            {
                _countdown = new AutoPlayCountdown();

                _countdown.CountdownTick += (s, remaining) =>
                {
                    CountdownSeconds = remaining;
                };

                _countdown.CountdownCompleted += async (s, e) =>
                {
                    IsCountdownActive = false;
                    await _audioPlayer.PlayAsync();
                };

                _countdown.CountdownCancelled += (s, e) =>
                {
                    IsCountdownActive = false;
                    CountdownSeconds = 0;
                };
            }

            IsCountdownActive = true;
            _countdown.Start(delaySeconds);
        }
        catch (Exception ex)
        {
            StatusMessage = $"Countdown error: {ex.Message}";
            IsCountdownActive = false;
        }
    }

    private async Task TryLoadAudioAsync()
    {
        if (CurrentHymn == null)
            return;

        try
        {
            // Check if audio recording exists for this hymn
            var recording = CurrentHymn.AudioRecordings.FirstOrDefault();
            if (recording != null)
            {
                // Get audio library path from settings
                var audioLibraryPath = await _settingsService.GetAudioLibraryPathAsync();
                await _audioPlayer.LoadAsync(recording, audioLibraryPath);

                CurrentAudioRecording = recording;
                AudioDuration = _audioPlayer.TotalDuration.TotalSeconds;
                AudioPosition = 0;
                IsAudioLoaded = true;

                // Load timing map if available
                if (!string.IsNullOrEmpty(recording.TimingMapJson))
                {
                    _synchronizer.LoadTimingMap(recording.TimingMapJson);
                }

                StatusMessage = $"Audio loaded: {recording.FilePath}";
            }
            else
            {
                IsAudioLoaded = false;
                StatusMessage = "No audio file available for this hymn";
            }
        }
        catch (FileNotFoundException)
        {
            IsAudioLoaded = false;
            StatusMessage = "Audio file not found. Check audio library path in settings.";
        }
        catch (Exception ex)
        {
            IsAudioLoaded = false;
            StatusMessage = $"Error loading audio: {ex.Message}";
        }
    }

    // === Enhanced Slide Formatting - Ending Slide Timer ===

    /// <summary>
    /// Closes the display after the end slide and rewinds, so showing the hymn again starts
    /// from its first slide - what PowerPoint does when a show is run again.
    /// </summary>
    /// <summary>
    /// The screen goes black and stays black, in the same window, until Blank again or a
    /// slide press (docs/DECISIONS.md D3: blank is deliberate, closing is the end of a show).
    /// </summary>
    [ObservableProperty]
    private bool _isBlanked;

    public void ToggleBlank() => IsBlanked = !IsBlanked;

    /// <summary>Closes the display, as Esc or a press on the end slide do.</summary>
    public void CloseDisplay() => EndShow();

    /// <summary>
    /// Every stop of the show in order: the title slide (when the profile has one), each
    /// screen of lyrics, the end slide (when it has one). What a remote's strip draws and
    /// what <see cref="GoToSlide"/> jumps to.
    /// </summary>
    public IReadOnlyList<SlideStop> Slides
    {
        get
        {
            if (ReferenceEquals(_slidesFor.Verses, Verses) && ReferenceEquals(_slidesFor.Profile, ActiveProfile) && _slides is { } known)
            {
                return known;
            }

            _slidesFor = (Verses, ActiveProfile);
            return _slides = SlidePlan.Build(Verses, ActiveProfile);
        }
    }

    /// <summary>Where the show is, as an index into <see cref="Slides"/>.</summary>
    public int SlidePosition
    {
        get
        {
            if (Verses.Count == 0)
            {
                return 0;
            }

            var title = ShowsTitleSlide ? 1 : 0;
            if (IsTitleSlide)
            {
                return 0;
            }

            return IsOnEndingSlide
                ? title + ScreenCount
                : title + ScreenNumberOf(CurrentVerseIndex) - 1;
        }
    }

    /// <summary>Jumps to a stop of <see cref="Slides"/> (a remote's strip, Home and End).</summary>
    public void GoToSlide(int position)
    {
        var slides = Slides;
        if (position < 0 || position >= slides.Count)
        {
            return;
        }

        IsBlanked = false;
        var stop = slides[position];
        switch (stop.Kind)
        {
            case SlideKind.Title:
                IsOnEndingSlide = false;
                StopEndingSlideTimer();
                CurrentVerseIndex = 0;
                IsTitleSlide = true;
                break;
            case SlideKind.End:
                IsTitleSlide = false;
                IsOnEndingSlide = true;
                StartEndingSlideTimer();
                break;
            default:
                IsTitleSlide = false;
                IsOnEndingSlide = false;
                StopEndingSlideTimer();
                CurrentVerseIndex = stop.Start;
                break;
        }

        RaiseSlideChanged();
    }

    private void EndShow()
    {
        Continuation?.ShowEnded();
        IsBlanked = false;
        StopEndingSlideTimer();
        IsOnEndingSlide = false;
        CurrentVerseIndex = 0;
        IsTitleSlide = ShowsTitleSlide;
        IsDisplayWindowOpen = false;
        DisplayWindowCloseRequested?.Invoke();
    }

    private void StartEndingSlideTimer()
    {
        StopEndingSlideTimer(); // Clean up any existing timer

        if (ActiveProfile?.EndingSlideAutoCloseDuration > 0)
        {
            EndingSlideCountdown = ActiveProfile.EndingSlideAutoCloseDuration;

            _endingSlideTimer = new System.Timers.Timer(1000); // 1 second interval
            _endingSlideTimer.Elapsed += OnEndingSlideTimerElapsed;
            _endingSlideTimer.AutoReset = true;
            _endingSlideTimer.Start();
        }
    }

    private void OnEndingSlideTimerElapsed(object? sender, System.Timers.ElapsedEventArgs e)
    {
        EndingSlideCountdown--;

        if (EndingSlideCountdown <= 0)
        {
            StopEndingSlideTimer();
            // Request display window close
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                IsDisplayWindowOpen = false;
                DisplayWindowCloseRequested?.Invoke();
            });
        }
    }

    private void StopEndingSlideTimer()
    {
        if (_endingSlideTimer != null)
        {
            _endingSlideTimer.Stop();
            _endingSlideTimer.Elapsed -= OnEndingSlideTimerElapsed;
            _endingSlideTimer.Dispose();
            _endingSlideTimer = null;
        }
        EndingSlideCountdown = 0;
    }

    // Event that DisplayWindow can subscribe to for auto-close
    public event Action? DisplayWindowCloseRequested;

    public void Dispose()
    {
        if (_disposed)
            return;

        // Clean up timers
        StopEndingSlideTimer();

        // Unsubscribe from audio player events to prevent memory leaks
        _audioPlayer.PositionChanged -= OnAudioPositionChanged;
        _audioPlayer.PlaybackEnded -= OnAudioPlaybackEnded;
        _audioPlayer.StateChanged -= OnAudioStateChanged;
        _synchronizer.VerseChangeRequested -= OnSynchronizerVerseChangeRequested;

        _synchronizer?.Dispose();
        _countdown?.Dispose();

        _disposed = true;
    }
}

public enum SlideKind
{
    Title,
    Lyrics,
    End,
}

/// <summary>One stop of a show: the title slide, a screen of lyrics (its sections), or the end slide.</summary>
/// <param name="Start">The index in the hymn's verses where a lyrics screen begins.</param>
public sealed record SlideStop(SlideKind Kind, int Start, IReadOnlyList<Verse> Sections);
