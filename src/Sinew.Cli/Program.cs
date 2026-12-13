using BarPos.Sinew.Runtime;
using Sinew.Cli.Updates;
using Sinew.Packages;

namespace Sinew.Cli;

public static class Program
{
    private static readonly Dictionary<string, int> PlannedCommands = new(StringComparer.Ordinal)
    {
        ["build"] = 5,
        ["add"] = 5,
        ["remove"] = 5,
        ["install"] = 5,
        ["task"] = 5,
        ["pack"] = 5,
        ["secrets"] = 5,
        ["watch"] = 6,
    };

    public static int Main(string[] args)
    {
        try
        {
            return Run(args);
        }
        catch (IOException ex)
        {
            return Fail(ex.Message);
        }
        catch (UnauthorizedAccessException ex)
        {
            return Fail(ex.Message);
        }
    }

    private static int Run(string[] args)
    {
        if (args.Length == 0)
        {
            StartUp(null);
            return Repl.Run();
        }

        string command = args[0];
        string[] rest = args[1..];
        StartUp(command);
        switch (command)
        {
            case "--version" or "-v" or "version":
                Console.WriteLine(SinewEngine.Version);
                return 0;
            case "--help" or "-h" or "help":
                PrintHelp();
                return 0;
            case "repl":
                return Repl.Run();
            case "run":
                return RunCommand(rest);
            case "check":
                return CheckCommand(rest);
            case "test":
                return TestCommand.Run(rest);
            case "new":
                return NewCommand(rest);
            case "update":
                return SelfUpdater.Run(rest);
        }

        if (PlannedCommands.TryGetValue(command, out int milestone))
        {
            return Fail($"'sinew {command}' is planned for milestone {milestone} and is not available yet", 2);
        }

        if (command.EndsWith(".snw", StringComparison.OrdinalIgnoreCase))
        {
            return RunCommand(args);
        }

        Console.Error.WriteLine($"sinew: unknown command '{command}'");
        PrintHelp(Console.Error);
        return 2;
    }

    /// <summary>Tidies up after a Windows update, then shows the once-a-day new version notice.</summary>
    private static void StartUp(string? command)
    {
        SelfUpdater.CleanUpPreviousUpdate();
        UpdateCheck.ShowNoticeIfNewer(command);
    }

    /// <summary>
    /// sinew run [--no-input] [file] [--help] [-- script arguments]. Everything after -- goes to the
    /// script; --help after the file prints the help generated from the script's args block.
    /// </summary>
    private static int RunCommand(string[] args)
    {
        int separator = Array.IndexOf(args, "--");
        string[] own = separator < 0 ? args : args[..separator];
        var scriptArguments = new List<string>(separator < 0 ? [] : args[(separator + 1)..]);

        string? file = null;
        bool noInput = false;
        foreach (string arg in own)
        {
            switch (arg)
            {
                case "--no-input":
                    noInput = true;
                    break;
                case "--help" or "-h" when file is not null:
                    scriptArguments.Insert(0, "--help");
                    break;
                case "--help" or "-h":
                    Console.WriteLine("""
                        Usage: sinew run [--no-input] [file.snw] [--help] [-- arguments for the script]

                          --no-input   never ask questions; ask and choose use their defaults
                          --help       after a file: show the arguments the script takes
                        """);
                    return 0;
                default:
                    if (arg.StartsWith('-'))
                    {
                        return Fail($"unknown option '{arg}' for sinew run; arguments for the script go after --", 2);
                    }

                    if (file is not null)
                    {
                        return Fail($"'{arg}' looks like an argument for the script; put it after --: sinew run {file} -- {arg}", 2);
                    }

                    file = arg;
                    break;
            }
        }

        if (file is null)
        {
            var project = ProjectFile.FindNearest(Directory.GetCurrentDirectory());
            string? entry = project?.Get("project", "entry");
            if (project is null || entry is null)
            {
                return Fail("no file given and no sinew.toml with a [project] entry found here", 2);
            }

            file = Path.Combine(project.Directory, entry);
        }

        if (!File.Exists(file))
        {
            return Fail($"file not found: {file}", 2);
        }

        bool stdinPiped = Console.IsInputRedirected;
        bool interactive = !noInput && !stdinPiped;
        var engine = SinewEngine.Create(new SinewOptions
        {
            Output = Console.Out,
            Notes = Console.Error,
            TerminalWidth = TerminalWidth,
            TerminalColor = TerminalColor,
            Arguments = scriptArguments,
            Input = interactive ? new ConsoleInput() : null,
            Stdin = stdinPiped ? Console.In : null,
        });
        var result = engine.RunFile(file, Path.GetRelativePath(Directory.GetCurrentDirectory(), file).Replace('\\', '/'));
        if (result.Error is { } error)
        {
            Console.Out.Flush();
            Console.Error.WriteLine(error.Formatted);
            return 1;
        }

        return 0;
    }

    private static int CheckCommand(string[] args)
    {
        if (args.Length == 0)
        {
            return Fail("usage: sinew check <file.snw>", 2);
        }

        int failures = 0;
        foreach (string file in args)
        {
            if (!File.Exists(file))
            {
                Console.Error.WriteLine($"sinew: file not found: {file}");
                failures++;
                continue;
            }

            if (SinewEngine.Check(File.ReadAllText(file), file, Path.GetDirectoryName(Path.GetFullPath(file))) is { } error)
            {
                Console.Error.WriteLine(error.Formatted);
                failures++;
            }
            else
            {
                Console.WriteLine($"{file}: ok");
            }
        }

        return failures == 0 ? 0 : 1;
    }

    private static int NewCommand(string[] args)
    {
        if (args.Length != 2 || !Scaffolder.TryParseKind(args[0], out var kind))
        {
            return Fail("usage: sinew new <solution|project|package|plugin> <name>", 2);
        }

        string name = args[1];
        if (!Scaffolder.IsValidName(name))
        {
            return Fail($"'{name}' is not a valid name: use letters, digits, '-' and '_', starting with a letter", 2);
        }

        var files = Scaffolder.Create(kind, name, Directory.GetCurrentDirectory());
        Console.WriteLine($"Created {kind.ToString().ToLowerInvariant()} '{name}':");
        foreach (string file in files.Distinct())
        {
            Console.WriteLine("  " + Path.GetRelativePath(Directory.GetCurrentDirectory(), file).Replace('\\', '/'));
        }

        if (kind == ScaffoldKind.Project)
        {
            Console.WriteLine($"Run it with: cd {name} && sinew run");
        }

        return 0;
    }

    /// <summary>Columns for terminal charts: the window width at a terminal, else 80.</summary>
    internal static int TerminalWidth
    {
        get
        {
            if (Console.IsOutputRedirected)
            {
                return 80;
            }

            try
            {
                return Console.WindowWidth > 0 ? Console.WindowWidth - 1 : 80;
            }
            catch (IOException)
            {
                return 80;
            }
        }
    }

    /// <summary>Colour in terminal charts: only at a terminal, and never when NO_COLOR is set or TERM is dumb.</summary>
    internal static bool TerminalColor =>
        !Console.IsOutputRedirected &&
        string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("NO_COLOR")) &&
        System.Environment.GetEnvironmentVariable("TERM") != "dumb";

    private static int Fail(string message, int code = 1)
    {
        Console.Error.WriteLine("sinew: " + message);
        return code;
    }

    private static void PrintHelp(TextWriter? writer = null)
    {
        writer ??= Console.Out;
        writer.WriteLine($"""
            Sinew {SinewEngine.Version}: load tables, shape them with pipelines, turn them into pictures.

            Usage:
              sinew                         open the REPL
              sinew repl                    open the REPL
              sinew run [file.snw] [-- args] run a file, or the entry of the project in this folder
              sinew run file.snw --help     show the arguments a script takes
              sinew check <file.snw>...     check syntax, types and units without reading data
              sinew test [folder] [--update] run the tests in tests/: golden outputs and expect checks
              sinew new <kind> <name>       create a solution, project, package or plugin
              sinew update [--check]        update sinew to the latest release
              sinew --version               print the version
              sinew --help                  print this help

            Planned: build, add, remove, install, task, pack, secrets, watch.
            Sinew checks for a new release once a day; set SINEW_NO_UPDATE_CHECK=1 to turn that off.
            Docs: https://barpos.github.io/Sinew
            """);
    }
}
