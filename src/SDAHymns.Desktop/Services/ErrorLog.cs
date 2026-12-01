using SDAHymns.Core.Data;

namespace SDAHymns.Desktop.Services;

/// <summary>
/// Errors the app survived, one block each, in errors.log beside the user's database (the newest at
/// the end; the file is cut back to its last 256 KB when it grows past 1 MB).
/// </summary>
public static class ErrorLog
{
    private static readonly object Gate = new();

    public static string PathFor(string directory) => Path.Combine(directory, "errors.log");

    public static void Write(string where, Exception exception)
    {
        try
        {
            var path = PathFor(UserDatabase.DefaultDirectory());
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                if (File.Exists(path) && new FileInfo(path).Length > 1024 * 1024)
                {
                    var text = File.ReadAllText(path);
                    File.WriteAllText(path, text[^(256 * 1024)..]);
                }

                File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{where}] {exception}{Environment.NewLine}{Environment.NewLine}");
            }
        }
        catch (Exception)
        {
            // Writing the log must never be what brings the app down.
        }

        System.Diagnostics.Trace.WriteLine($"SDAHymns: {where} error: {exception}");
    }
}
