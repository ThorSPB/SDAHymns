using System;
using Avalonia;
using Velopack;

namespace SDAHymns.Desktop;

sealed class Program
{
    // Initialization code. Don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
    // yet and stuff might break.
    [STAThread]
    public static void Main(string[] args)
    {
        // The window that stands in while an update replaces the app: a copy of this exe, not an app (D38).
        if (Services.UpdateCover.IsCover(args))
        {
            VelopackStarted = true;
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
            return;
        }

        // Velopack's install and update hooks come first: they run with their own arguments and exit. An update left
        // downloaded by a run that ended badly is not applied here, behind Velopack's dialog: the check at start finds it
        // again, already downloaded, and it goes the usual way (D38).
        var velopack = VelopackApp.Build().SetAutoApplyOnStartup(false);
        if (OperatingSystem.IsWindows())
        {
            // Uninstalled: nothing left in Windows' list of what starts at sign-in (D42).
            velopack.OnBeforeUninstallFastCallback(_ => SDAHymns.Core.Setup.StartWithComputer.For(Environment.ProcessPath)?.Set(false));
        }

        velopack.Run();
        VelopackStarted = true;

        // One app at a time (D15): a second start brings the running one forward. If the running one
        // cannot be reached, this one starts anyway - a stuck app must never keep the hymns off screen.
        var key = Services.SingleInstance.CurrentKey();
        if (!Services.SingleInstance.Claim(key) && Services.SingleInstance.Signal(key, args))
        {
            return;
        }

        App.InstanceKey = key;
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    /// <summary>Velopack was set up by Main (tools that start the app without Main leave it to App).</summary>
    public static bool VelopackStarted { get; private set; }

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .With(Win32Options())
            .WithInterFont()
            .LogToTrace();

    /// <summary>
    /// Windows composition (D25). SDAHYMNS_COMPOSITION=winui|dcomp|redirect picks one for measuring;
    /// unset = Avalonia's default order.
    /// </summary>
    private static Win32PlatformOptions Win32Options()
    {
        var options = new Win32PlatformOptions();
        var mode = Environment.GetEnvironmentVariable("SDAHYMNS_COMPOSITION");
        if (mode is { Length: > 0 })
        {
            options.CompositionMode = mode switch
            {
                "dcomp" => [Win32CompositionMode.DirectComposition, Win32CompositionMode.RedirectionSurface],
                "redirect" => [Win32CompositionMode.RedirectionSurface],
                _ => [Win32CompositionMode.WinUIComposition, Win32CompositionMode.DirectComposition, Win32CompositionMode.RedirectionSurface],
            };
        }

        return options;
    }
}
