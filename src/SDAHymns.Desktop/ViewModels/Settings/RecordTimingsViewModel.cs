using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SDAHymns.Core.Data.Models;
using SDAHymns.Core.Services;
using SDAHymns.Desktop.Localization;

namespace SDAHymns.Desktop.ViewModels.Settings;

/// <summary>One screen of the hymn and when the recording reaches it.</summary>
public sealed partial class TimingRow(int number, string name, int key) : ObservableObject
{
    /// <summary>1 = the title.</summary>
    public int Number { get; } = number;

    /// <summary>"Titlu", "Strofa 1 + refren".</summary>
    public string Name { get; } = name;

    /// <summary>The key in <see cref="AudioRecording.TimingMapJson"/> (<see cref="RecordTimingsViewModel.KeyOf"/>).</summary>
    public int Key { get; } = key;

    public bool IsTitle => Key == 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRecorded), nameof(Time))]
    private double? _seconds;

    public bool IsRecorded => Seconds is not null;

    public string Time => Seconds is { } s ? RecordTimingsViewModel.Clock(s, tenths: true) : "";

    /// <summary>The last one marked: highlighted (board 13).</summary>
    [ObservableProperty]
    private bool _isLatest;
}

/// <summary>
/// Înregistrează timpii slide-urilor (design board 13): play the piano recording and tap Space as
/// each screen begins; the title starts at 0:00. One timing per screen of the show, so "Urmează
/// înregistrarea" can move the slides with the music.
/// </summary>
/// <remarks>
/// The timing map is keyed per screen and does not depend on the profile: "0" is the title, "k"
/// the lyric screen that starts at the hymn's k-th section (<see cref="SlideStop.Start"/> + 1).
/// <see cref="StopFor"/> turns a key back into a stop of any profile's plan.
/// </remarks>
public sealed partial class RecordTimingsViewModel : ObservableObject, IDisposable
{
    private readonly IAudioPlayerService _player;
    private readonly TimingRecorder _recorder;
    private readonly AudioRecording _recording;
    private readonly string _libraryPath;
    private readonly SynchronizationContext? _ui = SynchronizationContext.Current;
    private bool _fromPlayer;

    public RecordTimingsViewModel(IAudioPlayerService player, Hymn hymn, IReadOnlyList<Verse> verses, AudioRecording recording, string libraryPath, DisplayProfile? profile)
    {
        _player = player;
        _recorder = new TimingRecorder(player);
        _recording = recording;
        _libraryPath = libraryPath;
        Hymn = hymn;

        // Every lyric screen of the show the profile builds; the title is always first, at 0:00.
        var plan = SlidePlan.Build(verses.ToList(), profile);
        Rows.Add(new TimingRow(1, Strings.Get("slide.name.title"), 0) { Seconds = 0 });
        foreach (var stop in plan.Where(s => s.Kind == SlideKind.Lyrics))
        {
            Rows.Add(new TimingRow(Rows.Count + 1, RemoteWidgetViewModel.SlideName(stop), KeyOf(stop)));
        }

        Load(recording.TimingMapJson);
        _player.PositionChanged += OnPosition;
        _player.StateChanged += OnState;
        _player.PlaybackEnded += OnEnded;
        Duration = Math.Max(recording.DurationSeconds, 0);
        Refresh();
    }

    public Hymn Hymn { get; }

    public ObservableCollection<TimingRow> Rows { get; } = [];

    /// <summary>ÎNREGISTRATE: the screens already timed, in order.</summary>
    public IEnumerable<TimingRow> Recorded => Rows.Where(r => r.IsRecorded);

    /// <summary>"24 · Măriți pe Isus prin cântare · pian, 3:12".</summary>
    public string Subtitle => Strings.Format("rec.subOf", ("n", Hymn.Number), ("title", Hymn.Title), ("d", Clock(Duration, tenths: false)));

    /// <summary>The key a stop is saved under: "0" the title, Start + 1 a lyric screen.</summary>
    public static int KeyOf(SlideStop stop) => stop.Kind == SlideKind.Title ? 0 : stop.Start + 1;

    /// <summary>
    /// The stop a saved timing key means in a plan (any profile's): the title for "0", the lyric
    /// screen that holds section k - 1 otherwise; -1 when the plan has no such screen (no title slide).
    /// </summary>
    public static int StopFor(IReadOnlyList<SlideStop> slides, int key)
    {
        for (var i = 0; i < slides.Count; i++)
        {
            var stop = slides[i];
            if (key == 0 ? stop.Kind == SlideKind.Title
                : stop.Kind == SlideKind.Lyrics && key - 1 >= stop.Start && key - 1 < stop.Start + Math.Max(1, stop.Sections.Count))
            {
                return i;
            }
        }

        return -1;
    }

    private void Load(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return;
        }

        try
        {
            var map = JsonSerializer.Deserialize<Dictionary<string, double>>(json) ?? [];
            foreach (var row in Rows.Where(r => !r.IsTitle))
            {
                if (map.TryGetValue(row.Key.ToString(CultureInfo.InvariantCulture), out var seconds))
                {
                    row.Seconds = seconds;
                }
            }
        }
        catch (JsonException)
        {
            // Unreadable timings are recorded again.
        }
    }

    /// <summary>Opens the recording; false (and a message) when it cannot be played.</summary>
    public async Task<bool> LoadAsync()
    {
        try
        {
            await _player.LoadAsync(_recording, _libraryPath);
            Duration = _player.TotalDuration.TotalSeconds;
            Error = null;
            return true;
        }
        catch (FileNotFoundException)
        {
            Error = Strings.Format("rec.missing", ("path", Path.Combine(_libraryPath, _recording.FilePath)));
            return false;
        }
        catch (Exception ex)
        {
            Error = Strings.Format("rec.cannotPlay", ("message", ex.Message));
            return false;
        }
    }

    // ------------------------------------------------------------------ playback

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TimeText), nameof(Subtitle), nameof(Marks))]
    private double _duration;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TimeText))]
    private double _position;

    partial void OnPositionChanged(double value)
    {
        if (!_fromPlayer && _player.IsLoaded)
        {
            _ = _player.SeekAsync(TimeSpan.FromSeconds(Math.Clamp(value, 0, Duration)));
        }
    }

    public string TimeText => Clock(Position, tenths: false) + " / " + Clock(Duration, tenths: false);

    [ObservableProperty]
    private bool _isPlaying;

    /// <summary>The recording cannot be played (missing file, no sound device).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError), nameof(CanTap))]
    private string? _error;

    public bool HasError => Error is not null;

    /// <summary>The tap card works while a screen is left to time and the recording can play.</summary>
    public bool CanTap => HasNext && !HasError;

    [RelayCommand]
    private async Task PlayPauseAsync()
    {
        try
        {
            if (!_player.IsLoaded && !await LoadAsync())
            {
                return;
            }

            if (_player.PlaybackState == PlaybackState.Playing)
            {
                await _player.PauseAsync();
                return;
            }

            if (!_recorder.IsRecording)
            {
                _recorder.StartRecording();
            }

            await _player.PlayAsync();
        }
        catch (Exception ex)
        {
            Error = Strings.Format("rec.cannotPlay", ("message", ex.Message));
        }
    }

    [RelayCommand]
    private async Task StopAsync()
    {
        try
        {
            await _player.StopAsync();
        }
        catch (Exception)
        {
            // Nothing was playing.
        }

        _recorder.StopRecording();
        OnUi(() => Position = 0);
    }

    // ------------------------------------------------------------------ marking

    /// <summary>The next screen to time; null when every one has its timing.</summary>
    public TimingRow? Next => Rows.FirstOrDefault(r => !r.IsRecorded);

    public bool HasNext => Next is not null;

    /// <summary>"Apasă: începe strofa 4".</summary>
    public string TapText => Next is { } next
        ? Strings.Format("rec.tapOf", ("slide", Lower(next.Name)))
        : Strings.Get("rec.allDone");

    /// <summary>"De marcat: slide-ul 5 din 6".</summary>
    public string TapDetail => Next is { } next
        ? Strings.Format("rec.tapNextOf", ("n", next.Number), ("k", Rows.Count))
        : Strings.Get("rec.allDoneHelp");

    /// <summary>"Mai sunt 2 slide-uri".</summary>
    public string Remaining => Strings.Count("rec.more", Rows.Count(r => !r.IsRecorded));

    /// <summary>Where the timed screens start along the seek bar, 0–1.</summary>
    public IReadOnlyList<double> Marks => Duration <= 0 ? [] : Recorded.Where(r => !r.IsTitle).Select(r => Math.Clamp(r.Seconds!.Value / Duration, 0, 1)).ToList();

    /// <summary>Space: the next screen starts now.</summary>
    [RelayCommand]
    private void Tap()
    {
        if (Next is not { } next || !IsPlaying)
        {
            return;
        }

        if (!_recorder.IsRecording)
        {
            _recorder.StartRecording();
        }

        // The title is always at 0:00, so the next screen is a lyric one (key 1 or more).
        _recorder.RecordTiming(next.Key);
        next.Seconds = Math.Round(_recorder.GetTiming(next.Key) ?? Position, 1);
        Mark(next);
        Refresh();
    }

    [RelayCommand]
    private void Remove(TimingRow row)
    {
        if (row.IsTitle)
        {
            return;
        }

        row.Seconds = null;
        _recorder.RemoveTiming(row.Key);
        Mark(Recorded.LastOrDefault(r => !r.IsTitle));
        Refresh();
    }

    /// <summary>Șterge tot: every screen but the title is timed again.</summary>
    [RelayCommand]
    private void ClearAll()
    {
        foreach (var row in Rows.Where(r => !r.IsTitle))
        {
            row.Seconds = null;
        }

        _recorder.ClearTimings();
        Mark(null);
        Refresh();
    }

    private void Mark(TimingRow? latest)
    {
        foreach (var row in Rows)
        {
            row.IsLatest = row == latest;
        }
    }

    private void Refresh()
    {
        OnPropertyChanged(nameof(Recorded));
        OnPropertyChanged(nameof(Next));
        OnPropertyChanged(nameof(HasNext));
        OnPropertyChanged(nameof(CanTap));
        OnPropertyChanged(nameof(TapText));
        OnPropertyChanged(nameof(TapDetail));
        OnPropertyChanged(nameof(Remaining));
        OnPropertyChanged(nameof(Marks));
        OnPropertyChanged(nameof(CanSave));
    }

    public bool CanSave => Rows.Any(r => !r.IsTitle && r.IsRecorded);

    /// <summary>Salvează timpii: the map, one entry per timed screen, title included.</summary>
    public string TimingMapJson() =>
        JsonSerializer.Serialize(Recorded.OrderBy(r => r.Number).ToDictionary(r => r.Key.ToString(CultureInfo.InvariantCulture), r => r.Seconds!.Value));

    // ------------------------------------------------------------------ the player's events (its own thread)

    private void OnPosition(object? sender, TimeSpan position) => OnUi(() =>
    {
        _fromPlayer = true;
        Position = position.TotalSeconds;
        _fromPlayer = false;
    });

    private void OnState(object? sender, PlaybackState state) => OnUi(() => IsPlaying = state == PlaybackState.Playing);

    private void OnEnded(object? sender, EventArgs e) => OnUi(() =>
    {
        IsPlaying = false;
        _recorder.StopRecording();
    });

    private void OnUi(Action action)
    {
        if (_ui is null || SynchronizationContext.Current == _ui)
        {
            action();
        }
        else
        {
            _ui.Post(_ => action(), null);
        }
    }

    public void Dispose()
    {
        _player.PositionChanged -= OnPosition;
        _player.StateChanged -= OnState;
        _player.PlaybackEnded -= OnEnded;
        if (_player.PlaybackState != PlaybackState.Stopped)
        {
            _ = _player.StopAsync();
        }
    }

    // ------------------------------------------------------------------ text

    /// <summary>"1:07,0" (tenths, in the UI language's decimal mark) or "3:12".</summary>
    public static string Clock(double seconds, bool tenths)
    {
        seconds = Math.Max(0, seconds);
        var minutes = (int)(seconds / 60);
        var rest = seconds - (minutes * 60);
        return tenths
            ? minutes + ":" + rest.ToString("00.0", CultureInfo.CurrentUICulture)
            : minutes + ":" + ((int)rest).ToString("00", CultureInfo.InvariantCulture);
    }

    private static string Lower(string name) =>
        name.Length == 0 ? name : char.ToLower(name[0], CultureInfo.CurrentUICulture) + name[1..];
}
