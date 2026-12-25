using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace SDAHymns.Desktop.Controls;

/// <summary>
/// The remote's picture in Alt+Tab and over the taskbar (D37). The remote's window is as big as the remote can
/// get, side panel and ⋯ included, and mostly empty (D15), so Windows' own picture of it was a small remote in
/// a corner of a large blank. Windows asks for a picture instead (DWM's iconic thumbnail), and gets the remote
/// exactly as it is now. Drawn only when asked for.
/// </summary>
public static partial class AltTabPicture
{
    private const uint SendThumbnail = 0x0323;     // WM_DWMSENDICONICTHUMBNAIL
    private const uint SendLivePreview = 0x0326;   // WM_DWMSENDICONICLIVEPREVIEWBITMAP
    private const int ForceIconic = 7;             // DWMWA_FORCE_ICONIC_REPRESENTATION
    private const int HasIconicBitmap = 10;        // DWMWA_HAS_ICONIC_BITMAP

    /// <param name="window">The window Windows shows in Alt+Tab.</param>
    /// <param name="shown">The part of it that is the remote now, in logical units.</param>
    public static void Attach(Window window, Func<Rect> shown)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10) || window.TryGetPlatformHandle()?.Handle is not { } hwnd || hwnd == IntPtr.Zero)
        {
            return;
        }

        var on = 1;
        if (DwmSetWindowAttribute(hwnd, HasIconicBitmap, ref on, sizeof(int)) != 0
            || DwmSetWindowAttribute(hwnd, ForceIconic, ref on, sizeof(int)) != 0)
        {
            return;   // Windows keeps its own picture
        }

        Win32Properties.AddWndProcHookCallback(window, (IntPtr h, uint message, IntPtr wParam, IntPtr lParam, ref bool handled) =>
        {
            if (message is SendThumbnail or SendLivePreview)
            {
                handled = true;
                var packed = unchecked((uint)lParam.ToInt64());
                try
                {
                    if (message == SendThumbnail)
                    {
                        Send(window, shown(), (int)(packed >> 16), (int)(packed & 0xFFFF), bitmap => DwmSetIconicThumbnail(hwnd, bitmap, 0));
                    }
                    else
                    {
                        var part = shown();
                        var point = new Point32 { X = (int)(part.X * window.RenderScaling), Y = (int)(part.Y * window.RenderScaling) };
                        Send(window, part, 0, 0, bitmap => DwmSetIconicLivePreviewBitmap(hwnd, bitmap, ref point, 0));
                    }
                }
                catch (Exception ex)
                {
                    Services.ErrorLog.Write("alt+tab picture", ex);
                }
            }

            return IntPtr.Zero;
        });
    }

    /// <summary>What it shows has changed: Windows asks again the next time it needs a picture.</summary>
    public static void Changed(Window window)
    {
        if (OperatingSystem.IsWindows() && window.TryGetPlatformHandle()?.Handle is { } hwnd && hwnd != IntPtr.Zero)
        {
            var answer = DwmInvalidateIconicBitmaps(hwnd);
            Diagnostics.DevDriver.Note($"alt+tab picture out of date, 0x{answer:X}");
        }
    }

    /// <summary>
    /// Part of the window as it is drawn now, no bigger than asked (0 = its own size on screen). The whole
    /// window is drawn and the part cut out of it: a control drawn by itself lands at its place in its parent.
    /// </summary>
    public static RenderTargetBitmap? Draw(Window window, Rect part, int maxWidth, int maxHeight)
    {
        // Drawn at 96 DPI whatever the screen's scaling: with another DPI the bitmap gets the remote's contents
        // scaled twice inside a frame scaled once. Alt+Tab's pictures are smaller than this anyway.
        var whole = PixelSize.FromSize(window.Bounds.Size, 1);
        if (part.Width < 1 || part.Height < 1 || whole.Width < 1 || whole.Height < 1)
        {
            return null;
        }

        // Exactly the size asked for, the remote in its middle: Alt+Tab lays its tile out before the picture
        // comes, and stretched a narrower one over it.
        var bounded = maxWidth > 0 && maxHeight > 0;
        var fit = bounded ? Math.Min(maxWidth / part.Width, maxHeight / part.Height) : window.RenderScaling;
        var drawn = part.Size * fit;
        var pixels = bounded ? new PixelSize(maxWidth, maxHeight) : new PixelSize(Math.Max(1, (int)drawn.Width), Math.Max(1, (int)drawn.Height));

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

    private static unsafe void Send(Window window, Rect part, int maxWidth, int maxHeight, Func<IntPtr, int> send)
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        using var picture = Draw(window, part, maxWidth, maxHeight);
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
            var filled = 0;
            for (var i = 3; i < stride * pixels.Height; i += 4)
            {
                filled += ((byte*)bits)[i] > 0 ? 1 : 0;
            }

            Diagnostics.DevDriver.Note($"alt+tab picture {pixels.Width}x{pixels.Height} in {System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds:0.0} ms, 0x{answer:X}, {filled * 100 / (pixels.Width * pixels.Height)}% drawn");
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

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmInvalidateIconicBitmaps(IntPtr hwnd);

    [LibraryImport("gdi32.dll")]
    private static partial IntPtr CreateDIBSection(IntPtr dc, ref BitmapInfo info, uint usage, out IntPtr bits, IntPtr section, uint offset);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteObject(IntPtr handle);
}
