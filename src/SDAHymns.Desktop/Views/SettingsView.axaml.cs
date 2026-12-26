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

            // Opened straight onto a page (F1's "Schimbă scurtăturile", Personalizează…): host it now.
            OnPageChanged(vm, new System.ComponentModel.PropertyChangedEventArgs(nameof(SettingsViewModel.Page)));
            vm.LookAtStart();
            await vm.InitializeAsync();
            if (TopLevel.GetTopLevel(this) is Window window)
            {
                vm.SetScreens(window.Screens.All.Select((s, i) => new ProjectorChoice(
                    i + 1, s.DisplayName ?? "", s.Bounds.X, s.Bounds.Y, s.Bounds.Width, s.Bounds.Height, s.IsPrimary)).ToList());
            }
        };
        DetachedFromVisualTree += (_, _) =>
        {
            // The settings live as long as the app: a closed main window must not stay hooked to them,
            // or it is never freed (D25).
            if (DataContext is SettingsViewModel vm)
            {
                vm.EditProfilesRequested -= OpenProfiles;
                vm.PropertyChanged -= OnPageChanged;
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
