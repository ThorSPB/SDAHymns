namespace SDAHymns.Core.Setup;

/// <summary>What is wrong with a folder the user picked for the app; None = the app can go there.</summary>
public enum FolderProblem
{
    None,

    /// <summary>It holds files that are not the app's.</summary>
    HoldsFiles,

    /// <summary>Windows' own folder, a network place, a removable or unknown drive, or no real path at all.</summary>
    NotSuitable,

    /// <summary>The drive has no room for it.</summary>
    NoSpace,
}

/// <summary>A folder checked for the app: whether it can go there, and what is in the way.</summary>
/// <param name="Folder">The folder itself.</param>
/// <param name="Problem">None when the app can go there.</param>
/// <param name="HasApp">An installed copy of the app is there now.</param>
/// <param name="Strangers">The first few names that are not the app's.</param>
public sealed record FolderCheck(string Folder, FolderProblem Problem, bool HasApp, IReadOnlyList<string> Strangers)
{
    public bool IsOk => Problem == FolderProblem.None;
}

/// <summary>
/// The rules for the folder the app is installed in (D38). They matter: Velopack's setup, told to install into a
/// folder that holds anything, deletes everything in it without a word (tried on 2026-12-25). So the app always gets a
/// folder of its own, and one that holds anything else is refused.
/// </summary>
/// <remarks>Also compiled into the setup program, which does not carry this whole library.</remarks>
public static class InstallFolder
{
    /// <summary>The app's own folder, wherever it goes; also Velopack's package id.</summary>
    public const string Name = "SDAHymns";

    /// <summary>What an installed copy consists of; anything else in its folder is somebody's.</summary>
    private static readonly HashSet<string> Parts = new(StringComparer.OrdinalIgnoreCase)
    {
        "current", "packages", "Update.exe", "SDAHymns.exe", "velopack.log", "desktop.ini",
    };

    /// <summary>Added to the name of a part that is being deleted (<see cref="AppSwap"/>).</summary>
    internal const string Going = ".going";

    private static bool IsPart(string name) => Parts.Contains(name.EndsWith(Going, StringComparison.Ordinal) ? name[..^Going.Length] : name);

    /// <summary>
    /// The folder the app goes in when <paramref name="picked"/> was chosen: a folder of its own inside it, unless
    /// that is what was picked ("…\SDAHymns", or a folder with an installed copy in it).
    /// </summary>
    public static string Within(string picked)
    {
        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(picked));
        return string.Equals(Path.GetFileName(folder), Name, StringComparison.OrdinalIgnoreCase) || HasApp(folder)
            ? folder
            : Path.Combine(folder, Name);
    }

    /// <summary>Whether the app can be installed in <paramref name="folder"/> (asked again right before it is).</summary>
    /// <param name="folder">The app's own folder, from <see cref="Within"/>.</param>
    /// <param name="bytes">The room it needs.</param>
    public static FolderCheck Check(string folder, long bytes = 0)
    {
        FolderCheck Says(FolderProblem problem, bool app = false, IReadOnlyList<string>? strangers = null) => new(folder, problem, app, strangers ?? []);

        if (!IsSuitable(folder))
        {
            return Says(FolderProblem.NotSuitable);
        }

        if (File.Exists(folder))
        {
            return Says(FolderProblem.HoldsFiles, strangers: [Path.GetFileName(folder)]);
        }

        var app = false;
        if (Directory.Exists(folder))
        {
            app = HasApp(folder);
            var names = Directory.EnumerateFileSystemEntries(folder).Select(e => Path.GetFileName(e)!);
            var ours = app || IsLeftover(folder);
            var strangers = names.Where(n => !(ours && IsPart(n))).Order(StringComparer.OrdinalIgnoreCase).Take(3).ToList();
            if (strangers.Count > 0)
            {
                return Says(FolderProblem.HoldsFiles, app, strangers);
            }
        }

        return bytes > 0 && FreeSpace(folder) is { } free && free < bytes ? Says(FolderProblem.NoSpace, app) : Says(FolderProblem.None, app);
    }

    /// <summary>An installed copy of this app (not only a folder named like it).</summary>
    public static bool HasApp(string folder) => File.Exists(Path.Combine(folder, "Update.exe")) && InstalledVersion(folder) is not null;

    /// <summary>
    /// What is left of a copy of this app that no longer works (an installation or a removal cut short): the updater
    /// or one of the app's own packages, and no other app's name on it. The installer may put a new one over it.
    /// </summary>
    public static bool IsLeftover(string folder)
    {
        try
        {
            return !File.Exists(Path.Combine(folder, "current", "sq.version"))
                && (File.Exists(Path.Combine(folder, Name + ".exe"))
                    || (Directory.Exists(Path.Combine(folder, "packages")) && Directory.EnumerateFiles(Path.Combine(folder, "packages"), Name + "-*.nupkg").Any()));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>The version installed in a folder, from Velopack's own file; null when it is not this app.</summary>
    public static string? InstalledVersion(string folder)
    {
        var file = Path.Combine(folder, "current", "sq.version");
        try
        {
            if (!File.Exists(file))
            {
                return null;
            }

            var text = File.ReadAllText(file);
            return Tag(text, "id") == Name ? Tag(text, "version") : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The parts of an installed copy, to set aside or to clear.</summary>
    public static IEnumerable<string> PartsIn(string folder) =>
        Directory.Exists(folder)
            ? Directory.EnumerateFileSystemEntries(folder).Where(e => IsPart(Path.GetFileName(e)))
            : [];

    /// <summary>
    /// Whether files can be made in the folder without an administrator: tried for real in the nearest folder that
    /// exists, as Windows' rights cannot be told from their list alone.
    /// </summary>
    public static bool CanWrite(string folder)
    {
        var nearest = folder;
        while (!Directory.Exists(nearest))
        {
            if (Path.GetDirectoryName(nearest) is not { } parent)
            {
                return false;
            }

            nearest = parent;
        }

        var probe = Path.Combine(nearest, "." + Name + "-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            Directory.CreateDirectory(probe);
            Directory.Delete(probe);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool IsSuitable(string folder)
    {
        if (!Path.IsPathFullyQualified(folder) || Path.GetDirectoryName(folder) is null || folder.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return false;
        }

        if (!OperatingSystem.IsWindows())
        {
            return true;
        }

        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (windows.Length > 0 && (folder + @"\").StartsWith(windows + @"\", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        try
        {
            return new DriveInfo(folder).DriveType == DriveType.Fixed;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static long? FreeSpace(string folder)
    {
        try
        {
            return new DriveInfo(Path.GetPathRoot(folder)!).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string? Tag(string xml, string name)
    {
        var start = xml.IndexOf($"<{name}>", StringComparison.Ordinal);
        var end = start < 0 ? -1 : xml.IndexOf($"</{name}>", start, StringComparison.Ordinal);
        return end < 0 ? null : xml[(start + name.Length + 2)..end].Trim();
    }
}
