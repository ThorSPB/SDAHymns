using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Data.Core;
using Avalonia.Data.Core.Plugins;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SDAHymns.Core.Data;
using SDAHymns.Core.Services;
using SDAHymns.Desktop.Services;
using SDAHymns.Desktop.ViewModels;
using SDAHymns.Desktop.Views;
using Velopack;

namespace SDAHymns.Desktop;

public partial class App : Application
{
    private ServiceProvider? _serviceProvider;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    /// <summary>
    /// Every service and view model the app runs with. Shared with the headless renderer
    /// (tools/SDAHymns.Render) so its screenshots come from the same wiring as the app.
    /// </summary>
    public static void ConfigureServices(IServiceCollection services, string dbPath)
    {
        // Transient contexts and data services: the remote and the presentation each hold their
        // own, so one window's query never runs on a context another window is using (EF Core
        // refuses a second operation on a busy context).
        services.AddDbContext<HymnsContext>(options =>
        {
            options.UseSqlite($"Data Source={dbPath}");
        }, ServiceLifetime.Transient);

        services.Configure<SDAHymns.Core.Services.UpdateOptions>(options =>
        {
            options.GitHubRepoUrl = "https://github.com/ThorSPB/SDAHymns";
        });

        services.AddTransient<IHymnDisplayService, HymnDisplayService>();
        services.AddTransient<ISearchService, SearchService>();
        services.AddTransient<IDisplayProfileService, DisplayProfileService>();
        services.AddSingleton<IUpdateService, UpdateService>();
        services.AddSingleton<IHotKeyManager, HotKeyManager>();
        services.AddSingleton<IAudioPlayerService, AudioPlayerService>();
        services.AddTransient<ISettingsService, SettingsService>();
        services.AddScoped<IAudioLibraryService, AudioLibraryService>();
        services.AddScoped<IAudioDownloadService, AudioDownloadService>();
        services.AddSingleton<HttpClient>();  // For AudioDownloadService

        // One show: the remote, the main window and the display window share this presentation.
        services.AddSingleton<MainWindowViewModel>();
        services.AddSingleton<UsageLog>();
        services.AddSingleton<PlayHistory>();
        services.AddSingleton<SDAHymns.Desktop.Services.IDisplayHost, SDAHymns.Desktop.Services.DisplayHost>();
        services.AddTransient<IQueueStore, QueueStore>();
        services.AddSingleton<ShowQueue>();
        services.AddSingleton<RemoteWidgetViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<AppShellViewModel>();
        services.AddSingleton<UpdateNotice>();
        if (SDAHymns.Core.Setup.StartWithComputer.For(Environment.ProcessPath) is { } start)
        {
            services.AddSingleton(start);
        }

        services.AddSingleton<UpdateBeacon>();
        SDAHymns.Desktop.Views.Settings.SettingsPages.Register(services);
    }

    private static AppWindow? _appWindow;

    /// <summary>The single-instance key this app holds (set by Program; null in tools and tests).</summary>
    public static string? InstanceKey { get; set; }

    /// <summary>The main window: one per app; asking again brings it forward.</summary>
    public static AppWindow OpenAppWindow(IServiceProvider services)
    {
        if (_appWindow is { } open)
        {
            if (open.WindowState == Avalonia.Controls.WindowState.Minimized)
            {
                open.WindowState = Avalonia.Controls.WindowState.Normal;
            }

            open.Activate();
            return open;
        }

        var window = new AppWindow { DataContext = services.GetRequiredService<AppShellViewModel>() };
        window.SetServiceProvider(services);
        window.Closed += (_, _) =>
        {
            _appWindow = null;
            QuitIfNothingOpen(services);
        };
        _appWindow = window;
        window.Show();
        return window;
    }

    private static RemoteWidget? _remote;

    /// <summary>The main window is open (the remote's × then only hides the remote).</summary>
    public static bool HasAppWindow => _appWindow is not null;

    /// <summary>
    /// The remote, made once and shown again whenever asked: at every start, from the main window's
    /// title bar or Ctrl M, and by a second start of the app (D16).
    /// </summary>
    /// <summary>The main window's remote button: hides the remote when it is on screen, else opens it.</summary>
    public static void ToggleRemote(IServiceProvider services)
    {
        if (_remote is { IsVisible: true } remote)
        {
            remote.Close();   // with the main window open, closing only hides it (D16)
            return;
        }

        OpenRemote(services);
    }

    /// <summary>The remote came on screen (true) or left it.</summary>
    public static event Action<bool>? RemoteShownChanged;

    internal static void RaiseRemoteShown(bool shown) => RemoteShownChanged?.Invoke(shown);

    public static bool RemoteShown => _remote is { IsVisible: true };

    public static RemoteWidget OpenRemote(IServiceProvider services, bool show = true)
    {
        if (_remote is null)
        {
            _remote = new RemoteWidget { DataContext = services.GetRequiredService<RemoteWidgetViewModel>() };
            _remote.SetServiceProvider(services);
            _remote.Closed += (_, _) =>
            {
                _remote = null;
                QuitIfNothingOpen(services);
            };
        }

        if (show)
        {
            if (_remote.WindowState == Avalonia.Controls.WindowState.Minimized)
            {
                _remote.WindowState = Avalonia.Controls.WindowState.Normal;
            }

            _remote.Show();
            _remote.Activate();
        }

        return _remote;
    }

    /// <summary>
    /// Start (D17): when the Pi's beacon says (within 1.2 s) that a newer version exists, the update
    /// window shows instead of the remote, downloads it and restarts into it, with a way to start
    /// without it. Otherwise the remote (and the main window with --advanced) opens at once. Then the
    /// app keeps the beacon's stream open, so a release made while it runs shows in the header.
    /// </summary>
    private static async Task StartAsync(IServiceProvider services, bool advanced)
    {
        var notice = services.GetRequiredService<UpdateNotice>();
        var beacon = services.GetRequiredService<UpdateBeacon>();
        notice.Cover = async (from, to) =>
            await Services.UpdateCover.ShowAsync(from, to, await services.GetRequiredService<ISettingsService>().LoadRemoteWidgetSettingsAsync());
        notice.PrepareCover = to => _ = Services.UpdateCover.PrepareAsync(to);
        void Open()
        {
            OpenRemote(services);
            if (advanced)
            {
                OpenAppWindow(services);
            }
        }

        UpdateWindow? window = null;
        try
        {
            if (notice.CurrentVersion is { } current
                && await beacon.LatestAsync(TimeSpan.FromMilliseconds(1200)) is { } latest
                && UpdateBeacon.IsNewer(latest, current))
            {
                window = new UpdateWindow { DataContext = notice };
                window.Place(await services.GetRequiredService<ISettingsService>().LoadRemoteWidgetSettingsAsync());
                window.StartWithout += Open;
                window.Opened += (_, _) => Services.UpdateCover.Done();
                window.Show();
                if (!await notice.UpdateNowAsync(latest))
                {
                    // GitHub has nothing yet (the beacon ran ahead) or did not answer: start as usual
                    // (UpdateNowAsync has dropped the restart, so a later download only shows the chip).
                    window.CloseQuietly();
                    Open();
                }
            }
            else
            {
                Open();
                _ = notice.CheckAsync();
            }
        }
        catch (Exception ex)
        {
            ErrorLog.Write("start", ex);
            notice.DoNotRestart();
            window?.CloseQuietly();
            Open();
        }

        if (notice.CurrentVersion is not null)
        {
            _ = Task.Delay(TimeSpan.FromSeconds(20)).ContinueWith(_ => Services.UpdateCover.CleanUp(), TaskScheduler.Default);

            // Only an installed app: a copy run from a build must not take the installed one's place at sign-in.
            _ = Task.Run(() =>
            {
                try
                {
                    services.GetService<SDAHymns.Core.Setup.StartWithComputer>()?.Refresh();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                {
                    ErrorLog.Write("start with the computer", ex);
                }
            });
            _ = beacon.ListenAsync(v => Dispatcher.UIThread.Post(() => notice.Heard(v)), CancellationToken.None);
        }
    }

    /// <summary>
    /// Each window closes by itself; the app ends when neither the remote nor the main window is left
    /// (the projector closes with it). ⋯ › Ieșire and Ctrl Q end it at once (D16).
    /// </summary>
    public static void QuitIfNothingOpen(IServiceProvider services)
    {
        if (_remote is { IsVisible: true } || _appWindow is not null
            || (Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Windows.OfType<UpdateWindow>().Any() == true)
        {
            return;
        }

        services.GetService<IDisplayHost>()?.Close();
        if (Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.Shutdown();
        }
    }

    /// <summary>
    /// The user's copy in their data folder, brought up to date with the shipped hymns (D11). If
    /// that fails the app still starts, on the shipped file - showing hymns matters more than
    /// keeping settings.
    /// </summary>
    private static string DatabasePath()
    {
        var shipped = Path.Combine(AppContext.BaseDirectory, "Resources", "hymns.db");
        try
        {
            return UserDatabase.Prepare(shipped, UserDatabase.DefaultDirectory(), what => ErrorLog.Write("database", new InvalidDataException(what)));
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.WriteLine($"SDAHymns: the user database could not be prepared, running on the shipped one: {ex}");
            return shipped;
        }
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime cover && Services.UpdateCover.IsCover(cover.Args ?? []))
        {
            Services.UpdateCover.Open(cover, cover.Args ?? []);
            base.OnFrameworkInitializationCompleted();
            return;
        }

        // Romanian unless the user chose otherwise (docs/DECISIONS.md D4). The choice will be
        // read from settings once the settings screen offers it.
        SDAHymns.Desktop.Localization.Strings.Use(Environment.GetEnvironmentVariable("SDAHYMNS_LANGUAGE"));

        // Velopack is set up in Program.Main (before the single-instance check); the headless renderer
        // and other tools start the app without Main, and the update service still needs it.
        if (!Program.VelopackStarted)
        {
            VelopackApp.Build().SetAutoApplyOnStartup(false).Run();
        }

        // The show must go on: an error in a click or an animation is written down and the app keeps
        // running, instead of closing the projector in the middle of a service (D15).
        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            ErrorLog.Write("UI", e.Exception);
            e.Handled = true;
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            ErrorLog.Write("task", e.Exception);
            e.SetObserved();
        };

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // Avoid duplicate validations from both Avalonia and the CommunityToolkit.
            // More info: https://docs.avaloniaui.net/docs/guides/development-guides/data-validation#manage-validationplugins
            DisableAvaloniaDataAnnotationValidation();

            // Setup Dependency Injection
            var services = new ServiceCollection();
            ConfigureServices(services, DatabasePath());
            _serviceProvider = services.BuildServiceProvider();

            // What is projected goes into the history (D21).
            _serviceProvider.GetRequiredService<MainWindowViewModel>().UsageLog = _serviceProvider.GetRequiredService<UsageLog>();

            // Istoric reads it back, grouped by service, a year of it (D31); the view models get it injected.
            _ = Task.Run(_serviceProvider.GetRequiredService<PlayHistory>().PruneAsync);

            // The language and the projector come from the user's preferences (D4, D11).
            var services0 = _serviceProvider;
            var prefs = Task.Run(() => services0.GetRequiredService<ISettingsService>().LoadRemoteWidgetSettingsAsync()).GetAwaiter().GetResult();
            SDAHymns.Desktop.Localization.Strings.Use(Environment.GetEnvironmentVariable("SDAHYMNS_LANGUAGE") ?? prefs.Language);

            // The update channel (D22): the install's own, unless a switch chosen in Setări › Despre is
            // still on its way (see RemoteWidgetSettings.ResolveUpdateChannel).
            var updates = services0.GetRequiredService<IUpdateService>();
            var (ask, keep) = prefs.ResolveUpdateChannel(updates.Channel, updates.CurrentVersion);
            if (ask is not null)
            {
                updates.UseChannel(ask);
            }

            if (!keep && prefs.UpdateChannel is not null)
            {
                prefs.UpdateChannel = prefs.UpdateChannelChosenAt = null;
                Task.Run(() => services0.GetRequiredService<ISettingsService>().SaveRemoteWidgetSettingsAsync(prefs)).GetAwaiter().GetResult();
            }

            services0.GetRequiredService<UpdateBeacon>().Channel = updates.Channel;

            // Where the time of each press goes, kept on the machine for a delay felt in a service (D27).
            if (services0.GetRequiredService<IDisplayHost>() is DisplayHost host)
            {
                PressLog.Start(services0.GetRequiredService<MainWindowViewModel>(), host, $"{updates.CurrentVersion ?? "dev"} ({updates.Channel})");
            }

            // The remote always; with --advanced the main window too, in front (D16). Each window
            // closes by itself; the app ends when none is left (QuitIfNothingOpen).
            desktop.ShutdownMode = Avalonia.Controls.ShutdownMode.OnExplicitShutdown;

            // A downloaded update installs as the app closes (D12), handed to Velopack only now (D18).
            var exiting = _serviceProvider;
            desktop.Exit += (_, _) => exiting.GetService<UpdateNotice>()?.InstallOnExit();
            var args = Environment.GetCommandLineArgs();
            var started = _serviceProvider;
            Dispatcher.UIThread.Post(() => _ = StartAsync(started, args.Contains("--advanced")));

            // F1's "Schimbă scurtăturile": the main window, on the shortcuts page.
            var provider = _serviceProvider;
            SDAHymns.Desktop.Views.Settings.SettingsPages.ShortcutsPageRequested += _ =>
            {
                OpenAppWindow(provider);
                var shell = provider.GetRequiredService<AppShellViewModel>();
                if (!shell.IsSettings)
                {
                    shell.ShowSettingsCommand.Execute(null);
                }

                provider.GetRequiredService<SettingsViewModel>().ShowPageCommand.Execute("shortcuts");
            };


            // Started again while running: the running app comes forward with what that start
            // would have opened - the remote, or the main window with --advanced (D15).
            if (InstanceKey is { } key)
            {
                _ = Services.SingleInstance.Listen(key, args => Dispatcher.UIThread.Post(() => BringForward(desktop, provider, args)));
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static void BringForward(IClassicDesktopStyleApplicationLifetime desktop, IServiceProvider services, string[] args)
    {
        OpenRemote(services);
        if (args.Contains("--advanced"))
        {
            OpenAppWindow(services);
        }
    }

    private void DisableAvaloniaDataAnnotationValidation()
    {
        // Get an array of plugins to remove
        var dataValidationPluginsToRemove =
            BindingPlugins.DataValidators.OfType<DataAnnotationsValidationPlugin>().ToArray();

        // remove each entry found
        foreach (var plugin in dataValidationPluginsToRemove)
        {
            BindingPlugins.DataValidators.Remove(plugin);
        }
    }
}
