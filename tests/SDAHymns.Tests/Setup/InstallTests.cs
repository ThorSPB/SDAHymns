using FluentAssertions;
using SDAHymns.Core.Setup;

namespace SDAHymns.Tests.Setup;

/// <summary>Where the app may be installed, and what happens to the copy that was there (D38).</summary>
public sealed class InstallTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("sda-setup-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string At(params string[] parts) => Path.Combine([_root, .. parts]);

    private string Installed(string folder, string version = "0.24.0", string id = "SDAHymns")
    {
        Directory.CreateDirectory(Path.Combine(folder, "current", "Resources"));
        Directory.CreateDirectory(Path.Combine(folder, "packages"));
        File.WriteAllText(Path.Combine(folder, "Update.exe"), "updater");
        File.WriteAllText(Path.Combine(folder, "SDAHymns.exe"), "stub");
        File.WriteAllText(Path.Combine(folder, "current", "SDAHymns.Desktop.exe"), "app " + version);
        File.WriteAllText(Path.Combine(folder, "current", "Resources", "hymns.db"), "hymns");
        File.WriteAllText(Path.Combine(folder, "current", "sq.version"), $"<package><metadata><id>{id}</id><version>{version}</version></metadata></package>");
        return folder;
    }

    [Fact]
    public void A_picked_folder_gets_a_folder_of_the_apps_own()
    {
        InstallFolder.Within(At("Programe")).Should().Be(At("Programe", "SDAHymns"));
        InstallFolder.Within(At("Programe", "SDAHymns")).Should().Be(At("Programe", "SDAHymns"));
        InstallFolder.Within(At("Programe", "sdahymns") + Path.DirectorySeparatorChar).Should().Be(At("Programe", "sdahymns"));
    }

    [Fact]
    public void Picking_the_folder_an_installed_copy_is_in_means_that_folder()
    {
        Installed(At("Imnuri"));

        InstallFolder.Within(At("Imnuri")).Should().Be(At("Imnuri"));
    }

    [Fact]
    public void A_new_or_empty_folder_is_fine()
    {
        Directory.CreateDirectory(At("gol", "SDAHymns"));

        InstallFolder.Check(At("nou", "SDAHymns")).Should().Match<FolderCheck>(c => c.IsOk && !c.HasApp);
        InstallFolder.Check(At("gol", "SDAHymns")).Should().Match<FolderCheck>(c => c.IsOk && !c.HasApp);
    }

    /// <summary>Velopack's setup would delete them (tried on 2026-12-25: a document and a folder of pictures, gone).</summary>
    [Fact]
    public void A_folder_with_anything_else_in_it_is_refused()
    {
        Directory.CreateDirectory(At("SDAHymns", "poze"));
        File.WriteAllText(At("SDAHymns", "document.txt"), "important");

        var check = InstallFolder.Check(At("SDAHymns"));

        check.Problem.Should().Be(FolderProblem.HoldsFiles);
        check.Strangers.Should().Equal("document.txt", "poze");
    }

    [Fact]
    public void An_installed_copy_can_be_replaced_but_not_with_somebodys_files_beside_it()
    {
        Installed(At("SDAHymns"), "0.23.0");
        InstallFolder.Check(At("SDAHymns")).Should().Match<FolderCheck>(c => c.IsOk && c.HasApp);
        InstallFolder.InstalledVersion(At("SDAHymns")).Should().Be("0.23.0");

        File.WriteAllText(At("SDAHymns", "program duminica.docx"), "important");

        InstallFolder.Check(At("SDAHymns")).Should().Match<FolderCheck>(c => c.Problem == FolderProblem.HoldsFiles && c.Strangers[0] == "program duminica.docx");
    }

    [Fact]
    public void Another_velopack_app_is_not_ours()
    {
        Installed(At("SDAHymns"), id: "AltceVa");

        InstallFolder.HasApp(At("SDAHymns")).Should().BeFalse();
        InstallFolder.Check(At("SDAHymns")).Problem.Should().Be(FolderProblem.HoldsFiles);
    }

    [Fact]
    public void A_drive_itself_a_relative_or_a_network_path_is_refused()
    {
        InstallFolder.Check(Path.GetPathRoot(_root)!).Problem.Should().Be(FolderProblem.NotSuitable);
        InstallFolder.Check("SDAHymns").Problem.Should().Be(FolderProblem.NotSuitable);
        InstallFolder.Check(@"\\server\programe\SDAHymns").Problem.Should().Be(FolderProblem.NotSuitable);
        InstallFolder.Within(Path.GetPathRoot(_root)!).Should().Be(Path.Combine(Path.GetPathRoot(_root)!, "SDAHymns"), "a drive gets the app's folder in it");
    }

    [Fact]
    public void Windows_own_folder_is_refused()
    {
        if (OperatingSystem.IsWindows())
        {
            var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            InstallFolder.Check(Path.Combine(windows, "SDAHymns")).Problem.Should().Be(FolderProblem.NotSuitable);
            InstallFolder.Check(windows).Problem.Should().Be(FolderProblem.NotSuitable);
        }
    }

    [Fact]
    public void A_full_drive_is_said_before_anything_is_touched()
    {
        InstallFolder.Check(At("SDAHymns"), long.MaxValue).Problem.Should().Be(FolderProblem.NoSpace);
        InstallFolder.CanWrite(At("nou", "mai jos", "SDAHymns")).Should().BeTrue();
        Directory.Exists(At("nou")).Should().BeFalse("asking leaves nothing behind");
    }

    // ---------- the old copy ----------

    [Fact]
    public void Replacing_in_place_leaves_the_folder_empty_for_the_new_copy_then_forgets_the_old()
    {
        var folder = Installed(At("SDAHymns"));

        var old = AppSwap.SetAside(folder, At("aside"));
        Directory.EnumerateFileSystemEntries(folder).Should().BeEmpty();

        Installed(folder, "0.25.0");
        old.Forget(folder);

        InstallFolder.InstalledVersion(folder).Should().Be("0.25.0");
        Directory.Exists(At("aside")).Should().BeFalse();
    }

    [Fact]
    public void Moving_to_another_folder_removes_the_old_one()
    {
        var folder = Installed(At("AppData", "SDAHymns"));

        var old = AppSwap.SetAside(folder, At("aside"));
        Installed(At("Programe", "SDAHymns"), "0.25.0");
        old.Forget(At("Programe", "SDAHymns"));

        Directory.Exists(folder).Should().BeFalse();
        Directory.Exists(At("AppData")).Should().BeTrue();
        InstallFolder.InstalledVersion(At("Programe", "SDAHymns")).Should().Be("0.25.0");
    }

    [Fact]
    public void A_failed_install_puts_the_old_copy_back_over_the_half_done_one()
    {
        var folder = Installed(At("SDAHymns"));

        var old = AppSwap.SetAside(folder, At("aside"));
        Directory.CreateDirectory(Path.Combine(folder, "current"));
        File.WriteAllText(Path.Combine(folder, "current", "half.dll"), "half");
        old.PutBack();

        InstallFolder.InstalledVersion(folder).Should().Be("0.24.0");
        File.ReadAllText(Path.Combine(folder, "current", "Resources", "hymns.db")).Should().Be("hymns");
        File.Exists(Path.Combine(folder, "current", "half.dll")).Should().BeFalse();
        Directory.Exists(At("aside")).Should().BeFalse();
    }

    [Fact]
    public void A_copy_in_use_stays_whole()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;   // only Windows keeps a file that is open where it is
        }

        var folder = Installed(At("SDAHymns"));
        using (File.Open(Path.Combine(folder, "current", "SDAHymns.Desktop.exe"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var act = () => AppSwap.SetAside(folder, At("aside"), TimeSpan.Zero);
            act.Should().Throw<Exception>().Which.Should().Match(e => e is IOException || e is UnauthorizedAccessException);
        }

        InstallFolder.InstalledVersion(folder).Should().Be("0.24.0");
        File.Exists(Path.Combine(folder, "Update.exe")).Should().BeTrue();
        Directory.Exists(Path.Combine(folder, "packages")).Should().BeTrue();
    }

    /// <summary>Installing again seconds after an install: the new files were still held for a moment.</summary>
    [Fact]
    public async Task A_copy_in_use_for_a_moment_is_waited_for()
    {
        var folder = Installed(At("SDAHymns"));
        var held = File.Open(Path.Combine(folder, "current", "SDAHymns.Desktop.exe"), FileMode.Open, FileAccess.Read, FileShare.Read);

        var moving = Task.Run(() => AppSwap.SetAside(folder, At("aside"), TimeSpan.FromSeconds(20)));
        await Task.Delay(600);
        await held.DisposeAsync();
        await moving;

        InstallFolder.InstalledVersion(At("aside")).Should().Be("0.24.0");
        Directory.EnumerateFileSystemEntries(folder).Should().BeEmpty();
    }

    // ---------- one file ----------

    [Fact]
    public void The_setup_carries_velopacks_and_gives_it_back_whole()
    {
        var payload = new byte[3_000_000];
        new Random(5).NextBytes(payload);
        File.WriteAllBytes(At("program.exe"), [1, 2, 3, 4, 5]);
        File.WriteAllBytes(At("velopack.exe"), payload);

        SetupPayload.Attach(At("program.exe"), At("velopack.exe"), "0.25.0-dev.60", 123_456_789, At("setup.exe"));

        File.ReadAllBytes(At("setup.exe"))[..5].Should().Equal(1, 2, 3, 4, 5);
        var read = SetupPayload.Read(At("setup.exe"))!;
        read.Version.Should().Be("0.25.0-dev.60");
        read.InstalledBytes.Should().Be(123_456_789);
        var last = 0.0;
        read.Extract(At("out.exe"), p => last = p);
        File.ReadAllBytes(At("out.exe")).Should().Equal(payload);
        last.Should().Be(1);
    }

    [Fact]
    public void A_setup_with_nothing_in_it_or_cut_short_says_so()
    {
        File.WriteAllBytes(At("program.exe"), new byte[5000]);
        File.WriteAllBytes(At("velopack.exe"), new byte[9000]);
        SetupPayload.Attach(At("program.exe"), At("velopack.exe"), "1.0.0", 1, At("setup.exe"));
        File.WriteAllBytes(At("short.exe"), File.ReadAllBytes(At("setup.exe"))[..^100]);

        SetupPayload.Read(At("program.exe")).Should().BeNull();
        SetupPayload.Read(At("short.exe")).Should().BeNull("a download that stopped half way");
        var twice = () => SetupPayload.Attach(At("setup.exe"), At("velopack.exe"), "1.0.0", 1, At("twice.exe"));
        twice.Should().Throw<InvalidOperationException>();
    }
}
