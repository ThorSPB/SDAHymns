using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using SDAHymns.Desktop.Localization;
using SDAHymns.Desktop.ViewModels.Settings;

namespace SDAHymns.Desktop.Views.Settings;

/// <summary>Setări › Audio; the folder pickers live here, the rest in the view model.</summary>
public partial class AudioPage : UserControl
{
    public AudioPage()
    {
        InitializeComponent();
        AttachedToVisualTree += async (_, _) =>
        {
            if (DataContext is AudioSettingsViewModel vm)
            {
                await vm.InitializeAsync();
                await vm.RefreshLibraryAsync();
            }
        };
    }

    private AudioSettingsViewModel? ViewModel => DataContext as AudioSettingsViewModel;

    private async Task<string?> PickFolderAsync(string titleKey)
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { CanPickFolder: true } storage)
        {
            return null;
        }

        var start = ViewModel is { LibraryPath: { Length: > 0 } path } && Directory.Exists(path)
            ? await storage.TryGetFolderFromPathAsync(path)
            : null;
        var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = Strings.Get(titleKey),
            AllowMultiple = false,
            SuggestedStartLocation = start,
        });
        return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
    }

    private async void Browse_Click(object? sender, RoutedEventArgs e)
    {
        if (await PickFolderAsync("settings.audio.browseTitle") is { } path && ViewModel is { } vm)
        {
            await vm.UseFolderAsync(path);
        }
    }

    private async void Move_Click(object? sender, RoutedEventArgs e)
    {
        if (await PickFolderAsync("settings.audio.moveTitle") is { } path && ViewModel is { } vm)
        {
            await vm.MoveToAsync(path);
        }
    }
}
