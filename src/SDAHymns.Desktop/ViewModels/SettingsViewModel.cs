using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SDAHymns.Core.Data.Models;
using SDAHymns.Core.Models;
using SDAHymns.Core.Services;
using SDAHymns.Desktop.Localization;
using SDAHymns.Desktop.Rendering;

namespace SDAHymns.Desktop.ViewModels;

/// <summary>A screen the display can open on.</summary>
/// <param name="Bounds">"x,y,w,h": how the choice is remembered.</param>
public sealed record ProjectorChoice(string Bounds, string Label, double Aspect);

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
        RemoteWidgetViewModel? remote = null)
    {
        _settings = settings;
        _profiles = profiles;
        _hymns = hymns;
        _remote = remote;
        Live = live;
    }

    public MainWindowViewModel Live { get; }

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

            PerSlide = _prefs.TextSizePerSlide;
            CeilingOn = _prefs.TextCeilingOn;
            Ceiling = _prefs.TextCeiling;
            AspectMode = _prefs.AspectMode;
            Language = _prefs.Language;
            Advanced = _prefs.AdvancedSettings;
            ShowCard = _remote?.ShowCard ?? _prefs.ShowCard;
            RemoteSize = _remote is { IsCollapsed: true } ? "bar" : _remote is { ShowNumberPad: false } ? "compact" : "normal";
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

    [ObservableProperty]
    private bool _perSlide;

    [ObservableProperty]
    private bool _ceilingOn;

    [ObservableProperty]
    private int _ceiling = 96;

    partial void OnPerSlideChanged(bool value) => ApplyTextSize();

    partial void OnCeilingOnChanged(bool value) => ApplyTextSize();

    partial void OnCeilingChanged(int value) => ApplyTextSize();

    [RelayCommand]
    private void SetPerSlide(string value) => PerSlide = value == "slide";

    private void ApplyTextSize()
    {
        TextSize.Set(PerSlide, CeilingOn ? Math.Clamp(Ceiling, 24, 400) : 0);
        _prefs.TextSizePerSlide = PerSlide;
        _prefs.TextCeilingOn = CeilingOn;
        _prefs.TextCeiling = Ceiling;
        Save();
    }

    // ------------------------------------------------------------------ Ecran

    public ObservableCollection<ProjectorChoice> Projectors { get; } = [];

    [ObservableProperty]
    private ProjectorChoice? _projector;

    /// <summary>The window lists the screens it can see.</summary>
    public void SetScreens(IEnumerable<ProjectorChoice> screens)
    {
        _loading = true;
        Projectors.Clear();
        foreach (var screen in screens)
        {
            Projectors.Add(screen);
        }

        Projector = Projectors.FirstOrDefault(p => p.Bounds == _prefs.ProjectorScreen) ?? Projectors.LastOrDefault();
        _loading = false;
        ApplyAspect();
    }

    partial void OnProjectorChanged(ProjectorChoice? value)
    {
        if (_loading || value is null)
        {
            return;
        }

        _prefs.ProjectorScreen = value.Bounds;
        Services.DisplayHost.PreferredScreen = value.Bounds;
        ApplyAspect();
        Save();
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

    /// <summary>"normal", "compact" (no number pad), "bar".</summary>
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

        _remote.SetCollapsed(size == "bar");
        if ((size == "compact") == _remote.ShowNumberPad)
        {
            _remote.ToggleNumberPadCommand.Execute(null);
        }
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
        LanguageChanged = true;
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

    public bool AutoContinue
    {
        get => _remote?.Queue.AutoContinue ?? _prefs.QueueAutoContinue;
        set
        {
            if (_remote is not null && _remote.Queue.AutoContinue != value)
            {
                _remote.ToggleAutoContinueCommand.Execute(null);
            }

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
    private void ShowPage(string page) => Page = page;

    public string VersionText => Strings.Format("settings.versionNow", ("v", Version));

    public string Version =>
        typeof(SettingsViewModel).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "";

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
