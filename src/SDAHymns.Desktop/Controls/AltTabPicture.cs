using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;

namespace SDAHymns.Desktop.Controls;

/// <summary>
/// The remote's picture in Alt+Tab and over the taskbar (D37). The remote's window is as big as the remote can
/// get, side panel and ⋯ included, and mostly empty (D15), so Windows' own picture of it was a small remote in
/// a corner of a large blank. It takes a picture from the app instead (DWM's iconic thumbnail): the remote as it
/// is now, handed over whenever it has changed and then stood still for a moment.
/// </summary>
/// <remarks>
/// The documented way, telling Windows the picture is out of date and drawing one when it asks, left the tile
/// black about one time in three on Windows 11: it asks as Alt+Tab opens, and takes the answer without showing it.
/// </remarks>
public sealed partial class AltTabPicture
{
    /// <summary>How long the remote stands still first: the drawing (about 10 ms) never meets a quick second press.</summary>
    private static readonly TimeSpan Still = TimeSpan.FromMilliseconds(400);

    private const uint SendThumbnail = 0x0323;     // WM_DWMSENDICONICTHUMBNAIL
    private const uint SendLivePreview = 0x0326;   // WM_DWMSENDICONICLIVEPREVIEWBITMAP
    private const int ForceIconic = 7;             // DWMWA_FORCE_ICONIC_REPRESENTATION
    private const int HasIconicBitmap = 10;        // DWMWA_HAS_ICONIC_BITMAP

    private readonly Window _window;
    private readonly Func<Rect> _shown;
    private readonly IntPtr _hwnd;
    private readonly DispatcherTimer _timer;
    private PixelSize _size;

    private AltTabPicture(Window window, IntPtr hwnd, Func<Rect> shown)
    {
        _window = window;
        _hwnd = hwnd;
        _shown = shown;
        // What Windows 11 asks for (200 x 106 at 100 %), until it has asked; the tile keeps that shape.
        _size = new PixelSize((int)(200 * window.RenderScaling), (int)(106.4 * window.RenderScaling));
        _timer = new DispatcherTimer(Still, DispatcherPriority.Background, (_, _) =>
        {
            _timer!.Stop();
            Give();
        });
        window.Closed += (_, _) => _timer.Stop();
        Win32Properties.AddWndProcHookCallback(window, Answer);
        Changed();
    }

    /// <param name="window">The window Windows shows in Alt+Tab.</param>
    /// <param name="shown">The part of it that is the remote now, in logical units.</param>
    /// <returns>Null where Windows keeps its own picture.</returns>
    public static AltTabPicture? Attach(Window window, Func<Rect> shown)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10) || window.TryGetPlatformHandle()?.Handle is not { } hwnd || hwnd == IntPtr.Zero)
        {
            return null;
        }

        var on = 1;
        return DwmSetWindowAttribute(hwnd, HasIconicBitmap, ref on, sizeof(int)) == 0
            && DwmSetWindowAttribute(hwnd, ForceIconic, ref on, sizeof(int)) == 0
                ? new AltTabPicture(window, hwnd, shown)
                : null;
    }

    /// <summary>What it shows has changed: a new picture once it stands still.</summary>
    public void Changed()
    {
        _timer.Stop();
        _timer.Start();
    }

    private void Give() => Send(_shown(), _size, bitmap => DwmSetIconicThumbnail(_hwnd, bitmap, 0));

    /// <summary>Windows asks: for a tile (the first time), or for the window at its size (pointing at its taskbar picture).</summary>
    private IntPtr Answer(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == SendThumbnail)
        {
            handled = true;
            var packed = unchecked((uint)lParam.ToInt64());
            _size = new PixelSize(Math.Max(1, (int)(packed >> 16)), Math.Max(1, (int)(packed & 0xFFFF)));
            Give();
        }
        else if (message == SendLivePreview)
        {
            handled = true;
            var part = _shown();
            var at = new Point32 { X = (int)(part.X * _window.RenderScaling), Y = (int)(part.Y * _window.RenderScaling) };
            Send(part, null, bitmap => DwmSetIconicLivePreviewBitmap(_hwnd, bitmap, ref at, 0));
        }

        return IntPtr.Zero;
    }

    /// <summary>
    /// Part of the window as it is drawn now, in a picture of <paramref name="size"/> (null = its own size on
    /// screen). The whole window is drawn and the part cut out of it: a control drawn by itself lands at its
    /// place in its parent.
    /// </summary>
    public static RenderTargetBitmap? Draw(Window window, Rect part, PixelSize? size)
    {
        // Drawn at 96 DPI whatever the screen's scaling: with another DPI the bitmap gets the remote's contents
        // scaled twice inside a frame scaled once. Alt+Tab's pictures are smaller than this anyway.
        var whole = PixelSize.FromSize(window.Bounds.Size, 1);
        if (part.Width < 1 || part.Height < 1 || whole.Width < 1 || whole.Height < 1)
        {
            return null;
        }

        // Exactly the size asked for, the remote in its middle: Alt+Tab stretched a narrower one over its tile.
        var fit = size is { } room ? Math.Min(room.Width / part.Width, room.Height / part.Height) : window.RenderScaling;
        var drawn = part.Size * fit;
        var pixels = size ?? new PixelSize(Math.Max(1, (int)drawn.Width), Math.Max(1, (int)drawn.Height));

        using var full = new RenderTargetBitmap(whole, new Vector(96, 96));
        full.Render(window);
        var picture = new RenderTargetBitmap(pixels, new Vector(96, 96));
        using (var context = picture.CreateDrawingContext())
        using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.HighQuality }))
        {
            context.DrawImage(full, part, new Rect(pixels.ToSize(1)).CenterRect(new Rect(drawn)));
        }

        return picture;
    }

    private unsafe void Send(Rect part, PixelSize? size, Func<IntPtr, int> send)
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        using var picture = _window.IsVisible ? Draw(_window, part, size) : null;
        if (picture is null)
        {
            return;
        }

        var pixels = picture.PixelSize;
        var info = new BitmapInfo { Size = 40, Width = pixels.Width, Height = -pixels.Height, Planes = 1, BitCount = 32 };
        var dib = CreateDIBSection(IntPtr.Zero, ref info, 0, out var bits, IntPtr.Zero, 0);
        if (dib == IntPtr.Zero || bits == IntPtr.Zero)
        {
            return;
        }

        try
        {
            var stride = pixels.Width * 4;
            picture.CopyPixels(new PixelRect(pixels), bits, stride * pixels.Height, stride);
            if (picture.Format == PixelFormat.Rgba8888)
            {
                var p = (byte*)bits;
                for (var i = 0; i < pixels.Width * pixels.Height; i++, p += 4)
                {
                    (p[0], p[2]) = (p[2], p[0]);
                }
            }

            var answer = send(dib);
            Diagnostics.DevDriver.Note($"alt+tab picture {pixels.Width}x{pixels.Height} in {System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds:0.0} ms, 0x{answer:X}");
        }
        finally
        {
            DeleteObject(dib);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point32
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public uint Size;
        public int Width;
        public int Height;
        public ushort Planes;
        public ushort BitCount;
        public uint Compression;
        public uint SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public uint ClrUsed;
        public uint ClrImportant;
        public uint Colours;
    }

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetIconicThumbnail(IntPtr hwnd, IntPtr bitmap, uint flags);

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetIconicLivePreviewBitmap(IntPtr hwnd, IntPtr bitmap, ref Point32 at, uint flags);

    [LibraryImport("gdi32.dll")]
    private static partial IntPtr CreateDIBSection(IntPtr dc, ref BitmapInfo info, uint usage, out IntPtr bits, IntPtr section, uint offset);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteObject(IntPtr handle);
}
