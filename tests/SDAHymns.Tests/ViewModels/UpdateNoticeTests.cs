using FluentAssertions;
using Moq;
using SDAHymns.Core.Services;
using SDAHymns.Desktop.ViewModels;
using Velopack;
using Xunit;

namespace SDAHymns.Tests.ViewModels;

/// <summary>
/// When the app restarts into an update (D17): only from the startup window or after a click on
/// Repornește, never by itself later — the projector may be on by then.
/// </summary>
public class UpdateNoticeTests
{
    private readonly Mock<IUpdateService> _updates = new();
    private readonly UpdateNotice _notice;
    private readonly List<string> _logged = [];

    public UpdateNoticeTests()
    {
        _updates.Setup(u => u.CurrentVersion).Returns("0.18.0");
        _notice = new UpdateNotice(_updates.Object)
        {
            OnUi = action =>
            {
                action();
                return Task.CompletedTask;
            },
            PostToUi = action => action(),
            InstallingShown = TimeSpan.Zero,
            LogError = (where, _) => _logged.Add(where),
        };
    }

    private static UpdateInfo Release(string version) =>
        new(new VelopackAsset { PackageId = "SDAHymns", Version = NuGet.Versioning.SemanticVersion.Parse(version), Size = 45L * 1048576 }, false);

    private void Offers(string? version, bool downloads = true)
    {
        _updates.Setup(u => u.CheckForUpdatesAsync()).ReturnsAsync(version is null ? null : Release(version));
        _updates.Setup(u => u.DownloadUpdatesAsync(It.IsAny<UpdateInfo>(), It.IsAny<IProgress<int>?>())).ReturnsAsync(downloads);
    }

    [Fact]
    public async Task BackgroundCheck_DownloadsAndWaits_NeverRestarts()
    {
        Offers("0.18.1");

        await _notice.CheckAsync();

        _notice.IsReady.Should().BeTrue();
        _notice.Version.Should().Be("0.18.1");
        _updates.Verify(u => u.ApplyUpdatesAndRestart(It.IsAny<UpdateInfo>()), Times.Never);
    }

    [Fact]
    public async Task ADownload_IsHandedToVelopackOnlyAsTheAppExits()
    {
        // Velopack's updater kills a still-running app 60 s after it is started (D18): registering it
        // when the download finished closed the remote mid-service.
        Offers("0.18.1");
        await _notice.CheckAsync();
        _updates.Verify(u => u.ApplyOnExit(It.IsAny<UpdateInfo>()), Times.Never);

        _notice.InstallOnExit();
        _notice.InstallOnExit(); // the Exit event once more: one updater only

        _updates.Verify(u => u.ApplyOnExit(It.IsAny<UpdateInfo>()), Times.Once);
    }

    [Fact]
    public void Exit_WithNothingDownloaded_StartsNoUpdater()
    {
        _notice.InstallOnExit();

        _updates.Verify(u => u.ApplyOnExit(It.IsAny<UpdateInfo>()), Times.Never);
    }

    [Fact]
    public async Task Exit_AfterARestartWasHandedOver_StartsNoSecondUpdater()
    {
        Offers("0.18.1");
        await _notice.UpdateNowAsync("0.18.1");
        _updates.Verify(u => u.ApplyUpdatesAndRestart(It.IsAny<UpdateInfo>()), Times.Once);

        _notice.InstallOnExit();

        _updates.Verify(u => u.ApplyOnExit(It.IsAny<UpdateInfo>()), Times.Never);
    }

    [Fact]
    public async Task Exit_WhenVelopackFails_IsLoggedNotThrown()
    {
        Offers("0.18.1");
        await _notice.CheckAsync();
        _updates.Setup(u => u.ApplyOnExit(It.IsAny<UpdateInfo>())).Throws(new InvalidOperationException("no Update.exe"));

        _notice.Invoking(n => n.InstallOnExit()).Should().NotThrow();
        _logged.Should().Contain("update on exit");
    }

    [Fact]
    public async Task StartupWindow_RestartsIntoTheDownload()
    {
        Offers("0.18.1");

        (await _notice.UpdateNowAsync("0.18.1")).Should().BeTrue();

        _notice.IsInstalling.Should().BeTrue();
        _updates.Verify(u => u.ApplyUpdatesAndRestart(It.IsAny<UpdateInfo>()), Times.Once);
    }

    /// <summary>The cover is up before the app goes, so there is never a moment with nothing on screen (D38).</summary>
    [Fact]
    public async Task Restart_PutsTheCoverUpFirst()
    {
        var order = new List<string>();
        Offers("0.18.1");
        _notice.Cover = (_, to) =>
        {
            order.Add("cover " + to);
            return Task.CompletedTask;
        };
        _updates.Setup(u => u.ApplyUpdatesAndRestart(It.IsAny<UpdateInfo>())).Callback(() => order.Add("install"));

        await _notice.UpdateNowAsync("0.18.1");

        order.Should().Equal("cover 0.18.1", "install");
    }

    /// <summary>The church, 26 December 2026: announced at once, listed by GitHub without its files for a minute (D41).</summary>
    [Fact]
    public void Heard_AVersionThatIsNotThereYet_IsAskedForAgain()
    {
        _updates.Setup(u => u.CurrentVersion).Returns("0.25.0");
        var asked = 0;
        _updates.Setup(u => u.CheckForUpdatesAsync()).ReturnsAsync(() => ++asked < 3 ? null : Release("0.25.1"));
        _updates.Setup(u => u.DownloadUpdatesAsync(It.IsAny<UpdateInfo>(), It.IsAny<IProgress<int>?>())).ReturnsAsync(true);
        var waited = new List<TimeSpan>();
        _notice.Pause = pause =>
        {
            waited.Add(pause);
            return Task.CompletedTask;
        };

        _notice.Heard("0.25.1");

        _notice.IsReady.Should().BeTrue();
        asked.Should().Be(3);
        waited.Should().Equal(TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2));
        _notice.Heard("0.25.1");
        asked.Should().Be(3, "the beacon's repeats are for apps that do not have it");
    }

    [Fact]
    public void Heard_AVersionThatNeverComes_IsGivenUp_UntilItIsAnnouncedAgain()
    {
        _updates.Setup(u => u.CurrentVersion).Returns("0.25.0");
        Offers(null);
        _notice.Pause = _ => Task.CompletedTask;

        _notice.Heard("0.25.1");

        _updates.Verify(u => u.CheckForUpdatesAsync(), Times.Exactly(4));
        _notice.IsFound.Should().BeFalse();
        Offers("0.25.1");
        _notice.Heard("0.25.1");
        _notice.IsReady.Should().BeTrue();
    }

    /// <summary>Setări › Despre › Repară: the same version once more, under the same cover (D39).</summary>
    [Fact]
    public async Task Repair_InstallsThisVersionAgainUnderTheCover()
    {
        var order = new List<string>();
        _updates.Setup(u => u.CurrentVersion).Returns("0.25.0");
        _updates.Setup(u => u.CanReinstall).Returns(true);
        _updates.Setup(u => u.ReinstallAndRestart()).Callback(() => order.Add("install"));
        _notice.Cover = (from, to) =>
        {
            order.Add($"cover {from} {to}");
            return Task.CompletedTask;
        };

        (await _notice.RepairAsync()).Should().BeTrue();

        order.Should().Equal("cover 0.25.0 0.25.0", "install");
        _notice.InstallOnExit();
        _updates.Verify(u => u.ApplyOnExit(It.IsAny<UpdateInfo>()), Times.Never);
        var cover = UpdateNotice.Installing(_updates.Object, "0.25.0");
        cover.IsRepair.Should().BeTrue();
        cover.Versions.Should().NotContain("→");
        UpdateNotice.Installing(_updates.Object, "0.26.0").IsRepair.Should().BeFalse();
    }

    [Fact]
    public async Task Repair_ThatCannotStart_SaysSo_AndTheAppGoesOn()
    {
        _updates.Setup(u => u.CurrentVersion).Returns("0.25.0");
        (await _notice.RepairAsync()).Should().BeFalse("no package is kept: a copy run from a folder");

        _updates.Setup(u => u.CanReinstall).Returns(true);
        _updates.Setup(u => u.ReinstallAndRestart()).Throws(new InvalidOperationException("no Update.exe"));
        (await _notice.RepairAsync()).Should().BeFalse();
        _logged.Should().Contain("repair");
    }

    [Fact]
    public async Task Restart_GoesOnWithoutACoverThatFails()
    {
        Offers("0.18.1");
        _notice.Cover = (_, _) => throw new InvalidOperationException("no settings");

        await _notice.UpdateNowAsync("0.18.1");

        _updates.Verify(u => u.ApplyUpdatesAndRestart(It.IsAny<UpdateInfo>()), Times.Once);
        _logged.Should().Contain("update cover");
    }

    /// <summary>Alt+F4 on the update window while the cover starts: this version opens, nothing is installed under it.</summary>
    [Fact]
    public async Task Restart_CalledOffWhileTheCoverStarts_InstallsNothing()
    {
        Offers("0.18.1");
        _notice.Cover = (_, _) =>
        {
            _notice.DoNotRestart();
            return Task.CompletedTask;
        };

        await _notice.UpdateNowAsync("0.18.1");

        _updates.Verify(u => u.ApplyUpdatesAndRestart(It.IsAny<UpdateInfo>()), Times.Never);
        _notice.IsInstalling.Should().BeFalse();
        _notice.IsReady.Should().BeTrue("it installs when the app closes");
    }

    [Fact]
    public async Task StartupWindow_ShowsTheAnnouncedVersionAtOnce()
    {
        var gate = new TaskCompletionSource<UpdateInfo?>();
        _updates.Setup(u => u.CheckForUpdatesAsync()).Returns(gate.Task);

        var running = _notice.UpdateNowAsync("0.18.1");

        _notice.Versions.Should().Be("0.18.0 → 0.18.1");
        gate.SetResult(null);
        (await running).Should().BeFalse();
    }

    [Fact]
    public async Task StartupCheckFindsNothing_ALaterDownloadDoesNotRestart()
    {
        Offers(null);
        (await _notice.UpdateNowAsync("0.18.1")).Should().BeFalse();

        // The beacon's stream then hears the version and GitHub answers this time.
        Offers("0.18.1");
        await _notice.CheckAsync();

        _notice.IsReady.Should().BeTrue();
        _updates.Verify(u => u.ApplyUpdatesAndRestart(It.IsAny<UpdateInfo>()), Times.Never);
    }

    [Fact]
    public async Task StartupDownloadFails_RetryDoesNotRestart()
    {
        Offers("0.18.1", downloads: false);
        (await _notice.UpdateNowAsync("0.18.1")).Should().BeTrue();
        _notice.IsFailed.Should().BeTrue();

        Offers("0.18.1");
        await _notice.RetryCommand.ExecuteAsync(null);

        _notice.IsReady.Should().BeTrue();
        _updates.Verify(u => u.ApplyUpdatesAndRestart(It.IsAny<UpdateInfo>()), Times.Never);
    }

    [Fact]
    public async Task StartWithoutUpdating_DuringTheDownload_DoesNotRestart()
    {
        var gate = new TaskCompletionSource<bool>();
        _updates.Setup(u => u.CheckForUpdatesAsync()).ReturnsAsync(Release("0.18.1"));
        _updates.Setup(u => u.DownloadUpdatesAsync(It.IsAny<UpdateInfo>(), It.IsAny<IProgress<int>?>())).Returns(gate.Task);

        var running = _notice.UpdateNowAsync("0.18.1");
        _notice.DoNotRestart(); // Pornește fără actualizare
        gate.SetResult(true);
        await running;

        _notice.IsReady.Should().BeTrue();
        _updates.Verify(u => u.ApplyUpdatesAndRestart(It.IsAny<UpdateInfo>()), Times.Never);
    }

    [Fact]
    public async Task RepornesteWhileDownloading_RestartsWhenReady_AndFailureClearsIt()
    {
        var gate = new TaskCompletionSource<bool>();
        _updates.Setup(u => u.CheckForUpdatesAsync()).ReturnsAsync(Release("0.18.1"));
        _updates.Setup(u => u.DownloadUpdatesAsync(It.IsAny<UpdateInfo>(), It.IsAny<IProgress<int>?>())).Returns(gate.Task);

        var running = _notice.CheckAsync();
        _notice.RestartNowCommand.Execute(null);
        _notice.IsRestarting.Should().BeTrue();
        gate.SetResult(false); // the download fails
        await running;

        _notice.IsFailed.Should().BeTrue();
        _notice.IsRestarting.Should().BeFalse();
        _notice.IsShown.Should().BeFalse(); // only the ⋯ row says so

        Offers("0.18.1");
        await _notice.RetryCommand.ExecuteAsync(null);
        _updates.Verify(u => u.ApplyUpdatesAndRestart(It.IsAny<UpdateInfo>()), Times.Never);
    }

    [Fact]
    public async Task RepornesteWhenReady_Restarts()
    {
        Offers("0.18.1");
        await _notice.CheckAsync();

        _notice.RestartNowCommand.Execute(null);
        await Task.Yield();

        _updates.Verify(u => u.ApplyUpdatesAndRestart(It.IsAny<UpdateInfo>()), Times.Once);
    }

    [Fact]
    public async Task VelopackCannotRestart_ShowsFailedInsteadOfRestartingForEver()
    {
        Offers("0.18.1");
        _updates.Setup(u => u.ApplyUpdatesAndRestart(It.IsAny<UpdateInfo>())).Throws(new InvalidOperationException("no Update.exe"));

        await _notice.UpdateNowAsync("0.18.1");

        _notice.IsFailed.Should().BeTrue();
        _notice.IsInstalling.Should().BeFalse();
        _notice.IsRestarting.Should().BeFalse();
        _logged.Should().Contain("update restart"); // in the test's list, not the real errors.log
    }

    [Fact]
    public async Task AnotherChannel_DropsWhatWasFound_AndAsksTheNewOne()
    {
        Offers("0.21.1");
        await _notice.CheckAsync();
        _notice.IsReady.Should().BeTrue();
        _updates.Setup(u => u.Channel).Returns("stable");

        Offers("0.21.2-dev.3");
        _notice.UseChannel("dev");
        await Task.Yield();

        _updates.Verify(u => u.UseChannel("dev"), Times.Once);
        _notice.Version.Should().Be("0.21.2-dev.3");
    }

    [Fact]
    public void RepornesteWithNothingFound_DoesNothing()
    {
        _notice.RestartNowCommand.Execute(null);

        _notice.IsRestarting.Should().BeFalse();
        _notice.IsShown.Should().BeFalse();
    }
}
