using System.Diagnostics;

namespace SDAHymns.Desktop.Diagnostics;

/// <summary>
/// Timings for the performance audit (D25). Off unless the driver turns it on, and then it costs a
/// timestamp and an allocation counter per call: a key press is timed from its handler's start to its end
/// (everything that runs synchronously on it), and each slide view's refit and restyle are counted and
/// summed, with the bytes each allocated on the UI thread.
/// </summary>
public static class PerfProbe
{
    public static bool Active { get; set; }

    public static long KeyStart { get; private set; }

    public static long KeyEnd { get; private set; }

    public static long KeyBytes { get; private set; }

    public static int Refits { get; private set; }

    public static double RefitMs { get; private set; }

    public static long RefitBytes { get; private set; }

    public static int Restyles { get; private set; }

    public static double RestyleMs { get; private set; }

    public static long RestyleBytes { get; private set; }

    public static long Now => Stopwatch.GetTimestamp();

    public static double Ms(long from, long to) => (to - from) * 1000.0 / Stopwatch.Frequency;

    private static long Allocated => GC.GetAllocatedBytesForCurrentThread();

    public static void Reset()
    {
        KeyStart = KeyEnd = 0;
        Refits = Restyles = 0;
        RefitMs = RestyleMs = 0;
        KeyBytes = RefitBytes = RestyleBytes = 0;
    }

    /// <summary>Runs a key handler, timing it (the first handler to see the press starts the clock).</summary>
    public static void Key(Action handler)
    {
        if (!Active)
        {
            handler();
            return;
        }

        var start = Now;
        var bytes = Allocated;
        if (KeyStart == 0)
        {
            KeyStart = start;
        }

        handler();
        KeyEnd = Now;
        KeyBytes += Allocated - bytes;
    }

    public static void Refit(Action refit)
    {
        if (!Active)
        {
            refit();
            return;
        }

        var start = Now;
        var bytes = Allocated;
        refit();
        Refits++;
        RefitMs += Ms(start, Now);
        RefitBytes += Allocated - bytes;
    }

    public static void Restyle(Action restyle)
    {
        if (!Active)
        {
            restyle();
            return;
        }

        var start = Now;
        var bytes = Allocated;
        restyle();
        Restyles++;
        RestyleMs += Ms(start, Now);
        RestyleBytes += Allocated - bytes;
    }
}
