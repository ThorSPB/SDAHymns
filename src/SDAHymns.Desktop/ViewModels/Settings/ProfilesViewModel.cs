using System.Collections.ObjectModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using Avalonia;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SDAHymns.Core.Data.Models;
using SDAHymns.Core.Services;
using SDAHymns.Desktop.Localization;

namespace SDAHymns.Desktop.ViewModels.Settings;

/// <summary>A profile in the left column: a built-in style or one of the user's.</summary>
public sealed partial class ProfileItem(DisplayProfile profile, bool builtIn, string nameKey, string descriptionKey) : ObservableObject
{
    /// <summary>As saved.</summary>
    public DisplayProfile Profile { get; internal set; } = profile;

    public bool IsBuiltIn { get; } = builtIn;

    public string Name => IsBuiltIn ? Strings.Get(nameKey) : Profile.Name;

    /// <summary>A style's one-line description; a copy's "pornit din „Clasic”".</summary>
    public string Description => descriptionKey.Length == 0 ? "" : IsBuiltIn ? Strings.Get(descriptionKey) : Strings.Format("profiles.basedOn", ("p", Strings.Get(descriptionKey)));

    public bool HasDescription => Description.Length > 0;

    [ObservableProperty]
    private SlidePreview? _thumb;

    [ObservableProperty]
    private bool _isSelected;

    /// <summary>PE ECRAN: the live show uses it.</summary>
    [ObservableProperty]
    private bool _isActive;

    /// <summary>Changed and not saved yet.</summary>
    [ObservableProperty]
    private bool _isDirty;

    internal void Reword()
    {
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Description));
        OnPropertyChanged(nameof(HasDescription));
    }
}

/// <summary>An option of a select: a stored value and its label's string key.</summary>
public sealed record Choice(string Value, string LabelKey)
{
    public string Label => Strings.Get(LabelKey);

    public override string ToString() => Label;
}

/// <summary>A sample hymn for the preview.</summary>
public sealed record SampleHymn(Hymn Hymn, List<Verse> Verses)
{
    public string Label => $"{Hymn.Number} · {Hymn.Title}";
}

/// <summary>
/// Setări › Profiluri de afișare (design boards 05, 06; SPEC §7, §7a): the built-in styles first
/// (read-only: their one action is <i>Duplică pentru a personaliza</i>), then the user's profiles;
/// six tabs edit the <see cref="DisplayProfile"/> fields, a live preview draws the real
/// <see cref="Views.SlideView"/>. Edits stay in a draft per profile until Salvează; saving puts the
/// new values on the live show at once.
/// </summary>
public sealed partial class ProfilesViewModel : ObservableObject
{
    /// <summary>The built-in styles, in the design's order, with their names and descriptions.</summary>
    public static readonly IReadOnlyList<(string Name, string Key)> BuiltIn =
    [
        ("PowerPoint", "preset.clasic"),
        ("Modern", "preset.modern"),
        ("High Contrast", "preset.contrast"),
        ("OBS Stream", "preset.stream"),
        ("Bright Room", "preset.large"),
    ];

    /// <summary>The preview's samples: a stanza with its refrain, a refrain on its own, a continuation, a long stanza, a short one.</summary>
    public static readonly int[] SampleNumbers = [24, 471, 463, 583, 381];

    private readonly Func<IDisplayProfileService> _profiles;
    private readonly Func<IHymnDisplayService> _hymns;
    private readonly Dictionary<int, DisplayProfile> _drafts = [];
    private SampleHymn? _thumbSample;
    private bool _loaded;

    public ProfilesViewModel(Func<IDisplayProfileService> profiles, Func<IHymnDisplayService> hymns, MainWindowViewModel live)
    {
        _profiles = profiles;
        _hymns = hymns;
        Live = live;
        PreviewFourByThree = live.IsAspectRatio43;
        Strings.LanguageChanged += Reword;

        // A style picked in Esențiale (or by the remote) moves PE ECRAN here too.
        live.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainWindowViewModel.ActiveProfile))
            {
                MarkActive();
            }
        };
        Rendering.TextSize.Changed += () =>
        {
            OnPropertyChanged(nameof(SizeNote));
            OnPropertyChanged(nameof(HasSizeNote));
        };
    }

    public MainWindowViewModel Live { get; }

    /// <summary>The profiles changed on disk (saved, duplicated, deleted, imported): the style picker reloads.</summary>
    public event Action? ProfilesChanged;

    public ObservableCollection<ProfileItem> Styles { get; } = [];

    public ObservableCollection<ProfileItem> Mine { get; } = [];

    public bool HasMine => Mine.Count > 0;

    public ObservableCollection<SampleHymn> Samples { get; } = [];

    /// <summary>The profile to select on the next load (Personalizează… in Esențiale).</summary>
    public int? PendingSelect { get; set; }

    public async Task LoadAsync()
    {
        if (Samples.Count == 0)
        {
            var hymns = _hymns();
            foreach (var number in SampleNumbers)
            {
                if (await hymns.GetHymnByNumberAsync(number, "crestine") is { } hymn)
                {
                    Samples.Add(new SampleHymn(hymn, hymn.Verses.OrderBy(v => v.DisplayOrder).ToList()));
                }
            }

            _thumbSample = Samples.FirstOrDefault();
            _sample = Samples.FirstOrDefault();
        }

        var all = await _profiles().GetAllProfilesAsync();
        Styles.Clear();
        foreach (var (name, key) in BuiltIn)
        {
            if (all.FirstOrDefault(p => p.Name == name && p.IsSystemProfile) is { } profile)
            {
                Styles.Add(Item(profile, true, key, key + ".desc"));
            }
        }

        Mine.Clear();
        foreach (var profile in all.Where(p => !p.IsSystemProfile).OrderBy(p => p.CreatedAt).ThenBy(p => p.Id))
        {
            // A copy keeps its style's description (DuplicateProfileAsync): that says where it started.
            var origin = all.FirstOrDefault(p => p.IsSystemProfile && p.Description.Length > 0 && p.Description == profile.Description);
            var originKey = origin is null ? "" : BuiltIn.FirstOrDefault(b => b.Name == origin.Name).Key ?? "";
            Mine.Add(Item(profile, false, "", originKey));
        }

        foreach (var id in _drafts.Keys.Where(id => !Mine.Any(m => m.Profile.Id == id)).ToList())
        {
            _drafts.Remove(id);
        }

        OnPropertyChanged(nameof(HasMine));
        MarkActive();

        var want = PendingSelect ?? (_loaded ? Selected?.Profile.Id : null) ?? Live.ActiveProfile?.Id;
        PendingSelect = null;
        _loaded = true;
        Select(All.FirstOrDefault(i => i.Profile.Id == want) ?? Styles.FirstOrDefault() ?? Mine.FirstOrDefault());

        ProfileItem Item(DisplayProfile profile, bool builtIn, string nameKey, string descriptionKey) =>
            new(profile, builtIn, nameKey, descriptionKey)
            {
                Thumb = Thumbnail(profile),
                IsDirty = !builtIn && _drafts.ContainsKey(profile.Id),
            };
    }

    private IEnumerable<ProfileItem> All => Styles.Concat(Mine);

    private SlidePreview? Thumbnail(DisplayProfile profile) =>
        _thumbSample is { } s ? new SlidePreview(s.Hymn, s.Verses, profile, fourByThree: false, position: profile.ShowHymnTitle ? 1 : 0) : null;

    private void MarkActive()
    {
        foreach (var item in All)
        {
            item.IsActive = item.Profile.Id == Live.ActiveProfile?.Id;
        }

        OnPropertyChanged(nameof(IsActive));
        OnPropertyChanged(nameof(Status));
    }

    // ------------------------------------------------------------------ selection and the draft

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReadOnly), nameof(IsEditable), nameof(IsActive), nameof(CanDelete), nameof(Status), nameof(CanSave))]
    private ProfileItem? _selected;

    /// <summary>The profile being edited: a copy of the saved one, changed by the tabs.</summary>
    public DisplayProfile Draft { get; private set; } = new();

    /// <summary>A built-in style: nothing can be changed, only duplicated.</summary>
    public bool IsReadOnly => Selected?.IsBuiltIn ?? true;

    public bool IsEditable => !IsReadOnly;

    public bool IsActive => Selected?.IsActive == true;

    public bool CanDelete => Selected is { IsBuiltIn: false };

    [RelayCommand]
    public void Select(ProfileItem? item)
    {
        ConfirmingDelete = false;
        if (item != Selected)
        {
            Toast = null;
        }

        foreach (var other in All)
        {
            other.IsSelected = other == item;
        }

        Selected = item;
        Draft = item is null ? new DisplayProfile() : _drafts.TryGetValue(item.Profile.Id, out var draft) ? draft : Clone(item.Profile);
        IsDirty = item?.IsDirty == true;
        NameText = item is { IsBuiltIn: false } ? Draft.Name : item?.Name ?? "";
        NameError = null;
        _lastEdited = null;
        OnDraftReplaced();
        RaiseUndo();
    }

    /// <summary>Every field reads the new draft.</summary>
    private void OnDraftReplaced()
    {
        OnPropertyChanged(string.Empty);
        RebuildPreview();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Status), nameof(CanSave))]
    private bool _isDirty;

    public bool CanSave => IsDirty && IsEditable;

    /// <summary>The footer's line: saved, in use, or not saved yet.</summary>
    public string Status => IsDirty
        ? Strings.Get(IsActive ? "profiles.unsaved" : "profiles.unsavedShort")
        : Strings.Get(IsActive ? "profiles.saved" : "profiles.savedOnly");

    /// <summary>Applies one field's change to the draft: marks it dirty and redraws the preview.</summary>
    private void Edit<T>(T current, T value, Action<T> set, [CallerMemberName] string? name = null)
    {
        if (IsReadOnly || EqualityComparer<T>.Default.Equals(current, value) || Selected is not { } item)
        {
            // A built-in style never changes; the control reads the value back.
            OnPropertyChanged(name);
            return;
        }

        Remember(item, name);
        set(value);
        _drafts[item.Profile.Id] = Draft;
        item.IsDirty = true;
        IsDirty = true;
        OnPropertyChanged(name);
        RebuildPreview();
        RaiseUndo();
    }

    // ------------------------------------------------------------------ undo / redo (D26)

    /// <summary>Each look's history of drafts: what Ctrl Z goes back to, what Ctrl Y goes forward to.</summary>
    private readonly Dictionary<int, (Stack<DisplayProfile> Undo, Stack<DisplayProfile> Redo)> _history = [];

    private string? _lastEdited;
    private long _lastEditAt;

    /// <summary>One drag of a slider, or one burst of typing in a field, is one step.</summary>
    private static readonly TimeSpan StepGap = TimeSpan.FromMilliseconds(700);

    private (Stack<DisplayProfile> Undo, Stack<DisplayProfile> Redo) HistoryOf(ProfileItem item)
    {
        if (!_history.TryGetValue(item.Profile.Id, out var history))
        {
            history = ([], []);
            _history[item.Profile.Id] = history;
        }

        return history;
    }

    /// <summary>Before a change: the draft as it was, unless this continues the same field's change.</summary>
    private void Remember(ProfileItem item, string? field)
    {
        var now = System.Diagnostics.Stopwatch.GetTimestamp();
        var continues = field is not null && field == _lastEdited
            && System.Diagnostics.Stopwatch.GetElapsedTime(_lastEditAt, now) < StepGap;
        _lastEdited = field;
        _lastEditAt = now;
        if (continues)
        {
            return;
        }

        var (undo, redo) = HistoryOf(item);
        undo.Push(Clone(Draft));
        redo.Clear();
    }

    public bool CanUndo => Selected is { } item && IsEditable && _history.TryGetValue(item.Profile.Id, out var h) && h.Undo.Count > 0;

    public bool CanRedo => Selected is { } item && IsEditable && _history.TryGetValue(item.Profile.Id, out var h) && h.Redo.Count > 0;

    private void RaiseUndo()
    {
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
        UndoCommand.NotifyCanExecuteChanged();
        RedoCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Ctrl Z / the undo button: the draft before the last change.</summary>
    [RelayCommand(CanExecute = nameof(CanUndo))]
    private void Undo() => Step(back: true);

    /// <summary>Ctrl Y, Ctrl Shift Z / the redo button: the change undone last, again.</summary>
    [RelayCommand(CanExecute = nameof(CanRedo))]
    private void Redo() => Step(back: false);

    private void Step(bool back)
    {
        if (Selected is not { } item)
        {
            return;
        }

        var (undo, redo) = HistoryOf(item);
        var from = back ? undo : redo;
        if (from.Count == 0)
        {
            return;
        }

        (back ? redo : undo).Push(Clone(Draft));
        Draft = from.Pop();
        _lastEdited = null;
        var changed = !Same(Draft, item.Profile);
        if (changed)
        {
            _drafts[item.Profile.Id] = Draft;
        }
        else
        {
            _drafts.Remove(item.Profile.Id);
        }

        item.IsDirty = changed;
        IsDirty = changed;
        NameText = Draft.Name;
        OnDraftReplaced();
        RaiseUndo();
    }

    /// <summary>The same look, value for value (the save time aside).</summary>
    private static bool Same(DisplayProfile a, DisplayProfile b) =>
        typeof(DisplayProfile).GetProperties()
            .Where(p => p.CanRead && p.CanWrite && p.Name is not (nameof(DisplayProfile.UpdatedAt) or nameof(DisplayProfile.CreatedAt)))
            .All(p => Equals(p.GetValue(a), p.GetValue(b)));

    // ------------------------------------------------------------------ name

    [ObservableProperty]
    private string _nameText = "";

    partial void OnNameTextChanged(string value)
    {
        if (IsReadOnly || Selected is not { } item || value == Draft.Name)
        {
            return;
        }

        Edit(Draft.Name, value, v => Draft.Name = v, nameof(NameText));
        NameError = string.IsNullOrWhiteSpace(value) ? Strings.Get("profiles.nameEmpty")
            : NameTaken(value.Trim(), item.Profile.Id) ? Strings.Get("profiles.nameTaken") : null;
    }

    /// <summary>"Există deja un profil cu acest nume" (components board 2).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNameError))]
    private string? _nameError;

    public bool HasNameError => NameError is not null;

    private bool NameTaken(string name, int except) =>
        All.Any(i => i.Profile.Id != except && (string.Equals(i.Profile.Name, name, StringComparison.OrdinalIgnoreCase)
                                               || string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase)));

    private string UniqueName(string wanted)
    {
        var name = wanted.Length > 90 ? wanted[..90] : wanted;
        for (var n = 2; NameTaken(name, -1); n++)
        {
            name = $"{wanted} ({n})";
        }

        return name;
    }

    // ------------------------------------------------------------------ tabs

    /// <summary>"text", "layout", "colours", "background", "slides", "effects".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTextTab), nameof(IsLayoutTab), nameof(IsColoursTab), nameof(IsBackgroundTab), nameof(IsSlidesTab), nameof(IsEffectsTab), nameof(SafeAreaVisible))]
    private string _tab = "text";

    public bool IsTextTab => Tab == "text";

    public bool IsLayoutTab => Tab == "layout";

    public bool IsColoursTab => Tab == "colours";

    public bool IsBackgroundTab => Tab == "background";

    public bool IsSlidesTab => Tab == "slides";

    public bool IsEffectsTab => Tab == "effects";

    [RelayCommand]
    private void ShowTab(string tab) => Tab = tab;

    // ------------------------------------------------------------------ Text

    public ObservableCollection<string> Fonts { get; } = ["Georgia", "Gelasio", "Atkinson Hyperlegible Next"];

    /// <summary>The window adds the fonts installed on this computer.</summary>
    public void AddFonts(IEnumerable<string> names)
    {
        foreach (var name in names.Where(n => !Fonts.Contains(n, StringComparer.OrdinalIgnoreCase)).Order(StringComparer.CurrentCulture))
        {
            Fonts.Add(name);
        }

        OnPropertyChanged(nameof(FontFamily));
    }

    public string FontFamily
    {
        get => Draft.FontFamily;
        set
        {
            if (value is null)
            {
                return;
            }

            Edit(Draft.FontFamily, value, v => Draft.FontFamily = v);
            OnPropertyChanged(nameof(FontHelp));
        }
    }

    /// <summary>Georgia falls back to the bundled Gelasio; the others say where they come from.</summary>
    public string FontHelp => FontFamily switch
    {
        "Georgia" => Strings.Get("profiles.fontHelp"),
        "Gelasio" or "Atkinson Hyperlegible Next" => Strings.Get("profiles.fontBundled"),
        _ => Strings.Get("profiles.fontSystem"),
    };

    /// <summary>"Normal", "Medium", "SemiBold", "Bold".</summary>
    public string Weight
    {
        get => Draft.FontWeight is { Length: > 0 } w ? w : "Normal";
        set => Edit(Weight, value, v => Draft.FontWeight = v);
    }

    [RelayCommand]
    private void SetWeight(string weight) => Weight = weight;

    /// <summary>Per imn (one size for every slide of the hymn) or per slide (D6).</summary>
    public bool PerHymn
    {
        get => Draft.UniformSizePerHymn;
        set
        {
            Edit(Draft.UniformSizePerHymn, value, v => Draft.UniformSizePerHymn = v);
            OnPropertyChanged(nameof(SizeNote));
            OnPropertyChanged(nameof(HasSizeNote));
        }
    }

    [RelayCommand]
    private void SetSizeMode(string mode) => PerHymn = mode == "hymn";

    /// <summary>Esențiale's text size applies over every profile (D6): say so where it overrides this one.</summary>
    public string SizeNote => Rendering.TextSize.PerSlide && Draft.UniformSizePerHymn
        ? Strings.Get("profiles.size.essentialsPerSlide")
        : Rendering.TextSize.Ceiling > 0 ? Strings.Format("profiles.size.essentialsCeiling", ("n", Rendering.TextSize.Ceiling)) : "";

    public bool HasSizeNote => SizeNote.Length > 0;

    /// <summary>Cel mai mic: below it the lines wrap.</summary>
    public string MinSizeText
    {
        get => Draft.MinFontSize.ToString(CultureInfo.InvariantCulture);
        set
        {
            if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n is >= 12 and <= 300)
            {
                Edit(Draft.MinFontSize, n, v => Draft.MinFontSize = v);
            }
        }
    }

    /// <summary>Niciodată mai mare de: off = 0 (the text grows as far as it fits).</summary>
    public bool CeilingOn
    {
        get => Draft.MaxFontSize > 0;
        set
        {
            Edit(Draft.MaxFontSize > 0, value, v => Draft.MaxFontSize = v ? Math.Max(Draft.MinFontSize, 96) : 0);
            OnPropertyChanged(nameof(CeilingText));
        }
    }

    public string CeilingText
    {
        get => Draft.MaxFontSize > 0 ? Draft.MaxFontSize.ToString(CultureInfo.InvariantCulture) : "";
        set
        {
            if (CeilingOn && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n is >= 12 and <= 400)
            {
                Edit(Draft.MaxFontSize, n, v => Draft.MaxFontSize = v);
            }
        }
    }

    public double LineHeight
    {
        get => Draft.LineHeight;
        set
        {
            Edit(Draft.LineHeight, Math.Round(value, 2), v => Draft.LineHeight = v);
            OnPropertyChanged(nameof(LineHeightText));
        }
    }

    public string LineHeightText => Draft.LineHeight.ToString("0.00", CultureInfo.CurrentUICulture);

    public double LetterSpacing
    {
        get => Draft.LetterSpacing;
        set
        {
            Edit(Draft.LetterSpacing, Math.Round(value * 2) / 2, v => Draft.LetterSpacing = v);
            OnPropertyChanged(nameof(LetterSpacingText));
        }
    }

    public string LetterSpacingText => Draft.LetterSpacing.ToString("0.#", CultureInfo.CurrentUICulture) + " px";

    // ------------------------------------------------------------------ Aranjare

    /// <summary>"Left", "Center", "Right".</summary>
    public string Alignment
    {
        get => Draft.TextAlignment;
        set => Edit(Draft.TextAlignment, value, v => Draft.TextAlignment = v);
    }

    [RelayCommand]
    private void SetAlignment(string value) => Alignment = value;

    /// <summary>"Top", "Center", "Bottom".</summary>
    public string Vertical
    {
        get => Draft.VerticalAlignment;
        set => Edit(Draft.VerticalAlignment, value, v => Draft.VerticalAlignment = v);
    }

    [RelayCommand]
    private void SetVertical(string value) => Vertical = value;

    /// <summary>
    /// The safe area in percent of the screen (SPEC §7): the profile keeps it in pixels of the
    /// 1080-high canvas, so the sides are a percent of the width of the format the preview shows.
    /// </summary>
    public string SafeTop
    {
        get => Percent(Draft.MarginTop, 1080);
        set => SetPercent(value, 1080, Draft.MarginTop, v => Draft.MarginTop = v);
    }

    public string SafeBottom
    {
        get => Percent(Draft.MarginBottom, 1080);
        set => SetPercent(value, 1080, Draft.MarginBottom, v => Draft.MarginBottom = v);
    }

    public string SafeLeft
    {
        get => Percent(Draft.MarginLeft, CanvasWidth);
        set => SetPercent(value, CanvasWidth, Draft.MarginLeft, v => Draft.MarginLeft = v);
    }

    public string SafeRight
    {
        get => Percent(Draft.MarginRight, CanvasWidth);
        set => SetPercent(value, CanvasWidth, Draft.MarginRight, v => Draft.MarginRight = v);
    }

    private double CanvasWidth => PreviewFourByThree ? 1440 : 1920;

    private static string Percent(int pixels, double of) =>
        Math.Round(pixels * 100 / of, 1).ToString("0.#", CultureInfo.CurrentUICulture);

    private void SetPercent(string text, double of, int current, Action<int> set, [CallerMemberName] string? name = null)
    {
        if (text == Percent(current, of))
        {
            return;
        }

        var normalized = text.Replace(',', '.').Trim();
        if (double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out var percent) && percent is >= 0 and <= 40)
        {
            Edit(current, (int)Math.Round(percent * of / 100), set, name);
            OnPropertyChanged(nameof(SafeArea));
        }
    }

    /// <summary>The dashed rectangle on the preview, in canvas pixels.</summary>
    public Thickness SafeArea => new(Draft.MarginLeft, Draft.MarginTop, Draft.MarginRight, Draft.MarginBottom);

    /// <summary>Arată zona sigură pe previzualizare (the preview only; not saved).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SafeAreaVisible))]
    private bool _showSafeArea = true;

    /// <summary>The dashed safe area shows while the Aranjare tab is open (board 06), when asked for.</summary>
    public bool SafeAreaVisible => ShowSafeArea && IsLayoutTab;

    /// <summary>Numărul strofei, as one choice over the renderer's fields.</summary>
    public IReadOnlyList<Choice> NumberChoices { get; } =
    [
        new("hanging", "profiles.number.hanging"),
        new("hangingBold", "profiles.number.hangingBold"),
        new("above", "profiles.number.above"),
        new("badge", "profiles.number.badge"),
        new("large", "profiles.number.large"),
        new("none", "profiles.number.none"),
    ];

    public Choice? NumberStyle
    {
        get => NumberChoices.FirstOrDefault(c => c.Value == NumberStyleValue(Draft));
        set
        {
            if (value is null || value.Value == NumberStyleValue(Draft))
            {
                return;
            }

            Edit(NumberStyleValue(Draft), value.Value, v =>
            {
                Draft.ShowVerseNumbers = v != "none";
                Draft.VerseNumberSeparateLine = v is "above" or "badge" or "large";
                Draft.VerseNumberStyle = v switch
                {
                    "hangingBold" => "InlineBold",
                    "badge" => "Badge",
                    "large" => "LargeDecorative",
                    "none" => Draft.VerseNumberStyle,
                    _ => "InlinePlain",
                };
            });
            OnPropertyChanged(nameof(NumberHelp));
        }
    }

    private static string NumberStyleValue(DisplayProfile p) =>
        !p.ShowVerseNumbers || p.VerseNumberStyle == "None" ? "none"
        : p.VerseNumberSeparateLine ? p.VerseNumberStyle switch { "Badge" => "badge", "LargeDecorative" => "large", _ => "above" }
        : p.VerseNumberStyle == "InlineBold" ? "hangingBold" : "hanging";

    /// <summary>Centred lines have no column to hang from; "Fără numere" also hides "Refren:".</summary>
    public string NumberHelp => NumberStyleValue(Draft) switch
    {
        "none" => Strings.Get("profiles.number.noneHelp"),
        "hanging" or "hangingBold" when Draft.TextAlignment != "Left" => Strings.Get("profiles.number.inlineHelp"),
        _ => "",
    };

    public IReadOnlyList<Choice> RefrainLabels { get; } =
    [
        new("italic", "profiles.refrainLabel.lineItalic"),
        new("upright", "profiles.refrainLabel.line"),
    ];

    public Choice? RefrainLabel
    {
        get => RefrainLabels[Draft.RefrainLabelItalic ? 0 : 1];
        set
        {
            if (value is not null)
            {
                Edit(Draft.RefrainLabelItalic, value.Value == "italic", v => Draft.RefrainLabelItalic = v);
            }
        }
    }

    /// <summary>A caption on its own line ("Refren:", "1." above) relative to the lyrics, in percent.</summary>
    public double CaptionScale
    {
        get => Math.Round(Draft.CaptionScale * 100);
        set
        {
            Edit(Draft.CaptionScale, Math.Round(value) / 100, v => Draft.CaptionScale = v);
            OnPropertyChanged(nameof(CaptionScaleText));
        }
    }

    public string CaptionScaleText => Math.Round(Draft.CaptionScale * 100).ToString(CultureInfo.CurrentUICulture) + " %";

    public bool FollowDeckSlides
    {
        get => Draft.FollowDeckSlides;
        set => Edit(Draft.FollowDeckSlides, value, v => Draft.FollowDeckSlides = v);
    }

    public bool TitleSlide
    {
        get => Draft.ShowHymnTitle;
        set => Edit(Draft.ShowHymnTitle, value, v => Draft.ShowHymnTitle = v);
    }

    public bool TitleNumberAbove
    {
        get => Draft.TitleNumberSeparateLine;
        set => Edit(Draft.TitleNumberSeparateLine, value, v => Draft.TitleNumberSeparateLine = v);
    }

    public bool EndSlide
    {
        get => Draft.EnableBlackEndingSlide;
        set => Edit(Draft.EnableBlackEndingSlide, value, v => Draft.EnableBlackEndingSlide = v);
    }

    // ------------------------------------------------------------------ Culori

    public string BackgroundColor
    {
        get => Draft.BackgroundColor;
        set => Edit(Draft.BackgroundColor, value, v => Draft.BackgroundColor = v);
    }

    public string TextColor
    {
        get => Draft.TextColor;
        set => Edit(Draft.TextColor, value, v => Draft.TextColor = v);
    }

    public string TitleColor
    {
        get => Draft.TitleColor;
        set => Edit(Draft.TitleColor, value, v => Draft.TitleColor = v);
    }

    /// <summary>The stanza numbers and "Refren:" (the renderer's VerseNumberColor).</summary>
    public string NumberColor
    {
        get => Draft.VerseNumberColor;
        set => Edit(Draft.VerseNumberColor, value, v => Draft.VerseNumberColor = v);
    }

    /// <summary>"(continuare – N)" (the renderer's LabelColor).</summary>
    public string ContinuationColor
    {
        get => Draft.LabelColor;
        set => Edit(Draft.LabelColor, value, v => Draft.LabelColor = v);
    }

    public string AccentColor
    {
        get => Draft.AccentColor;
        set => Edit(Draft.AccentColor, value, v => Draft.AccentColor = v);
    }

    // ------------------------------------------------------------------ Fundal

    public bool Transparent
    {
        get => Draft.TransparentBackground;
        set => Edit(Draft.TransparentBackground, value, v => Draft.TransparentBackground = v);
    }

    public double BackgroundOpacity
    {
        get => Math.Round(Draft.BackgroundOpacity * 100);
        set
        {
            Edit(Draft.BackgroundOpacity, Math.Round(value) / 100, v => Draft.BackgroundOpacity = v);
            OnPropertyChanged(nameof(BackgroundOpacityText));
        }
    }

    public string BackgroundOpacityText => Math.Round(Draft.BackgroundOpacity * 100).ToString(CultureInfo.CurrentUICulture) + " %";

    public string? ImagePath
    {
        get => Draft.BackgroundImagePath;
        set
        {
            Edit(Draft.BackgroundImagePath, string.IsNullOrWhiteSpace(value) ? null : value, v => Draft.BackgroundImagePath = v);
            OnPropertyChanged(nameof(HasImage));
            OnPropertyChanged(nameof(ImageName));
        }
    }

    public bool HasImage => !string.IsNullOrWhiteSpace(Draft.BackgroundImagePath);

    public string ImageName => HasImage ? Path.GetFileName(Draft.BackgroundImagePath!) : Strings.Get("profiles.bg.noImage");

    [RelayCommand]
    private void ClearImage() => ImagePath = null;

    /// <summary>"Fill", "Fit", "Stretch", "Tile".</summary>
    public string ImageMode
    {
        get => Draft.BackgroundImageMode;
        set => Edit(Draft.BackgroundImageMode, value, v => Draft.BackgroundImageMode = v);
    }

    [RelayCommand]
    private void SetImageMode(string mode) => ImageMode = mode;

    public double ImageOpacity
    {
        get => Math.Round(Draft.BackgroundImageOpacity * 100);
        set
        {
            Edit(Draft.BackgroundImageOpacity, Math.Round(value) / 100, v => Draft.BackgroundImageOpacity = v);
            OnPropertyChanged(nameof(ImageOpacityText));
        }
    }

    public string ImageOpacityText => Math.Round(Draft.BackgroundImageOpacity * 100).ToString(CultureInfo.CurrentUICulture) + " %";

    // ------------------------------------------------------------------ Slide-uri

    public IReadOnlyList<Choice> ChorusStyles { get; } =
    [
        new("SameAsVerse", "profiles.chorus.same"),
        new("Indented", "profiles.chorus.indented"),
        new("Italic", "profiles.chorus.italic"),
        new("ColoredText", "profiles.chorus.coloured"),
        new("BackgroundHighlight", "profiles.chorus.highlight"),
        new("Combined", "profiles.chorus.combined"),
    ];

    public Choice? ChorusStyle
    {
        get => ChorusStyles.FirstOrDefault(c => c.Value == Draft.ChorusStyle) ?? ChorusStyles[0];
        set
        {
            if (value is null)
            {
                return;
            }

            Edit(Draft.ChorusStyle, value.Value, v => Draft.ChorusStyle = v);
            OnPropertyChanged(nameof(ChorusIndents));
            OnPropertyChanged(nameof(ChorusColours));
            OnPropertyChanged(nameof(ChorusFills));
            OnPropertyChanged(nameof(IsCombined));
        }
    }

    public bool ChorusIndents => Draft.ChorusStyle is "Indented" or "Combined";

    public bool ChorusColours => Draft.ChorusStyle is "ColoredText" or "Combined";

    public bool ChorusFills => Draft.ChorusStyle is "BackgroundHighlight" or "Combined";

    public bool IsCombined => Draft.ChorusStyle == "Combined";

    public string ChorusIndentText
    {
        get => Draft.ChorusIndentAmount.ToString(CultureInfo.InvariantCulture);
        set
        {
            if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n is >= 0 and <= 600)
            {
                Edit(Draft.ChorusIndentAmount, n, v => Draft.ChorusIndentAmount = v);
            }
        }
    }

    public bool ChorusItalic
    {
        get => Draft.ChorusItalic;
        set => Edit(Draft.ChorusItalic, value, v => Draft.ChorusItalic = v);
    }

    public string ChorusTextColor
    {
        get => Draft.ChorusTextColor;
        set => Edit(Draft.ChorusTextColor, value, v => Draft.ChorusTextColor = v);
    }

    public string ChorusBackgroundColor
    {
        get => Draft.ChorusBackgroundColor;
        set => Edit(Draft.ChorusBackgroundColor, value, v => Draft.ChorusBackgroundColor = v);
    }

    public IReadOnlyList<Choice> Transitions { get; } =
    [
        new("None", "profiles.transition.none"),
        new("Fade", "profiles.transition.fade"),
        new("Slide", "profiles.transition.slide"),
        new("Dissolve", "profiles.transition.dissolve"),
        new("FadeToBlack", "profiles.transition.black"),
    ];

    public Choice? Transition
    {
        get => Transitions.FirstOrDefault(c => c.Value == Draft.VerseTransition) ?? Transitions[0];
        set
        {
            if (value is null)
            {
                return;
            }

            Edit(Draft.VerseTransition, value.Value, v => Draft.VerseTransition = v);
            OnPropertyChanged(nameof(HasTransition));
        }
    }

    public bool HasTransition => Draft.VerseTransition is { Length: > 0 } t && t != "None";

    public double TransitionDuration
    {
        get => Draft.TransitionDuration;
        set
        {
            Edit(Draft.TransitionDuration, (int)(Math.Round(value / 50) * 50), v => Draft.TransitionDuration = v);
            OnPropertyChanged(nameof(TransitionDurationText));
        }
    }

    public string TransitionDurationText => Draft.TransitionDuration.ToString(CultureInfo.CurrentUICulture) + " ms";

    /// <summary>The end slide closes by itself after a while (0 = waits for a press, the default).</summary>
    public bool AutoClose
    {
        get => Draft.EndingSlideAutoCloseDuration > 0;
        set
        {
            Edit(Draft.EndingSlideAutoCloseDuration > 0, value, v => Draft.EndingSlideAutoCloseDuration = v ? 10 : 0);
            OnPropertyChanged(nameof(AutoCloseText));
        }
    }

    public string AutoCloseText
    {
        get => Draft.EndingSlideAutoCloseDuration > 0 ? Draft.EndingSlideAutoCloseDuration.ToString(CultureInfo.InvariantCulture) : "";
        set
        {
            if (AutoClose && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n is >= 1 and <= 600)
            {
                Edit(Draft.EndingSlideAutoCloseDuration, n, v => Draft.EndingSlideAutoCloseDuration = v);
            }
        }
    }

    // ------------------------------------------------------------------ Efecte

    public bool Shadow
    {
        get => Draft.EnableTextShadow;
        set => Edit(Draft.EnableTextShadow, value, v => Draft.EnableTextShadow = v);
    }

    public string ShadowColor
    {
        get => Draft.ShadowColor;
        set => Edit(Draft.ShadowColor, value, v => Draft.ShadowColor = v);
    }

    public double ShadowBlur
    {
        get => Draft.ShadowBlurRadius;
        set
        {
            Edit(Draft.ShadowBlurRadius, (int)Math.Round(value), v => Draft.ShadowBlurRadius = v);
            OnPropertyChanged(nameof(ShadowBlurText));
        }
    }

    public string ShadowBlurText => Draft.ShadowBlurRadius.ToString(CultureInfo.CurrentUICulture) + " px";

    public double ShadowX
    {
        get => Draft.ShadowOffsetX;
        set
        {
            Edit(Draft.ShadowOffsetX, (int)Math.Round(value), v => Draft.ShadowOffsetX = v);
            OnPropertyChanged(nameof(ShadowOffsetText));
        }
    }

    public double ShadowY
    {
        get => Draft.ShadowOffsetY;
        set
        {
            Edit(Draft.ShadowOffsetY, (int)Math.Round(value), v => Draft.ShadowOffsetY = v);
            OnPropertyChanged(nameof(ShadowOffsetText));
        }
    }

    public string ShadowOffsetText => $"{Draft.ShadowOffsetX} · {Draft.ShadowOffsetY} px";

    public bool Outline
    {
        get => Draft.EnableTextOutline;
        set => Edit(Draft.EnableTextOutline, value, v => Draft.EnableTextOutline = v);
    }

    public string OutlineColor
    {
        get => Draft.OutlineColor;
        set => Edit(Draft.OutlineColor, value, v => Draft.OutlineColor = v);
    }

    public double OutlineThickness
    {
        get => Draft.OutlineThickness;
        set
        {
            Edit(Draft.OutlineThickness, (int)Math.Round(value), v => Draft.OutlineThickness = v);
            OnPropertyChanged(nameof(OutlineThicknessText));
        }
    }

    public string OutlineThicknessText => Draft.OutlineThickness.ToString(CultureInfo.CurrentUICulture) + " px";

    // ------------------------------------------------------------------ preview

    [ObservableProperty]
    private SlidePreview? _preview;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SafeLeft), nameof(SafeRight))]
    private bool _previewFourByThree;

    partial void OnPreviewFourByThreeChanged(bool value) => RebuildPreview();

    [RelayCommand]
    private void SetPreviewAspect(string aspect) => PreviewFourByThree = aspect == "4:3";

    /// <summary>Titlu, Strofă, Refren, Continuare, Sfârșit.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTitleKind), nameof(IsStanzaKind), nameof(IsRefrainKind), nameof(IsContKind), nameof(IsEndKind))]
    private string _kind = "stanza";

    public bool IsTitleKind => Kind == "title";

    public bool IsStanzaKind => Kind == "stanza";

    public bool IsRefrainKind => Kind == "refrain";

    public bool IsContKind => Kind == "cont";

    public bool IsEndKind => Kind == "end";

    [RelayCommand]
    private void ShowKind(string kind)
    {
        Kind = kind;
        // A refrain on its own screen and a continuation are in other hymns than 24 (471, 463).
        if (Sample is { } s && StopOf(s, kind) < 0 && Samples.FirstOrDefault(x => StopOf(x, kind) >= 0) is { } other)
        {
            _sample = other;
            OnPropertyChanged(nameof(Sample));
        }

        RebuildPreview();
    }

    private SampleHymn? _sample;

    public SampleHymn? Sample
    {
        get => _sample;
        set
        {
            if (value is null || value == _sample)
            {
                return;
            }

            _sample = value;
            OnPropertyChanged();
            if (StopOf(value, Kind) < 0)
            {
                Kind = "stanza";
            }

            RebuildPreview();
        }
    }

    /// <summary>The kind has no screen in this hymn with this profile (no title slide, no end slide).</summary>
    [ObservableProperty]
    private bool _kindMissing;

    /// <summary>The stop of a sample that shows a kind of screen with the draft, or -1.</summary>
    private int StopOf(SampleHymn sample, string kind)
    {
        var stops = SlidePlan.Build(sample.Verses, Draft);
        for (var i = 0; i < stops.Count; i++)
        {
            var stop = stops[i];
            var first = stop.Sections.Count > 0 ? stop.Sections[0] : null;
            var matches = kind switch
            {
                "title" => stop.Kind == SlideKind.Title,
                "end" => stop.Kind == SlideKind.End,
                "refrain" => stop.Kind == SlideKind.Lyrics && first is not null && IsRefrain(first),
                "cont" => stop.Kind == SlideKind.Lyrics && first is { IsContinuation: true },
                _ => stop.Kind == SlideKind.Lyrics && first is { IsContinuation: false, VerseNumber: > 0 } && !IsRefrain(first),
            };
            if (matches)
            {
                return i;
            }
        }

        return -1;
    }

    private static bool IsRefrain(Verse verse) =>
        verse.Label is { } label && label.StartsWith("Refren", StringComparison.OrdinalIgnoreCase);

    /// <summary>The preview draws the draft, so a change shows before it is saved.</summary>
    private void RebuildPreview()
    {
        if (Sample is not { } sample)
        {
            Preview = null;
            return;
        }

        var stop = StopOf(sample, Kind);
        KindMissing = stop < 0;
        Preview = new SlidePreview(sample.Hymn, sample.Verses, Clone(Draft), PreviewFourByThree, Math.Max(0, stop));
        if (IsTesting)
        {
            Live.ShowUnsavedProfile(Clone(Draft));   // the projector follows the edits while testing
        }
        OnPropertyChanged(nameof(SafeArea));
        OnPropertyChanged(nameof(ScreenCount));
    }

    /// <summary>The lyric screens of the sample with the draft (for the fit line).</summary>
    public int ScreenCount => Sample is { } s ? SlidePlan.Build(s.Verses, Draft).Count(st => st.Kind == SlideKind.Lyrics) : 0;

    /// <summary>POTRIVIRE: what the fitter chose for the preview, filled in by the view once it is drawn.</summary>
    [ObservableProperty]
    private string _fitLine = "";

    [ObservableProperty]
    private string _fitHelp = "";

    // ------------------------------------------------------------------ actions

    [RelayCommand]
    public async Task SaveAsync()
    {
        if (!CanSave || Selected is not { } item)
        {
            return;
        }

        var name = NameText.Trim();
        if (name.Length == 0 || NameTaken(name, item.Profile.Id))
        {
            NameError = Strings.Get(name.Length == 0 ? "profiles.nameEmpty" : "profiles.nameTaken");
            return;
        }

        Draft.Name = name;
        try
        {
            var saved = await _profiles().UpdateProfileAsync(Draft);
            _drafts.Remove(saved.Id);
            IsDirty = false;
            PendingSelect = saved.Id;
            await LoadAsync();
            await RefreshLiveAsync(saved.Id);
            Toast = null;
        }
        catch (Exception ex)
        {
            Toast = Strings.Format("profiles.error", ("message", ex.Message));
        }
    }

    /// <summary>Revino: back to what is saved.</summary>
    [RelayCommand]
    private void Revert()
    {
        if (Selected is not { } item)
        {
            return;
        }

        if (IsDirty)
        {
            // Revino is a step too: Ctrl Z brings the changes back.
            var (undo, redo) = HistoryOf(item);
            undo.Push(Clone(Draft));
            redo.Clear();
        }

        _drafts.Remove(item.Profile.Id);
        item.IsDirty = false;
        IsDirty = false;
        Select(item);
    }

    /// <summary>Duplică (pentru a personaliza): an editable copy under PROFILURILE MELE, selected.</summary>
    [RelayCommand]
    private async Task DuplicateAsync()
    {
        if (Selected is not { } item)
        {
            return;
        }

        try
        {
            var copy = await _profiles().DuplicateProfileAsync(item.Profile.Id, UniqueName(Strings.Format("settings.copyName", ("name", item.Name))));
            PendingSelect = copy.Id;
            await LoadAsync();
            Tab = "text";
            ProfilesChanged?.Invoke();
        }
        catch (Exception ex)
        {
            Toast = Strings.Format("profiles.error", ("message", ex.Message));
        }
    }

    /// <summary>+: a new profile, started from Clasic.</summary>
    [RelayCommand]
    private async Task NewAsync()
    {
        var source = Styles.FirstOrDefault() ?? Selected;
        if (source is null)
        {
            return;
        }

        try
        {
            var copy = await _profiles().DuplicateProfileAsync(source.Profile.Id, UniqueName(Strings.Get("profiles.custom")));
            PendingSelect = copy.Id;
            await LoadAsync();
            Tab = "text";
            ProfilesChanged?.Invoke();
        }
        catch (Exception ex)
        {
            Toast = Strings.Format("profiles.error", ("message", ex.Message));
        }
    }

    /// <summary>Șterge asks once more in the footer.</summary>
    [ObservableProperty]
    private bool _confirmingDelete;

    public string DeleteQuestion => Strings.Format("profiles.deleteAsk", ("name", Selected?.Name ?? ""));

    [RelayCommand]
    private void AskDelete()
    {
        if (CanDelete)
        {
            OnPropertyChanged(nameof(DeleteQuestion));
            ConfirmingDelete = true;
        }
    }

    [RelayCommand]
    private void KeepProfile() => ConfirmingDelete = false;

    [RelayCommand]
    private async Task DeleteAsync()
    {
        ConfirmingDelete = false;
        if (Selected is not { IsBuiltIn: false } item)
        {
            return;
        }

        try
        {
            // The live show never runs on a deleted profile: it falls back to Clasic first.
            if (Live.ActiveProfile?.Id == item.Profile.Id && Styles.FirstOrDefault() is { } clasic)
            {
                Live.ActiveProfile = Live.AvailableProfiles.FirstOrDefault(p => p.Id == clasic.Profile.Id) ?? clasic.Profile;
            }

            await _profiles().DeleteProfileAsync(item.Profile.Id);
            _drafts.Remove(item.Profile.Id);
            IsDirty = false;
            PendingSelect = Styles.FirstOrDefault()?.Profile.Id;
            await LoadAsync();
            await RefreshLiveAsync(null);
            ProfilesChanged?.Invoke();
        }
        catch (Exception ex)
        {
            Toast = Strings.Format("profiles.error", ("message", ex.Message));
        }
    }

    // ------------------------------------------------------------------ Testează pe ecran

    /// <summary>The projector, to try the draft on it.</summary>
    public Services.IDisplayHost? Display { get; set; }

    /// <summary>The draft is on the projector, unsaved, until the test stops.</summary>
    [ObservableProperty]
    private bool _isTesting;

    private DisplayProfile? _beforeTest;
    private bool _openedForTest;

    /// <summary>
    /// Testează pe ecran: the draft goes on the projector as it is, without saving; edits follow it
    /// there. With nothing on screen, the sample hymn is shown on the previewed slide. Again stops it:
    /// the saved profile comes back (and a display opened for the test closes).
    /// </summary>
    [RelayCommand]
    private async Task TestOnDisplayAsync()
    {
        if (IsTesting)
        {
            StopTest();
            return;
        }

        _beforeTest = Live.ActiveProfile;
        _openedForTest = Display is { IsOpen: false };
        IsTesting = true;
        Live.ShowUnsavedProfile(Clone(Draft));
        if (_openedForTest && _sample is { } sample)
        {
            await Live.LoadHymnDirectlyAsync(sample.Hymn);
            Live.GoToSlide(Preview?.Position ?? 0);
            Display?.Open();
        }
    }

    public void StopTest()
    {
        if (!IsTesting)
        {
            return;
        }

        IsTesting = false;
        if (_beforeTest is not null)
        {
            Live.ShowUnsavedProfile(_beforeTest);
        }

        if (_openedForTest)
        {
            Live.CloseDisplay();
            Display?.Close();
        }
    }

    /// <summary>Folosește pe ecran: the live show uses the selected profile (as saved).</summary>
    [RelayCommand]
    private void Use()
    {
        if (Selected is not { } item)
        {
            return;
        }

        Live.ActiveProfile = Live.AvailableProfiles.FirstOrDefault(p => p.Id == item.Profile.Id) ?? item.Profile;
        MarkActive();
        ProfilesChanged?.Invoke();
    }

    /// <summary>The selected profile as a JSON file's text.</summary>
    public async Task<string?> ExportAsync() =>
        Selected is { } item ? await _profiles().ExportProfileAsync(item.Profile.Id) : null;

    public string ExportFileName => (Selected?.Name ?? "profil") + ".json";

    /// <summary>A profile from a file: kept under its own name, or "(2)" after it when that is taken.</summary>
    public async Task ImportAsync(string json)
    {
        try
        {
            var node = JsonNode.Parse(json) as JsonObject ?? throw new FormatException();
            var name = node["name"]?.GetValue<string>() ?? node["Name"]?.GetValue<string>() ?? Strings.Get("profiles.custom");
            node.Remove("Name");
            node["name"] = UniqueName(name.Trim());
            var imported = await _profiles().ImportProfileAsync(node.ToJsonString());
            PendingSelect = imported.Id;
            await LoadAsync();
            Toast = Strings.Format("profiles.imported", ("name", imported.Name));
            ProfilesChanged?.Invoke();
        }
        catch (Exception)
        {
            Toast = Strings.Get("profiles.importFailed");
        }
    }

    public void Exported(string path) => Toast = Strings.Format("profiles.exported", ("path", path));

    /// <summary>A one-line result in the footer (imported, exported, an error).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasToast))]
    private string? _toast;

    public bool HasToast => Toast is not null;

    /// <summary>The live show reads the saved values at once (D10: one presentation for every window).</summary>
    private async Task RefreshLiveAsync(int? savedId)
    {
        var active = Live.ActiveProfile?.Id;
        await Live.LoadProfilesCommand.ExecuteAsync(null);
        if (savedId is { } id && active == id && Live.AvailableProfiles.FirstOrDefault(p => p.Id == id) is { } fresh)
        {
            Live.ActiveProfile = fresh;
        }

        MarkActive();
        ProfilesChanged?.Invoke();
    }

    private static DisplayProfile Clone(DisplayProfile source)
    {
        var copy = new DisplayProfile();
        foreach (var property in typeof(DisplayProfile).GetProperties().Where(p => p.CanRead && p.CanWrite))
        {
            property.SetValue(copy, property.GetValue(source));
        }

        return copy;
    }

    private void Reword()
    {
        foreach (var item in All)
        {
            item.Reword();
        }

        OnPropertyChanged(string.Empty);
    }
}
