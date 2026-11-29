using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using SDAHymns.Core.Data.Models;
using SDAHymns.Core.Services;
using SDAHymns.Desktop;
using SDAHymns.Desktop.ViewModels;
using SDAHymns.Desktop.Views;

// Renders SDAHymns' real windows to PNG without a screen: Avalonia's headless platform
// with Skia drawing, the app's own service wiring (App.ConfigureServices) and a scratch
// copy of the shipped database, so nothing here can change the real one.
//
//   slides  --hymn crestine:24 [--profile "Classic Dark"] [--size 1920x1080] [--aspect 4:3] --out DIR
//           every slide of a hymn as the display window shows it
//   remote  --hymn 24 [--presses 4] --out DIR
//           a remote-widget session: type the number, load, press Next; captures the
//           widget and the display after each step
//   windows [--hymn crestine:24] --out DIR
//           the main window and the remote widget at their designed sizes
//
// Exit code 0 = every frame written; 1 = bad arguments; 2 = a frame failed to render.

var options = Options.Parse(args);
if (options is null)
{
    Console.Error.WriteLine("usage: render slides|remote|windows --hymn <category:number> --out <dir> [--profile NAME] [--size WxH] [--presses N]");
    return 1;
}

AppBuilder.Configure<App>()
    .UseSkia()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .SetupWithoutStarting();

var scratchDb = Path.Combine(Path.GetTempPath(), $"sdahymns-render-{Environment.ProcessId}.db");
File.Copy(Paths.ShippedDatabase(), scratchDb, overwrite: true);

var services = new ServiceCollection();
App.ConfigureServices(services, scratchDb);
using var provider = services.BuildServiceProvider();

Directory.CreateDirectory(options.Out);
var renderer = new Renderer(provider, options);

try
{
    return options.Command switch
    {
        "slides" => renderer.Slides(),
        "remote" => renderer.Remote(),
        "windows" => renderer.Windows(),
        _ => 1,
    };
}
finally
{
    Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
    File.Delete(scratchDb);
}

internal sealed record Options(string Command, string Category, int Number, string Out, string? Profile, int Width, int Height, int Presses, bool FourByThree)
{
    public static Options? Parse(string[] args)
    {
        if (args.Length == 0)
        {
            return null;
        }

        string? Value(string name) =>
            args.SkipWhile(a => a != name).Skip(1).FirstOrDefault();

        var hymn = (Value("--hymn") ?? "crestine:1").Split(':');
        var (category, number) = hymn.Length == 2 ? (hymn[0], hymn[1]) : ("crestine", hymn[0]);
        var size = (Value("--size") ?? "1920x1080").Split('x');
        var outDir = Value("--out");
        if (outDir is null || !int.TryParse(number, out var n))
        {
            return null;
        }

        return new Options(args[0], category, n, outDir, Value("--profile"),
            int.Parse(size[0]), int.Parse(size[1]), int.Parse(Value("--presses") ?? "4"),
            Value("--aspect") == "4:3");
    }
}

internal static class Paths
{
    public static string ShippedDatabase()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "Resources", "hymns.db");
            if (File.Exists(candidate) && dir.GetFiles("*.sln").Length > 0)
            {
                return candidate;
            }
        }

        throw new FileNotFoundException("Resources/hymns.db not found above " + AppContext.BaseDirectory);
    }
}

internal sealed class Renderer(IServiceProvider provider, Options options)
{
    public int Slides()
    {
        var presentation = Presentation();
        presentation.IsAspectRatio43 = options.FourByThree;
        var display = new DisplayWindow { DataContext = presentation, Width = options.Width, Height = options.Height };
        display.Show();
        if (presentation.ActiveProfile is not null)
        {
            display.ApplyProfile(presentation.ActiveProfile);
        }

        presentation.SelectedCategory = options.Category;
        presentation.HymnNumber = options.Number;
        Wait(presentation.LoadHymnAsync());

        var index = 0;
        var ok = Capture(display, $"{options.Category}-{options.Number:D3}-{index:D2}");
        // Stop on the end slide: Next there closes the display (docs/DECISIONS.md D3).
        while (!presentation.IsOnEndingSlide && presentation.NextVerseCommand.CanExecute(null) && index < 60)
        {
            presentation.NextVerseCommand.Execute(null);
            index++;
            ok &= Capture(display, $"{options.Category}-{options.Number:D3}-{index:D2}");
        }

        var slide = display.FindControl<SlideView>("Slide");
        Console.WriteLine($"{index + 1} slides -> {options.Out}  (lyrics {slide?.LyricsFontSize:0}px, profile '{presentation.ActiveProfile?.Name}')");
        return ok ? 0 : 2;
    }

    public int Remote()
    {
        var remoteModel = provider.GetRequiredService<RemoteWidgetViewModel>();
        var remote = new RemoteWidget { DataContext = remoteModel };
        remote.SetServiceProvider(provider);
        remote.Show();
        Settle();

        if (options.Profile is not null && remoteModel.Presentation is { } p)
        {
            WaitFor(() => p.AvailableProfiles.Count > 0);
            p.ActiveProfile = p.AvailableProfiles.First(x => x.Name == options.Profile);
        }

        remoteModel.HymnNumberInput = options.Number.ToString();
        var ok = Capture(remote, "remote-0-typed");
        Wait(remoteModel.LoadHymnCommand.ExecuteAsync(null));
        Settle();

        var display = DisplayOf(remote);
        ok &= Capture(remote, "remote-1-loaded");
        ok &= display is not null && Capture(display, "display-1-loaded");

        for (var press = 1; press <= options.Presses && remoteModel.Presentation?.IsOnEndingSlide != true; press++)
        {
            remoteModel.NextVerseCommand.Execute(null);
            Settle();
            ok &= Capture(remote, $"remote-{press + 1}-next{press}");
            ok &= display is not null && Capture(display, $"display-{press + 1}-next{press}");
            Console.WriteLine($"next {press}: remote says '{remoteModel.VerseIndicator}', display shows '{First(remoteModel.Presentation?.CurrentVerseContent)}'");
        }

        return ok ? 0 : 2;
    }

    public int Windows()
    {
        var presentation = Presentation();
        var main = new MainWindow(provider.GetRequiredService<IHotKeyManager>()) { DataContext = presentation };
        main.SetServiceProvider(provider);
        main.Show();
        presentation.SelectedCategory = options.Category;
        presentation.HymnNumber = options.Number;
        Wait(presentation.LoadHymnAsync());
        var ok = Capture(main, "main-window");

        presentation.NextVerseCommand.Execute(null);
        ok &= Capture(main, "main-window-stanza1");

        var remote = new RemoteWidget { DataContext = provider.GetRequiredService<RemoteWidgetViewModel>() };
        remote.SetServiceProvider(provider);
        remote.Show();
        ok &= Capture(remote, "remote-widget");
        return ok ? 0 : 2;
    }

    private MainWindowViewModel Presentation()
    {
        var presentation = provider.GetRequiredService<MainWindowViewModel>();
        WaitFor(() => presentation.AvailableProfiles.Count > 0);
        if (options.Profile is not null)
        {
            presentation.ActiveProfile = presentation.AvailableProfiles.First(p => p.Name == options.Profile);
        }

        return presentation;
    }

    /// <summary>The display window a remote opened; it keeps it in a private field.</summary>
    private static DisplayWindow? DisplayOf(RemoteWidget remote) =>
        typeof(RemoteWidget).GetField("_displayWindow", BindingFlags.Instance | BindingFlags.NonPublic)?
            .GetValue(remote) as DisplayWindow;

    private bool Capture(TopLevel window, string name)
    {
        Settle();
        var frame = window.CaptureRenderedFrame();
        if (frame is null)
        {
            Console.Error.WriteLine($"no frame for {name}");
            return false;
        }

        frame.Save(Path.Combine(options.Out, name + ".png"));
        return true;
    }

    private static string First(string? text) => text?.Split('\n')[0] ?? "(none)";

    private static void Settle()
    {
        for (var i = 0; i < 4; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    /// <summary>Runs the UI loop until a task finishes, so its continuations can land.</summary>
    private static void Wait(Task task)
    {
        while (!task.IsCompleted)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(2);
        }

        task.GetAwaiter().GetResult();
        Settle();
    }

    private static void WaitFor(Func<bool> condition, int timeoutMs = 15000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (!condition())
        {
            if (Environment.TickCount64 > deadline)
            {
                throw new TimeoutException("the view model did not finish initialising");
            }

            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(2);
        }
    }
}
