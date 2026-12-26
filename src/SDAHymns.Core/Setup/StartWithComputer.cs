using System.Runtime.Versioning;
using System.Security;
using Microsoft.Win32;

namespace SDAHymns.Core.Setup;

/// <summary>
/// "Pornește odată cu Windows" and its like on macOS and Linux (D42). The answer is kept where the system keeps it, not
/// in the app's settings: it can be switched off in Task Manager too, and the two must never disagree.
/// </summary>
/// <remarks>Also compiled into the setup program, which moves the app.</remarks>
public abstract class StartWithComputer
{
    /// <summary>For this system and this program; null where there is no such thing.</summary>
    /// <param name="exe">The program to start: the app's own file.</param>
    public static StartWithComputer? For(string? exe)
    {
        if (string.IsNullOrEmpty(exe))
        {
            return null;
        }

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return OperatingSystem.IsWindows() ? new OnWindows(exe, Registry.CurrentUser)
            : OperatingSystem.IsMacOS() ? new OnMac(exe, Path.Combine(home, "Library", "LaunchAgents"))
            : OperatingSystem.IsLinux() ? new OnLinux(
                Environment.GetEnvironmentVariable("APPIMAGE") is { Length: > 0 } image ? image : exe,   // exe is inside its mount
                Path.Combine(Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } config ? config : Path.Combine(home, ".config"), "autostart"))
            : null;
    }

    /// <summary>The app starts when the user signs in.</summary>
    public abstract bool IsOn { get; }

    /// <exception cref="IOException">The system did not let it (also <see cref="UnauthorizedAccessException"/>, <see cref="SecurityException"/>).</exception>
    public abstract void Set(bool on);

    /// <summary>
    /// The app may have moved since it was switched on: writes this program's place where the old one is. Off, or
    /// switched off by the system's own list, stays as it is.
    /// </summary>
    public abstract void Refresh();

    /// <summary>The user's Run list, and Task Manager's own mark for what it switched off.</summary>
    [SupportedOSPlatform("windows")]
    public sealed class OnWindows(string exe, RegistryKey user) : StartWithComputer
    {
        public const string List = @"Software\Microsoft\Windows\CurrentVersion\Run";
        public const string Marks = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

        private string Command => $"\"{exe}\"";

        public override bool IsOn
        {
            get
            {
                using var list = user.OpenSubKey(List);
                using var marks = user.OpenSubKey(Marks);
                return list?.GetValue(InstallFolder.Name) is string
                    && !(marks?.GetValue(InstallFolder.Name) is byte[] { Length: > 0 } mark && (mark[0] & 1) == 1);   // 3 = switched off there
            }
        }

        public override void Set(bool on)
        {
            using var list = user.CreateSubKey(List);
            using var marks = user.OpenSubKey(Marks, writable: true);
            marks?.DeleteValue(InstallFolder.Name, throwOnMissingValue: false);
            if (on)
            {
                list.SetValue(InstallFolder.Name, Command);
            }
            else
            {
                list.DeleteValue(InstallFolder.Name, throwOnMissingValue: false);
            }
        }

        public override void Refresh()
        {
            using var list = user.OpenSubKey(List, writable: true);
            if (list?.GetValue(InstallFolder.Name) is string now && now != Command)
            {
                list.SetValue(InstallFolder.Name, Command);
            }
        }
    }

    /// <summary>A launch agent, read by macOS at the next sign-in.</summary>
    public sealed class OnMac(string exe, string folder) : StartWithComputer
    {
        private const string Label = "net.thorsp.sdahymns";

        private string AgentFile => Path.Combine(folder, Label + ".plist");

        public override bool IsOn => File.Exists(AgentFile);

        public override void Set(bool on)
        {
            if (!on)
            {
                File.Delete(AgentFile);
                return;
            }

            Directory.CreateDirectory(folder);
            File.WriteAllText(AgentFile, Agent());
        }

        public override void Refresh()
        {
            if (IsOn && File.ReadAllText(AgentFile) != Agent())
            {
                File.WriteAllText(AgentFile, Agent());
            }
        }

        /// <summary>An app in a bundle is opened as Finder does it; its program started by itself has no icon in the Dock.</summary>
        private string Agent()
        {
            var inside = exe.IndexOf(".app/Contents/", StringComparison.Ordinal);
            string[] command = inside < 0 ? [exe] : ["/usr/bin/open", exe[..(inside + 4)]];
            return $"""
                <?xml version="1.0" encoding="UTF-8"?>
                <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
                <plist version="1.0">
                <dict>
                  <key>Label</key><string>{Label}</string>
                  <key>ProgramArguments</key><array>{string.Concat(command.Select(c => $"<string>{SecurityElement.Escape(c)}</string>"))}</array>
                  <key>RunAtLoad</key><true/>
                  <key>LimitLoadToSessionType</key><string>Aqua</string>
                </dict>
                </plist>

                """;
        }
    }

    /// <summary>A desktop entry in the autostart folder (freedesktop.org), which GNOME, KDE and the others read.</summary>
    public sealed class OnLinux(string exe, string folder) : StartWithComputer
    {
        private string Entry => Path.Combine(folder, "sdahymns.desktop");

        public override bool IsOn =>
            File.Exists(Entry) && !File.ReadLines(Entry).Any(l => l.Trim() is "Hidden=true" or "X-GNOME-Autostart-enabled=false");

        public override void Set(bool on)
        {
            if (!on)
            {
                File.Delete(Entry);
                return;
            }

            Directory.CreateDirectory(folder);
            File.WriteAllText(Entry, $"[Desktop Entry]\nType=Application\nName=Imnuri Creștine\n{Exec}\nX-GNOME-Autostart-enabled=true\n");
        }

        public override void Refresh()
        {
            if (File.Exists(Entry) && File.ReadAllLines(Entry) is { } lines && !lines.Contains(Exec))
            {
                File.WriteAllLines(Entry, lines.Select(l => l.StartsWith("Exec=", StringComparison.Ordinal) ? Exec : l));
            }
        }

        /// <summary>Quoted as the desktop entry standard asks: first for the argument, then for the file's own escapes.</summary>
        private string Exec
        {
            get
            {
                var quoted = string.Concat(exe.Select(c => c is '"' or '`' or '$' or '\\' ? $"\\{c}" : c == '%' ? "%%" : c.ToString()));
                return $"Exec=\"{quoted.Replace("\\", "\\\\", StringComparison.Ordinal)}\"";
            }
        }
    }
}
