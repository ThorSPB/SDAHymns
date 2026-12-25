namespace SDAHymns.Core.Setup;

/// <summary>The old copy could not go back to its folder. It is whole, in the work folder; the next run puts it back.</summary>
public sealed class SwapNotUndoneException(Exception inner) : IOException("The copy installed before could not be put back yet.", inner);

/// <param name="Patience">How long a file in use is waited for: Windows' virus scan holds fresh files for seconds.</param>
/// <param name="AlwaysCopy">For tests: as if the work folder were on another drive.</param>
public sealed record SwapOptions(TimeSpan Patience, bool AlwaysCopy = false)
{
    public static readonly SwapOptions Default = new(TimeSpan.FromSeconds(8));
}

/// <summary>
/// Replaces an installed copy with a new one, in the same folder or another, so that a working copy is never lost
/// (D38). Velopack's setup sets the old copy aside by renaming the app's folder, which needs rights over the folder
/// that one is in: in Program Files it cannot. This only touches what is inside the app's folder.
/// </summary>
/// <remarks>
/// What holds at every moment, power cuts included:
/// <list type="bullet">
/// <item>each part of the old copy is whole, under its own name, in its folder or in <c>parts</c> beside the journal.
/// Across drives it is copied under another name and renamed when finished; the original is renamed before it is
/// deleted, which Windows refuses while any file in it is open;</item>
/// <item>a journal in the work folder says what is under way; it goes only once the new copy is in, so one that is
/// found means "undo";</item>
/// <item>nothing is cleared out of the folder unless the journal says the new copy was already being put there.</item>
/// </list>
/// Also compiled into the setup program.
/// </remarks>
public sealed class AppSwap
{
    private const string Moving = "moving";
    private const string Installing = "installing";

    private readonly string _home;
    private readonly string _aside;
    private readonly string _journal;
    private readonly SwapOptions _options;
    private readonly Action<string> _log;

    private AppSwap(string work, string name, string home, SwapOptions options, Action<string> log)
    {
        _home = home;
        _aside = Path.Combine(work, name);
        _journal = Path.Combine(work, name + ".swap");
        _options = options;
        _log = log;
    }

    private string Parts => Path.Combine(_aside, "parts");

    private string Coming => Path.Combine(_aside, "coming");

    /// <summary>
    /// Runs <paramref name="install"/> with the app's folder empty; if it throws, everything is as before.
    /// </summary>
    /// <param name="work">A folder of the installer's own, the same every time (it is where <see cref="Recover"/> looks).</param>
    /// <param name="folder">Where the new copy goes: checked by <see cref="InstallFolder.Check"/>.</param>
    /// <param name="old">The folder of a copy the new one replaces, when it is another; null or the same otherwise.</param>
    /// <param name="install">Puts the new copy in <paramref name="folder"/>.</param>
    /// <param name="log">What happened, for the log.</param>
    /// <param name="options">For tests.</param>
    /// <exception cref="SwapNotUndoneException">It failed, and undoing it did too.</exception>
    public static void Replace(string work, string folder, string? old, Action install, Action<string>? log = null, SwapOptions? options = null)
    {
        log ??= _ => { };
        options ??= SwapOptions.Default;
        Recover(work, log, options);

        var swaps = new List<AppSwap> { new(work, "here", folder, options, log) };
        if (old is not null && !Same(old, folder))
        {
            swaps.Add(new AppSwap(work, "there", old, options, log));
        }

        try
        {
            swaps.ForEach(s => s.SetAside());
            swaps[0].Write(Installing);
            install();
        }
        catch (Exception ex)
        {
            log("undoing: " + ex.Message);
            Undo(swaps);
            throw;
        }

        // The new copy is in. From here on nothing may make it look otherwise.
        swaps.ForEach(s => s.Forget(folder));
    }

    /// <summary>Undoes what an earlier run left half done (it was ended, or the power went).</summary>
    /// <exception cref="SwapNotUndoneException">Not yet: something is in use.</exception>
    public static void Recover(string work, Action<string>? log = null, SwapOptions? options = null)
    {
        if (!Directory.Exists(work))
        {
            return;
        }

        var swaps = new List<AppSwap>();
        foreach (var journal in Directory.EnumerateFiles(work, "*.swap"))
        {
            var lines = File.ReadAllLines(journal);
            if (lines.Length >= 2 && Path.IsPathFullyQualified(lines[1]))
            {
                swaps.Add(new AppSwap(work, Path.GetFileNameWithoutExtension(journal), lines[1], options ?? SwapOptions.Default, log ?? (_ => { })));
            }
        }

        if (swaps.Count > 0)
        {
            log?.Invoke("an earlier installation was not finished: undoing it");
            Undo(swaps);
        }
    }

    private static void Undo(List<AppSwap> swaps)
    {
        Exception? failed = null;
        foreach (var swap in swaps)
        {
            try
            {
                swap.PutBack();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                swap._log("not put back: " + ex.Message);
                failed ??= ex;   // the other copy still goes back
            }
        }

        if (failed is not null)
        {
            throw new SwapNotUndoneException(failed);
        }
    }

    private void SetAside()
    {
        Directory.CreateDirectory(Parts);
        Write(Moving);
        foreach (var part in InstallFolder.PartsIn(_home).ToList())
        {
            var name = Path.GetFileName(part);
            Patiently(() =>
            {
                if (OneDrive(part, Parts))
                {
                    Rename(part, Path.Combine(Parts, name));
                    return;
                }

                // Whole under its name, or not there at all; the original goes only then.
                var whole = Path.Combine(Parts, name);
                if (!Exists(whole))
                {
                    Remove(Coming);
                    Directory.CreateDirectory(Coming);
                    Copy(part, Path.Combine(Coming, name));
                    Rename(Path.Combine(Coming, name), whole);
                }

                Rename(part, part + InstallFolder.Going);
            });
            Tidy(() => Remove(part + InstallFolder.Going));
        }
    }

    private void PutBack()
    {
        if (!File.Exists(_journal))
        {
            return;   // it had not begun
        }

        var parts = Directory.Exists(Parts) ? Directory.EnumerateFileSystemEntries(Parts).ToList() : [];
        var installing = File.ReadLines(_journal).FirstOrDefault() == Installing;
        if (installing)
        {
            // What the failed installation left beside them. Before that point, what is there is still the old copy.
            var names = parts.Select(p => Path.GetFileName(p)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var left in InstallFolder.PartsIn(_home).Where(p => !names.Contains(Path.GetFileName(p))).ToList())
            {
                Patiently(() => Remove(left));
            }
        }

        foreach (var part in parts)
        {
            var home = Path.Combine(_home, Path.GetFileName(part));
            Patiently(() =>
            {
                if (!installing && Exists(home))
                {
                    return;   // copied, and the original never touched: it stays
                }

                Directory.CreateDirectory(_home);
                Remove(home);
                if (OneDrive(part, _home))
                {
                    Rename(part, home);
                }
                else
                {
                    Copy(part, home);   // half done, it is done again the next time: the part here stays whole
                    Remove(part);
                }
            });
        }

        File.Delete(_journal);
        Tidy(() => Remove(_aside));
    }

    /// <summary>The new copy is in: the old one goes, and its folder too when the app has moved. Failing at it is only untidy.</summary>
    private void Forget(string installedIn)
    {
        Patiently(() => File.Delete(_journal));   // first: a journal that is found means "undo"
        Tidy(() => Remove(_aside));
        if (!Same(installedIn, _home))
        {
            Tidy(() =>
            {
                if (Directory.Exists(_home) && !Directory.EnumerateFileSystemEntries(_home).Any())
                {
                    Directory.Delete(_home);
                }
            });
        }
    }

    private void Write(string phase) => File.WriteAllLines(_journal, [phase, _home]);

    private void Tidy(Action step)
    {
        try
        {
            Patiently(step);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log("left behind: " + ex.Message);
        }
    }

    private void Patiently(Action step)
    {
        for (var until = DateTime.UtcNow + _options.Patience; ;)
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

    private bool OneDrive(string a, string b) =>
        !_options.AlwaysCopy && string.Equals(Path.GetPathRoot(Path.GetFullPath(a)), Path.GetPathRoot(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

    private static bool Same(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b), StringComparison.OrdinalIgnoreCase);

    private static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

    private static void Rename(string from, string to)
    {
        if (File.Exists(from))
        {
            File.Move(from, to);
        }
        else if (Directory.Exists(from))
        {
            Directory.Move(from, to);
        }
    }

    private static void Copy(string from, string to)
    {
        if (File.Exists(from))
        {
            File.Copy(from, to, overwrite: true);
            return;
        }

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
