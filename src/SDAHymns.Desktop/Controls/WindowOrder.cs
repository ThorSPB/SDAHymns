using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;

namespace SDAHymns.Desktop.Controls;

/// <summary>
/// What lies over a projector window, and bringing it back to the front without taking the keyboard (D43). Windows
/// puts a window another program opens or brings forward over ours, and a window of ours opened while another
/// program has the keyboard under all of that program's. Elsewhere nothing is known and nothing is done.
/// </summary>
public static partial class WindowOrder
{
    /// <param name="Ours">A window of this app.</param>
    /// <param name="Topmost">Above every ordinary window ("always on top").</param>
    /// <param name="ClickThrough">A see-through layer clicks pass through (a graphics driver's or a recorder's overlay): hides nothing.</param>
    public readonly record struct Above(IntPtr Handle, PixelRect Bounds, bool Ours, bool Topmost, bool ClickThrough);

    /// <summary>
    /// The window that hides the projector: another program's, over at least half of it. A notification, a tooltip or
    /// the volume over a corner does not count.
    /// </summary>
    /// <param name="above">The windows above it, the nearest first.</param>
    public static Above? CoverOf(PixelRect projector, IEnumerable<Above> above)
    {
        foreach (var window in above)
        {
            var shared = window.Bounds.Intersect(projector);
            if (!window.Ours && !window.ClickThrough && shared.Width > 0 && shared.Height > 0
                && 2L * shared.Width * shared.Height >= (long)projector.Width * projector.Height)
            {
                return window;
            }
        }

        return null;
    }

    /// <summary>What hides this window now (its program and title, for the log); null when nothing does.</summary>
    public static string? Cover(Window window) =>
        Handle(window) is { } hwnd && CoverOf(BoundsOf(hwnd), WindowsAbove(hwnd)) is { } cover ? Who(cover.Handle) : null;

    /// <summary>
    /// Brings the window back in front of the other programs when one of them hides it, and never over this app's own
    /// windows there (the remote on the only screen).
    /// </summary>
    /// <returns>What had hidden it, as <see cref="Cover"/>; null when nothing did.</returns>
    public static string? Uncover(Window window)
    {
        if (Handle(window) is not { } hwnd)
        {
            return null;
        }

        var bounds = BoundsOf(hwnd);
        var above = WindowsAbove(hwnd);
        if (CoverOf(bounds, above) is not { } cover)
        {
            return null;
        }

        // Ours over it: first they come forward, the lowest first so they keep their order, then it goes under that one.
        var ours = above.Where(w => w.Ours && w.Bounds.Intersects(bounds)).ToList();
        foreach (var mine in ours)
        {
            ToFront(mine.Handle, mine.Topmost);
        }

        if (ours.Count > 0)
        {
            Place(hwnd, ours[0].Handle);
        }
        else
        {
            // Under a window that is always on top there is no "in front" but being so too, until the show closes.
            ToFront(hwnd, window.Topmost || cover.Topmost);
        }

        return Who(cover.Handle);
    }

    /// <summary>
    /// In front of every window of its kind. Made topmost and then ordinary again, an ordinary window lands above all
    /// the others, also while another program has the keyboard, when Windows ignores a plain "to the top".
    /// </summary>
    private static void ToFront(IntPtr hwnd, bool topmost)
    {
        Place(hwnd, Topmost);
        if (!topmost)
        {
            Place(hwnd, NotTopmost);
        }
    }

    private static void Place(IntPtr hwnd, IntPtr after) =>
        SetWindowPos(hwnd, after, 0, 0, 0, 0, NoMove | NoSize | NoActivate | NoOwnerZOrder);

    /// <summary>The visible windows above this one, the nearest first.</summary>
    private static List<Above> WindowsAbove(IntPtr hwnd)
    {
        var found = new List<Above>();
        var h = hwnd;

        // The order can change while it is walked: a limit instead of trusting it to end.
        for (var i = 0; i < 2000 && (h = GetWindow(h, Previous)) != IntPtr.Zero; i++)
        {
            if (!IsWindowVisible(h) || IsIconic(h) || (DwmGetWindowAttribute(h, Cloaked, out var cloaked, sizeof(int)) == 0 && cloaked != 0))
            {
                continue;
            }

            var bounds = BoundsOf(h);
            if (bounds.Width < 2 || bounds.Height < 2)
            {
                continue;
            }

            _ = GetWindowThreadProcessId(h, out var process);
            var style = GetWindowLongW(h, ExtendedStyle);
            found.Add(new Above(h, bounds, process == Environment.ProcessId, (style & TopmostStyle) != 0,
                (style & ClickThroughStyle) == ClickThroughStyle));
        }

        return found;
    }

    private static unsafe string Who(IntPtr hwnd)
    {
        _ = GetWindowThreadProcessId(hwnd, out var process);
        var buffer = stackalloc char[128];
        var length = GetWindowTextW(hwnd, buffer, 128);
        string program;
        try
        {
            using var owner = System.Diagnostics.Process.GetProcessById(process);
            program = owner.ProcessName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            program = "?";
        }

        return $"{program} '{new string(buffer, 0, Math.Max(0, length)).Replace('\t', ' ')}'";
    }

    private static PixelRect BoundsOf(IntPtr hwnd) =>
        GetWindowRect(hwnd, out var r) ? new PixelRect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top) : default;

    private static IntPtr? Handle(Window window) =>
        OperatingSystem.IsWindows() && window.TryGetPlatformHandle()?.Handle is { } hwnd && hwnd != IntPtr.Zero ? hwnd : null;

    private static readonly IntPtr Topmost = new(-1);
    private static readonly IntPtr NotTopmost = new(-2);
    private const uint Previous = 3;
    private const int Cloaked = 14;
    private const int ExtendedStyle = -20;
    private const int TopmostStyle = 0x00000008;
    private const int ClickThroughStyle = 0x00080020;   // layered and transparent
    private const uint NoSize = 0x0001;
    private const uint NoMove = 0x0002;
    private const uint NoActivate = 0x0010;
    private const uint NoOwnerZOrder = 0x0200;

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect32
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetWindow(IntPtr hwnd, uint which);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(IntPtr hwnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsIconic(IntPtr hwnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(IntPtr hwnd, out Rect32 rect);

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(IntPtr hwnd, out int process);

    [LibraryImport("user32.dll")]
    private static partial int GetWindowLongW(IntPtr hwnd, int index);

    [LibraryImport("user32.dll")]
    private static unsafe partial int GetWindowTextW(IntPtr hwnd, char* text, int max);

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
}
