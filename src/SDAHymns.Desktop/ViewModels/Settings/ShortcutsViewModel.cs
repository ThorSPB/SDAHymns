using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SDAHymns.Core.Services;
using SDAHymns.Desktop.Localization;

namespace SDAHymns.Desktop.ViewModels.Settings;

/// <summary>One key chip: the keys of one action (or a fixed text such as "0–9").</summary>
public sealed partial class KeyChip(string? action, KeyFace face) : ObservableObject
{
    /// <summary>The action these keys run; null on a fixed chip.</summary>
    public string? Action { get; } = action;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Text), nameof(Icon), nameof(HasText), nameof(HasIcon))]
    private KeyFace _face = face;

    public string Text => Face.Text;

    public string? Icon => Face.Icon;

    public bool HasText => Face.Text.Length > 0;

    public bool HasIcon => Face.Icon is not null;

    /// <summary>This chip waits for new keys.</summary>
    [ObservableProperty]
    private bool _isCapturing;
}

/// <summary>A line of the table: what it does and its key chips.</summary>
public sealed partial class ShortcutLine(ShortcutRow row) : ObservableObject
{
    public ShortcutRow Row { get; } = row;

    public string Label => Strings.Get(Row.LabelKey);

    public ObservableCollection<KeyChip> Chips { get; } = [];

    public bool IsEditable => Row.IsEditable;

    /// <summary>The chip whose keys the line waits for (board 08: "Apasă tastele…"); null = not waiting.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCapturing))]
    private KeyChip? _captureChip;

    public bool IsCapturing => CaptureChip is not null;

    [ObservableProperty]
    private bool _isVisible = true;

    internal void Reword() => OnPropertyChanged(nameof(Label));
}

/// <summary>A clash offered as a swap (board 08), or a key that cannot be used.</summary>
public sealed record ShortcutConflict(string Message, string? Action, KeyGesture? Gesture, string? Other)
{
    public bool CanSwap => Other is not null;
}

/// <summary>A group of the table: PREZENTARE, TELECOMANDA, BIBLIOTECĂ, FERESTRE.</summary>
public sealed partial class ShortcutGroup(string id, string labelKey) : ObservableObject
{
    public string Id { get; } = id;

    public string Title => Strings.Get(labelKey);

    public ObservableCollection<ShortcutLine> Lines { get; } = [];

    [ObservableProperty]
    private bool _isVisible = true;

    /// <summary>Shown under the group's lines, where the clash happened.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasConflict))]
    private ShortcutConflict? _conflict;

    public bool HasConflict => Conflict is not null;

    internal void Reword()
    {
        OnPropertyChanged(nameof(Title));
        foreach (var line in Lines)
        {
            line.Reword();
        }
    }
}

/// <summary>
/// Setări › Scurtături (design board 08) and F1 (board 10): the one shortcut table for the remote
/// and the main window, on <see cref="IHotKeyManager"/>. Click a line (or one of its chips), then
/// press the new keys; a clash with an action of the same window is offered as a swap. Every
/// change is saved at once.
/// </summary>
public sealed partial class ShortcutsViewModel : ObservableObject, IDisposable
{
    private readonly IHotKeyManager _keys;
    private (ShortcutLine Line, KeyChip Chip)? _capture;

    public ShortcutsViewModel(IHotKeyManager keys)
    {
        _keys = keys;
        foreach (var (id, labelKey) in ShortcutTable.Groups)
        {
            var group = new ShortcutGroup(id, labelKey);
            foreach (var row in ShortcutTable.Rows.Where(r => r.Group == id))
            {
                group.Lines.Add(new ShortcutLine(row));
            }

            Groups.Add(group);
        }

        Refresh();
        Strings.LanguageChanged += Reword;
    }

    public ObservableCollection<ShortcutGroup> Groups { get; } = [];

    public ShortcutGroup Group(string id) => Groups.First(g => g.Id == id);

    public ShortcutGroup Presentation => Group("presentation");

    public ShortcutGroup Remote => Group("remote");

    public ShortcutGroup Library => Group("library");

    public ShortcutGroup Windows => Group("windows");

    /// <summary>Caută o scurtătură: the label or the keys, whatever the case and diacritics.</summary>
    [ObservableProperty]
    private string _filter = "";

    partial void OnFilterChanged(string value) => ApplyFilter();

    /// <summary>A line is waiting for keys.</summary>
    public bool IsCapturing => _capture is not null;

    /// <summary>Starts waiting for new keys on a line; on a chip of it, for that chip's action. Again = stop.</summary>
    [RelayCommand]
    private void Capture(object? target)
    {
        var (line, chip) = target switch
        {
            KeyChip c => (Groups.SelectMany(g => g.Lines).FirstOrDefault(l => l.Chips.Contains(c)), c),
            ShortcutLine l => (l, l.Chips.FirstOrDefault(c => c.Action is not null)),
            _ => (null, null),
        };

        var again = _capture is { } current && current.Line == line && (target is ShortcutLine || current.Chip == chip);
        CancelCapture();
        if (again || line is not { IsEditable: true } || chip?.Action is null)
        {
            return;
        }

        foreach (var group in Groups)
        {
            group.Conflict = null;
        }

        _capture = (line, chip);
        line.CaptureChip = chip;
        chip.IsCapturing = true;
        OnPropertyChanged(nameof(IsCapturing));
    }

    [RelayCommand]
    public void CancelCapture()
    {
        if (_capture is { } c)
        {
            c.Line.CaptureChip = null;
            c.Chip.IsCapturing = false;
        }

        _capture = null;
        OnPropertyChanged(nameof(IsCapturing));
    }

    /// <summary>
    /// A key pressed while a line waits: assigns it, or offers the swap when another action of the
    /// same window has it. Returns false when nothing waits (the key is not ours).
    /// </summary>
    public bool Press(string key, string modifiers)
    {
        if (_capture is not { } capture || capture.Chip.Action is not { } action)
        {
            return false;
        }

        key = KeyNames.Canonical(key);
        if (KeyNames.IsModifier(key))
        {
            return true;
        }

        var gesture = new KeyGesture(key, modifiers);
        var group = GroupOf(capture.Line);
        if (KeyNames.IsBareDigit(gesture))
        {
            group.Conflict = new ShortcutConflict(Strings.Get("settings.keys.digits"), null, null, null);
            return true;
        }

        CancelCapture();
        var mine = _keys.GetAllHotKeys().GetValueOrDefault(action);
        if (mine is not null && ShortcutTable.Same(mine, gesture))
        {
            return true;
        }

        if (ShortcutTable.ConflictOf(_keys, action, gesture) is { } other)
        {
            var otherLabel = ShortcutTable.RowOf(other) is { } row ? Strings.Get(row.LabelKey) : other;
            group.Conflict = new ShortcutConflict(
                Strings.Format("settings.keys.conflictOf", ("keys", KeyNames.Words(gesture)), ("action", otherLabel)),
                action, gesture, other);
            return true;
        }

        _keys.RegisterHotKey(action, gesture);
        Save();
        return true;
    }

    /// <summary>Schimbă: the action takes the keys, the other one gets its old keys.</summary>
    [RelayCommand]
    private void Swap(ShortcutGroup group)
    {
        if (group.Conflict is not { Action: { } action, Gesture: { } gesture, Other: { } other })
        {
            return;
        }

        var all = _keys.GetAllHotKeys();
        if (all.GetValueOrDefault(action) is { } old)
        {
            _keys.RegisterHotKey(other, old);
        }
        else
        {
            _keys.UnregisterHotKey(other);
        }

        _keys.RegisterHotKey(action, gesture);
        group.Conflict = null;
        Save();
    }

    [RelayCommand]
    private static void Dismiss(ShortcutGroup group) => group.Conflict = null;

    /// <summary>Revino la implicite.</summary>
    [RelayCommand]
    private void ResetDefaults()
    {
        CancelCapture();
        _keys.ResetToDefaults();
        foreach (var group in Groups)
        {
            group.Conflict = null;
        }

        Save();
    }

    private void Save()
    {
        _keys.SaveCustomBindings();
        Refresh();
    }

    /// <summary>The chips from the manager's keys.</summary>
    private void Refresh()
    {
        var all = _keys.GetAllHotKeys();
        foreach (var line in Groups.SelectMany(g => g.Lines))
        {
            var faces = line.Row.FixedText is { } fixedText
                ? fixedText.Select(t => (Action: (string?)null, Face: new KeyFace(t, null))).ToList()
                : line.Row.Actions.Where(all.ContainsKey).Select(a => (Action: (string?)a, Face: KeyNames.Face(all[a]))).ToList();

            if (line.Chips.Count == faces.Count && line.Chips.Select(c => c.Action).SequenceEqual(faces.Select(f => f.Action)))
            {
                for (var i = 0; i < faces.Count; i++)
                {
                    line.Chips[i].Face = faces[i].Face;
                }
            }
            else
            {
                line.Chips.Clear();
                foreach (var (action, face) in faces)
                {
                    line.Chips.Add(new KeyChip(action, face));
                }
            }
        }

        ApplyFilter();
    }

    private void ApplyFilter()
    {
        var query = Fold(Filter);
        foreach (var group in Groups)
        {
            foreach (var line in group.Lines)
            {
                line.IsVisible = query.Length == 0
                    || Fold(line.Label).Contains(query, StringComparison.Ordinal)
                    || line.Chips.Any(c => Fold(c.Text).Contains(query, StringComparison.Ordinal));
            }

            group.IsVisible = group.Lines.Any(l => l.IsVisible);
        }
    }

    private ShortcutGroup GroupOf(ShortcutLine line) => Groups.First(g => g.Lines.Contains(line));

    private void Reword()
    {
        foreach (var group in Groups)
        {
            group.Reword();
        }

        ApplyFilter();
    }

    /// <summary>Case and diacritics never matter (ș = s, Ă = a), as in the search (D5).</summary>
    private static string Fold(string text)
    {
        var decomposed = text.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var kept = decomposed.Where(ch => CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark);
        return new string(kept.ToArray());
    }

    public void Dispose() => Strings.LanguageChanged -= Reword;
}
