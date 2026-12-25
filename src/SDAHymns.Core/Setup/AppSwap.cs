namespace SDAHymns.Core.Setup;

/// <summary>
/// Sets an installed copy aside while a new one is installed, in the same folder or another, and puts it back if
/// that fails (D38). Velopack's setup does this by renaming the app's folder, which needs rights over the folder it is
/// in: in Program Files it cannot. This only touches what is inside the app's folder.
/// </summary>
/// <remarks>Also compiled into the setup program.</remarks>
public sealed class AppSwap
{
    /// <summary>
    /// How long a file in use is waited for: Windows' virus scan holds the files of a copy for some seconds after it
    /// has been installed or closed.
    /// </summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(8);

    private readonly string _folder;
    private readonly string _aside;
    private readonly TimeSpan _patience;

    private AppSwap(string folder, string aside, TimeSpan patience)
    {
        _folder = folder;
        _aside = aside;
        _patience = patience;
    }

    /// <summary>Moves the installed copy out of its folder; the folder itself stays, empty, with its rights.</summary>
    /// <param name="folder">The app's folder.</param>
    /// <param name="aside">Where its copy waits; made here.</param>
    /// <param name="patience">For tests: how long to wait for a file in use.</param>
    /// <exception cref="IOException">Something in it stays in use; everything is back in its place.</exception>
    public static AppSwap SetAside(string folder, string aside, TimeSpan? patience = null)
    {
        var swap = new AppSwap(folder, aside, patience ?? Patience);
        try
        {
            Directory.CreateDirectory(aside);
            foreach (var part in InstallFolder.PartsIn(folder).ToList())
            {
                swap.Patiently(() => Move(part, Path.Combine(aside, Path.GetFileName(part))));
            }
        }
        catch (Exception)
        {
            swap.PutBack();
            throw;
        }

        return swap;
    }

    /// <summary>The new copy did not go in: the old one goes back, over whatever was left half done in its folder.</summary>
    public void PutBack()
    {
        if (!Directory.Exists(_aside))
        {
            return;
        }

        Directory.CreateDirectory(_folder);
        foreach (var part in Directory.EnumerateFileSystemEntries(_aside).ToList())
        {
            var home = Path.Combine(_folder, Path.GetFileName(part));
            Patiently(() => Remove(home));
            Patiently(() => Move(part, home));
        }

        Patiently(() => Remove(_aside));
    }

    /// <summary>The new copy is in: the old one goes for good, and its folder too when the app has moved elsewhere.</summary>
    public void Forget(string installedIn)
    {
        Patiently(() => Remove(_aside));
        if (!string.Equals(Path.TrimEndingDirectorySeparator(installedIn), Path.TrimEndingDirectorySeparator(_folder), StringComparison.OrdinalIgnoreCase)
            && Directory.Exists(_folder) && !Directory.EnumerateFileSystemEntries(_folder).Any())
        {
            Directory.Delete(_folder);
        }
    }

    private void Patiently(Action step)
    {
        for (var until = DateTime.UtcNow + _patience; ;)
        {
            try
            {
                step();
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && DateTime.UtcNow < until)
            {
                Thread.Sleep(250);
            }
        }
    }

    private static void Move(string from, string to)
    {
        if (File.Exists(from))
        {
            File.Move(from, to, overwrite: true);   // copies to another drive by itself
            return;
        }

        if (string.Equals(Path.GetPathRoot(Path.GetFullPath(from)), Path.GetPathRoot(Path.GetFullPath(to)), StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                Directory.Move(from, to);
                return;
            }
            catch (IOException) when (!OperatingSystem.IsWindows())
            {
                // Another file system under the same root: copied below.
            }
        }

        // Another drive: copied whole first, so a failure half way leaves the original complete.
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
        }

        Directory.CreateDirectory(to);
        Directory.Delete(from, recursive: true);
    }

    private static void Remove(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
        else if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }
    }
}
