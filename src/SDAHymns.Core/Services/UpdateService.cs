using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Velopack;
using Velopack.Sources;

namespace SDAHymns.Core.Services;

public interface IUpdateService
{
    Task<UpdateInfo?> CheckForUpdatesAsync();
    Task<bool> DownloadUpdatesAsync(UpdateInfo updateInfo, IProgress<int>? progress = null);
    void ApplyUpdatesAndRestart(UpdateInfo updateInfo);

    /// <summary>
    /// Installs a downloaded update once the app has exited, without restarting it. Call it as the app
    /// exits, never earlier: the updater kills the app if it is still running after 60 s (D18).
    /// </summary>
    void ApplyOnExit(UpdateInfo updateInfo);

    /// <summary>This version's package is kept beside it, so it can be installed once more without internet (D39).</summary>
    bool CanReinstall { get; }

    /// <summary>Installs the kept package over the app, unseen, and starts it again (Repară). Does not return.</summary>
    void ReinstallAndRestart();
    bool IsUpdateAvailable { get; }
    string? LatestVersion { get; }

    /// <summary>The installed version ("0.17.0"); null when not installed by Velopack (a dev build).</summary>
    string? CurrentVersion { get; }

    /// <summary>"dev" when this app follows the developer channel (D22), else "stable".</summary>
    string Channel { get; }

    /// <summary>
    /// Follow the developer channel (its test builds and every stable release) or stable releases only.
    /// Moving back to stable installs the latest stable release even when it is older.
    /// </summary>
    void UseChannel(string channel);
}

public class UpdateService : IUpdateService
{
    public const string Dev = "dev";
    public const string Stable = "stable";

    private readonly string _repoUrl;
    private readonly string _installedChannel;
    private UpdateManager _updateManager;
    private string _channel;
    private readonly ILogger<UpdateService>? _logger;
    private UpdateInfo? _pendingUpdate;

    public bool IsUpdateAvailable => _pendingUpdate != null;
    public string? LatestVersion => _pendingUpdate?.TargetFullRelease.Version.ToString();

    public string? CurrentVersion
    {
        get
        {
            try
            {
                return _updateManager.IsInstalled ? _updateManager.CurrentVersion?.ToString() : null;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }

    /// <summary>
    /// Creates a new UpdateService
    /// </summary>
    /// <param name="options">Update configuration options</param>
    /// <param name="logger">Optional logger for diagnostic information</param>
    public UpdateService(IOptions<UpdateOptions> options, ILogger<UpdateService>? logger = null)
    {
        _logger = logger;

        // Configure GitHub Releases source from options
        _repoUrl = options.Value.GitHubRepoUrl;
        _installedChannel = InstalledChannel();
        _channel = _installedChannel;
        _updateManager = Create(_channel);
    }

    public string Channel => _channel;

    public void UseChannel(string channel)
    {
        channel = channel == Dev ? Dev : Stable;
        if (channel == _channel)
        {
            return;
        }

        _channel = channel;
        _pendingUpdate = null;
        _updateManager = Create(channel);
    }

    /// <summary>The channel this install was packed for: dev builds are packed with "--channel dev".</summary>
    private static string InstalledChannel()
    {
        try
        {
            return Velopack.Locators.VelopackLocator.IsCurrentSet && Velopack.Locators.VelopackLocator.Current.Channel == Dev ? Dev : Stable;
        }
        catch (Exception)
        {
            return Stable;
        }
    }

    /// <summary>
    /// The update source for a channel: GitHub releases (dev builds are GitHub pre-releases, so only a
    /// dev app looks at those), or SDAHYMNS_UPDATE_SOURCE, a local folder of packed releases for tests.
    /// Another channel than the installed one is asked for explicitly; going back to stable may go down.
    /// </summary>
    private UpdateManager Create(string channel)
    {
        var dev = channel == Dev;
        IUpdateSource source = Environment.GetEnvironmentVariable("SDAHYMNS_UPDATE_SOURCE") is { Length: > 0 } local
            ? new SimpleFileSource(new DirectoryInfo(local))
            : new GithubSource(_repoUrl, null, dev);
        var switching = channel != _installedChannel;
        return new UpdateManager(source, new Velopack.UpdateOptions
        {
            ExplicitChannel = switching ? (dev ? Dev : StableChannelName) : null,
            AllowVersionDowngrade = switching && !dev,
        });
    }

    /// <summary>Velopack's name for this platform's default (stable) channel.</summary>
    private static string StableChannelName =>
        OperatingSystem.IsWindows() ? "win" : OperatingSystem.IsMacOS() ? "osx" : "linux";

    public async Task<UpdateInfo?> CheckForUpdatesAsync()
    {
        try
        {
            _pendingUpdate = await _updateManager.CheckForUpdatesAsync();
            return _pendingUpdate;
        }
        catch (Exception ex)
        {
            // Log error (no internet, GitHub down, etc.)
            _logger?.LogWarning(ex, "Failed to check for updates. This is expected if there's no internet connection or GitHub is unreachable.");
            // Silently fail - app continues normally
            return null;
        }
    }

    public async Task<bool> DownloadUpdatesAsync(UpdateInfo updateInfo, IProgress<int>? progress = null)
    {
        // Guard clause - validate input
        if (updateInfo == null)
        {
            _logger?.LogWarning("DownloadUpdatesAsync called with null updateInfo");
            return false;
        }

        try
        {
            // Convert IProgress<int> to Action<int> for Velopack
            Action<int>? progressAction = progress != null
                ? (p => progress.Report(p))
                : null;

            await _updateManager.DownloadUpdatesAsync(updateInfo, progressAction);
            return true;
        }
        catch (Exception ex)
        {
            // Log download failure
            _logger?.LogError(ex, "Failed to download update package. Network issue or corrupted download.");
            return false;
        }
    }

    /// <summary>
    /// Call only as the app exits: Velopack's updater waits 60 s for this process and then kills it
    /// (SDAHymns D18).
    /// </summary>
    public void ApplyOnExit(UpdateInfo updateInfo) =>
        _updateManager.WaitExitThenApplyUpdates(updateInfo, silent: true, restart: false);

    public bool CanReinstall => KeptPackage() is not null;

    public void ReinstallAndRestart()
    {
        var package = KeptPackage() ?? throw new InvalidOperationException("No package is kept beside this app.");
        _updateManager.WaitExitThenApplyUpdates(package, silent: true, restart: true);
        Environment.Exit(0);
    }

    /// <summary>The newest package in the app's folder: this version's, or an update already downloaded.</summary>
    private VelopackAsset? KeptPackage()
    {
        try
        {
            return _updateManager.IsInstalled ? Velopack.Locators.VelopackLocator.Current.GetLatestLocalFullPackage() : null;
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "The kept packages could not be read.");
            return null;
        }
    }

    /// <summary>
    /// Velopack's own ApplyUpdatesAndRestart, but silent: that one opens a plain Windows dialog while it
    /// installs. The app shows its own window instead (UpdateCover, D38).
    /// </summary>
    public void ApplyUpdatesAndRestart(UpdateInfo updateInfo)
    {
        _updateManager.WaitExitThenApplyUpdates(updateInfo, silent: true, restart: true);
        Environment.Exit(0);
    }
}
