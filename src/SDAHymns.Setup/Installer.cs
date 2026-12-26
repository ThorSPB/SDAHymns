using System.ComponentModel;
using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32;
using SDAHymns.Core.Setup;

namespace SDAHymns.Setup;

/// <summary>Why it was not installed, as far as the person in front of it can do something about it.</summary>
public enum SetupFailure
{
    /// <summary>The folder cannot be used after all.</summary>
    Folder,

    /// <summary>Windows was not given the permission it asked for.</summary>
    Denied,

    /// <summary>The app is still open.</summary>
    InUse,

    /// <summary>This file is not whole.</summary>
    Damaged,

    /// <summary>The temp folder's drive is full; the message is "C:\ 260" (MB).</summary>
    NoRoom,

    /// <summary>It failed and the copy that was there is not back yet; trying again starts with that.</summary>
    NotUndone,

    Other,
}

public sealed class SetupException(SetupFailure reason, string message, Exception? inner = null) : Exception(message, inner)
{
    public SetupFailure Reason { get; } = reason;
}

/// <summary>The copy of the app on this computer now.</summary>
public sealed record InstalledApp(string Folder, string Version);

/// <summary>
/// Installs the app with Velopack's setup, unseen (D38). Around it: the folder (made once as administrator where the
/// user cannot write, with rights for this user, so later updates never ask again), the app closed, the old copy set
/// aside and put back if anything fails, the desktop icon.
/// </summary>
public sealed class Installer
{
    private const string AppExe = "SDAHymns.Desktop.exe";
    private const string AppProcess = "SDAHymns.Desktop";
    private const int Cancelled = 1223;   // ERROR_CANCELLED: "No" at Windows' question

    private static readonly string Work = Path.Combine(Path.GetTempPath(), "SDAHymns-setup");

    private Installer(SetupPayload? payload, InstalledApp? existing, string? broken)
    {
        Payload = payload;
        Existing = existing;
        BrokenFolder = broken;
    }

    public SetupPayload? Payload { get; }

    public InstalledApp? Existing { get; }

    /// <summary>With no working copy: where what is left of one is, to be repaired.</summary>
    public string? BrokenFolder { get; }

    /// <summary>Kept after the setup has ended, for whoever is asked why it did not work.</summary>
    public static string LogFile { get; } = Path.Combine(Path.GetTempPath(), "SDAHymns-setup.log");

    /// <summary>Where programs go; an administrator is asked once.</summary>
    public static string ProgramsFolder { get; } = InstallFolder.Within(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));

    /// <summary>The user's own, where nobody is asked.</summary>
    public static string UserFolder { get; } = InstallFolder.Within(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

    private static string DesktopIcon { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), InstallFolder.Name + ".lnk");

    public static bool HasDesktopIcon => File.Exists(DesktopIcon);

    public static Installer Create()
    {
        SetupPayload? payload = null;
        try
        {
            payload = Environment.ProcessPath is { } self ? SetupPayload.Read(self) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log(ex.ToString());
        }

        // An installation that was cut short is undone before looking at what there is.
        try
        {
            AppSwap.Recover(Work, Log);
        }
        catch (IOException ex)
        {
            Log(ex.ToString());   // tried again when installing
        }

        var existing = Find();
        var broken = existing is null
            ? new[] { ListedFolder(), ProgramsFolder, UserFolder }.OfType<string>().FirstOrDefault(f => InstallFolder.IsLeftover(f) && InstallFolder.Check(f).IsOk)
            : null;
        return new Installer(payload, existing, broken);
    }

    /// <summary>The room it needs: the app, its package kept for updates, and the old copy meanwhile.</summary>
    public long BytesNeeded => Payload is { } p ? (p.InstalledBytes * 2) + (p.Length * 2) : 0;

    public static bool IsRunning => Process.GetProcessesByName(AppProcess).Length > 0;

    /// <summary>The installed copy, from Windows' list of programs; checked on disk.</summary>
    private static InstalledApp? Find()
    {
        return ListedFolder() is { } folder && InstallFolder.InstalledVersion(folder) is { } version
            ? new InstalledApp(folder, version)
            : InstallFolder.InstalledVersion(UserFolder) is { } there ? new InstalledApp(UserFolder, there) : null;
    }

    /// <summary>Where Windows' list of programs says it is.</summary>
    private static string? ListedFolder()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + InstallFolder.Name);
        return key?.GetValue("InstallLocation") is string { Length: > 0 } folder ? Path.TrimEndingDirectorySeparator(folder) : null;
    }

    /// <param name="folder">The app's own folder (<see cref="InstallFolder.Within"/>).</param>
    /// <param name="desktopIcon">Null: as it is now (a new install gets one).</param>
    /// <param name="askAdministrator">Whether Windows may ask for one (never from a script).</param>
    /// <param name="progress">0 to 1.</param>
    public async Task InstallAsync(string folder, bool? desktopIcon, bool askAdministrator, IProgress<double> progress)
    {
        if (Payload is not { } payload)
        {
            throw new SetupException(SetupFailure.Damaged, "This setup file carries nothing.");
        }

        Log($"--- installing {payload.Version} in {folder}; now: {Existing?.ToString() ?? "nothing"}");
        var icon = desktopIcon ?? (Existing is null || HasDesktopIcon);
        await Task.Run(() => Usable(folder));
        if (Environment.IsPrivilegedProcess && OperatingSystem.IsWindows())
        {
            // Started as administrator: everything can be written now, but the app's own updates later could not.
            var made = await Task.Run(() => PrepareAsAdministrator(folder, WindowsIdentity.GetCurrent().User!.Value));
            Log($"the folder's rights: {made}");
        }
        else if (!await Task.Run(() => InstallFolder.CanWrite(folder)))
        {
            if (!askAdministrator)
            {
                throw new SetupException(SetupFailure.Denied, "The folder needs an administrator.");
            }

            await PrepareAsync(folder);
        }

        await CloseAppAsync();
        await UpdaterDoneAsync(folder);
        try
        {
            await Task.Run(() => Replace(payload, folder, icon, progress));
        }
        catch (SwapNotUndoneException ex)
        {
            throw new SetupException(SetupFailure.NotUndone, ex.Message, ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
        {
            throw new SetupException(IsRunning || ex is not Win32Exception && IsHeld(ex) ? SetupFailure.InUse : SetupFailure.Other, ex.Message, ex);
        }
    }

    /// <summary>A file of the installed copy is open in some program (Windows says "in use" or refuses access).</summary>
    private static bool IsHeld(Exception ex) => ex is UnauthorizedAccessException || (ex.HResult & 0xFFFF) is 5 or 32 or 33;

    private void Usable(string folder)
    {
        // Always asked again right before: Velopack's setup deletes whatever it finds in the folder.
        var check = InstallFolder.Check(folder, BytesNeeded);
        if (!check.IsOk)
        {
            throw new SetupException(SetupFailure.Folder, $"{folder}: {check.Problem} {string.Join(", ", check.Strangers)}");
        }
    }

    private void Replace(SetupPayload payload, string folder, bool icon, IProgress<double> progress)
    {
        AppSwap.Recover(Work, Log);
        if (Directory.Exists(Work))
        {
            Directory.Delete(Work, recursive: true);
        }

        // A copy in another folder goes with the move, unless somebody's files are beside it.
        var old = Existing is { } there && !Same(there.Folder, folder) ? there.Folder : null;
        if (old is not null && !InstallFolder.Check(old).IsOk)
        {
            Log($"the old copy stays: {old} holds other files");
            old = null;
        }

        RoomFor(payload, folder, old);
        Directory.CreateDirectory(Work);
        var setup = Path.Combine(Work, "velopack-setup.exe");
        payload.Extract(setup, p => progress.Report(p * 0.12));
        AppSwap.Replace(Work, folder, old, () =>
        {
            progress.Report(0.15);
            Usable(folder);
            Run(setup, folder, payload, progress);
        }, Log);

        // Installed. What is left is tidying up: failing at it is not failing to install.
        Tidy(() =>
        {
            if (!icon)
            {
                File.Delete(DesktopIcon);
            }
        });
        Tidy(() => Directory.Delete(Work, recursive: true));
        Tidy(() => StartWithComputer.For(Path.Combine(folder, "current", AppExe))?.Refresh());   // it may have moved
        progress.Report(1);
        Log("installed");
    }

    /// <summary>The temp folder's drive holds Velopack's setup, and the old copy too when that is on another drive.</summary>
    private static void RoomFor(SetupPayload payload, string folder, string? old)
    {
        var drive = Path.GetPathRoot(Path.GetTempPath())!;
        var needed = payload.Length + new[] { folder, old }
            .Where(f => f is not null && !Same(Path.GetPathRoot(f)!, drive))
            .Sum(f => InstallFolder.PartsIn(f!).Sum(part => File.Exists(part) ? new FileInfo(part).Length : SizeOf(part)));
        needed += 50 << 20;
        if (new DriveInfo(drive).AvailableFreeSpace < needed)
        {
            throw new SetupException(SetupFailure.NoRoom, $"{drive} {needed >> 20}");
        }
    }

    private static void Tidy(Action step)
    {
        try
        {
            step();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log("left behind: " + ex.Message);
        }
    }

    /// <summary>
    /// Velopack's setup, silent. It says nothing of how far it is. Half of the bar is what is on disk so far, which
    /// comes in one rush after seconds of nothing; the other half is the time it has taken, so the bar keeps moving.
    /// </summary>
    private static void Run(string setup, string folder, SetupPayload payload, IProgress<double> progress)
    {
        var start = new ProcessStartInfo(setup) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Work };
        foreach (var argument in new[] { "--silent", "--installto", folder, "--log", Path.Combine(Path.GetTempPath(), "SDAHymns-setup-velopack.log") })
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start) ?? throw new IOException("Velopack's setup did not start.");
        var whole = (double)(payload.InstalledBytes + payload.Length);
        var clock = Stopwatch.StartNew();
        var written = 0.0;
        while (!process.WaitForExit(80))
        {
            written += (Math.Min(1, SizeOf(folder) / whole) - written) * 0.12;   // the rush, spread over a second
            var time = 1 - Math.Exp(-clock.Elapsed.TotalSeconds / 4);
            progress.Report(0.15 + (0.83 * ((written + time) / 2)));
        }

        if (process.ExitCode != 0 || InstallFolder.InstalledVersion(folder) != payload.Version || !File.Exists(Path.Combine(folder, "current", AppExe)))
        {
            throw new IOException($"Velopack's setup ended with {process.ExitCode}; installed: {InstallFolder.InstalledVersion(folder) ?? "nothing"}.");
        }
    }

    /// <summary>
    /// What is written so far. Each file is asked by itself: a folder's listing keeps the old size of a file that is
    /// still being written, and the bar stood still at 30 %.
    /// </summary>
    private static long SizeOf(string folder)
    {
        try
        {
            return Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length) : 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;   // moving under our eyes: the next look will do
        }
    }

    // ------------------------------------------------------------------ the folder, as administrator

    private static async Task PrepareAsync(string folder)
    {
        if (!OperatingSystem.IsWindows() || Environment.ProcessPath is not { } self)
        {
            throw new SetupException(SetupFailure.Denied, "No administrator to ask.");
        }

        var start = new ProcessStartInfo(self) { UseShellExecute = true, Verb = "runas" };
        start.ArgumentList.Add("--prepare");
        start.ArgumentList.Add(folder);
        start.ArgumentList.Add(WindowsIdentity.GetCurrent().User!.Value);
        try
        {
            using var process = Process.Start(start) ?? throw new Win32Exception(Cancelled);
            await process.WaitForExitAsync();
            if (process.ExitCode != 0 || !await Task.Run(() => InstallFolder.CanWrite(folder)))
            {
                throw new SetupException(SetupFailure.Denied, $"The folder was not made ({process.ExitCode}).");
            }
        }
        catch (Win32Exception ex)
        {
            throw new SetupException(SetupFailure.Denied, ex.Message, ex);
        }
    }

    /// <summary>
    /// Runs as administrator and does one thing: makes the app's folder and lets the user who is installing change
    /// what is in it, so the app can update itself without asking.
    /// </summary>
    public static int PrepareAsAdministrator(string folder, string user)
    {
        try
        {
            if (!OperatingSystem.IsWindows() || folder != InstallFolder.Within(folder) || !InstallFolder.Check(folder).IsOk)
            {
                return 2;
            }

            var made = Directory.CreateDirectory(folder);
            var rights = made.GetAccessControl();
            rights.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(user), FileSystemRights.Modify,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            made.SetAccessControl(rights);
            return 0;
        }
        catch (Exception ex)
        {
            Log("prepare: " + ex);
            return 1;
        }
    }

    // ------------------------------------------------------------------ the app

    /// <summary>Closes the app as its × would, window by window; one that does not go in 8 s is ended.</summary>
    private static async Task CloseAppAsync()
    {
        var until = DateTime.UtcNow.AddSeconds(8);
        while (Process.GetProcessesByName(AppProcess) is { Length: > 0 } running)
        {
            foreach (var process in running)
            {
                using (process)
                {
                    try
                    {
                        if (DateTime.UtcNow > until)
                        {
                            process.Kill();
                        }
                        else
                        {
                            process.CloseMainWindow();
                        }
                    }
                    catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
                    {
                        Log("close: " + ex.Message);
                    }
                }
            }

            if (DateTime.UtcNow > until.AddSeconds(4))
            {
                throw new SetupException(SetupFailure.InUse, "The app does not close.");
            }

            await Task.Delay(300);
        }
    }

    /// <summary>
    /// The app hands a downloaded update to its updater as it closes, which then works in the folder for some seconds:
    /// it finishes first, then its result is replaced.
    /// </summary>
    private async Task UpdaterDoneAsync(string folder)
    {
        var folders = new[] { folder, Existing?.Folder }.OfType<string>().Select(f => Path.Combine(f, "Update.exe")).ToList();
        for (var until = DateTime.UtcNow.AddSeconds(60); folders.Any(IsOpen);)
        {
            if (DateTime.UtcNow > until)
            {
                throw new SetupException(SetupFailure.InUse, "The updater does not finish.");
            }

            await Task.Delay(300);
        }
    }

    private static bool IsOpen(string exe)
    {
        var open = false;
        foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)))
        {
            using (process)
            {
                try
                {
                    open |= string.Equals(process.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase);
                }
                catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
                {
                    // Gone, or not this user's.
                }
            }
        }

        return open;
    }

    /// <summary>Opens the installed app, as the user even when this setup was started as administrator.</summary>
    public static void Open(string folder)
    {
        var app = Path.Combine(folder, "current", AppExe);
        var start = Environment.IsPrivilegedProcess
            ? new ProcessStartInfo("explorer.exe", $"\"{app}\"")
            : new ProcessStartInfo(app) { WorkingDirectory = Path.GetDirectoryName(app) };
        start.UseShellExecute = true;
        Process.Start(start)?.Dispose();
    }

    private static bool Same(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b), StringComparison.OrdinalIgnoreCase);

    public static void Log(string line)
    {
        try
        {
            File.AppendAllText(LogFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}{Environment.NewLine}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Nothing depends on it.
        }
    }
}
