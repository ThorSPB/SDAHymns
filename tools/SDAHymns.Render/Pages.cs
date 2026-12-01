using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using SDAHymns.Core.Data.Models;
using SDAHymns.Core.Models;
using SDAHymns.Core.Services;
using SDAHymns.Desktop.ViewModels;
using SDAHymns.Desktop.ViewModels.Settings;
using SDAHymns.Desktop.Views;
using SDAHymns.Desktop.Views.Settings;

/// <summary>
/// The settings pages and dialogs drawn on the design (design repo exports/main-05, 06, 08, 09, 10, 12, 13):
/// profiles (a built-in style and a profile of the user's, every tab, every kind of slide, 4:3), shortcuts
/// (waiting for keys, a clash), audio (as it is, and in the board's states), F1, record timings.
/// </summary>
internal sealed class PagesRenderer(IServiceProvider provider, string outDir)
{
    private AppWindow? _window;
    private SettingsViewModel? _settings;
    private bool _ok = true;

    public int Run()
    {
        var live = provider.GetRequiredService<MainWindowViewModel>();
        WaitFor(() => live.AvailableProfiles.Count > 0);
        var shell = provider.GetRequiredService<AppShellViewModel>();
        shell.SearchDelay = TimeSpan.Zero;
        _window = new AppWindow { DataContext = shell, Width = 1280, Height = 800 };
        _window.SetServiceProvider(provider);
        _window.Show();
        WaitFor(() => shell.Hymns.Count > 0);
        shell.ShowSettingsCommand.Execute(null);
        _settings = provider.GetRequiredService<SettingsViewModel>();
        WaitFor(() => _settings.Styles.Count > 0);

        Profiles();
        Shortcuts();
        Audio();
        KeyboardHelp();
        RecordTimings();
        English();
        return _ok ? 0 : 2;
    }

    // ------------------------------------------------------------------ profiles

    private void Profiles()
    {
        var vm = provider.GetRequiredService<ProfilesViewModel>();
        _settings!.ShowPageCommand.Execute("profiles");
        WaitFor(() => vm.Styles.Count > 0 && vm.Preview is not null);
        vm.PreviewFourByThree = false;
        vm.Select(vm.Styles[0]);
        Capture("pages-01-profiles-builtin-text");
        vm.ShowTabCommand.Execute("layout");
        Capture("pages-02-profiles-builtin-layout");

        // A profile of the user's, as on board 06: Maranatha, from Clasic.
        Wait(vm.DuplicateCommand.ExecuteAsync(null));
        vm.NameText = "Maranatha";
        Wait(vm.SaveCommand.ExecuteAsync(null));
        vm.Select(vm.Styles[1]);
        Wait(vm.DuplicateCommand.ExecuteAsync(null));
        vm.NameText = "Tineret – vineri";
        Wait(vm.SaveCommand.ExecuteAsync(null));
        vm.Select(vm.Mine.First(m => m.Name == "Maranatha"));

        var tab = 3;
        foreach (var name in new[] { "text", "layout", "colours", "background", "slides", "effects" })
        {
            vm.ShowTabCommand.Execute(name);
            Capture($"pages-{tab++:D2}-profiles-mine-{name}");
        }

        vm.ShowTabCommand.Execute("layout");
        vm.SetPreviewAspectCommand.Execute("4:3");
        Capture($"pages-{tab++:D2}-profiles-mine-layout-4x3");
        vm.SetPreviewAspectCommand.Execute("16:9");

        foreach (var kind in new[] { "title", "refrain", "cont", "end" })
        {
            vm.ShowKindCommand.Execute(kind);
            Capture($"pages-{tab++:D2}-profiles-kind-{kind}");
        }

        vm.ShowKindCommand.Execute("stanza");
        vm.Sample = vm.Samples.First();

        // Unsaved changes: a bold weight, centred, a shadow; the footer says the display still uses the saved one.
        vm.ShowTabCommand.Execute("effects");
        vm.Shadow = true;
        vm.Weight = "Bold";
        vm.Alignment = "Center";
        Capture($"pages-{tab++:D2}-profiles-unsaved");
        vm.RevertCommand.Execute(null);
        vm.AskDeleteCommand.Execute(null);
        Capture($"pages-{tab++:D2}-profiles-delete-asks");
        vm.KeepProfileCommand.Execute(null);

        _window!.Width = 1024;
        _window.Height = 700;
        vm.ShowTabCommand.Execute("text");
        Capture($"pages-{tab++:D2}-profiles-minimum-size");
        _window.Width = 1280;
        _window.Height = 800;
        Settle();
    }

    // ------------------------------------------------------------------ shortcuts

    private void Shortcuts()
    {
        var vm = provider.GetRequiredService<ShortcutsViewModel>();
        _settings!.ShowPageCommand.Execute("shortcuts");
        Capture("pages-20-shortcuts");

        var favourite = vm.Library.Lines.First(l => l.Row.LabelKey == "keys.fav");
        vm.CaptureCommand.Execute(favourite);
        Scroll<ShortcutsPage>(560);
        Capture("pages-21-shortcuts-waiting-for-keys");
        vm.Press("B", "Ctrl");
        Capture("pages-22-shortcuts-clash");
        Console.WriteLine($"clash: {vm.Library.Conflict?.Message}");
        vm.DismissCommand.Execute(vm.Library);

        vm.Filter = "ecran";
        Scroll<ShortcutsPage>(0);
        Capture("pages-23-shortcuts-filtered");
        vm.Filter = "";

        _window!.Height = 1560;
        Scroll<ShortcutsPage>(0);
        Capture("pages-24-shortcuts-whole-page");
        _window.Height = 800;
        Settle();
    }

    // ------------------------------------------------------------------ audio

    private void Audio()
    {
        var vm = provider.GetRequiredService<AudioSettingsViewModel>();
        vm.ManifestTimeout = TimeSpan.FromSeconds(6);
        _settings!.ShowPageCommand.Execute("audio");
        WaitFor(() => vm.ManifestState != AudioSettingsViewModel.ManifestStatus.Loading, 20000);
        Capture("pages-30-audio-as-it-is");
        Console.WriteLine($"audio: {vm.LibraryPath} | {vm.LibrarySummary} | manifest {vm.ManifestState} | devices {vm.Devices.Count}");

        // The board's states, set by hand: installed, an update, downloading, two to download.
        vm.LibraryPath = @"D:\SDAHymns\Audio";
        vm.RecordingCount = 983;
        vm.LibraryBytes = 2_791_728_742;
        vm.FreeBytes = 55_834_574_848;
        vm.ManifestState = AudioSettingsViewModel.ManifestStatus.Loaded;
        Set(vm.Packs[0], installed: 920, bytes: 2_576_980_377, available: 920);
        Set(vm.Packs[1], installed: 63, bytes: 167_772_160, available: 67);
        vm.Packs[1].HasUpdate = true;
        Set(vm.Packs[2], installed: 0, bytes: 0, available: 120);
        vm.Packs[2].IsBusy = true;
        vm.Packs[2].Progress = 45;
        vm.Packs[2].Note = "Se descarcă · 45 %";
        Set(vm.Packs[3], installed: 0, bytes: 0, available: 83);
        Set(vm.Packs[4], installed: 0, bytes: 0, available: 69);
        Capture("pages-31-audio-board-states");

        vm.Packs[0].ConfirmingRemove = true;
        Capture("pages-32-audio-remove-asks");
        vm.Packs[0].ConfirmingRemove = false;

        _window!.Height = 1100;
        Capture("pages-33-audio-whole-page");
        _window.Height = 800;
        Settle();
        vm.Packs[2].IsBusy = false;
        vm.Packs[2].Note = null;

        static void Set(AudioPack pack, int installed, long bytes, int available)
        {
            pack.InstalledCount = installed;
            pack.InstalledBytes = bytes;
            pack.Available = new CategoryPackage { FileCount = available, TotalSize = available * 2_700_000L };
            pack.HasUpdate = false;
        }
    }

    // ------------------------------------------------------------------ dialogs

    private void KeyboardHelp()
    {
        var help = new KeyboardHelpWindow { DataContext = new ShortcutsViewModel(provider.GetRequiredService<IHotKeyManager>()) };
        help.Show(_window!);
        Capture(help, "pages-40-keyboard-help-f1");
        help.Close();
    }

    private void RecordTimings()
    {
        var hymn = Wait(provider.GetRequiredService<IHymnDisplayService>().GetHymnByNumberAsync(24, "crestine"))!;
        var verses = hymn.Verses.OrderBy(v => v.DisplayOrder).ToList();
        var recording = new AudioRecording { FilePath = "crestine/024.mp3", DurationSeconds = 192, HymnId = hymn.Id };
        var player = new FakePlayer { Duration = TimeSpan.FromSeconds(192) };
        var live = provider.GetRequiredService<MainWindowViewModel>();
        var vm = new RecordTimingsViewModel(player, hymn, verses, recording, @"D:\SDAHymns\Audio", live.ActiveProfile);
        var dialog = new RecordTimingsWindow { DataContext = vm };
        dialog.Show(_window!);
        Capture(dialog, "pages-41-record-timings-start");

        Wait(vm.PlayPauseCommand.ExecuteAsync(null));
        foreach (var at in new[] { 9.6, 38.4, 67.0 })
        {
            player.Seek(at);
            vm.TapCommand.Execute(null);
        }

        player.Seek(68);
        Capture(dialog, "pages-42-record-timings-marking");
        Console.WriteLine($"timings: {vm.TimingMapJson()} | {vm.TapText} | {vm.TapDetail} | {vm.Remaining}");

        var missing = new RecordTimingsViewModel(provider.GetRequiredService<IAudioPlayerService>(), hymn, verses, recording, @"D:\nowhere", live.ActiveProfile);
        Wait(missing.LoadAsync());
        dialog.DataContext = missing;
        Capture(dialog, "pages-43-record-timings-missing-file");
        dialog.Close();
        vm.Dispose();
    }

    /// <summary>The same pages in English: the words are longer and must still fit.</summary>
    private void English()
    {
        SDAHymns.Desktop.Localization.Strings.Use("en");
        var profiles = provider.GetRequiredService<ProfilesViewModel>();
        _settings!.ShowPageCommand.Execute("profiles");
        WaitFor(() => profiles.Preview is not null);
        profiles.ShowTabCommand.Execute("layout");
        Capture("pages-50-en-profiles-layout");
        _settings.ShowPageCommand.Execute("shortcuts");
        Capture("pages-51-en-shortcuts");
        _settings.ShowPageCommand.Execute("audio");
        Capture("pages-52-en-audio");
        var help = new KeyboardHelpWindow { DataContext = new ShortcutsViewModel(provider.GetRequiredService<IHotKeyManager>()) };
        help.Show(_window!);
        Capture(help, "pages-53-en-keyboard-help");
        help.Close();
        SDAHymns.Desktop.Localization.Strings.Use("ro");
    }

    // ------------------------------------------------------------------ helpers

    private void Scroll<TPage>(double y) where TPage : Control
    {
        Settle();
        if (_window!.GetVisualDescendants().OfType<TPage>().FirstOrDefault()?.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault() is { } scroller)
        {
            scroller.Offset = new Vector(0, y);
        }
    }

    private void Capture(string name) => Capture(_window!, name);

    private void Capture(TopLevel window, string name)
    {
        // Let the enter animations and transitions (≤ 200 ms) finish: the headless clock follows real time.
        var until = Environment.TickCount64 + 450;
        while (Environment.TickCount64 < until)
        {
            Settle();
            Thread.Sleep(15);
        }

        var frame = window.CaptureRenderedFrame();
        if (frame is null)
        {
            Console.Error.WriteLine($"no frame for {name}");
            _ok = false;
            return;
        }

        frame.Save(Path.Combine(outDir, name + ".png"));
    }

    private static void Settle()
    {
        for (var i = 0; i < 4; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    private static void Wait(Task task)
    {
        while (!task.IsCompleted)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(2);
        }

        task.GetAwaiter().GetResult();
        Settle();
    }

    private static T Wait<T>(Task<T> task)
    {
        Wait((Task)task);
        return task.Result;
    }

    private static void WaitFor(Func<bool> condition, int timeoutMs = 15000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (!condition())
        {
            if (Environment.TickCount64 > deadline)
            {
                throw new TimeoutException("the page did not finish loading");
            }

            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(2);
        }
    }

    /// <summary>A recording that "plays" without a file or a sound card: its position is set by the renderer.</summary>
    private sealed class FakePlayer : IAudioPlayerService
    {
        public TimeSpan Duration { get; set; }

        public TimeSpan CurrentTime { get; private set; }

        public TimeSpan TotalDuration => Duration;

        public float Volume { get; set; } = 0.8f;

        public PlaybackState PlaybackState { get; private set; }

        public bool IsLoaded => true;

        public event EventHandler<TimeSpan>? PositionChanged;

        public event EventHandler? PlaybackEnded;

        public event EventHandler<PlaybackState>? StateChanged;

        public void Seek(double seconds)
        {
            CurrentTime = TimeSpan.FromSeconds(seconds);
            PositionChanged?.Invoke(this, CurrentTime);
        }

        public Task LoadAsync(AudioRecording recording, string audioLibraryPath) => Task.CompletedTask;

        public Task PlayAsync() => SetState(PlaybackState.Playing);

        public Task PauseAsync() => SetState(PlaybackState.Paused);

        public Task StopAsync()
        {
            CurrentTime = TimeSpan.Zero;
            PlaybackEnded?.Invoke(this, EventArgs.Empty);
            return SetState(PlaybackState.Stopped);
        }

        public Task SeekAsync(TimeSpan position)
        {
            CurrentTime = position;
            return Task.CompletedTask;
        }

        private Task SetState(PlaybackState state)
        {
            PlaybackState = state;
            StateChanged?.Invoke(this, state);
            return Task.CompletedTask;
        }

        public void SetOutputDevice(int deviceNumber)
        {
        }

        public IEnumerable<AudioDeviceInfo> GetOutputDevices() => [];

        public void Dispose()
        {
        }
    }
}
