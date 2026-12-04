using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using SDAHymns.Core.Data;

namespace SDAHymns.Desktop.Services;

/// <summary>
/// One running app per user (per data folder): one show, one queue. Starting it again while it runs
/// brings the running one forward instead of opening a second app with its own queue and its own
/// display (the operator saw the remote's queue and the main window's disagree: two apps) (D15).
/// </summary>
public static partial class SingleInstance
{
    private static Mutex? _mutex;

    /// <summary>The name both the lock and the wake-up pipe use: one per user session and data folder.</summary>
    public static string Key(string dataDirectory)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(dataDirectory).ToLowerInvariant()));
        return "SDAHymns-" + Convert.ToHexString(hash, 0, 8);
    }

    /// <summary>Whether this is the only app running; if so it holds the lock until it exits.</summary>
    public static bool Claim(string key)
    {
        _mutex = new Mutex(initiallyOwned: true, @"Local\" + key, out var createdNew);
        if (!createdNew)
        {
            _mutex.Dispose();
            _mutex = null;
        }

        return createdNew;
    }

    /// <summary>Asks the running app to come forward, passing on this start's arguments.</summary>
    public static bool Signal(string key, string[] args)
    {
        try
        {
            // This start was the user's own, so it may hand the foreground to the running app.
            if (OperatingSystem.IsWindows())
            {
                AllowSetForegroundWindow(AnyProcess);
            }

            using var pipe = new NamedPipeClientStream(".", key, PipeDirection.Out);
            pipe.Connect(2000);
            using var writer = new StreamWriter(pipe);
            writer.WriteLine(string.Join('\t', args));
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Listens for later starts; <paramref name="activate"/> gets their arguments (on a background
    /// thread). The task completes once the pipe exists and a later start can reach it.
    /// </summary>
    public static Task Listen(string key, Action<string[]> activate)
    {
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            while (true)
            {
                try
                {
                    using var pipe = new NamedPipeServerStream(key, PipeDirection.In, 1);
                    ready.TrySetResult();
                    pipe.WaitForConnection();
                    using var reader = new StreamReader(pipe);
                    var line = reader.ReadLine() ?? "";
                    activate(line.Length == 0 ? [] : line.Split('\t'));
                }
                catch (Exception)
                {
                    // A broken connection from a second start must never take the running app down.
                    Thread.Sleep(200);
                }
            }
        })
        {
            IsBackground = true,
            Name = "SDAHymns single instance",
        };
        thread.Start();
        return ready.Task;
    }

    /// <summary>The key for the data folder this start would use.</summary>
    public static string CurrentKey() => Key(UserDatabase.DefaultDirectory());

    private const int AnyProcess = -1;

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(int processId);
}
