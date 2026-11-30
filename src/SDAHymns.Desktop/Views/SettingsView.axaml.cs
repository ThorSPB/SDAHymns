using Avalonia.Controls;
using Avalonia.Interactivity;
using Microsoft.Extensions.DependencyInjection;
using SDAHymns.Core.Services;
using SDAHymns.Desktop.ViewModels;

namespace SDAHymns.Desktop.Views;

/// <summary>The settings page; the advanced pages not redrawn yet open their existing windows.</summary>
public partial class SettingsView : UserControl
{
    public SettingsView()
    {
        InitializeComponent();
        AttachedToVisualTree += async (_, _) =>
        {
            if (DataContext is not SettingsViewModel vm)
            {
                return;
            }

            vm.EditProfilesRequested -= OpenProfiles;
            vm.EditProfilesRequested += OpenProfiles;
            await vm.InitializeAsync();
            if (TopLevel.GetTopLevel(this) is Window window)
            {
                vm.SetScreens(window.Screens.All.Select((s, i) => new ProjectorChoice(
                    $"{s.Bounds.X},{s.Bounds.Y},{s.Bounds.Width},{s.Bounds.Height}",
                    $"{i + 1} · {s.DisplayName ?? "Display"} · {s.Bounds.Width} × {s.Bounds.Height}{(s.IsPrimary ? " ★" : "")}",
                    s.Bounds.Width / (double)Math.Max(1, s.Bounds.Height))));
            }
        };
    }

    private IServiceProvider? Services => (TopLevel.GetTopLevel(this) as AppWindow)?.Services;

    private Window? Owner => TopLevel.GetTopLevel(this) as Window;

    private void Profiles_Click(object? sender, RoutedEventArgs e) => OpenProfiles();

    private async void OpenProfiles()
    {
        if (Services?.GetService<IDisplayProfileService>() is not { } profiles || Owner is not { } owner)
        {
            return;
        }

        await new ProfileEditorWindow { DataContext = new ProfileEditorViewModel(profiles) }.ShowDialog(owner);
        if (DataContext is SettingsViewModel vm)
        {
            await vm.Live.LoadProfilesCommand.ExecuteAsync(null);
            await vm.InitializeAsync();
        }
    }

    private void Shortcuts_Click(object? sender, RoutedEventArgs e)
    {
        if (Services?.GetService<IHotKeyManager>() is { } keys && Owner is { } owner)
        {
            new ShortcutsWindow { DataContext = new ShortcutsWindowViewModel(keys) }.Show(owner);
        }
    }

    private async void Audio_Click(object? sender, RoutedEventArgs e)
    {
        if (Services?.GetService<SettingsWindowViewModel>() is { } audio && Owner is { } owner)
        {
            await new SettingsWindow { DataContext = audio }.ShowDialog(owner);
        }
    }
}
