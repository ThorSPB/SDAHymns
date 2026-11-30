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
        services.AddSingleton<SDAHymns.Desktop.Services.IDisplayHost, SDAHymns.Desktop.Services.DisplayHost>();
        services.AddTransient<IQueueStore, QueueStore>();
        services.AddSingleton<ShowQueue>();
        services.AddTransient<SettingsWindowViewModel>();
        services.AddTransient<RemoteWidgetViewModel>();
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
            return UserDatabase.Prepare(shipped, UserDatabase.DefaultDirectory());
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.WriteLine($"SDAHymns: the user database could not be prepared, running on the shipped one: {ex}");
            return shipped;
        }
    }

    public override void OnFrameworkInitializationCompleted()
    {
        // Velopack startup hook - MUST be called first
        VelopackApp.Build().Run();

        // Romanian unless the user chose otherwise (docs/DECISIONS.md D4). The choice will be
        // read from settings once the settings screen offers it.
        SDAHymns.Desktop.Localization.Strings.Use(Environment.GetEnvironmentVariable("SDAHYMNS_LANGUAGE"));

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // Avoid duplicate validations from both Avalonia and the CommunityToolkit.
            // More info: https://docs.avaloniaui.net/docs/guides/development-guides/data-validation#manage-validationplugins
            DisableAvaloniaDataAnnotationValidation();

            // Setup Dependency Injection
            var services = new ServiceCollection();
            ConfigureServices(services, DatabasePath());
            _serviceProvider = services.BuildServiceProvider();

            // Check launch mode - default to RemoteWidget
            var args = Environment.GetCommandLineArgs();
            bool advancedMode = args.Contains("--advanced");

            if (advancedMode)
            {
                // Launch full MainWindow in advanced mode
                var hotKeyManager = _serviceProvider.GetRequiredService<IHotKeyManager>();
                var mainWindow = new MainWindow(hotKeyManager)
                {
                    DataContext = _serviceProvider.GetRequiredService<MainWindowViewModel>()
                };

                // Provide service provider to main window for creating child windows
                mainWindow.SetServiceProvider(_serviceProvider);

                desktop.MainWindow = mainWindow;
            }
            else
            {
                // Launch compact RemoteWidget (default)
                var remoteWidget = new RemoteWidget
                {
                    DataContext = _serviceProvider.GetRequiredService<RemoteWidgetViewModel>()
                };

                // Provide service provider for creating child windows
                remoteWidget.SetServiceProvider(_serviceProvider);

                desktop.MainWindow = remoteWidget;
            }

            var mainWin = desktop.MainWindow;

            // Check for updates in background (non-blocking)
            Task.Run(async () =>
            {
                // Create a proper DI scope for the background task
                await using var scope = _serviceProvider.CreateAsyncScope();
                var logger = scope.ServiceProvider.GetService<ILogger<App>>();

                try
                {
                    var updateService = scope.ServiceProvider.GetRequiredService<IUpdateService>();
                    var updateInfo = await updateService.CheckForUpdatesAsync();

                    if (updateInfo != null)
                    {
                        // Dispatch to UI thread to show notification
                        await Dispatcher.UIThread.InvokeAsync(() =>
                        {
                            // Handle both RemoteWidget (default) and MainWindow (advanced mode)
                            if (mainWin.DataContext is MainWindowViewModel mainViewModel)
                            {
                                mainViewModel.ShowUpdateNotification(updateInfo);
                            }
                            else if (mainWin is RemoteWidget && mainWin.DataContext is RemoteWidgetViewModel)
                            {
                                // For RemoteWidget, show a simple status message
                                // (full update UI would be in MainWindow)
                                // TODO: Add update notification to RemoteWidget status bar
                                // For now, we'll just log it - user can see updates in advanced mode
                                logger?.LogInformation("Update available: {Version}", updateInfo.TargetFullRelease.Version);
                            }
                        });
                    }
                }
                catch (Exception ex)
                {
                    // Log the error but don't crash the app
                    logger?.LogWarning(ex, "Background update check failed during app startup");
                }
            });
        }

        base.OnFrameworkInitializationCompleted();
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
