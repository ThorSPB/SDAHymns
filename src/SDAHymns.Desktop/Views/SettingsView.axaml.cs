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
            vm.PropertyChanged -= OnPageChanged;
            vm.PropertyChanged += OnPageChanged;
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

    /// <summary>Profiles, shortcuts, audio: their own views, hosted here.</summary>
    private void OnPageChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsViewModel.Page) && sender is SettingsViewModel vm && Services is { } services)
        {
            PageHost.Content = vm.IsHostedPage ? Settings.SettingsPages.Create(vm.Page, services) ?? LegacyButton(vm.Page) : null;
        }
    }

    /// <summary>Until a page is redrawn, a button opens its old window.</summary>
    private Control LegacyButton(string page)
    {
        var button = new Button { Content = page, Classes = { "secondary" }, Height = 36, Padding = new Avalonia.Thickness(12, 0) };
        button.Click += (_, e) =>
        {
            switch (page)
            {
                case "profiles": OpenProfiles(); break;
                case "shortcuts": Shortcuts_Click(this, e); break;
                default: Audio_Click(this, e); break;
            }
        };
        return button;
    }

    private IServiceProvider? Services => (TopLevel.GetTopLevel(this) as AppWindow)?.Services;

    private Window? Owner => TopLevel.GetTopLevel(this) as Window;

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
