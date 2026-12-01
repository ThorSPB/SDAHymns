using FluentAssertions;
using Moq;
using SDAHymns.Core.Models;
using SDAHymns.Core.Services;
using SDAHymns.Desktop.Localization;
using SDAHymns.Desktop.ViewModels.Settings;

namespace SDAHymns.Tests.ViewModels.Settings;

/// <summary>Setări › Audio (design board 09): honest about what is installed and what can be fetched.</summary>
public sealed class AudioSettingsViewModelTests
{
    private readonly Mock<ISettingsService> _settings = new();
    private readonly Mock<IAudioLibraryService> _library = new();
    private readonly Mock<IAudioDownloadService> _downloads = new();
    private readonly Mock<IAudioPlayerService> _player = new();

    public AudioSettingsViewModelTests()
    {
        Strings.Use("ro");
        _settings.Setup(s => s.GetAudioLibraryPathAsync()).ReturnsAsync(Path.GetTempPath());
        _settings.Setup(s => s.GetGlobalVolumeAsync()).ReturnsAsync(0.8f);
        _settings.Setup(s => s.GetAutoPlayDelayAsync()).ReturnsAsync(5);
        _library.Setup(l => l.GetInstalledFilesAsync(It.IsAny<string>())).ReturnsAsync([]);
        _player.Setup(p => p.GetOutputDevices()).Returns([new AudioDeviceInfo(-1, "Default Output Device"), new AudioDeviceInfo(0, "Speakers")]);
    }

    private AudioSettingsViewModel Create() => new(_settings.Object, _library.Object, _downloads.Object, _player.Object);

    [Fact]
    public async Task Offline_the_page_says_so_and_offers_no_download()
    {
        _downloads.Setup(d => d.FetchManifestAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new HttpRequestException());
        var vm = Create();

        await vm.InitializeAsync();

        vm.ManifestUnavailable.Should().BeTrue();
        vm.Packs.Should().OnlyContain(p => !p.CanDownload && p.Meta == Strings.Get("settings.audio.notInstalled"));
        vm.LibrarySummary.Should().StartWith(Strings.Get("settings.audio.empty"));
        vm.Volume.Should().Be(80);
        vm.Countdown!.Seconds.Should().Be(5);
        vm.Devices.Select(d => d.Label).Should().Equal(Strings.Get("settings.audio.defaultDevice"), "Speakers");
    }

    [Fact]
    public async Task Installed_books_and_published_packs_show_their_state()
    {
        _library.Setup(l => l.GetInstalledFilesAsync("crestine")).ReturnsAsync(
            Enumerable.Range(1, 3).Select(n => new InstalledAudioFile { HymnNumber = n, FileSize = 1000, LastModified = new DateTime(2026, 1, 1) }).ToList());
        _library.Setup(l => l.GetInstalledFilesAsync("companioni")).ReturnsAsync(
            [new InstalledAudioFile { HymnNumber = 1, FileSize = 1000, LastModified = new DateTime(2026, 1, 1) }]);
        _downloads.Setup(d => d.FetchManifestAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AudioPackageManifest
        {
            Categories =
            {
                ["crestine"] = new CategoryPackage { FileCount = 3, TotalSize = 3000, LastUpdated = new DateTime(2025, 12, 1) },
                ["companioni"] = new CategoryPackage { FileCount = 2, TotalSize = 2000, LastUpdated = new DateTime(2026, 2, 1) },
                ["licurici"] = new CategoryPackage { FileCount = 83, TotalSize = 190_000_000 },
            },
        });
        var vm = Create();

        await vm.InitializeAsync();

        var crestine = vm.Packs.Single(p => p.Slug == "crestine");
        crestine.IsCurrent.Should().BeTrue();
        crestine.HasUpdate.Should().BeFalse();
        vm.Packs.Single(p => p.Slug == "companioni").HasUpdate.Should().BeTrue();
        vm.Packs.Single(p => p.Slug == "licurici").CanDownload.Should().BeTrue();
        vm.Packs.Single(p => p.Slug == "tineret").CanDownload.Should().BeFalse("nothing is published for it");
        vm.RecordingCount.Should().Be(4);
    }

    [Fact]
    public async Task A_download_shows_its_progress_and_can_be_cancelled()
    {
        _downloads.Setup(d => d.FetchManifestAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AudioPackageManifest
        {
            Categories = { ["licurici"] = new CategoryPackage { FileCount = 83, TotalSize = 190_000_000 } },
        });
        var started = new TaskCompletionSource();
        _downloads.Setup(d => d.DownloadCategoryAsync("licurici", It.IsAny<IProgress<DownloadProgress>>(), It.IsAny<CancellationToken>()))
            .Returns(async (string _, IProgress<DownloadProgress>? _, CancellationToken token) =>
            {
                started.SetResult();
                await Task.Delay(Timeout.Infinite, token);
            });
        var vm = Create();
        await vm.InitializeAsync();
        var pack = vm.Packs.Single(p => p.Slug == "licurici");

        var download = vm.DownloadCommand.ExecuteAsync(pack);
        await started.Task;
        pack.IsBusy.Should().BeTrue();
        pack.CanDownload.Should().BeFalse();

        vm.CancelDownloadCommand.Execute(pack);
        await download;

        pack.IsBusy.Should().BeFalse();
        pack.NoteIsError.Should().BeFalse("cancelling is not an error");
    }

    [Fact]
    public async Task Remove_asks_first_then_deletes()
    {
        _library.Setup(l => l.GetInstalledFilesAsync("crestine")).ReturnsAsync([new InstalledAudioFile { HymnNumber = 1, FileSize = 10 }]);
        _downloads.Setup(d => d.FetchManifestAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new HttpRequestException());
        _library.Setup(l => l.DeleteCategoryAsync("crestine")).ReturnsAsync(true);
        var vm = Create();
        await vm.InitializeAsync();
        var pack = vm.Packs.Single(p => p.Slug == "crestine");

        vm.AskRemoveCommand.Execute(pack);
        pack.ConfirmingRemove.Should().BeTrue();
        _library.Verify(l => l.DeleteCategoryAsync(It.IsAny<string>()), Times.Never);

        await vm.RemoveCommand.ExecuteAsync(pack);
        _library.Verify(l => l.DeleteCategoryAsync("crestine"), Times.Once);
    }

    [Fact]
    public async Task Playback_choices_are_saved()
    {
        _downloads.Setup(d => d.FetchManifestAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new HttpRequestException());
        var vm = Create();
        await vm.InitializeAsync();

        vm.Device = vm.Devices[1];
        vm.Countdown = vm.Countdowns.First(c => c.Seconds == 0);
        vm.FollowByDefault = true;

        _player.Verify(p => p.SetOutputDevice(0));
        _settings.Verify(s => s.SetAudioOutputDeviceIdAsync("0"));
        _settings.Verify(s => s.SetAutoPlayDelayAsync(0));
        _settings.Verify(s => s.SetAutoAdvanceEnabledAsync(true));
    }
}
