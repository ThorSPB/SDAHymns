using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SDAHymns.Core.Models;
using SDAHymns.Core.Services;
using SDAHymns.Desktop.Localization;

namespace SDAHymns.Desktop.ViewModels.Settings;

/// <summary>A book's piano recordings: installed, to download, downloading, or out of date.</summary>
public sealed partial class AudioPack(string slug) : ObservableObject
{
    public string Slug { get; } = slug;

    public string Name => Strings.Get("app.book." + Slug);

    /// <summary>Recordings on disk (0 = not installed).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInstalled), nameof(IsCurrent), nameof(CanDownload), nameof(Meta), nameof(ShowInstalledActions))]
    private int _installedCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Meta))]
    private long _installedBytes;

    /// <summary>What the published pack holds; null when the list could not be fetched or has no such pack.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDownload), nameof(Meta))]
    private CategoryPackage? _available;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Meta), nameof(ShowInstalledActions), nameof(IsCurrent), nameof(CanUpdate))]
    private bool _hasUpdate;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Meta), nameof(CanDownload), nameof(ShowInstalledActions), nameof(IsIdle), nameof(CanUpdate))]
    private bool _isBusy;

    /// <summary>0–100 while downloading, updating, verifying or moving.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Meta), nameof(ProgressText))]
    private int _progress;

    /// <summary>What the pack is doing or what it found ("Verificat: nicio problemă").</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Meta))]
    private string? _note;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Meta))]
    private bool _noteIsError;

    /// <summary>Șterge asks once more before anything is deleted.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowInstalledActions), nameof(CanUpdate))]
    private bool _confirmingRemove;

    internal CancellationTokenSource? Cancel { get; set; }

    /// <summary>When the oldest installed recording was written: a pack published later is an update.</summary>
    internal DateTime? InstalledAt { get; set; }

    public bool IsInstalled => InstalledCount > 0;

    /// <summary>INSTALAT: installed and as published.</summary>
    public bool IsCurrent => IsInstalled && !HasUpdate;

    public bool CanUpdate => HasUpdate && !IsBusy && !ConfirmingRemove;

    public bool IsIdle => !IsBusy;

    public bool CanDownload => !IsInstalled && !IsBusy && Available is not null;

    public bool ShowInstalledActions => IsInstalled && !IsBusy && !ConfirmingRemove;

    public string ProgressText => Progress.ToString(CultureInfo.CurrentUICulture) + " %";

    /// <summary>The line under the name (board 09).</summary>
    public string Meta
    {
        get
        {
            if (IsBusy || Note is not null)
            {
                return Note ?? "";
            }

            if (IsInstalled)
            {
                return Strings.Count("count.recordings", InstalledCount) + " · " + AudioSettingsViewModel.Size(InstalledBytes)
                    + (HasUpdate ? " · " + Strings.Get("settings.audio.updateReady") : "");
            }

            return Available is { } pack
                ? Strings.Count("count.recordings", pack.FileCount) + " · " + AudioSettingsViewModel.Size(pack.TotalSize)
                : Strings.Get("settings.audio.notInstalled");
        }
    }

    internal void Reword()
    {
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Meta));
    }
}

/// <summary>An output device; -1 is the system's default, worded in the UI language.</summary>
public sealed record DeviceChoice(AudioDeviceInfo Device)
{
    public string Label => Device.DeviceNumber < 0 ? Strings.Get("settings.audio.defaultDevice") : Device.DeviceName;
}

/// <summary>An option of the count-down select: off, or a number of seconds.</summary>
public sealed record CountdownChoice(int Seconds)
{
    public string Label => Seconds == 0 ? Strings.Get("settings.audio.noCountdown") : Strings.Format("settings.audio.seconds", ("n", Seconds));
}

/// <summary>
/// Setări › Audio (design boards 09, 12): the library folder, the piano recordings per book
/// (download, update, verify, remove), and how they play. No recordings are published yet, so
/// every part says plainly what is there and what is not.
/// </summary>
public sealed partial class AudioSettingsViewModel : ObservableObject
{
    /// <summary>The books, in the order the library lists them.</summary>
    public static readonly string[] Books = ["crestine", "companioni", "exploratori", "licurici", "tineret"];

    private readonly ISettingsService _settings;
    private readonly IAudioLibraryService _library;
    private readonly IAudioDownloadService _downloads;
    private readonly IAudioPlayerService _player;
    private bool _loading;
    private Task? _initializing;

    public AudioSettingsViewModel(ISettingsService settings, IAudioLibraryService library, IAudioDownloadService downloads, IAudioPlayerService player)
    {
        _settings = settings;
        _library = library;
        _downloads = downloads;
        _player = player;
        foreach (var slug in Books)
        {
            Packs.Add(new AudioPack(slug));
        }

        Strings.LanguageChanged += () =>
        {
            foreach (var pack in Packs)
            {
                pack.Reword();
            }

            OnPropertyChanged(nameof(LibrarySummary));
            OnPropertyChanged(nameof(Countdowns));
        };
    }

    /// <summary>How long the manifest may take before the page says it could not be fetched.</summary>
    public TimeSpan ManifestTimeout { get; set; } = TimeSpan.FromSeconds(8);

    public ObservableCollection<AudioPack> Packs { get; } = [];

    public Task InitializeAsync() => _initializing ??= LoadAsync();

    private async Task LoadAsync()
    {
        _loading = true;
        try
        {
            LibraryPath = await _settings.GetAudioLibraryPathAsync();
            Volume = Math.Round(await _settings.GetGlobalVolumeAsync() * 100);
            var delay = await _settings.GetAutoPlayDelayAsync();
            Countdown = Countdowns.FirstOrDefault(c => c.Seconds == delay) ?? AddCountdown(delay);
            FollowByDefault = await _settings.GetAutoAdvanceEnabledAsync();

            Devices.Clear();
            try
            {
                foreach (var device in _player.GetOutputDevices())
                {
                    Devices.Add(new DeviceChoice(device));
                }
            }
            catch (Exception)
            {
                // No sound devices (a server, a headless machine): the select stays empty.
            }

            var saved = await _settings.GetAudioOutputDeviceIdAsync();
            Device = Devices.FirstOrDefault(d => d.Device.DeviceNumber.ToString(CultureInfo.InvariantCulture) == saved) ?? Devices.FirstOrDefault();
        }
        finally
        {
            _loading = false;
        }

        await RefreshLibraryAsync();
        await RefreshManifestAsync();
    }

    // ------------------------------------------------------------------ library

    [ObservableProperty]
    private string _libraryPath = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LibrarySummary), nameof(HasRecordings))]
    private int _recordingCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LibrarySummary))]
    private long _libraryBytes;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LibrarySummary))]
    private long? _freeBytes;

    public bool HasRecordings => RecordingCount > 0;

    /// <summary>"2,6 GB · 983 de înregistrări · 52 GB liberi", or that there is nothing yet.</summary>
    public string LibrarySummary
    {
        get
        {
            var parts = new List<string>();
            parts.Add(RecordingCount == 0
                ? Strings.Get("settings.audio.empty")
                : Size(LibraryBytes) + " · " + Strings.Count("count.recordings", RecordingCount));
            if (FreeBytes is { } free)
            {
                parts.Add(Strings.Format("settings.audio.free", ("size", Size(free))));
            }

            return string.Join(" · ", parts);
        }
    }

    /// <summary>The result of the last library action (scan, move), with its tone.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLibraryNote))]
    private string? _libraryNote;

    [ObservableProperty]
    private bool _libraryNoteIsError;

    public bool HasLibraryNote => LibraryNote is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    private bool _isWorking;

    public bool IsIdle => !IsWorking;

    [ObservableProperty]
    private int _workProgress;

    /// <summary>What is on disk, per book.</summary>
    public async Task RefreshLibraryAsync()
    {
        var total = 0;
        try
        {
            foreach (var pack in Packs)
            {
                var files = await _library.GetInstalledFilesAsync(pack.Slug);
                pack.InstalledCount = files.Count;
                pack.InstalledBytes = files.Sum(f => f.FileSize);
                pack.InstalledAt = files.Count == 0 ? null : files.Min(f => f.LastModified);
                total += files.Count;
                UpdateFlag(pack);
            }

            LibraryBytes = await _library.GetTotalLibrarySizeAsync();
        }
        catch (Exception)
        {
            // An unreadable folder reads as empty; the path is still shown and can be changed.
        }

        RecordingCount = total;
        FreeBytes = FreeSpace(LibraryPath);
    }

    /// <summary>
    /// The published packs. Fetched with a time limit: offline, or before any pack is published,
    /// the page says so instead of waiting.
    /// </summary>
    [RelayCommand]
    public async Task RefreshManifestAsync()
    {
        ManifestState = ManifestStatus.Loading;
        try
        {
            using var limit = new CancellationTokenSource(ManifestTimeout);
            var manifest = await _downloads.FetchManifestAsync(limit.Token);
            foreach (var pack in Packs)
            {
                pack.Available = manifest.Categories.GetValueOrDefault(pack.Slug);
                UpdateFlag(pack);
            }

            ManifestState = manifest.Categories.Count == 0 ? ManifestStatus.NonePublished : ManifestStatus.Loaded;
        }
        catch (Exception)
        {
            foreach (var pack in Packs)
            {
                pack.Available = null;
            }

            ManifestState = ManifestStatus.Unavailable;
        }
    }

    public enum ManifestStatus
    {
        Loading,
        Loaded,
        NonePublished,
        Unavailable,
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ManifestUnavailable), nameof(ManifestLoading), nameof(NonePublished))]
    private ManifestStatus _manifestState = ManifestStatus.Loading;

    public bool ManifestUnavailable => ManifestState == ManifestStatus.Unavailable;

    public bool ManifestLoading => ManifestState == ManifestStatus.Loading;

    public bool NonePublished => ManifestState == ManifestStatus.NonePublished;

    /// <summary>
    /// An installed pack is out of date when the published one is newer than its files or holds a
    /// different number of recordings (the manifest carries no per-file versions).
    /// </summary>
    private static void UpdateFlag(AudioPack pack) =>
        pack.HasUpdate = pack.IsInstalled && pack.Available is { } published
            && (published.FileCount != pack.InstalledCount
                || (published.LastUpdated is { } date && pack.InstalledAt is { } installed && date > installed));

    /// <summary>Răsfoiește…: the recordings are somewhere else already; point the app there.</summary>
    public async Task UseFolderAsync(string path)
    {
        LibraryPath = path;
        await _settings.SetAudioLibraryPathAsync(path);
        LibraryNote = null;
        await RefreshLibraryAsync();
    }

    /// <summary>Mută biblioteca…: copies every recording to a new folder and uses it from then on.</summary>
    public async Task MoveToAsync(string path)
    {
        if (IsWorking || string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        IsWorking = true;
        LibraryNote = Strings.Get("settings.audio.moving");
        LibraryNoteIsError = false;
        try
        {
            var ok = await _library.MigrateLibraryAsync(path, new Progress<int>(p => WorkProgress = p));
            if (ok)
            {
                LibraryPath = path;
                LibraryNote = Strings.Format("settings.audio.moved", ("path", path));
            }
            else
            {
                LibraryNote = Strings.Get("settings.audio.moveFailed");
                LibraryNoteIsError = true;
            }
        }
        catch (Exception ex)
        {
            LibraryNote = Strings.Format("settings.audio.error", ("message", ex.Message));
            LibraryNoteIsError = true;
        }
        finally
        {
            IsWorking = false;
            WorkProgress = 0;
        }

        await RefreshLibraryAsync();
    }

    /// <summary>Verifică biblioteca: every file readable, every recording where it should be.</summary>
    [RelayCommand]
    private async Task ScanAsync()
    {
        if (IsWorking)
        {
            return;
        }

        IsWorking = true;
        LibraryNote = Strings.Get("settings.audio.scanning");
        LibraryNoteIsError = false;
        try
        {
            var health = await _library.ScanLibraryHealthAsync();
            if (health.TotalFiles == 0)
            {
                LibraryNote = Strings.Get("settings.audio.scanEmpty");
            }
            else if (health.IsHealthy)
            {
                LibraryNote = Strings.Format("settings.audio.scanOk", ("count", Strings.Count("count.recordings", health.TotalFiles)));
            }
            else
            {
                LibraryNote = Strings.Format("settings.audio.scanBad", ("n", health.CorruptedFiles + health.Issues.Count));
                LibraryNoteIsError = true;
            }
        }
        catch (Exception ex)
        {
            LibraryNote = Strings.Format("settings.audio.error", ("message", ex.Message));
            LibraryNoteIsError = true;
        }
        finally
        {
            IsWorking = false;
        }

        await RefreshLibraryAsync();
    }

    // ------------------------------------------------------------------ packs

    [RelayCommand]
    private Task DownloadAsync(AudioPack pack) =>
        RunAsync(pack, Strings.Get("settings.audio.downloading"), (progress, token) => _downloads.DownloadCategoryAsync(pack.Slug, progress, token));

    [RelayCommand]
    private Task UpdateAsync(AudioPack pack) =>
        RunAsync(pack, Strings.Get("settings.audio.updating"), (progress, token) => _downloads.UpdateCategoryAsync(pack.Slug, progress, token));

    private async Task RunAsync(AudioPack pack, string doing, Func<IProgress<DownloadProgress>, CancellationToken, Task> work)
    {
        if (pack.IsBusy)
        {
            return;
        }

        pack.Cancel = new CancellationTokenSource();
        pack.IsBusy = true;
        pack.NoteIsError = false;
        pack.Progress = 0;
        pack.Note = doing;
        try
        {
            await work(new Progress<DownloadProgress>(p =>
            {
                pack.Progress = p.PercentComplete;
                pack.Note = doing + " · " + pack.ProgressText;
            }), pack.Cancel.Token);
            pack.Note = null;
        }
        catch (OperationCanceledException)
        {
            pack.Note = null;
        }
        catch (Exception ex)
        {
            pack.Note = Strings.Format("settings.audio.error", ("message", ex.Message));
            pack.NoteIsError = true;
        }
        finally
        {
            pack.IsBusy = false;
            pack.Progress = 0;
            pack.Cancel.Dispose();
            pack.Cancel = null;
        }

        await RefreshLibraryAsync();
    }

    [RelayCommand]
    private static void CancelDownload(AudioPack pack) => pack.Cancel?.Cancel();

    [RelayCommand]
    private async Task VerifyAsync(AudioPack pack)
    {
        if (pack.IsBusy)
        {
            return;
        }

        pack.IsBusy = true;
        pack.NoteIsError = false;
        pack.Note = Strings.Get("settings.audio.verifying");
        try
        {
            var ok = await _downloads.VerifyCategoryAsync(pack.Slug, new Progress<int>(p => pack.Progress = p));
            pack.Note = ok
                ? Strings.Format("settings.audio.verified", ("count", Strings.Count("count.recordings", pack.InstalledCount)))
                : Strings.Get("settings.audio.verifyBad");
            pack.NoteIsError = !ok;
        }
        catch (Exception ex)
        {
            pack.Note = Strings.Format("settings.audio.error", ("message", ex.Message));
            pack.NoteIsError = true;
        }
        finally
        {
            pack.IsBusy = false;
            pack.Progress = 0;
        }
    }

    [RelayCommand]
    private static void AskRemove(AudioPack pack) => pack.ConfirmingRemove = true;

    [RelayCommand]
    private static void KeepPack(AudioPack pack) => pack.ConfirmingRemove = false;

    [RelayCommand]
    private async Task RemoveAsync(AudioPack pack)
    {
        pack.ConfirmingRemove = false;
        try
        {
            var ok = await _library.DeleteCategoryAsync(pack.Slug);
            pack.Note = ok ? null : Strings.Get("settings.audio.removeFailed");
            pack.NoteIsError = !ok;
        }
        catch (Exception ex)
        {
            pack.Note = Strings.Format("settings.audio.error", ("message", ex.Message));
            pack.NoteIsError = true;
        }

        await RefreshLibraryAsync();
    }

    // ------------------------------------------------------------------ playback

    public ObservableCollection<DeviceChoice> Devices { get; } = [];

    public bool HasDevices => Devices.Count > 0;

    [ObservableProperty]
    private DeviceChoice? _device;

    async partial void OnDeviceChanged(DeviceChoice? value)
    {
        OnPropertyChanged(nameof(HasDevices));
        if (_loading || value is null)
        {
            return;
        }

        try
        {
            _player.SetOutputDevice(value.Device.DeviceNumber);
            await _settings.SetAudioOutputDeviceIdAsync(value.Device.DeviceNumber.ToString(CultureInfo.InvariantCulture));
        }
        catch (Exception)
        {
            // The device went away between listing and choosing; the next start lists again.
        }
    }

    /// <summary>Volum implicit, 0–100.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VolumeText))]
    private double _volume = 80;

    public string VolumeText => Math.Round(Volume).ToString(CultureInfo.CurrentUICulture) + " %";

    async partial void OnVolumeChanged(double value)
    {
        if (_loading)
        {
            return;
        }

        try
        {
            _player.Volume = (float)(Math.Clamp(value, 0, 100) / 100);
            await _settings.SetGlobalVolumeAsync((float)(Math.Clamp(value, 0, 100) / 100));
        }
        catch (Exception)
        {
            // Kept for this session; saved again on the next change.
        }
    }

    public ObservableCollection<CountdownChoice> Countdowns { get; } = [new(0), new(3), new(5), new(10)];

    private CountdownChoice AddCountdown(int seconds)
    {
        var choice = new CountdownChoice(seconds);
        Countdowns.Add(choice);
        return choice;
    }

    [ObservableProperty]
    private CountdownChoice? _countdown;

    async partial void OnCountdownChanged(CountdownChoice? value)
    {
        if (_loading || value is null)
        {
            return;
        }

        try
        {
            await _settings.SetAutoPlayDelayAsync(value.Seconds);
        }
        catch (Exception)
        {
            // Kept for this session.
        }
    }

    /// <summary>Urmează înregistrarea implicit.</summary>
    [ObservableProperty]
    private bool _followByDefault;

    async partial void OnFollowByDefaultChanged(bool value)
    {
        if (_loading)
        {
            return;
        }

        try
        {
            await _settings.SetAutoAdvanceEnabledAsync(value);
        }
        catch (Exception)
        {
            // Kept for this session.
        }
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>"2,6 GB", "160 MB" in the UI language's number format.</summary>
    public static string Size(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        var format = value >= 10 || unit == 0 ? "0" : "0.#";
        return value.ToString(format, CultureInfo.CurrentUICulture) + " " + units[unit];
    }

    private static long? FreeSpace(string path)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(path));
            return string.IsNullOrEmpty(root) ? null : new DriveInfo(root).AvailableFreeSpace;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
