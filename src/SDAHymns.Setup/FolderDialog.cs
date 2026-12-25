using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Avalonia.Threading;

namespace SDAHymns.Setup;

/// <summary>
/// Keeps Windows' folder window unseen until it has drawn itself. It comes up as an empty white window and fills in
/// over some 0.4 s (recorded at 60 fps): next to a dark window that looks like something else opening (D38).
/// </summary>
/// <remarks>
/// Cloaked (DWMWA_CLOAK) from the moment it is made, and shown a while after it would have been: the drawing starts
/// only then. Making it see-through instead left black patches and a flash in the screen's corner. It is always shown
/// in the end.
/// </remarks>
internal static partial class FolderDialog
{
    private static readonly TimeSpan Drawn = TimeSpan.FromMilliseconds(420);

    private static nint _dialog;

    /// <summary>Opens it with <paramref name="open"/>.</summary>
    public static async Task<T> OpenAsync<T>(Func<Task<T>> open)
    {
        if (!OperatingSystem.IsWindows())
        {
            return await open();
        }

        var hook = Watch();
        try
        {
            return await open();
        }
        finally
        {
            if (hook != 0)
            {
                UnhookWinEvent(hook);
            }

            _dialog = 0;
        }
    }

    private static unsafe nint Watch() =>
        SetWinEventHook(ObjectCreate, ObjectShow, 0, &OnWindow, (uint)Environment.ProcessId, 0, 0);

    /// <summary>A window of this process was made or shown (told on the UI thread).</summary>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static void OnWindow(nint hook, uint happened, nint window, int part, int child, uint thread, uint time)
    {
        if (window == 0 || part != 0 || !IsDialog(window))
        {
            return;
        }

        if (happened == ObjectCreate && _dialog == 0)
        {
            _dialog = window;
            Cloak(window, true);
        }
        else if (happened == ObjectShow && window == _dialog)
        {
            DispatcherTimer.RunOnce(() => Cloak(window, false), Drawn);
        }
    }

    private static unsafe bool IsDialog(nint window)
    {
        const int Length = 16;
        var name = stackalloc char[Length];
        var length = GetClassNameW(window, name, Length);
        return new ReadOnlySpan<char>(name, Math.Max(0, length)).SequenceEqual("#32770");
    }

    private static void Cloak(nint window, bool on)
    {
        var value = on ? 1 : 0;
        _ = DwmSetWindowAttribute(window, CloakAttribute, ref value, sizeof(int));
    }

    private const uint ObjectCreate = 0x8000;
    private const uint ObjectShow = 0x8002;
    private const int CloakAttribute = 13;   // DWMWA_CLOAK

    [LibraryImport("user32.dll")]
    private static unsafe partial nint SetWinEventHook(uint from, uint to, nint module, delegate* unmanaged[Stdcall]<nint, uint, nint, int, int, uint, uint, void> callback, uint process, uint thread, uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnhookWinEvent(nint hook);

    [LibraryImport("user32.dll")]
    private static unsafe partial int GetClassNameW(nint window, char* name, int length);

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
}
