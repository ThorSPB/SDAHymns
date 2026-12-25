using Avalonia;
using SDAHymns.Core.Setup;
using SDAHymns.Desktop.Localization;

namespace SDAHymns.Setup;

internal static class Program
{
    /// <summary>
    /// No arguments: the window. <c>--silent [--installto FOLDER]</c>: installs without one, for scripts; exit code
    /// 0 done, 2 the folder cannot be used, 3 needs an administrator, 4 another one is
    /// open, 1 anything else. <c>--prepare FOLDER SID</c>:
    /// what the window starts as administrator, only to make the folder.
    /// </summary>
    [STAThread]
    public static int Main(string[] args)
    {
        if (args is ["--prepare", var folder, var user])
        {
            return Installer.PrepareAsAdministrator(folder, user);
        }

        // One at a time: two would work in the same folders.
        using var only = new Mutex(initiallyOwned: true, @"Local\SDAHymns-setup", out var first);
        if (!first)
        {
            return 4;
        }

        if (args.Contains("--silent"))
        {
            return Silent(args);
        }

        Strings.Use("en");   // the operator's choice: one language and no switch (D38); the app itself opens in Romanian (D4)
        AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().LogToTrace().StartWithClassicDesktopLifetime(args);
        return 0;
    }

    private static int Silent(string[] args)
    {
        var installer = Installer.Create();
        var at = Array.IndexOf(args, "--installto");
        var folder = at >= 0 && at + 1 < args.Length ? InstallFolder.Within(args[at + 1]) : installer.Existing?.Folder ?? installer.BrokenFolder ?? Installer.UserFolder;
        try
        {
            installer.InstallAsync(folder, desktopIcon: null, askAdministrator: false, new Progress<double>()).GetAwaiter().GetResult();
            return 0;
        }
        catch (SetupException ex)
        {
            Installer.Log(ex.ToString());
            return ex.Reason switch { SetupFailure.Folder => 2, SetupFailure.Denied => 3, _ => 1 };
        }
    }
}
