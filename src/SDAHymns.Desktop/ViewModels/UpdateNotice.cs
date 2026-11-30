using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SDAHymns.Core.Services;
using SDAHymns.Desktop.Localization;
using Velopack;

namespace SDAHymns.Desktop.ViewModels;

/// <summary>
/// A new version, downloaded in the background: it installs when the app closes, or now on
/// Repornește. The remote and the main window both show it; nothing interrupts a service.
/// </summary>
public sealed partial class UpdateNotice(IUpdateService updates) : ObservableObject
{
    private UpdateInfo? _update;

    [ObservableProperty]
    private bool _isReady;

    [ObservableProperty]
    private string _text = "";

    /// <summary>Checks, downloads, and arranges the install for when the app exits.</summary>
    public async Task CheckAsync()
    {
        var update = await updates.CheckForUpdatesAsync();
        if (update is null || !await updates.DownloadUpdatesAsync(update))
        {
            return;
        }

        _update = update;
        updates.ApplyOnExit(update);
        Text = Strings.Format("update.ready", ("v", update.TargetFullRelease.Version));
        IsReady = true;
    }

    [RelayCommand]
    private void RestartNow()
    {
        if (_update is not null)
        {
            updates.ApplyUpdatesAndRestart(_update);
        }
    }

    [RelayCommand]
    private void Later() => IsReady = false;
}
