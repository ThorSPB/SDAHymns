using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using SDAHymns.Desktop.Localization;

namespace SDAHymns.Setup;

public partial class SetupWindow : Window
{
    public SetupWindow()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is SetupViewModel vm)
            {
                vm.CloseRequested += Close;
            }
        };

        // Enter installs and Esc closes from the start.
        Opened += (_, _) => Install.Focus();

        // Dragged by any part of the frame that does nothing else.
        Frame.PointerPressed += (_, e) =>
        {
            if (!e.Handled && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                BeginMoveDrag(e);
            }
        };
    }

    /// <summary>Not while files are being replaced (Alt+F4 included).</summary>
    protected override void OnClosing(WindowClosingEventArgs e)
    {
        e.Cancel = DataContext is SetupViewModel { CanClose: false };
        base.OnClosing(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
        }

        base.OnKeyDown(e);
    }

    private async void Change_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not SetupViewModel vm)
        {
            return;
        }

        // Beside the app's own folder, not in it: the place it goes in is what is picked.
        var start = Path.GetDirectoryName(vm.Folder) ?? vm.Folder;
        while (!Directory.Exists(start) && Path.GetDirectoryName(start) is { } parent)
        {
            start = parent;
        }

        var options = new FolderPickerOpenOptions
        {
            Title = Strings.Get("setup.pick"),
            SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(start),
        };
        var picked = await FolderDialog.OpenAsync(() => StorageProvider.OpenFolderPickerAsync(options));
        if (picked.Count > 0 && picked[0].TryGetLocalPath() is { } folder)
        {
            vm.Choose(folder);
        }
    }
}
