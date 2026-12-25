using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using SDAHymns.Core.Models;
using SDAHymns.Core.Services;
using SDAHymns.Desktop.Localization;
using SDAHymns.Desktop.ViewModels;
using SDAHymns.Desktop.Views;
using Velopack;

namespace SDAHymns.Desktop.Services;

/// <summary>
/// The small update window kept on screen while the app itself is replaced (D38). Velopack swaps the app's
/// folder, so the app has to be gone; its own dialog in the meantime is switched off ("silent"). A copy of this
/// exe in the temp folder, outside that folder, shows the same window ("Se instalează…") in the same place until
/// the new version has its remote on screen.
/// </summary>
/// <remarks>
/// Only a cover: whatever goes wrong with it (no copy, blocked, too slow) the update goes on without it.
/// Two named events tie the three processes together: the cover sets "shown" (the old app may go), the new app
/// sets "done" (the cover may go). A version from before the cover sets nothing, so its window is looked for too.
/// </remarks>
public static partial class UpdateCover
{
    private const string Argument = "--update-cover";
    private const string ShownEvent = @"Local\SDAHymns-update-cover-shown";
    private const string DoneEvent = @"Local\SDAHymns-update-done";

    /// <summary>The copy is made while the update downloads; a slow disk may not hold the restart up.</summary>
    private static readonly TimeSpan CopiedWithin = TimeSpan.FromSeconds(12);

    private static EventWaitHandle? _done;

    /// <summary>How long the old app waits for its cover before going without one.</summary>
    private static readonly TimeSpan ShownWithin = TimeSpan.FromSeconds(5);

    /// <summary>The new version should have opened by now; else the cover opens the app itself.</summary>
    private static readonly TimeSpan GiveUpAfter = TimeSpan.FromSeconds(75);

    private static string Folder => Path.Combine(Path.GetTempPath(), "SDAHymns-update");

    /// <summary>This process is a cover, not the app.</summary>
    public static bool IsCover(string[] args) => args.Contains(Argument);

    // ------------------------------------------------------------------ the old app

    /// <summary>
    /// Copies this app for the cover while the update downloads: 180 MB, some 4 s on the test laptop, which a
    /// click on Repornește would otherwise wait for. One copy per version, whoever asks.
    /// </summary>
    public static Task<string?> PrepareAsync(string to)
    {
        lock (Copies)
        {
            if (!Copies.TryGetValue(to, out var copying) || copying is { IsCompleted: true, Result: null })
            {
                Copies[to] = copying = Task.Run(() => Copy(to));
            }

            return copying;
        }
    }

    private static readonly Dictionary<string, Task<string?>> Copies = [];

    private static string? Copy(string to)
    {
        if (!OperatingSystem.IsWindows() || Environment.ProcessPath is not { } exe)
        {
            return null;
        }

        try
        {
            var copy = Path.Combine(Folder, to, Path.GetFileName(exe));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(exe, copy, overwrite: true);
            return copy;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ErrorLog.Write("update cover copy", ex);
            return null;
        }
    }

    /// <summary>Starts the cover in the update window's place and waits until it is on screen.</summary>
    /// <param name="from">The version running now.</param>
    /// <param name="to">The version being installed.</param>
    /// <param name="remote">Where the remote is: a restart asked from its header has no update window to stand in for.</param>
    public static async Task ShowAsync(string? from, string to, RemoteWidgetSettings remote)
    {
        if (!OperatingSystem.IsWindows() || Environment.ProcessPath is not { } exe)
        {
            return;
        }

        try
        {
            var at = await Dispatcher.UIThread.InvokeAsync(() =>
            {
                var open = (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Windows.OfType<UpdateWindow>().FirstOrDefault();
                if (open is null)
                {
                    open = new UpdateWindow();
                    open.Place(remote);
                }

                return open.Position;
            });
            var copy = await PrepareAsync(to).WaitAsync(CopiedWithin) ?? throw new IOException("no copy to show");

            // Made here, before the cover: calling the restart off reaches a cover that is still starting.
            _done ??= new EventWaitHandle(false, EventResetMode.ManualReset, DoneEvent);
            _done.Reset();
            using var shown = new EventWaitHandle(false, EventResetMode.ManualReset, ShownEvent);
            shown.Reset();

            // Its own folder as the working directory: this app's would keep the folder being replaced in use.
            var start = new ProcessStartInfo(copy) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(copy) };
            foreach (var argument in new[] { Argument, from ?? "", to, $"{at.X}", $"{at.Y}", Strings.Language, exe })
            {
                start.ArgumentList.Add(argument);
            }

            using var cover = Process.Start(start);
            if (cover is not null)
            {
                AllowSetForegroundWindow(cover.Id);
                await Task.Run(() => shown.WaitOne(ShownWithin));
            }
        }
        catch (Exception ex)
        {
            ErrorLog.Write("update cover", ex);
        }
    }

    // ------------------------------------------------------------------ the new app

    /// <summary>The app is on screen: a cover that is up may go.</summary>
    public static void Done()
    {
        if (OperatingSystem.IsWindows() && EventWaitHandle.TryOpenExisting(DoneEvent, out var done))
        {
            done.Set();
            done.Dispose();
        }
    }

    /// <summary>Removes the copies earlier updates left; not this run's (one still running goes the next time).</summary>
    public static void CleanUp()
    {
        if (!Directory.Exists(Folder))
        {
            return;
        }

        foreach (var old in Directory.EnumerateDirectories(Folder))
        {
            lock (Copies)
            {
                if (Copies.ContainsKey(Path.GetFileName(old)))
                {
                    continue;
                }
            }

            try
            {
                Directory.Delete(old, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Still in use: next time.
            }
        }
    }

    // ------------------------------------------------------------------ the cover

    /// <summary>The cover's whole life: the window, then away once the new version is on screen.</summary>
    public static void Open(IClassicDesktopStyleApplicationLifetime desktop, string[] args)
    {
        desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var given = args.SkipWhile(a => a != Argument).Skip(1).ToArray();
        if (given.Length < 6 || !OperatingSystem.IsWindows())
        {
            desktop.Shutdown();
            return;
        }

        var (from, to, exe) = (given[0], given[1], given[5]);
        Strings.Use(given[4]);
        var done = new EventWaitHandle(false, EventResetMode.ManualReset, DoneEvent);   // set already: called off

        var window = new UpdateWindow
        {
            DataContext = UpdateNotice.Installing(new NoUpdates(from), to),
            WindowStartupLocation = WindowStartupLocation.Manual,
            Position = new PixelPoint(int.Parse(given[2]), int.Parse(given[3])),
        };
        window.Closed += (_, _) => desktop.Shutdown();   // Alt+F4 included
        window.Opened += async (_, _) =>
        {
            await Task.Delay(220);   // its fade-in
            if (EventWaitHandle.TryOpenExisting(ShownEvent, out var shown))
            {
                shown.Set();
                shown.Dispose();
            }

            await Task.Run(() => WaitForTheApp(done, exe));
            await window.FadeOutAsync();
            window.CloseQuietly();
        };
        window.Show();
    }

    private static void WaitForTheApp(EventWaitHandle done, string exe)
    {
        var clock = Stopwatch.StartNew();
        var opened = false;
        while (!done.WaitOne(500))
        {
            if (HasWindow(exe))
            {
                // On screen without having said so: a version from before the cover.
                if (!done.WaitOne(1500))
                {
                    return;
                }
            }
            else if (clock.Elapsed > GiveUpAfter)
            {
                // The updater did not start it again: open whichever version is installed, then go.
                if (opened)
                {
                    return;
                }

                opened = true;
                clock.Restart();
                if (File.Exists(exe))
                {
                    Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe) })?.Dispose();
                }
            }
        }
    }

    /// <summary>Whether the installed app (started after this cover) has a window.</summary>
    private static bool HasWindow(string exe)
    {
        var started = Process.GetCurrentProcess().StartTime;
        foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)))
        {
            using (process)
            {
                try
                {
                    if (process.StartTime > started && process.MainWindowHandle != IntPtr.Zero
                        && string.Equals(process.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    // It has just gone.
                }
            }
        }

        return false;
    }

    /// <summary>The cover only shows versions; it asks nobody for updates.</summary>
    private sealed class NoUpdates(string from) : IUpdateService
    {
        public bool IsUpdateAvailable => false;
        public string? LatestVersion => null;
        public string? CurrentVersion => from.Length == 0 ? null : from;
        public string Channel => UpdateService.Stable;
        public Task<UpdateInfo?> CheckForUpdatesAsync() => Task.FromResult<UpdateInfo?>(null);
        public Task<bool> DownloadUpdatesAsync(UpdateInfo updateInfo, IProgress<int>? progress = null) => Task.FromResult(false);
        public void ApplyUpdatesAndRestart(UpdateInfo updateInfo) { }
        public void ApplyOnExit(UpdateInfo updateInfo) { }
        public bool CanReinstall => false;
        public void ReinstallAndRestart() { }
        public void UseChannel(string channel) { }
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(int process);
}
