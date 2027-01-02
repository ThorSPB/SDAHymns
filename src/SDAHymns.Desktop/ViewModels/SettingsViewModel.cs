using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SDAHymns.Core.Data.Models;
using SDAHymns.Core.Models;
using SDAHymns.Core.Services;
using SDAHymns.Desktop.Localization;
using SDAHymns.Desktop.Rendering;

namespace SDAHymns.Desktop.ViewModels;

/// <summary>A screen the show can be projected on, drawn where it sits among the others.</summary>
public sealed partial class ProjectorChoice : ObservableObject
{
    public ProjectorChoice(int number, string name, int x, int y, int width, int height, bool isPrimary)
    {
        Number = number;
        Name = name;
        X = x;
        Y = y;
        PixelWidth = width;
        PixelHeight = height;
        IsPrimary = isPrimary;
    }

    /// <summary>"x,y,w,h": how the choice is remembered.</summary>
    public string Bounds => $"{X},{Y},{PixelWidth},{PixelHeight}";

    public int Number { get; }

    public string Name { get; }

    public int X { get; }

    public int Y { get; }

    public int PixelWidth { get; }

    public int PixelHeight { get; }

    public bool IsPrimary { get; }

    public double Aspect => PixelWidth / (double)Math.Max(1, PixelHeight);

    /// <summary>"1920 × 1080".</summary>
    public string Resolution => $"{PixelWidth} × {PixelHeight}";

    /// <summary>Where the screen is drawn on the map.</summary>
    [ObservableProperty]
    private double _left;

    [ObservableProperty]
    private double _top;

    [ObservableProperty]
    private double _width;

    [ObservableProperty]
    private double _height;

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>A screen style in the picker: a profile and a thumbnail of it.</summary>
public sealed partial class StyleChoice(DisplayProfile profile, string label, SlidePreview sample) : ObservableObject
{
    public DisplayProfile Profile { get; } = profile;

    public string Label { get; } = label;

    public SlidePreview Sample { get; } = sample;

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>
/// Settings in two levels (D8, design SPEC §7a): Esențiale - what people touch every week - and,
/// behind the Setări avansate switch, everything else.
/// </summary>
public partial class SettingsViewModel : ViewModelBase
{
    /// <summary>The built-in styles, in the order the picker shows them, with their Romanian names.</summary>
    private static readonly (string Name, string Key)[] BuiltIn =
    [
        ("PowerPoint", "Clasic"),
        ("Modern", "Modern"),
        ("High Contrast", "Contrast mare"),
        ("OBS Stream", "Transmisie (OBS)"),
        ("Bright Room", "Text mare"),
    ];

    private readonly ISettingsService _settings;
    private readonly IDisplayProfileService _profiles;
    private readonly IHymnDisplayService _hymns;
    private readonly RemoteWidgetViewModel? _remote;
    private RemoteWidgetSettings _prefs = new();
    private bool _loading;

    public SettingsViewModel(
        ISettingsService settings,
        IDisplayProfileService profiles,
        IHymnDisplayService hymns,
        MainWindowViewModel live,
        RemoteWidgetViewModel? remote = null,
        UpdateNotice? updates = null,
        Services.UpdateBeacon? beacon = null,
        SDAHymns.Core.Setup.StartWithComputer? start = null)
    {
        _start = start;
        _updates = updates;
        _beacon = beacon;
        _settings = settings;
        _profiles = profiles;
        _hymns = hymns;
        _remote = remote;
        Services.DisplayHost.AspectModeChanged += () => AspectMode = Services.DisplayHost.AspectMode;
        Live = live;
        if (remote is not null)
        {
            // The ⋯ tiles change the size too: Mărime follows.
            remote.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(RemoteWidgetViewModel.IsCompact) or nameof(RemoteWidgetViewModel.IsCollapsed))
                {
                    RemoteSize = RemoteSizeNow();
                }
            };
            remote.Queue.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(ShowQueue.AutoContinue))
                {
                    OnPropertyChanged(nameof(AutoContinue));
                }
            };
        }
    }

    public MainWindowViewModel Live { get; }

    /// <summary>The user's preferences: one object shared with the remote.</summary>
    public RemoteWidgetSettings Prefs => _prefs;

    public void SavePrefs() => Save();

    public async Task InitializeAsync()
    {
        _loading = true;
        try
        {
            if (_remote is not null)
            {
                // One preferences object for the remote and this page, or each would save over the other.
                await _remote.InitializeAsync();
                _prefs = _remote.Settings;
            }
            else
            {
                _prefs = await _settings.LoadRemoteWidgetSettingsAsync();
            }

            SizeMode = _prefs.EffectiveTextSizeMode;
            CeilingOn = _prefs.TextCeilingOn;
            Ceiling = _prefs.TextCeiling;
            AspectMode = _prefs.AspectMode;
            Language = _prefs.Language;
            Advanced = _prefs.AdvancedSettings;
            ShowCard = _remote?.ShowCard ?? _prefs.ShowCard;
            RemoteSize = RemoteSizeNow();
            await LoadStylesAsync();
        }
        finally
        {
            _loading = false;
        }
    }

    private async Task LoadStylesAsync()
    {
        var all = await _profiles.GetAllProfilesAsync();
        var sample = await _hymns.GetHymnByNumberAsync(24, "crestine");
        var verses = sample?.Verses.OrderBy(v => v.DisplayOrder).ToList() ?? [];
        Styles.Clear();
        Custom.Clear();
        foreach (var (name, label) in BuiltIn)
        {
            if (all.FirstOrDefault(p => p.Name == name) is { } profile)
            {
                Styles.Add(Choice(profile, label));
            }
        }

        foreach (var profile in all.Where(p => !p.IsSystemProfile))
        {
            Custom.Add(Choice(profile, profile.Name));
        }

        MarkStyle();

        StyleChoice Choice(DisplayProfile profile, string label) =>
            new(profile, label, new SlidePreview(sample ?? new Hymn { Title = "" }, verses, profile, fourByThree: false, position: profile.ShowHymnTitle ? 1 : 0));
    }

    // ------------------------------------------------------------------ Stil pe ecran

    public ObservableCollection<StyleChoice> Styles { get; } = [];

    /// <summary>PROFILURILE MELE: the user's own profiles.</summary>
    public ObservableCollection<StyleChoice> Custom { get; } = [];

    public bool HasCustom => Custom.Count > 0;

    [RelayCommand]
    private void SelectStyle(StyleChoice choice)
    {
        Live.ActiveProfile = choice.Profile;
        MarkStyle();
    }

    private void MarkStyle()
    {
        foreach (var choice in Styles.Concat(Custom))
        {
            choice.IsSelected = choice.Profile.Id == Live.ActiveProfile?.Id;
        }

        OnPropertyChanged(nameof(HasCustom));
    }

    /// <summary>Personalizează…: a copy of the selected style to change; built-in styles never change.</summary>
    [RelayCommand]
    private async Task CustomiseAsync()
    {
        if (Live.ActiveProfile is not { } current)
        {
            return;
        }

        var copy = await _profiles.DuplicateProfileAsync(current.Id, Strings.Format("settings.copyName", ("name", Styles.FirstOrDefault(s => s.Profile.Id == current.Id)?.Label ?? current.Name)));
        Advanced = true;
        await LoadStylesAsync();
        Live.ActiveProfile = copy;
        MarkStyle();
        EditProfilesRequested?.Invoke();
    }

    /// <summary>The window opens the profile editor (Profiluri de afișare).</summary>
    public event Action? EditProfilesRequested;

    // ------------------------------------------------------------------ Mărimea textului (D6)

    /// <summary>"hymn", "balanced" or "slide" (D21).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PerSlide), nameof(IsBalancedSize), nameof(IsHymnSize))]
    private string _sizeMode = "hymn";

    public bool PerSlide => SizeMode == "slide";

    public bool IsBalancedSize => SizeMode == "balanced";

    public bool IsHymnSize => SizeMode == "hymn";

    [ObservableProperty]
    private bool _ceilingOn;

    [ObservableProperty]
    private int _ceiling = 86;

    partial void OnSizeModeChanged(string value) => ApplyTextSize();

    partial void OnCeilingOnChanged(bool value) => ApplyTextSize();

    partial void OnCeilingChanged(int value) => ApplyTextSize();

    [RelayCommand]
    private void SetPerSlide(string value) => SizeMode = value is "slide" or "balanced" ? value : "hymn";

    private void ApplyTextSize()
    {
        // While the page loads, these properties are filled one by one: writing back then put the ones not
        // filled yet over the saved ones. The size mode came first, so opening the main window with
        // Echilibrat on switched "Niciodată mai mare de" off, every time (D36).
        if (_loading)
        {
            return;
        }

        TextSize.Set(SizeMode, CeilingOn ? Math.Clamp(Ceiling, 24, 400) : 0);
        _prefs.TextSizeMode = SizeMode;
        _prefs.TextSizePerSlide = PerSlide;
        _prefs.TextCeilingOn = CeilingOn;
        _prefs.TextCeiling = Ceiling;
        Save();
    }

    // ------------------------------------------------------------------ Ecran

    public ObservableCollection<ProjectorChoice> Projectors { get; } = [];

    /// <summary>The map's size: the screens drawn to scale inside it.</summary>
    public const double MapWidth = 420;

    public const double MapHeight = 150;

    /// <summary>The first chosen screen (its shape decides "Automat").</summary>
    public ProjectorChoice? Projector => Projectors.FirstOrDefault(p => p.IsSelected) ?? Projectors.FirstOrDefault(p => !p.IsPrimary) ?? Projectors.FirstOrDefault();

    /// <summary>The window lists the screens it can see; they are laid out to scale, as Windows shows them.</summary>
    public void SetScreens(IReadOnlyList<ProjectorChoice> screens)
    {
        Projectors.Clear();
        if (screens.Count == 0)
        {
            return;
        }

        var minX = screens.Min(sc => sc.X);
        var minY = screens.Min(sc => sc.Y);
        var spanX = screens.Max(sc => sc.X + sc.PixelWidth) - minX;
        var spanY = screens.Max(sc => sc.Y + sc.PixelHeight) - minY;
        var scale = Math.Min((MapWidth - 8) / spanX, (MapHeight - 8) / spanY);
        var offsetX = (MapWidth - spanX * scale) / 2;
        var offsetY = (MapHeight - spanY * scale) / 2;
        var chosen = _prefs.ProjectorScreens.Count > 0 ? _prefs.ProjectorScreens : (_prefs.ProjectorScreen is { } one ? [one] : []);
        foreach (var screen in screens)
        {
            screen.Left = offsetX + (screen.X - minX) * scale + 2;
            screen.Top = offsetY + (screen.Y - minY) * scale + 2;
            screen.Width = screen.PixelWidth * scale - 4;
            screen.Height = screen.PixelHeight * scale - 4;
            screen.IsSelected = chosen.Contains(screen.Bounds);
            Projectors.Add(screen);
        }

        // Nothing chosen yet: the screen that is not the primary one, as the display has always opened there.
        if (!Projectors.Any(p => p.IsSelected) && (Projectors.FirstOrDefault(p => !p.IsPrimary) ?? Projectors.FirstOrDefault()) is { } first)
        {
            first.IsSelected = true;
        }

        OnPropertyChanged(nameof(Projector));
        OnPropertyChanged(nameof(MirrorCount));
        ApplyAspect();
    }

    /// <summary>A screen on the map: chosen or not. Several chosen = the show is mirrored on each.</summary>
    [RelayCommand]
    private void ToggleProjector(ProjectorChoice screen)
    {
        screen.IsSelected = !screen.IsSelected;
        if (!Projectors.Any(p => p.IsSelected))
        {
            screen.IsSelected = true;   // at least one: a show has to go somewhere
        }

        _prefs.ProjectorScreens = Projectors.Where(p => p.IsSelected).Select(p => p.Bounds).ToList();
        _prefs.ProjectorScreen = _prefs.ProjectorScreens.FirstOrDefault();
        Services.DisplayHost.PreferredScreens = _prefs.ProjectorScreens;
        OnPropertyChanged(nameof(Projector));
        OnPropertyChanged(nameof(MirrorCount));
        ApplyAspect();
        Save();
    }

    /// <summary>"Oglindit pe 2 ecrane" when more than one is chosen.</summary>
    public string MirrorCount
    {
        get
        {
            var n = Projectors.Count(p => p.IsSelected);
            return n > 1 ? Strings.Format("settings.mirrored", ("n", n)) : Strings.Get("settings.projectorHelp");
        }
    }

    /// <summary>A projector in a window of its own, for OBS or a stream.</summary>
    public bool ProjectorWindow
    {
        get => _prefs.ProjectorWindow;
        set
        {
            _prefs.ProjectorWindow = value;
            Services.DisplayHost.WindowedProjector = value;
            OnPropertyChanged();
            Save();
        }
    }

    /// <summary>The projectors stay above the other programs; off, they come forward at every slide (D43).</summary>
    public bool ProjectorOnTop
    {
        get => _prefs.ProjectorOnTop;
        set
        {
            _prefs.ProjectorOnTop = value;
            Services.DisplayHost.KeepOnTop = value;
            OnPropertyChanged();
            Save();
        }
    }

    /// <summary>macOS gives a full-screen window a space of its own, where nothing covers it.</summary>
    public static bool CanKeepProjectorOnTop => !OperatingSystem.IsMacOS();

    /// <summary>One projector window kept in Alt+Tab and the taskbar, from the next show on (D37).</summary>
    public bool ProjectorInAltTab
    {
        get => _prefs.ProjectorInAltTab;
        set
        {
            _prefs.ProjectorInAltTab = value;
            Services.DisplayHost.ProjectorInAltTab = value;
            OnPropertyChanged();
            Save();
        }
    }

    /// <summary>"auto", "16:9", "4:3".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAutoAspect), nameof(Is169), nameof(Is43))]
    private string _aspectMode = "auto";

    public bool IsAutoAspect => AspectMode == "auto";

    public bool Is169 => AspectMode == "16:9";

    public bool Is43 => AspectMode == "4:3";

    [RelayCommand]
    private void SetAspect(string mode)
    {
        AspectMode = mode;
        _prefs.AspectMode = mode;
        Services.DisplayHost.AspectMode = mode;
        ApplyAspect();
        Save();
    }

    /// <summary>Automat: 4:3 when the projector is closer to 4:3 than to 16:9.</summary>
    private void ApplyAspect()
    {
        Live.IsAspectRatio43 = AspectMode switch
        {
            "4:3" => true,
            "16:9" => false,
            _ => Projector is { } p ? Math.Abs(p.Aspect - 4.0 / 3) < Math.Abs(p.Aspect - 16.0 / 9) : Live.IsAspectRatio43,
        };
    }

    // ------------------------------------------------------------------ Telecomanda

    /// <summary>The remote's size as it is: the bar, the compact remote (D33), or the normal one.</summary>
    private string RemoteSizeNow() => _remote is { IsCollapsed: true } ? "bar" : _remote is { IsCompact: true } ? "compact" : "normal";

    /// <summary>"normal", "compact" (the old Imnuri AZS face, D33), "bar".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNormalRemote), nameof(IsCompactRemote), nameof(IsBarRemote))]
    private string _remoteSize = "normal";

    public bool IsNormalRemote => RemoteSize == "normal";

    public bool IsCompactRemote => RemoteSize == "compact";

    public bool IsBarRemote => RemoteSize == "bar";

    [RelayCommand]
    private void SetRemoteSize(string size)
    {
        RemoteSize = size;
        if (_remote is null)
        {
            return;
        }

        // Into the bar: collapse. Out of it: the size is set while the remote is still a bar, then it opens
        // already in that size.
        if (size == "bar")
        {
            _remote.SetCollapsed(true);
            return;
        }

        _remote.IsCompact = size == "compact";
        _remote.SetCollapsed(false);
    }

    /// <summary>The compact remote with one plain field instead of Deschidere / Închidere (D36).</summary>
    public bool CompactSingle
    {
        get => _remote?.CompactSingle ?? _prefs.CompactSingle;
        set
        {
            if (value == CompactSingle)
            {
                return;
            }

            if (_remote is not null)
            {
                _remote.SetCompactSingle(value);
            }
            else
            {
                _prefs.CompactSingle = value;
                SavePrefs();
            }

            OnPropertyChanged();
        }
    }

    /// <summary>Coada și istoricul: beside the remote, or in the keypad's place (D34).</summary>
    public bool PanelsBeside => _remote?.Settings.PanelsBeside ?? _prefs.PanelsBeside;

    public bool PanelsInPad => !PanelsBeside;

    [RelayCommand]
    private void SetPanelsBeside(string where)
    {
        var beside = where == "beside";
        if (_remote is not null)
        {
            _remote.SetPanelsBeside(beside);
        }
        else
        {
            _prefs.PanelsBeside = beside;
            SavePrefs();
        }

        OnPropertyChanged(nameof(PanelsBeside));
        OnPropertyChanged(nameof(PanelsInPad));
    }

    /// <summary>Mărimea telecomenzii (D35): the whole remote scaled evenly, 100 / 90 / 80 / 70 %.</summary>
    public int RemoteScale => _remote?.Settings.Scale ?? _prefs.Scale;

    public bool IsScale100 => RemoteScale >= 100;

    public bool IsScale90 => RemoteScale == 90;

    public bool IsScale80 => RemoteScale == 80;

    public bool IsScale70 => RemoteScale == 70;

    [RelayCommand]
    private void SetRemoteScale(string percent)
    {
        var scale = int.Parse(percent, System.Globalization.CultureInfo.InvariantCulture);
        if (_remote is not null)
        {
            _remote.SetScale(scale);
        }
        else
        {
            _prefs.Scale = scale;
            SavePrefs();
        }

        OnPropertyChanged(nameof(RemoteScale));
        OnPropertyChanged(nameof(IsScale100));
        OnPropertyChanged(nameof(IsScale90));
        OnPropertyChanged(nameof(IsScale80));
        OnPropertyChanged(nameof(IsScale70));
    }

    [ObservableProperty]
    private bool _showCard = true;

    partial void OnShowCardChanged(bool value)
    {
        if (!_loading && _remote is not null && _remote.ShowCard != value)
        {
            _remote.ToggleCardCommand.Execute(null);
        }
    }

    // ------------------------------------------------------------------ Limbă

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRomanian), nameof(IsEnglish))]
    private string _language = "ro";

    public bool IsRomanian => Language == "ro";

    public bool IsEnglish => Language == "en";

    /// <summary>The language changed in this session: it applies on the next start.</summary>
    [ObservableProperty]
    private bool _languageChanged;

    [RelayCommand]
    private void SetLanguage(string language)
    {
        if (Language == language)
        {
            return;
        }

        Language = language;
        _prefs.Language = language;
        Strings.Use(language);   // live: every label re-binds (StrExtension), view models re-word
        OnPropertyChanged(nameof(StartText));
        OnPropertyChanged(nameof(StartHelp));
        OnPropertyChanged(nameof(RepairHelp));
        Save();
    }

    // ------------------------------------------------------------------ Setări avansate

    [ObservableProperty]
    private bool _advanced;

    partial void OnAdvancedChanged(bool value)
    {
        _prefs.AdvancedSettings = value;
        Save();
    }

    /// <summary>The queue's one switch (the remote remembers it); without a remote, the preference itself.</summary>
    public bool AutoContinue
    {
        get => _remote?.Queue.AutoContinue ?? _prefs.QueueGoesOn;
        set
        {
            if (_remote is not null)
            {
                _remote.Queue.AutoContinue = value;
                return;
            }

            _prefs.QueueGoesOn = value;
            Save();
            OnPropertyChanged();
        }
    }

    /// <summary>Which page the right side shows: "essentials", "queue", "about".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEssentials), nameof(IsQueuePage), nameof(IsAboutPage), nameof(IsProfilesPage), nameof(IsShortcutsPage), nameof(IsAudioPage), nameof(IsHostedPage))]
    private string _page = "essentials";

    public bool IsProfilesPage => Page == "profiles";

    public bool IsShortcutsPage => Page == "shortcuts";

    public bool IsAudioPage => Page == "audio";

    /// <summary>A page drawn by its own view (Views/Settings), hosted in the settings view.</summary>
    public bool IsHostedPage => IsProfilesPage || IsShortcutsPage || IsAudioPage;

    public bool IsEssentials => Page == "essentials";

    public bool IsQueuePage => Page == "queue";

    public bool IsAboutPage => Page == "about";

    [RelayCommand]
    private void ShowPage(string page)
    {
        if (page != Page)
        {
            PageChanging?.Invoke();
            Page = page;
        }
    }

    /// <summary>About to move to another page: the main window's Back can return.</summary>
    public event Action? PageChanging;

    private readonly UpdateNotice? _updates;
    private readonly Services.UpdateBeacon? _beacon;

    public string VersionText => Strings.Format(IsDevChannel ? "settings.versionDev" : "settings.versionNow", ("v", Version));

    /// <summary>The installed version as Velopack knows it ("0.22.1-dev.4"), else the assembly's.</summary>
    public string Version => _updates?.CurrentVersion is { Length: > 0 } installed
        ? installed
        : typeof(SettingsViewModel).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "";

    // ------------------------------------------------------------------ Canal de actualizări (D22)

    public bool IsDevChannel => _updates?.Channel == "dev";

    public bool IsStableChannel => !IsDevChannel;

    /// <summary>Stabil | Dezvoltare: kept in the preferences; the switch asks the new channel at once.</summary>
    // ------------------------------------------------------------------ Pornește odată cu calculatorul (D42)

    private readonly SDAHymns.Core.Setup.StartWithComputer? _start;

    public bool CanStartWithComputer => _start is not null;

    public string StartText => Strings.Format("settings.start", ("os",
        OperatingSystem.IsWindows() ? "Windows" : OperatingSystem.IsMacOS() ? "macOS" : Strings.Get("settings.start.computer")));

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StartHelp))]
    private bool _startRefused;

    public string StartHelp => Strings.Get(StartRefused ? "settings.start.refused" : "settings.start.help");

    /// <summary>Asked of the system each time: it can be switched off in Task Manager too.</summary>
    public bool StartsWithComputer
    {
        get => Ask(() => _start?.IsOn == true);
        set
        {
            StartRefused = !Ask(() =>
            {
                _start?.Set(value);
                return true;
            });
            OnPropertyChanged();
        }
    }

    /// <summary>The page is opened: Task Manager may have had the last word since.</summary>
    public void LookAtStart()
    {
        StartRefused = false;
        OnPropertyChanged(nameof(StartsWithComputer));
    }

    private static bool Ask(Func<bool> system)
    {
        try
        {
            return system();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Services.ErrorLog.Write("start with the computer", ex);
            return false;
        }
    }

    // ------------------------------------------------------------------ Repară (D39)

    /// <summary>An installed app; a copy run from a folder has nothing to be repaired from.</summary>
    public bool CanRepair => _updates?.CanRepair == true;

    /// <summary>Pressed once: the row says what will happen and asks again.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RepairHelp))]
    private bool _isRepairAsked;

    [ObservableProperty]
    private bool _isRepairing;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RepairHelp))]
    private bool _repairFailed;

    public string RepairHelp => Strings.Get(RepairFailed ? "settings.repair.failed" : IsRepairAsked ? "settings.repair.sure" : "settings.repair.help");

    [RelayCommand]
    private void AskRepair()
    {
        RepairFailed = false;
        IsRepairAsked = true;
    }

    [RelayCommand]
    private void CancelRepair() => IsRepairAsked = false;

    [RelayCommand]
    private async Task RepairAsync()
    {
        if (_updates is null || IsRepairing)
        {
            return;
        }

        IsRepairing = true;
        try
        {
            // The app's files now, by Velopack; the hymns at the start that follows.
            SDAHymns.Core.Data.UserDatabase.AskRepair(DataFolder);
            RepairFailed = !await _updates.RepairAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Services.ErrorLog.Write("repair", ex);
            RepairFailed = true;
        }
        finally
        {
            IsRepairing = IsRepairAsked = false;
        }
    }

    /// <summary>Tests: not the real user's.</summary>
    internal string DataFolder { get; set; } = SDAHymns.Core.Data.UserDatabase.DefaultDirectory();

    [RelayCommand]
    private void SetUpdateChannel(string channel)
    {
        channel = channel == "dev" ? "dev" : "stable";
        _prefs.UpdateChannel = channel;
        _prefs.UpdateChannelChosenAt = _updates?.CurrentVersion;
        _updates?.UseChannel(channel);
        if (_beacon is not null && _updates is not null)
        {
            _beacon.Channel = _updates.Channel;
        }

        OnPropertyChanged(nameof(IsDevChannel));
        OnPropertyChanged(nameof(IsStableChannel));
        OnPropertyChanged(nameof(VersionText));
        Save();
    }

    private async void Save()
    {
        if (_loading)
        {
            return;
        }

        try
        {
            await _settings.SaveRemoteWidgetSettingsAsync(_prefs);
        }
        catch (Exception)
        {
            // A preference that fails to save is a convenience lost, not a broken show.
        }
    }
}
