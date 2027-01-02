using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace SDAHymns.Desktop.Controls;

/// <summary>
/// Places a window in one step, and limits the part of it that is shown and takes clicks.
/// </summary>
/// <remarks>
/// The remote's window never resizes while something in it moves: Windows shows the old picture at
/// the new position for a frame after every resize (recorded at 60 fps: the remote jumped by the
/// size change for 16 ms at the start of each grow and the end of each shrink). Instead the window
/// is as big as the remote can get, mostly transparent, and its region - the frame plus its shadow -
/// is what shows and what the mouse hits; everywhere else clicks go to the windows beneath (D15).
/// </remarks>
public static partial class WindowBounds
{
    /// <param name="bounds">The window's new rectangle in screen pixels (physical).</param>
    public static void Set(Window window, PixelRect bounds)
    {
        if (Handle(window) is { } hwnd)
        {
            SetWindowPos(hwnd, IntPtr.Zero, bounds.X, bounds.Y, bounds.Width, bounds.Height,
                NoZOrder | NoActivate | NoOwnerZOrder);
            return;
        }

        window.Position = bounds.Position;
        window.Width = bounds.Width / window.RenderScaling;
        window.Height = bounds.Height / window.RenderScaling;
    }

    /// <summary>
    /// A full-screen window fills this screen, and the app lays its picture out for that size at the scaling Windows
    /// has for the window now (D44). Windows changes a projector's scaling more than once while it opens, and again
    /// when its place among the windows changes, on a screen scaled differently from the primary one; the window's
    /// size stays the same then, so Avalonia is not told its size again and keeps the one of the scaling before: the
    /// picture came out small in the corner, or so big that the title was off the screen.
    /// </summary>
    public static void Fill(Window window, PixelRect screen)
    {
        if (Handle(window) is not { } hwnd || !GetWindowRect(hwnd, out var at))
        {
            return;
        }

        if (at.Left != screen.X || at.Top != screen.Y || at.Right != screen.Right || at.Bottom != screen.Bottom)
        {
            SetWindowPos(hwnd, IntPtr.Zero, screen.X, screen.Y, screen.Width, screen.Height, NoZOrder | NoActivate | NoOwnerZOrder);
        }

        if (GetClientRect(hwnd, out var inside) && !IsDrawnAt(window, inside.Right, inside.Bottom))
        {
            SendMessageW(hwnd, SizeMessage, IntPtr.Zero, (inside.Bottom << 16) | (inside.Right & 0xFFFF));
        }
    }

    /// <summary>The size of the picture the app draws for this window, when it is not the window's own (D44).</summary>
    public static PixelSize? WrongPicture(Window window) =>
        Handle(window) is { } hwnd && GetClientRect(hwnd, out var inside) && !IsDrawnAt(window, inside.Right, inside.Bottom)
            ? PixelSize.FromSize(window.ClientSize, window.RenderScaling)
            : null;

    private static bool IsDrawnAt(Window window, int width, int height) =>
        Math.Abs(window.ClientSize.Width * window.RenderScaling - width) < 2
        && Math.Abs(window.ClientSize.Height * window.RenderScaling - height) < 2;

    /// <summary>
    /// Shows and hit-tests only this rectangle of the window (window pixels); null = all of it.
    /// Windows only; elsewhere the whole window stays.
    /// </summary>
    public static void SetRegion(Window window, PixelRect? region)
    {
        if (Handle(window) is not { } hwnd)
        {
            return;
        }

        // The system owns the region once it is set; it frees the previous one itself.
        var rgn = region is { } r ? CreateRectRgn(r.X, r.Y, r.Right, r.Bottom) : IntPtr.Zero;
        SetWindowRgn(hwnd, rgn, true);
    }

    /// <summary>Whether the window under this screen point is this window (tests: clicks outside the region pass through).</summary>
    public static bool Hits(Window window, PixelPoint point) =>
        Handle(window) is { } hwnd && GetAncestor(WindowFromPoint(new Point32 { X = point.X, Y = point.Y }), GetRoot) == hwnd;

    /// <summary>
    /// Takes an open window out of Alt+Tab (its taskbar button goes with <c>ShowInTaskbar = false</c>): Alt+Tab
    /// stands an owned window for its owner, and here that is an empty visible tool window, which it skips.
    /// Avalonia's own owner for such windows is hidden, and Alt+Tab passes over hidden owners. The window
    /// itself never gets the tool-window style: OBS leaves those out of Window Capture, and the church's
    /// stream captures the projector (D37).
    /// </summary>
    /// <param name="screen">
    /// The window's screen: the owner goes to its corner, under the window. Windows gives an owned window its owner's
    /// scaling at times, and an owner off every screen has the primary screen's (D44).
    /// </param>
    public static void LeaveAltTab(Window window, PixelPoint screen)
    {
        if (Handle(window) is not { } hwnd)
        {
            return;
        }

        // Made hidden and then shown without activating it, and disabled: made visible, it took the keyboard from the
        // projector and the remote, and after every hymn opened no key did anything until the remote was clicked
        // (the church, 26 December 2026; D40).
        var owner = CreateWindowExW(ToolWindow | NoActivateStyle, "Static", null, Popup | Disabled, screen.X, screen.Y, 1, 1, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        if (owner == IntPtr.Zero)
        {
            return;
        }

        ShowWindow(owner, ShowNoActivate);
        SetWindowLongPtrW(hwnd, OwnerIndex, owner);

        // Once the window is gone, not while it is going: destroying an owner destroys what it owns, and from inside
        // Closed that closed the same window again, 31 deep, with everything that listens to it (D40).
        window.Closed += (_, _) => Dispatcher.UIThread.Post(() => DestroyWindow(owner), DispatcherPriority.Background);
    }

    private const uint ToolWindow = 0x00000080;
    private const uint NoActivateStyle = 0x08000000;
    private const uint Popup = 0x80000000;
    private const uint Disabled = 0x08000000;
    private const int ShowNoActivate = 4;
    private const int OwnerIndex = -8;

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial IntPtr CreateWindowExW(uint exStyle, string className, string? title, uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindow(IntPtr hwnd, int how);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial IntPtr SetWindowLongPtrW(IntPtr hwnd, int index, IntPtr value);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyWindow(IntPtr hwnd);

    private static IntPtr? Handle(Window window) =>
        OperatingSystem.IsWindows() && window.TryGetPlatformHandle()?.Handle is { } hwnd && hwnd != IntPtr.Zero ? hwnd : null;

    private const uint SizeMessage = 0x0005;   // WM_SIZE
    private const uint NoZOrder = 0x0004;
    private const uint NoActivate = 0x0010;
    private const uint NoOwnerZOrder = 0x0200;
    private const uint GetRoot = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct Point32
    {
        public int X;
        public int Y;
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect32
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(IntPtr hwnd, out Rect32 rect);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetClientRect(IntPtr hwnd, out Rect32 rect);

    [LibraryImport("user32.dll")]
    private static partial IntPtr SendMessageW(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

    [LibraryImport("gdi32.dll")]
    private static partial IntPtr CreateRectRgn(int left, int top, int right, int bottom);

    [LibraryImport("user32.dll")]
    private static partial int SetWindowRgn(IntPtr hWnd, IntPtr hRgn, [MarshalAs(UnmanagedType.Bool)] bool redraw);

    [LibraryImport("user32.dll")]
    private static partial IntPtr WindowFromPoint(Point32 point);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetAncestor(IntPtr hwnd, uint flags);
}
