using Avalonia.Controls;
using Avalonia.Interactivity;
using SDAHymns.Desktop.ViewModels;

namespace SDAHymns.Desktop.Views;

/// <summary>The startup update window (D17): downloads, then the app restarts into the new version.</summary>
public partial class UpdateWindow : Window
{
    private bool _quiet;

    public UpdateWindow() => InitializeComponent();

    /// <summary>"Pornește fără actualizare": open the app now (the update installs on close).</summary>
    public event Action? StartWithout;

    /// <summary>Close without starting anything (the caller decides what opens next).</summary>
    public void CloseQuietly()
    {
        _quiet = true;
        Close();
    }

    private void Skip_Click(object? sender, RoutedEventArgs e)
    {
        (DataContext as UpdateNotice)?.DoNotRestart();
        CloseQuietly();
        StartWithout?.Invoke();
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);

        // Closed some other way (Alt+F4): the app must still open.
        if (!_quiet)
        {
            (DataContext as UpdateNotice)?.DoNotRestart();
            StartWithout?.Invoke();
        }
    }
}
