using Avalonia.Controls;
using SDAHymns.Desktop.ViewModels;

namespace SDAHymns.Desktop.Views;

/// <summary>The settings page; profiles, shortcuts and audio are hosted from Views/Settings.</summary>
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

    /// <summary>Profiles, shortcuts, audio: their own views (Views/Settings), hosted here.</summary>
    private void OnPageChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsViewModel.Page) && sender is SettingsViewModel vm && Services is { } services)
        {
            PageHost.Content = vm.IsHostedPage ? Settings.SettingsPages.Create(vm.Page, services) : null;
        }
    }

    private IServiceProvider? Services => (TopLevel.GetTopLevel(this) as AppWindow)?.Services;

    /// <summary>Personalizează… made a copy of the style: the editor opens on it.</summary>
    private void OpenProfiles()
    {
        if (DataContext is not SettingsViewModel vm || Services is not { } services)
        {
            return;
        }

        if (vm.Live.ActiveProfile is { } copy)
        {
            Settings.SettingsPages.SelectProfileNext(services, copy.Id);
        }

        vm.ShowPageCommand.Execute("profiles");
    }
}
