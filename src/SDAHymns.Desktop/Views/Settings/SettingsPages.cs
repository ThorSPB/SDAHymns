using Avalonia.Controls;
using Microsoft.Extensions.DependencyInjection;
using SDAHymns.Core.Data.Models;
using SDAHymns.Core.Services;
using SDAHymns.Desktop.ViewModels;
using SDAHymns.Desktop.ViewModels.Settings;

namespace SDAHymns.Desktop.Views.Settings;

/// <summary>
/// The advanced settings pages and the dialogs drawn on the design (profiles, shortcuts, audio,
/// F1, record timings). The settings view hosts what <see cref="Create"/> returns for a page key;
/// <see cref="Register"/> adds their view models to the app's services.
/// </summary>
public static class SettingsPages
{
    /// <summary>The page keys the settings list shows under AVANSAT, in order.</summary>
    public static readonly string[] Advanced = ["profiles", "queue", "shortcuts", "audio"];

    public static void Register(IServiceCollection services)
    {
        // The one shortcut table, with the user's changes (Setări › Scurtături) read at start.
        services.AddSingleton<IHotKeyManager>(_ =>
        {
            var keys = new Core.Services.HotKeyManager();
            keys.LoadCustomBindings();
            return keys;
        });
        // The player starts on the output device and volume chosen in Setări › Audio.
        services.AddSingleton<IAudioPlayerService>(provider =>
        {
            var player = new AudioPlayerService();
            try
            {
                var settings = provider.GetRequiredService<ISettingsService>();
                if (int.TryParse(Task.Run(settings.GetAudioOutputDeviceIdAsync).GetAwaiter().GetResult(), out var device))
                {
                    player.SetOutputDevice(device);
                }

                player.Volume = Task.Run(settings.GetGlobalVolumeAsync).GetAwaiter().GetResult();
            }
            catch (Exception)
            {
                // No settings yet (a first start): the defaults.
            }

            return player;
        });
        services.AddSingleton<ShortcutsViewModel>();
        services.AddSingleton(provider => new ProfilesViewModel(
            () => provider.GetRequiredService<IDisplayProfileService>(),
            () => provider.GetRequiredService<IHymnDisplayService>(),
            provider.GetRequiredService<MainWindowViewModel>())
        {
            Display = provider.GetService<Services.IDisplayHost>(),
        });
        services.AddSingleton<AudioSettingsViewModel>();
    }

    /// <summary>The page for a key, or null when it is drawn by the settings view itself ("queue").</summary>
    public static Control? Create(string page, IServiceProvider services) => page switch
    {
        "profiles" => new ProfilesPage { DataContext = Profiles(services) },
        "shortcuts" => new ShortcutsPage { DataContext = services.GetRequiredService<ShortcutsViewModel>() },
        "audio" => new AudioPage { DataContext = services.GetRequiredService<AudioSettingsViewModel>() },
        _ => null,
    };

    /// <summary>
    /// The profile editor's view model; when it saves, duplicates or deletes, the style picker in
    /// Esențiale reloads its thumbnails.
    /// </summary>
    private static ProfilesViewModel Profiles(IServiceProvider services)
    {
        var profiles = services.GetRequiredService<ProfilesViewModel>();
        if (!_profilesWired && services.GetService<SettingsViewModel>() is { } settings)
        {
            _profilesWired = true;
            profiles.ProfilesChanged += () => _ = settings.InitializeAsync();
        }

        return profiles;
    }

    private static bool _profilesWired;

    /// <summary>Opens Profiluri de afișare on a given profile next time (Personalizează… in Esențiale).</summary>
    public static void SelectProfileNext(IServiceProvider services, int profileId) =>
        services.GetRequiredService<ProfilesViewModel>().PendingSelect = profileId;

    /// <summary>
    /// "Schimbă scurtăturile" in F1: the window that opened F1 should show Setări › Scurtături.
    /// Raised with that window, after F1 has closed.
    /// </summary>
    public static event Action<Window>? ShortcutsPageRequested;

    private static KeyboardHelpWindow? _help;

    /// <summary>F1: the keyboard shortcuts at a glance (design board 10). Again = bring it forward.</summary>
    /// <param name="changeShortcuts">What "Schimbă scurtăturile" does; null raises <see cref="ShortcutsPageRequested"/>.</param>
    public static void ShowKeyboardHelp(Window owner, IServiceProvider services, Action? changeShortcuts = null)
    {
        if (_help is { } open)
        {
            open.Activate();
            return;
        }

        var window = new KeyboardHelpWindow { DataContext = new ShortcutsViewModel(services.GetRequiredService<IHotKeyManager>()) };
        window.ChangeRequested += () =>
        {
            if (changeShortcuts is not null)
            {
                changeShortcuts();
            }
            else
            {
                ShortcutsPageRequested?.Invoke(owner);
            }
        };
        window.Closed += (_, _) => _help = null;
        if (owner.Bounds.Width < window.Width)
        {
            // From the remote (320 wide) the dialog centres on its screen, not on the remote.
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        _help = window;
        window.Show(owner);
    }

    /// <summary>
    /// Înregistrează timpii slide-urilor (design board 13) for a hymn's recording, one timing per
    /// screen. Saved timings go to the recording (and to the live show when it is playing it).
    /// Returns the timing map, or null when cancelled.
    /// </summary>
    public static async Task<string?> ShowRecordTimings(Window owner, IServiceProvider services, Hymn hymn, AudioRecording recording)
    {
        var hymns = services.GetRequiredService<IHymnDisplayService>();
        var verses = hymn.Verses.Count > 0 ? hymn.Verses.OrderBy(v => v.DisplayOrder).ToList() : await hymns.GetVersesForHymnAsync(hymn.Id);
        var live = services.GetRequiredService<MainWindowViewModel>();
        var library = await services.GetRequiredService<ISettingsService>().GetAudioLibraryPathAsync();
        var vm = new RecordTimingsViewModel(services.GetRequiredService<IAudioPlayerService>(), hymn, verses, recording, library, live.ActiveProfile);
        _ = vm.LoadAsync();

        var json = await new RecordTimingsWindow { DataContext = vm }.ShowDialog<string?>(owner);
        if (json is null)
        {
            return null;
        }

        if (live.CurrentAudioRecording?.Id == recording.Id)
        {
            await live.SaveAudioTimingsCommand.ExecuteAsync(json);
        }
        else
        {
            recording.TimingMapJson = json;
            await hymns.UpdateAudioRecordingAsync(recording);
        }

        return json;
    }
}
