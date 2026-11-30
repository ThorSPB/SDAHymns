namespace SDAHymns.Desktop.Services;

/// <summary>
/// The projector window, as the remote and the main window see it: open it, close it, know
/// whether it is up. One host per app, so both windows drive the same screen.
/// </summary>
public interface IDisplayHost
{
    bool IsOpen { get; }

    /// <summary>Opens the display (full screen, on the second monitor when there is one).</summary>
    void Open();

    void Close();

    event Action? IsOpenChanged;
}
