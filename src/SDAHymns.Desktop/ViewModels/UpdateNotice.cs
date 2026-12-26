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
    Failed,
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
    private volatile bool _restartWhenReady;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFound), nameof(IsDownloading), nameof(IsReady), nameof(IsFailed), nameof(IsShown), nameof(Tip), nameof(ShowsDownloading), nameof(ShowsReady), nameof(ShowsWindowDownloading), nameof(IsPreparing), nameof(WindowProgressText))]
    private UpdateStage _stage;

    /// <summary>The startup window's download finished: installing, the new version opens by itself.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsWindowDownloading), nameof(IsPreparing), nameof(WindowProgressText))]
    private bool _isInstalling;

    /// <summary>The startup window shows the download (from before Velopack has answered).</summary>
    public bool ShowsWindowDownloading => !IsInstalling && !IsFailed;

    /// <summary>
    /// Velopack is still reading the release list (a few seconds): the startup window shows a moving bar
    /// and "Se pregătește descărcarea…" instead of a 0 % that looks stuck.
    /// </summary>
    public bool IsPreparing => ShowsWindowDownloading && TotalBytes == 0 && Progress == 0;

    /// <summary>The line under the startup window's bar.</summary>
    public string WindowProgressText => IsPreparing ? Strings.Get("update.window.checking") : ProgressText;

    /// <summary>"Pornește acum cu 0.17.0; încearcă din nou data viitoare."</summary>
    public string FailedHelp => Strings.Format("update.window.failedHelp", ("from", CurrentVersion ?? "?"));

    /// <summary>Repornește was clicked: "Se repornește…" until the app is gone.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsShown), nameof(ShowsDownloading), nameof(ShowsReady))]
    private bool _isRestarting;

    /// <summary>The chip shows the ring and "0.18.0 · 42 %".</summary>
    public bool ShowsDownloading => IsDownloading && !IsRestarting;

    /// <summary>The chip is the Repornește button.</summary>
    public bool ShowsReady => IsReady && !IsRestarting;

    /// <summary>The download's size in bytes (0 when Velopack did not say).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProgressText), nameof(IsPreparing), nameof(WindowProgressText))]
    private long _totalBytes;

    /// <summary>"0.17.1".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Text), nameof(Versions), nameof(HeaderText), nameof(Tip))]
    private string _version = "";

    /// <summary>The download, 0–100.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeaderText), nameof(ProgressText), nameof(Tip), nameof(IsPreparing), nameof(WindowProgressText))]
    private int _progress;

    public bool IsFound => Stage is UpdateStage.Downloading or UpdateStage.Ready or UpdateStage.Failed;

    public bool IsDownloading => Stage == UpdateStage.Downloading;

    public bool IsReady => Stage == UpdateStage.Ready;

    public bool IsFailed => Stage == UpdateStage.Failed;

    /// <summary>The header shows it: downloading, ready, or restarting.</summary>
    public bool IsShown => IsDownloading || IsReady || IsRestarting;

    /// <summary>"0.18.0 · 42 %".</summary>
    public string HeaderText => Strings.Format("update.header.downloading", ("v", Version), ("p", Progress));

    /// <summary>"42 % · 18 din 43 MB" (just the percentage when the size is unknown).</summary>
    public string ProgressText => TotalBytes > 0
        ? Strings.Format("update.window.progress", ("p", Progress), ("d", (int)Math.Round(TotalBytes * Progress / 100.0 / 1048576)), ("t", (int)Math.Round(TotalBytes / 1048576.0)))
        : $"{Progress} %";

    /// <summary>"0.17.0 → 0.18.0".</summary>
    public string Versions => IsRepair ? Strings.Format("setup.version", ("v", Version))
        : Strings.Format("update.window.versions", ("from", CurrentVersion ?? "?"), ("to", Version));

    /// <summary>The tooltip: downloading (keep working) or ready (installs on close; click to restart).</summary>
    public string Tip => IsReady
        ? Strings.Format("update.tip.ready", ("v", Version))
        : Strings.Format("update.tip.downloading", ("v", Version), ("p", Progress));

    /// <summary>"Imnuri Creștine 0.17.1 e gata".</summary>
    public string Text => Version.Length == 0 ? "" : Strings.Format("update.ready", ("v", Version));

    /// <summary>The installed version; null in a development build (nothing to update).</summary>
    public string? CurrentVersion => updates.CurrentVersion ?? _simulatedCurrent;

    private string? _simulatedCurrent;

    /// <summary>
    /// Development only (the real-run driver): shows a stage without Velopack, so the chip, the menu
    /// row and the startup window can be recorded. "downloading 42", "ready", "restarting",
    /// "installing", "failed", "none".
    /// </summary>
    internal void Simulate(string stage, int progress)
    {
        _simulatedCurrent ??= "0.18.0";
        if (Version.Length == 0)
        {
            Version = "0.18.1";
            TotalBytes = 45L * 1048576;
            OnPropertyChanged(nameof(FailedHelp));
            OnPropertyChanged(nameof(Versions));
        }

        switch (stage)
        {
            case "downloading":
                Stage = UpdateStage.Downloading;
                Progress = progress;
                IsRestarting = IsInstalling = false;
                break;
            case "ready":
                Progress = 100;
                Stage = UpdateStage.Ready;
                break;
            case "restarting":
                IsRestarting = true;
                break;
            case "installing":
                Progress = 100;
                Stage = UpdateStage.Ready;
                IsInstalling = true;
                break;
            case "failed":
                Stage = UpdateStage.Failed;
                IsRestarting = IsInstalling = false;
                break;
            default:
                Stage = UpdateStage.None;
                IsRestarting = IsInstalling = false;
                break;
        }
    }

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
                TotalBytes = update.TargetFullRelease.Size;
                Stage = UpdateStage.Downloading;
            });
            PrepareCover(version);
            var progress = new Progress<int>(p => PostToUi(() => Progress = Math.Clamp(p, 0, 100)));
            if (!await updates.DownloadUpdatesAsync(update, progress))
            {
                // Whoever wanted the restart has been told it failed; a later Retry must not
                // restart by itself (the projector may be on by then).
                _restartWhenReady = false;
                await OnUi(() =>
                {
                    Stage = UpdateStage.Failed;
                    IsRestarting = false;
                });
                return;
            }

            // Installed when the app closes (InstallOnExit), never registered now: Velopack's updater
            // waits only 60 s for the app to exit and then kills it (D18).
            _update = update;
            await OnUi(() =>
            {
                Progress = 100;
                Stage = UpdateStage.Ready;
            });
            if (_restartWhenReady)
            {
                await RestartIntoAsync(update);
            }
        }
        finally
        {
            _checking.Release();
        }
    }

    /// <summary>
    /// Restart into the downloaded version. From the startup window, "Se instalează · pornește singură"
    /// shows for a moment first, so the window does not just vanish.
    /// </summary>
    private async Task RestartIntoAsync(UpdateInfo update)
    {
        await OnUi(() => IsInstalling = true);
        await Task.Delay(InstallingShown);

        // Alt+F4 on the startup window in that moment opened this version instead: keep it.
        if (!_restartWhenReady)
        {
            await OnUi(() => IsInstalling = IsRestarting = false);
            return;
        }

        // The same window, in a process of its own, stays while this one is replaced (D38).
        try
        {
            await Cover(CurrentVersion, Version);
        }
        catch (Exception ex)
        {
            LogError("update cover", ex);   // without it, then
        }

        if (!_restartWhenReady)
        {
            Services.UpdateCover.Done();
            await OnUi(() => IsInstalling = IsRestarting = false);
            return;
        }

        try
        {
            _applying = true;
            updates.ApplyUpdatesAndRestart(update);
        }
        catch (Exception ex)
        {
            // Velopack could not start its updater: say so (the startup window then starts this
            // version by itself; the ⋯ menu offers another try) instead of "installing" for ever.
            _applying = false;
            Services.UpdateCover.Done();
            LogError("update restart", ex);
            await OnUi(() =>
            {
                IsInstalling = IsRestarting = false;
                Stage = UpdateStage.Failed;
            });
        }
    }

    /// <summary>
    /// The app is closing (the lifetime's Exit): hand a downloaded update to Velopack's updater, which
    /// installs it once this process has gone (D12). Only now — the updater waits just 60 s for the
    /// app to exit and then kills it, so registering it at download time closed the app mid-service
    /// a minute after every background download (D18). Not when a restart already handed it over.
    /// </summary>
    public void InstallOnExit()
    {
        if (_update is not { } update || !IsReady || _applying)
        {
            return;
        }

        try
        {
            _applying = true;
            updates.ApplyOnExit(update);
        }
        catch (Exception ex)
        {
            // Not installed now: Velopack applies a downloaded update when the app next starts.
            LogError("update on exit", ex);
        }
    }

    private volatile bool _applying;

    /// <summary>Puts the cover up and waits for it (set by the app; none in tests).</summary>
    internal Func<string?, string, Task> Cover { get; set; } = (_, _) => Task.CompletedTask;

    /// <summary>Gets the cover ready while the update downloads (set by the app).</summary>
    internal Action<string> PrepareCover { get; set; } = _ => { };

    /// <summary>What the cover shows: "0.24.0 → 0.25.0", installing; or with the same version, a repair.</summary>
    internal static UpdateNotice Installing(IUpdateService updates, string to) =>
        new(updates) { Version = to, Progress = 100, Stage = UpdateStage.Ready, IsInstalling = true, IsRepair = updates.CurrentVersion == to };

    /// <summary>The version running is being installed once more (D39).</summary>
    public bool IsRepair { get; private init; }

    /// <summary>"Imnuri Creștine se actualizează", or "… se repară".</summary>
    public string WindowTitle => Strings.Get(IsRepair ? "update.window.repairTitle" : "update.window.title");

    public string InstallingText => Strings.Get(IsRepair ? "update.window.repairing" : "update.window.installing");

    /// <summary>Setări › Despre offers Repară: an installed app with its package beside it.</summary>
    public bool CanRepair => CurrentVersion is not null && updates.CanReinstall;

    /// <summary>
    /// Installs this version once more under the cover and starts it again (D39). False when it could not be
    /// started; the app then goes on as it was.
    /// </summary>
    public async Task<bool> RepairAsync()
    {
        if (_applying || !CanRepair)
        {
            return false;
        }

        try
        {
            await Cover(CurrentVersion, CurrentVersion!);
        }
        catch (Exception ex)
        {
            LogError("update cover", ex);
        }

        try
        {
            _applying = true;
            updates.ReinstallAndRestart();
            return true;
        }
        catch (Exception ex)
        {
            _applying = false;
            Services.UpdateCover.Done();
            LogError("repair", ex);
            return false;
        }
    }

    /// <summary>Where errors the app survived go (tests: not the real user's errors.log).</summary>
    internal Action<string, Exception> LogError { get; set; } = ErrorLog.Write;

    /// <summary>How long "Se instalează · pornește singură" shows before Velopack takes over.</summary>
    internal TimeSpan InstallingShown { get; set; } = TimeSpan.FromMilliseconds(700);

    /// <summary>Runs on the UI thread and waits for it (tests: inline).</summary>
    internal Func<Action, Task> OnUi { get; set; } = action => Dispatcher.UIThread.InvokeAsync(action).GetTask();

    /// <summary>Queues on the UI thread (tests: inline).</summary>
    internal Action<Action> PostToUi { get; set; } = action => Dispatcher.UIThread.Post(action);

    /// <summary>"dev" or "stable" (D22).</summary>
    public string Channel => updates.Channel;

    /// <summary>
    /// Another channel: whatever was found on the old one is dropped (a download already handed to
    /// Velopack is not), and the new channel is asked at once.
    /// </summary>
    public void UseChannel(string channel)
    {
        if (channel == updates.Channel)
        {
            return;
        }

        updates.UseChannel(channel);
        _lookingFor = null;
        if (!_applying)
        {
            _update = null;
            Stage = UpdateStage.None;
            Version = "";
            Progress = 0;
        }

        OnPropertyChanged(nameof(Channel));
        _ = CheckAsync();
    }

    /// <summary>The beacon announced a version: check when it is newer than this one.</summary>
    public void Heard(string version)
    {
        if (UpdateBeacon.IsNewer(version, CurrentVersion) && !(IsReady && version == Version))
        {
            _ = LookForAsync(version);
        }
    }

    private string? _lookingFor;

    /// <summary>
    /// Asks for an announced version, and again if it is not there yet: GitHub can list a release a while before
    /// its files, and one early question used to mean no update until the next start (the church, D41).
    /// </summary>
    private async Task LookForAsync(string version)
    {
        if (_lookingFor == version)
        {
            await CheckAsync();   // announced again while waiting: now, and the waiting goes on
            return;
        }

        _lookingFor = version;
        await CheckAsync();
        foreach (var pause in AskAgainAfter)
        {
            if (Settled())
            {
                break;
            }

            await Pause(pause);
            if (Settled())
            {
                break;
            }

            await CheckAsync();
        }

        if (_lookingFor == version)
        {
            _lookingFor = null;
        }

        // Found (that one or a later one), or something else is looked for now, or the app is on its way out.
        bool Settled() => _lookingFor != version || _applying || (IsFound && !UpdateBeacon.IsNewer(version, Version));
    }

    private static readonly TimeSpan[] AskAgainAfter = [TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(5)];

    /// <summary>Waits (tests: not).</summary>
    internal Func<TimeSpan, Task> Pause { get; set; } = Task.Delay;

    /// <summary>
    /// The startup window: download and restart into the new version straight away. False when there
    /// turned out to be nothing to install (the app then starts as usual).
    /// </summary>
    public async Task<bool> UpdateNowAsync(string? announced = null)
    {
        _restartWhenReady = true;
        if (Version.Length == 0 && announced is not null)
        {
            Version = announced; // "0.17.0 → 0.18.0" at once, before GitHub has answered
        }

        try
        {
            await CheckAsync();
        }
        finally
        {
            // Nothing to install (GitHub had nothing yet or did not answer) or it failed: the app
            // starts as usual and must never restart by itself later.
            if (!IsFound || IsFailed)
            {
                _restartWhenReady = false;
            }
        }

        return IsFound;
    }

    /// <summary>For the startup window, which shows "installing" once the download is done.</summary>
    public bool WillRestart => _restartWhenReady;

    /// <summary>Start without updating: the download goes on quietly, the header shows it.</summary>
    public void DoNotRestart() => _restartWhenReady = false;

    /// <summary>Restart into the new version: now when it is downloaded, else as soon as it is.</summary>
    [RelayCommand]
    private void RestartNow()
    {
        if (!IsReady && !IsDownloading)
        {
            return;
        }

        IsRestarting = true;
        _restartWhenReady = true;
        if (_update is not null && IsReady)
        {
            _ = RestartIntoAsync(_update);
        }
    }

    /// <summary>"Încearcă din nou" after a failed download.</summary>
    [RelayCommand]
    private Task Retry() => CheckAsync();

    [RelayCommand]
    private void Later() => Stage = UpdateStage.None;

}
