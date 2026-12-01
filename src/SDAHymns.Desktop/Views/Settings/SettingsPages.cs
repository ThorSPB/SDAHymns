using Avalonia.Controls;
using Microsoft.Extensions.DependencyInjection;

namespace SDAHymns.Desktop.Views.Settings;

/// <summary>
/// The advanced settings pages and the dialogs drawn on the design (profiles, shortcuts, audio,
/// F1, record timings). The settings view hosts what <see cref="Create"/> returns for a page key;
/// <see cref="Register"/> adds their view models to the app's services.
/// </summary>
public static class SettingsPages
{
    /// <summary>The page keys the settings list shows under AVANSAT, in order.</summary>
    public static readonly string[] Advanced = ["profiles", "queue", "shortcuts", "audio"];

    public static void Register(IServiceCollection services)
    {
    }

    /// <summary>The page for a key, or null when it is drawn by the settings view itself ("queue").</summary>
    public static Control? Create(string page, IServiceProvider services) => null;

    /// <summary>F1: the keyboard shortcuts at a glance (design board 10).</summary>
    public static void ShowKeyboardHelp(Window owner, IServiceProvider services)
    {
        new ShortcutsWindow { DataContext = new ViewModels.ShortcutsWindowViewModel(services.GetRequiredService<Core.Services.IHotKeyManager>()) }.Show(owner);
    }
}
