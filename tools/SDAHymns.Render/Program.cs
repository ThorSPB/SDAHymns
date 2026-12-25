using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using SDAHymns.Core.Data.Models;
using SDAHymns.Core.Services;
using SDAHymns.Desktop;
using SDAHymns.Desktop.Services;
using SDAHymns.Desktop.ViewModels;
using SDAHymns.Desktop.Views;

// Renders SDAHymns' real windows to PNG without a screen: Avalonia's headless platform
// with Skia drawing, the app's own service wiring (App.ConfigureServices) and a scratch
// copy of the shipped database, so nothing here can change the real one.
//
//   slides  --hymn crestine:24 [--profile "Classic Dark"] [--size 1920x1080] [--aspect 4:3] --out DIR
//           every slide of a hymn as the display window shows it
//   remote  --hymn 24 --out DIR
//           the remote widget in the design's states (typing, live, blank, end, search,
//           bar, compact, another book) and the display at the key steps
//   windows [--hymn crestine:24] --out DIR
//           the main window and the remote widget at their designed sizes
//   pages   --out DIR
//           the settings pages and dialogs (profiles, shortcuts, audio, F1, record timings): Pages.cs
//
// Exit code 0 = every frame written; 1 = bad arguments; 2 = a frame failed to render.

var options = Options.Parse(args);
if (options is null)
{
    Console.Error.WriteLine("usage: render slides|remote|windows|pages --hymn <category:number> --out <dir> [--profile NAME] [--size WxH] [--presses N]");
    return 1;
}

AppBuilder.Configure<App>()
    .UseSkia()
    .WithInterFont()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .SetupWithoutStarting();

var scratchDb = Path.Combine(Path.GetTempPath(), $"sdahymns-render-{Environment.ProcessId}.db");
// --db PATH: a user's database (a copy: it is never written back), brought up to date the way the app
// does at start (migrations, shipped hymns merged in), e.g. to see what a church PC projects after an update.
var dbArg = args.SkipWhile(a => a != "--db").Skip(1).FirstOrDefault();
if (dbArg is not null)
{
    var dataDir = Path.Combine(Path.GetTempPath(), $"sdahymns-render-{Environment.ProcessId}");
    Directory.CreateDirectory(dataDir);
    File.Copy(dbArg, Path.Combine(dataDir, SDAHymns.Core.Data.UserDatabase.FileName), overwrite: true);
    File.Copy(SDAHymns.Core.Data.UserDatabase.Prepare(Paths.ShippedDatabase(), dataDir), scratchDb, overwrite: true);
    Directory.Delete(dataDir, recursive: true);
}
else
{
    File.Copy(Paths.ShippedDatabase(), scratchDb, overwrite: true);
}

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
        "pages" => new PagesRenderer(provider, options.Out).Run(),
        _ => 1,
    };
}
finally
{
    Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
    File.Delete(scratchDb);
}

internal sealed record Options(string Command, string Category, int Number, string Out, string? Profile, int Width, int Height, int Presses, bool FourByThree, string SizeMode = "", bool Check = false, string Format = "")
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
            Value("--aspect") == "4:3", Value("--size-mode") ?? "", args.Contains("--check"), Value("--format") ?? "");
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

        // --size-mode hymn|slide (else the profile's own), --check: the screen check drawn on (D20).
        if (options.SizeMode is "hymn" or "slide" or "balanced")
        {
            SDAHymns.Desktop.Rendering.TextSize.Set(options.SizeMode, 0);
        }

        SDAHymns.Desktop.Services.DisplayHost.ScreenCheck = options.Check;
        // --format auto|16:9|4:3: the projector format, as ⋯ › Format sets it (D19).
        if (options.Format is { Length: > 0 } format)
        {
            SDAHymns.Desktop.Services.DisplayHost.AspectMode = format;
        }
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
        var probe = display.FindControl<SlideView>("Slide")!;
        void Report()
        {
            // One line per slide: its font size and how much of the safe area its text takes.
            var safe = probe.SafeMargins;
            var (w, h) = (probe.Canvas.Width - safe.Left - safe.Right, probe.Canvas.Height - safe.Top - safe.Bottom);
            if (probe.TextOnShow() is { } t)
            {
                Console.WriteLine($"slide {index:D2}: {probe.LyricsFontSize:0} px, {t.Lines} lines, text {t.Bounds.Width * 100 / w:0}% x {t.Bounds.Height * 100 / h:0}% of the safe area");
            }
        }

        var ok = Capture(display, $"{options.Category}-{options.Number:D3}-{index:D2}");
        Report();
        // Stop on the end slide: Next there closes the display (docs/DECISIONS.md D3).
        while (!presentation.IsOnEndingSlide && presentation.NextVerseCommand.CanExecute(null) && index < 60)
        {
            presentation.NextVerseCommand.Execute(null);
            index++;
            ok &= Capture(display, $"{options.Category}-{options.Number:D3}-{index:D2}");
            Report();
        }

        var slide = display.FindControl<SlideView>("Slide");
        var active = presentation.ActiveProfile;
        Console.WriteLine($"{index + 1} slides -> {options.Out}  (lyrics {slide?.LyricsFontSize:0}px, profile '{active?.Name}' #{active?.Id}, margins {active?.MarginLeft}/{active?.MarginTop}/{active?.MarginRight}/{active?.MarginBottom}, number above title {active?.TitleNumberSeparateLine})");
        return ok ? 0 : 2;
    }

    /// <summary>
    /// The remote in the states the design draws (design repo exports/remote-*.png), driven
    /// through its view model the way the keys and buttons drive it.
    /// </summary>
    public int Remote()
    {
        Presentation();
        var vm = provider.GetRequiredService<RemoteWidgetViewModel>();
        vm.SearchDelay = TimeSpan.Zero;
        var remote = new RemoteWidget { DataContext = vm };
        remote.SetServiceProvider(provider);
        remote.Show();
        WaitFor(() => vm.Books.Count > 0);
        var host = (DisplayHost)provider.GetRequiredService<IDisplayHost>();

        var ok = Capture(remote, "remote-01-idle");

        Type(vm, "999");
        WaitFor(() => vm.IsNotFound);
        ok &= Capture(remote, "remote-03-not-found");

        Type(vm, options.Number.ToString());
        WaitFor(() => vm.HasMatch);
        ok &= Capture(remote, "remote-02-typed");
        Console.WriteLine($"typed {options.Number}: '{vm.HelperText}' {vm.HelperMeta}");

        Wait(vm.ShowCommand.ExecuteAsync(null));
        ok &= Capture(remote, "remote-04-live-title");
        ok &= host.Window is { } d1 && Capture(d1, "display-04-title");

        vm.NextCommand.Execute(null);
        ok &= Capture(remote, "remote-05-stanza1");
        Console.WriteLine($"next: {vm.LiveLine} | {vm.SlideTag} | {vm.NowText} | next: {vm.NextText}");

        vm.ToggleCardCommand.Execute(null);
        ok &= Capture(remote, "remote-06-card-off");
        vm.ToggleCardCommand.Execute(null);

        vm.ToggleBlankCommand.Execute(null);
        ok &= Capture(remote, "remote-07-blank");
        ok &= host.Window is { } d2 && Capture(d2, "display-07-blank");
        vm.ToggleBlankCommand.Execute(null);

        for (var i = 0; i < 60 && !vm.IsAtEnd && vm.NextCommand.CanExecute(null); i++)
        {
            vm.NextCommand.Execute(null);
        }

        ok &= Capture(remote, "remote-08-end");
        ok &= host.Window is { } d3 && Capture(d3, "display-08-end");

        Type(vm, "cântați");
        WaitFor(() => vm.Results.Count > 0);
        ok &= Capture(remote, "remote-09-search");
        Console.WriteLine($"search: {vm.HelperText}");
        Type(vm, "");

        vm.SetCollapsed(true);
        ok &= Capture(remote, "remote-10-bar");
        Type(vm, "471");
        WaitFor(() => vm.HasMatch);
        ok &= Capture(remote, "remote-11-bar-typing");
        Type(vm, "");
        vm.SetCollapsed(false);

        vm.ToggleNumberPadCommand.Execute(null);
        Type(vm, "463");
        WaitFor(() => vm.HasMatch);
        ok &= Capture(remote, "remote-12-compact");
        Wait(vm.ShowCommand.ExecuteAsync(null));
        vm.ToggleNumberPadCommand.Execute(null);
        for (var i = 0; i < 3; i++)
        {
            vm.NextCommand.Execute(null);
        }

        ok &= Capture(remote, "remote-14-463-third-press");
        Console.WriteLine($"463 after 3 presses: {vm.LiveLine} | {vm.SlideTag} | {vm.NowText} | next: {vm.NextText}");

        vm.Book = vm.Books.First(b => b.Slug == "tineret");
        Type(vm, "5");
        WaitFor(() => vm.HasMatch || vm.IsNotFound);
        ok &= Capture(remote, "remote-13-tineret");
        Type(vm, "");

        vm.CloseDisplayCommand.Execute(null);
        Settle();
        ok &= Capture(remote, "remote-15-closed");

        // The queue (D7): add without touching the screen, the strip, the list, the end slide that
        // names the next hymn, the press that shows it.
        vm.Book = vm.Books.First(b => b.Slug == "crestine");
        Type(vm, "24");
        WaitFor(() => vm.HasMatch);
        Wait(vm.ShowCommand.ExecuteAsync(null));
        foreach (var number in new[] { "471", "583" })
        {
            Type(vm, number);
            WaitFor(() => vm.HasMatch);
            Wait(vm.AddToQueueCommand.ExecuteAsync(null));
        }

        ok &= Capture(remote, "remote-16-queue-in-use");
        vm.ToggleQueueCommand.Execute(null);
        ok &= Capture(remote, "remote-17-queue-open");
        vm.ToggleQueueCommand.Execute(null);

        vm.Queue.AutoContinue = true;   // off by default (D13); on, the end slide names the next hymn
        for (var i = 0; i < 60 && !vm.IsAtEnd; i++)
        {
            vm.NextCommand.Execute(null);
        }

        ok &= Capture(remote, "remote-18-end-names-next");
        ok &= host.Window is { } d4 && Capture(d4, "display-18-end-names-next");
        vm.NextCommand.Execute(null);
        WaitFor(() => vm.Presentation.CurrentHymn?.Number == 471);
        ok &= Capture(remote, "remote-19-next-hymn-title");
        Console.WriteLine($"after the end slide: {vm.LiveLine} | back: {vm.PreviousTooltip}");

        vm.ToggleAutoContinueCommand.Execute(null);
        for (var i = 0; i < 60 && !vm.IsAtEnd; i++)
        {
            vm.NextCommand.Execute(null);
        }

        ok &= Capture(remote, "remote-20-end-offers-next");

        // The drawers: the ⋯ menu, the book picker (an overlay); the queue without the pad (the side panel).
        vm.ToggleMenuCommand.Execute(null);
        ok &= Capture(remote, "remote-21-menu");
        vm.ToggleMenuCommand.Execute(null);
        vm.ToggleBookPickerCommand.Execute(null);
        ok &= Capture(remote, "remote-22-book-picker");
        vm.SelectBookCommand.Execute(vm.Books.First(b => b.Slug == "exploratori"));
        Type(vm, "12");
        ok &= Capture(remote, "remote-23-book-picked");
        vm.SelectBookCommand.Execute(vm.Books.First(b => b.Slug == "crestine"));
        Type(vm, "");
        vm.ToggleNumberPadCommand.Execute(null);
        ok &= Capture(remote, "remote-24-compact");
        vm.ToggleQueueCommand.Execute(null);
        ok &= Capture(remote, "remote-26-compact-queue-side");
        vm.ToggleQueueCommand.Execute(null);
        vm.ToggleNumberPadCommand.Execute(null);
        vm.ToggleQueueCommand.Execute(null);
        ok &= Capture(remote, "remote-27-queue-in-pad-place");
        vm.ToggleQueueCommand.Execute(null);

        // The compact remote (D33): its two slots, then one plain field (D36).
        vm.IsCompact = true;
        ok &= Capture(remote, "remote-28-slots");
        vm.SetCompactSingle(true);
        Type(vm, "");
        ok &= Capture(remote, "remote-29-single-field");
        Type(vm, "24");
        ok &= Capture(remote, "remote-30-single-field-typed");
        Type(vm, "isus");
        ok &= Capture(remote, "remote-31-single-field-search");
        Type(vm, "");
        vm.ToggleMenuCommand.Execute(null);
        ok &= Capture(remote, "remote-32-compact-menu");
        return ok ? 0 : 2;
    }

    private static void Type(RemoteWidgetViewModel vm, string text)
    {
        vm.Input = text;
        Settle();
    }

    /// <summary>The main window (design repo exports/main-*.png): the library, search, a preview, live, settings.</summary>
    public int Windows()
    {
        Presentation();
        var shell = provider.GetRequiredService<AppShellViewModel>();
        shell.SearchDelay = TimeSpan.Zero;
        var window = new AppWindow { DataContext = shell, Width = 1280, Height = 800 };
        window.SetServiceProvider(provider);
        window.Show();
        WaitFor(() => shell.Hymns.Count > 0);
        var ok = Capture(window, "main-01-library");

        var row = shell.Hymns.First(h => h.Number == options.Number);
        Wait(shell.SelectCommand.ExecuteAsync(row));
        ok &= Capture(window, "main-02-preview");

        Wait(shell.ShowOnScreenCommand.ExecuteAsync(null));
        shell.Live.NextVerse();
        Settle();
        ok &= Capture(window, "main-03-live");

        shell.Query = "brațul";
        WaitFor(() => shell.Results.Count > 0);
        var hit = shell.Results.OfType<ResultRow>().First(r => r.IsLyrics);
        Wait(shell.SelectResultCommand.ExecuteAsync(hit));
        ok &= Capture(window, "main-04-search-preview");
        Console.WriteLine($"search: {shell.ResultCountText}; staged {shell.StageHymn?.Number} at {shell.StageSlideName}");

        shell.Query = "";
        shell.Queue.Add(shell.StageHymn!);
        var second = Wait2(provider.GetRequiredService<IHymnDisplayService>().GetHymnByNumberAsync(471, "crestine"));
        shell.Queue.Add(second!);
        shell.ShowQueueViewCommand.Execute(null);
        WaitFor(() => shell.Queue.PlanId is not null);
        Wait(shell.ClearQueueCommand.ExecuteAsync(null));        // the first queue goes to ISTORIC
        shell.Queue.Add(shell.StageHymn!);
        WaitFor(() => shell.HasHistory);
        ok &= Capture(window, "main-05-queue");

        shell.ToggleSidebarCommand.Execute(null);
        ok &= Capture(window, "main-05b-sidebar-rail");
        shell.ToggleListCommand.Execute(null);
        ok &= Capture(window, "main-05c-list-folded");
        shell.ToggleListCommand.Execute(null);
        shell.ToggleSidebarCommand.Execute(null);

        shell.ShowSettingsCommand.Execute(null);
        var settings = provider.GetRequiredService<SettingsViewModel>();
        WaitFor(() => settings.Styles.Count > 0);
        ok &= Capture(window, "main-06-settings");
        settings.SetLanguageCommand.Execute("en");
        ok &= Capture(window, "main-07-settings-english");
        shell.ShowLibraryCommand.Execute(null);
        ok &= Capture(window, "main-08-library-english");
        settings.SetLanguageCommand.Execute("ro");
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

    /// <summary>Runs the UI loop and enough frames for the 180 ms drawers and transitions to finish.</summary>
    private static void Settle()
    {
        for (var i = 0; i < 24; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    private static T Wait2<T>(Task<T> task)
    {
        Wait(task);
        return task.Result;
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
