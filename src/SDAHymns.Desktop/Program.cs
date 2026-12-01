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
        // Velopack's install and update hooks come first: they run with their own arguments and exit.
        VelopackApp.Build().Run();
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
            .WithInterFont()
            .LogToTrace();
}
