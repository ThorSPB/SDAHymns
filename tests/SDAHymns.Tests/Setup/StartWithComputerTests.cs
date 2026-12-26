using FluentAssertions;
using Microsoft.Win32;
using SDAHymns.Core.Setup;

namespace SDAHymns.Tests.Setup;

/// <summary>"Pornește odată cu Windows", and on macOS and Linux (D42). Never the real user's list.</summary>
public sealed class StartWithComputerTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("sda-start-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void Windows_is_on_and_off_and_follows_the_app_when_it_moves()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var name = @"Software\SDAHymns-tests-" + Guid.NewGuid().ToString("N");
        using var user = Registry.CurrentUser.CreateSubKey(name);
        try
        {
            string? Listed()
            {
                using var list = user.OpenSubKey(StartWithComputer.OnWindows.List);
                return list?.GetValue("SDAHymns") as string;
            }

            var old = new StartWithComputer.OnWindows(@"C:\Users\ana\AppData\Local\SDAHymns\current\SDAHymns.Desktop.exe", user);
            old.IsOn.Should().BeFalse();
            old.Refresh();
            Listed().Should().BeNull("it was never switched on");

            old.Set(true);
            old.IsOn.Should().BeTrue();

            var moved = new StartWithComputer.OnWindows(@"D:\Programele mele\SDAHymns\current\SDAHymns.Desktop.exe", user);
            moved.Refresh();
            Listed().Should().Be("\"D:\\Programele mele\\SDAHymns\\current\\SDAHymns.Desktop.exe\"");
            moved.IsOn.Should().BeTrue();

            moved.Set(false);
            moved.IsOn.Should().BeFalse();
            Listed().Should().BeNull();
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(name);
        }
    }

    /// <summary>Task Manager leaves the entry in the list and marks it: the switch must say off, and on must work again.</summary>
    [Fact]
    public void Windows_switched_off_in_Task_Manager_is_off()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var name = @"Software\SDAHymns-tests-" + Guid.NewGuid().ToString("N");
        using var user = Registry.CurrentUser.CreateSubKey(name);
        try
        {
            var start = new StartWithComputer.OnWindows(@"C:\SDAHymns\current\SDAHymns.Desktop.exe", user);
            start.Set(true);
            using (var marks = user.CreateSubKey(StartWithComputer.OnWindows.Marks))
            {
                marks.SetValue("SDAHymns", new byte[] { 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 });
                start.IsOn.Should().BeTrue();
                marks.SetValue("SDAHymns", new byte[] { 3, 0, 0, 0, 0x10, 0x20, 0x30, 0x40, 0x50, 0x60, 0x70, 1 });
                start.IsOn.Should().BeFalse();
                start.Refresh();
                start.IsOn.Should().BeFalse("only the user switches it on again");
            }

            start.Set(true);
            start.IsOn.Should().BeTrue();
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(name);
        }
    }

    [Fact]
    public void Mac_opens_the_bundle_and_follows_it()
    {
        var start = new StartWithComputer.OnMac("/Applications/SDA & Hymns.app/Contents/MacOS/SDAHymns.Desktop", _root);
        start.IsOn.Should().BeFalse();
        start.Refresh();
        Directory.EnumerateFiles(_root).Should().BeEmpty();

        start.Set(true);

        start.IsOn.Should().BeTrue();
        var agent = System.Xml.Linq.XDocument.Load(Directory.EnumerateFiles(_root).Single(), System.Xml.Linq.LoadOptions.None);
        agent.Descendants("array").Single().Elements("string").Select(e => e.Value).Should().Equal("/usr/bin/open", "/Applications/SDA & Hymns.app");

        var moved = new StartWithComputer.OnMac("/Users/ana/Applications/SDAHymns.app/Contents/MacOS/SDAHymns.Desktop", _root);
        moved.Refresh();
        File.ReadAllText(Directory.EnumerateFiles(_root).Single()).Should().Contain("<string>/Users/ana/Applications/SDAHymns.app</string>");
        moved.Set(false);
        moved.IsOn.Should().BeFalse();
        moved.Set(false);
    }

    [Fact]
    public void Linux_writes_an_autostart_entry_and_respects_the_desktops_own_switch()
    {
        var start = new StartWithComputer.OnLinux("/home/ana/Programe 100%/SDAHymns-x64.AppImage", Path.Combine(_root, "autostart"));
        start.IsOn.Should().BeFalse();

        start.Set(true);

        start.IsOn.Should().BeTrue();
        var entry = Path.Combine(_root, "autostart", "sdahymns.desktop");
        File.ReadAllLines(entry).Should().Contain("Exec=\"/home/ana/Programe 100%%/SDAHymns-x64.AppImage\"").And.StartWith("[Desktop Entry]");

        // GNOME Tweaks and KDE leave the file and write this in it.
        File.WriteAllText(entry, File.ReadAllText(entry).Replace("X-GNOME-Autostart-enabled=true", "X-GNOME-Autostart-enabled=false"));
        start.IsOn.Should().BeFalse();
        var moved = new StartWithComputer.OnLinux("/opt/SDAHymns.AppImage", Path.Combine(_root, "autostart"));
        moved.Refresh();
        moved.IsOn.Should().BeFalse("still switched off");
        File.ReadAllLines(entry).Should().Contain("Exec=\"/opt/SDAHymns.AppImage\"");

        moved.Set(true);
        moved.IsOn.Should().BeTrue();
        moved.Set(false);
        File.Exists(entry).Should().BeFalse();
    }
}
