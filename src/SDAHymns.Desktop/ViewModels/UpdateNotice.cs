using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SDAHymns.Core.Services;
using SDAHymns.Desktop.Localization;
using SDAHymns.Desktop.Services;
using Velopack;

namespace SDAHymns.Desktop.ViewModels;

/// <summary>Where a new version is: found and downloading, then ready to install.</summary>
public enum UpdateStage
{
    None,
    Downloading,
    Ready,
}

/// <summary>
/// A new version (D17): shown in the remote's header and the main window's title bar as soon as it is
/// found, with its download's progress, then "restart into it". It installs when the app closes, or at
/// once on a click; nothing pops up during a service. Running apps hear about a release from the Pi's
/// beacon within seconds; the app also checks once at start.
/// </summary>
public sealed partial class UpdateNotice(IUpdateService updates) : ObservableObject
{
    private readonly SemaphoreSlim _checking = new(1, 1);
    private UpdateInfo? _update;
    private bool _restartWhenReady;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFound), nameof(IsDownloading), nameof(IsReady))]
    private UpdateStage _stage;

    /// <summary>"0.17.1".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Text))]
    private string _version = "";

    /// <summary>The download, 0–100.</summary>
    [ObservableProperty]
    private int _progress;

    public bool IsFound => Stage != UpdateStage.None;

    public bool IsDownloading => Stage == UpdateStage.Downloading;

    public bool IsReady => Stage == UpdateStage.Ready;

    /// <summary>"Imnuri Creștine 0.17.1 e gata".</summary>
    public string Text => Version.Length == 0 ? "" : Strings.Format("update.ready", ("v", Version));

    /// <summary>The installed version; null in a development build (nothing to update).</summary>
    public string? CurrentVersion => updates.CurrentVersion;

    /// <summary>Asks GitHub for a newer version and downloads it in the background. Safe to call often.</summary>
    public async Task CheckAsync()
    {
        if (!await _checking.WaitAsync(0))
        {
            return;
        }

        try
        {
            var update = await updates.CheckForUpdatesAsync();
            if (update is null)
            {
                return;
            }

            var version = update.TargetFullRelease.Version.ToString();
            if (Stage == UpdateStage.Ready && version == Version)
            {
                return;
            }

            await OnUi(() =>
            {
                Version = version;
                Progress = 0;
                Stage = UpdateStage.Downloading;
            });
            var progress = new Progress<int>(p => Dispatcher.UIThread.Post(() => Progress = Math.Clamp(p, 0, 100)));
            if (!await updates.DownloadUpdatesAsync(update, progress))
            {
                await OnUi(() => Stage = UpdateStage.None);
                return;
            }

            _update = update;
            updates.ApplyOnExit(update);
            await OnUi(() =>
            {
                Progress = 100;
                Stage = UpdateStage.Ready;
            });
            if (_restartWhenReady)
            {
                updates.ApplyUpdatesAndRestart(update);
            }
        }
        finally
        {
            _checking.Release();
        }
    }

    /// <summary>The beacon announced a version: check when it is newer than this one.</summary>
    public void Heard(string version)
    {
        if (UpdateBeacon.IsNewer(version, CurrentVersion) && !(IsReady && version == Version))
        {
            _ = CheckAsync();
        }
    }

    /// <summary>
    /// The startup window: download and restart into the new version straight away. False when there
    /// turned out to be nothing to install (the app then starts as usual).
    /// </summary>
    public async Task<bool> UpdateNowAsync()
    {
        _restartWhenReady = true;
        await CheckAsync();
        return IsFound;
    }

    /// <summary>Start without updating: the download goes on quietly, the header shows it.</summary>
    public void DoNotRestart() => _restartWhenReady = false;

    /// <summary>Restart into the new version: now when it is downloaded, else as soon as it is.</summary>
    [RelayCommand]
    private void RestartNow()
    {
        if (_update is not null && IsReady)
        {
            updates.ApplyUpdatesAndRestart(_update);
            return;
        }

        _restartWhenReady = IsDownloading;
    }

    [RelayCommand]
    private void Later() => Stage = UpdateStage.None;

    private static Task OnUi(Action action) => Dispatcher.UIThread.InvokeAsync(action).GetTask();
}
