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

    /// <summary>A removal or an installation cut short: the installer must be able to repair it.</summary>
    [Fact]
    public void What_is_left_of_a_broken_copy_can_be_installed_over()
    {
        Installed(At("SDAHymns"));
        Directory.Delete(At("SDAHymns", "current"), recursive: true);

        InstallFolder.Check(At("SDAHymns")).Should().Match<FolderCheck>(c => c.IsOk && !c.HasApp);

        File.WriteAllText(At("SDAHymns", "document.txt"), "important");
        InstallFolder.Check(At("SDAHymns")).Problem.Should().Be(FolderProblem.HoldsFiles);

        Directory.CreateDirectory(At("altul", "SDAHymns", "packages"));
        InstallFolder.Check(At("altul", "SDAHymns")).Problem.Should().Be(FolderProblem.HoldsFiles, "a folder called packages says nothing");
    }

    // ---------- the old copy ----------

    private static readonly SwapOptions Quick = new(TimeSpan.Zero);

    /// <summary>As when the app and the temp folder are on two drives.</summary>
    private static readonly SwapOptions TwoDrives = new(TimeSpan.Zero, AlwaysCopy: true);

    private static SwapOptions On(bool twoDrives) => twoDrives ? TwoDrives : Quick;

    private void IsWhole(string folder, string version = "0.24.0")
    {
        InstallFolder.InstalledVersion(folder).Should().Be(version);
        File.ReadAllText(Path.Combine(folder, "current", "SDAHymns.Desktop.exe")).Should().Be("app " + version);
        File.ReadAllText(Path.Combine(folder, "current", "Resources", "hymns.db")).Should().Be("hymns");
        Directory.EnumerateFileSystemEntries(folder).Select(e => Path.GetFileName(e)).Should().BeEquivalentTo("current", "packages", "SDAHymns.exe", "Update.exe");
        if (Directory.Exists(At("work")))
        {
            Directory.EnumerateFileSystemEntries(At("work")).Should().BeEmpty("nothing is left waiting to be undone");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Replacing_in_place_installs_into_an_empty_folder(bool twoDrives)
    {
        var folder = Installed(At("SDAHymns"));

        AppSwap.Replace(At("work"), folder, folder, () =>
        {
            Directory.EnumerateFileSystemEntries(folder).Should().BeEmpty();
            Installed(folder, "0.25.0");
        }, options: On(twoDrives));

        IsWhole(folder, "0.25.0");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Moving_to_another_folder_removes_the_old_one(bool twoDrives)
    {
        var old = Installed(At("AppData", "SDAHymns"));
        var folder = At("Programe", "SDAHymns");

        AppSwap.Replace(At("work"), folder, old, () => Installed(folder, "0.25.0"), options: On(twoDrives));

        IsWhole(folder, "0.25.0");
        Directory.Exists(old).Should().BeFalse();
        Directory.Exists(At("AppData")).Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_failed_install_leaves_everything_as_it_was(bool twoDrives)
    {
        var here = Installed(At("aici", "SDAHymns"));
        var there = Installed(At("acolo", "SDAHymns"), "0.23.0");

        var act = () => AppSwap.Replace(At("work"), here, there, () =>
        {
            Directory.CreateDirectory(Path.Combine(here, "current"));
            File.WriteAllText(Path.Combine(here, "current", "half.dll"), "half");
            throw new IOException("the disk is full");
        }, options: On(twoDrives));

        act.Should().Throw<IOException>().WithMessage("the disk is full");
        IsWhole(here);
        IsWhole(there, "0.23.0");
        File.Exists(Path.Combine(here, "current", "half.dll")).Should().BeFalse();
    }

    [Fact]
    public void A_failed_first_install_leaves_nothing_of_itself()
    {
        var act = () => AppSwap.Replace(At("work"), At("SDAHymns"), null, () =>
        {
            Installed(At("SDAHymns"), "0.25.0");
            throw new IOException("it did not start");
        }, options: Quick);

        act.Should().Throw<IOException>();
        Directory.EnumerateFileSystemEntries(At("SDAHymns")).Should().BeEmpty();
        InstallFolder.Check(At("SDAHymns")).IsOk.Should().BeTrue("it can be tried again");
    }

    /// <summary>The setup was ended, or the power went, while Velopack's was running.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_installation_cut_short_is_undone_the_next_time(bool twoDrives)
    {
        var folder = Installed(At("SDAHymns"));
        CutShort(folder, On(twoDrives), () => Installed(folder, "0.25.0"));
        InstallFolder.InstalledVersion(folder).Should().Be("0.25.0", "it looks installed, and nothing says it is whole");

        AppSwap.Recover(At("work"), options: On(twoDrives));

        IsWhole(folder);
        AppSwap.Recover(At("work"), options: On(twoDrives));
        IsWhole(folder);
    }

    /// <summary>Runs a replacement up to the end of <paramref name="install"/>, then stops as a power cut does.</summary>
    private void CutShort(string folder, SwapOptions options, Action install)
    {
        AppSwap.Replace(At("work"), folder, null, () =>
        {
            install();
            CopyAll(At("work"), At("cut-work"));
            CopyAll(folder, At("cut-folder"));
        }, options: options);
        Directory.Delete(folder, recursive: true);
        Directory.Delete(At("work"), recursive: true);
        CopyAll(At("cut-work"), At("work"));
        CopyAll(At("cut-folder"), folder);
    }

    private static void CopyAll(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var folder in Directory.EnumerateDirectories(from, "*", SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, folder)));
        }

        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            File.Copy(file, Path.Combine(to, Path.GetRelativePath(from, file)), overwrite: true);
        }
    }

    /// <summary>The temp folder's drive filled up while the old copy was being copied there: half of it must never win.</summary>
    [Fact]
    public void A_half_copied_part_never_replaces_the_whole_one()
    {
        var folder = Installed(At("SDAHymns"));
        Directory.CreateDirectory(At("work", "here", "parts"));
        Directory.CreateDirectory(At("work", "here", "coming", "current"));
        File.WriteAllText(At("work", "here", "coming", "current", "SDAHymns.Desktop.exe"), "ap");
        File.WriteAllLines(At("work", "here.swap"), ["moving", folder]);

        AppSwap.Recover(At("work"), options: TwoDrives);

        IsWhole(folder);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_copy_in_use_stays_whole(bool twoDrives)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;   // only Windows keeps a file that is open where it is
        }

        var folder = Installed(At("SDAHymns"));
        using (File.Open(Path.Combine(folder, "current", "SDAHymns.Desktop.exe"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var act = () => AppSwap.Replace(At("work"), folder, null, () => throw new InvalidOperationException("must not get this far"), options: On(twoDrives));
            act.Should().Throw<Exception>().Which.Should().Match(e => e is IOException || e is UnauthorizedAccessException);
        }

        IsWhole(folder);
    }

    /// <summary>A file of the failed install is still held: the old copy waits, whole, and the next try puts it back.</summary>
    [Fact]
    public void An_undo_that_cannot_finish_says_so_and_finishes_later()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var folder = Installed(At("SDAHymns"));
        FileStream? held = null;
        var act = () => AppSwap.Replace(At("work"), folder, null, () =>
        {
            Directory.CreateDirectory(Path.Combine(folder, "current"));
            held = File.Open(Path.Combine(folder, "current", "half.dll"), FileMode.Create, FileAccess.Write, FileShare.None);
            throw new IOException("failed");
        }, options: Quick);

        act.Should().Throw<SwapNotUndoneException>();
        held!.Dispose();
        AppSwap.Recover(At("work"), options: Quick);

        IsWhole(folder);
    }

    /// <summary>Installing again seconds after an install: the new files were still held for a moment.</summary>
    [Fact]
    public async Task A_copy_in_use_for_a_moment_is_waited_for()
    {
        var folder = Installed(At("SDAHymns"));
        var held = File.Open(Path.Combine(folder, "current", "SDAHymns.Desktop.exe"), FileMode.Open, FileAccess.Read, FileShare.Read);

        var replacing = Task.Run(() => AppSwap.Replace(At("work"), folder, null, () => Installed(folder, "0.25.0"), options: new SwapOptions(TimeSpan.FromSeconds(20))));
        await Task.Delay(600);
        await held.DisposeAsync();
        await replacing;

        IsWhole(folder, "0.25.0");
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
