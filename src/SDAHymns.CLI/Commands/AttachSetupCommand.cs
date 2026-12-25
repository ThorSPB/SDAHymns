using CommandLine;
using SDAHymns.Core.Setup;

namespace SDAHymns.CLI.Commands;

[Verb("attach-setup", HelpText = "Join our setup program and Velopack's setup into the one file people download (D38)")]
public class AttachSetupCommand
{
    [Option("program", Required = true, HelpText = "Our published setup program (SDAHymns.Setup.exe)")]
    public string Program { get; set; } = string.Empty;

    [Option("payload", Required = true, HelpText = "The setup vpk pack made")]
    public string Payload { get; set; } = string.Empty;

    [Option("app", Required = true, HelpText = "The published app's folder (its size is the room the app needs)")]
    public string App { get; set; } = string.Empty;

    [Option("version", Required = true, HelpText = "The app's version")]
    public string Version { get; set; } = string.Empty;

    [Option('o', "out", Required = true, HelpText = "The file to write")]
    public string Output { get; set; } = string.Empty;
}

public class AttachSetupCommandHandler
{
    public int Execute(AttachSetupCommand options)
    {
        var bytes = Directory.EnumerateFiles(options.App, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
        SetupPayload.Attach(options.Program, options.Payload, options.Version, bytes, options.Output);

        // Read back as the program will: a file that would say "not whole" must never be released.
        if (SetupPayload.Read(options.Output) is not { } made || made.Version != options.Version || made.Length != new FileInfo(options.Payload).Length)
        {
            Console.Error.WriteLine("The joined file cannot be read back.");
            return 1;
        }

        Console.WriteLine($"{options.Output}: {new FileInfo(options.Output).Length / 1048576.0:0.0} MB, installs {options.Version} ({bytes / 1048576.0:0} MB)");
        return 0;
    }
}
