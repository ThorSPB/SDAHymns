using System.Text;

namespace SDAHymns.Core.Setup;

/// <summary>
/// Velopack's own setup, carried at the end of ours (D38): [our program][its setup][its details][their
/// length][mark]. One file to download that installs without internet, and never held in memory.
/// </summary>
/// <param name="Version">The version it installs.</param>
/// <param name="InstalledBytes">What the installed app takes on disk (for the progress bar and the room needed).</param>
/// <remarks>Also compiled into the setup program.</remarks>
public sealed record SetupPayload(string Version, long InstalledBytes)
{
    private static readonly byte[] Mark = Encoding.ASCII.GetBytes("SDAHYMNS-SETUP-1");

    private string _file = "";
    private long _start;

    /// <summary>The length of what it carries.</summary>
    public long Length { get; private init; }

    /// <summary>Joins our setup program and Velopack's setup into one file.</summary>
    public static void Attach(string program, string payload, string version, long installedBytes, string output)
    {
        if (Read(program) is not null)
        {
            throw new InvalidOperationException($"{program} already carries a payload.");
        }

        using var stream = File.Create(output);
        using (var first = File.OpenRead(program))
        {
            first.CopyTo(stream);
        }

        using (var second = File.OpenRead(payload))
        {
            second.CopyTo(stream);
        }

        var details = Encoding.UTF8.GetBytes($"{version}\n{installedBytes}\n{new FileInfo(payload).Length}");
        stream.Write(details);
        stream.Write(BitConverter.GetBytes(details.Length));
        stream.Write(Mark);
    }

    /// <summary>What a setup file carries; null when it carries nothing (built without a payload, or cut short).</summary>
    public static SetupPayload? Read(string file)
    {
        using var stream = File.OpenRead(file);
        var tail = new byte[Mark.Length + sizeof(int)];
        if (stream.Length < tail.Length)
        {
            return null;
        }

        stream.Seek(-tail.Length, SeekOrigin.End);
        stream.ReadExactly(tail);
        var size = BitConverter.ToInt32(tail);
        if (!tail.AsSpan(sizeof(int)).SequenceEqual(Mark) || size is <= 0 or > 4096 || stream.Length < tail.Length + size)
        {
            return null;
        }

        var details = new byte[size];
        stream.Seek(-tail.Length - size, SeekOrigin.End);
        stream.ReadExactly(details);
        var lines = Encoding.UTF8.GetString(details).Split('\n');
        if (lines.Length != 3 || !long.TryParse(lines[1], out var installed) || !long.TryParse(lines[2], out var length))
        {
            return null;
        }

        var start = stream.Length - tail.Length - size - length;
        return start < 0 ? null : new SetupPayload(lines[0], installed) { Length = length, _file = file, _start = start };
    }

    /// <summary>Writes the carried setup to a file of its own.</summary>
    /// <param name="output">The file to write.</param>
    /// <param name="progress">0 to 1.</param>
    public void Extract(string output, Action<double>? progress = null)
    {
        using var source = File.OpenRead(_file);
        source.Seek(_start, SeekOrigin.Begin);
        using var target = File.Create(output);
        var buffer = new byte[1 << 20];
        for (var left = Length; left > 0;)
        {
            var read = source.Read(buffer, 0, (int)Math.Min(buffer.Length, left));
            if (read == 0)
            {
                throw new EndOfStreamException("The setup file is not whole.");
            }

            target.Write(buffer, 0, read);
            left -= read;
            progress?.Invoke(1 - ((double)left / Length));
        }
    }
}
