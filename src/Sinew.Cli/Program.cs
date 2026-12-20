using BarPos.Sinew.Runtime;
using Sinew.Cli.Updates;
using Sinew.Packages;

namespace Sinew.Cli;

public static class Program
{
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
        catch (ArgumentException ex)
        {
            return Fail(ex.Message, 2);
        }
    }

    internal static int Run(string[] args)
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
            case "watch":
                return RunCommand(rest, watch: true);
            case "serve":
                return ServeCommand.Run(rest);
            case "check":
                return CheckCommand(rest);
            case "fmt":
                return FmtCommand.Run(rest);
            case "lsp":
                return Lsp.LanguageServer.Run(rest);
            case "test":
                return TestCommand.Run(rest);
            case "render":
                return RenderCommand.Run(rest);
            case "mcp":
                return Mcp.McpServer.Run(rest);
            case "new":
                return NewCommand(rest);
            case "update":
                return SelfUpdater.Run(rest);
            case "add":
                return ProjectCommands.Add(rest);
            case "remove":
                return ProjectCommands.Remove(rest);
            case "install":
                return ProjectCommands.Install(rest);
            case "upgrade":
                return ProjectCommands.Upgrade(rest);
            case "pack":
                return ProjectCommands.Pack(rest);
            case "task":
                return ProjectCommands.Task(rest, Run);
            case "secrets":
                return ProjectCommands.Secrets(rest);
            case "snapshots":
                return SnapshotCommands.Snapshots(rest);
            case "sql":
                return SqlCommands.Sql(rest);
            case "packages":
                return PackageCommands.Packages(rest);
            case "search":
                return PackageCommands.Search(rest);
            case "build":
                return ProjectCommands.Build(rest);
        }

        if (command.EndsWith(".snw", StringComparison.OrdinalIgnoreCase) || command.EndsWith(".snwnb", StringComparison.OrdinalIgnoreCase))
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
    private static int RunCommand(string[] args, bool watch = false)
    {
        string verb = watch ? "watch" : "run";
        int separator = Array.IndexOf(args, "--");
        string[] own = separator < 0 ? args : args[..separator];
        var scriptArguments = new List<string>(separator < 0 ? [] : args[(separator + 1)..]);

        string? file = null;
        string? environment = null;
        bool noInput = false;
        bool snapshot = false;
        bool refresh = false;
        string? replay = null;
        for (int i = 0; i < own.Length; i++)
        {
            string arg = own[i];
            switch (arg)
            {
                case "--no-input":
                    noInput = true;
                    break;
                case "--snapshot" when !watch:
                    snapshot = true;
                    break;
                case "--refresh":
                    refresh = true;
                    break;
                case "--replay" when !watch:
                    if (i + 1 >= own.Length)
                    {
                        return Fail("--replay needs a snapshot folder, such as --replay .sinew/snapshots/20261215-091500-report", 2);
                    }

                    replay = own[++i];
                    break;
                case "--env":
                    if (i + 1 >= own.Length)
                    {
                        return Fail("--env needs a name, such as --env prod (reads .env.prod)", 2);
                    }

                    environment = own[++i];
                    break;
                case "--help" or "-h" when file is not null:
                    scriptArguments.Insert(0, "--help");
                    break;
                case "--help" or "-h":
                    Console.WriteLine($"""
                        Usage: sinew {verb} [options] [file.snw] [--help] [-- arguments for the script]

                          --no-input       never ask questions; ask and choose use their defaults
                          --env name       also read secrets from .env.<name>, such as .env.prod
                          --refresh        run read sql … cache queries again instead of using kept rows
                        """ + (watch ? "" : "\n" + """
                          --snapshot       keep a copy of every input (files, query rows, piped input, arguments,
                                           the time) in .sinew/snapshots, to replay the run later
                          --replay folder  run on a snapshot's inputs instead of the real ones; without a file,
                                           runs the script the snapshot was taken of
                        """) + "\n" + """
                          --help           after a file: show the arguments the script takes
                        """ + (watch ? """

                        sinew watch runs the file, then keeps it running: when a file or query named by
                        watch changes, it reads it again, recomputes the live bindings that use it and
                        redraws. Questions are asked once, before the first run. Ctrl+C stops.
                        """ : ""));
                    return 0;
                default:
                    if (arg.StartsWith('-'))
                    {
                        return Fail($"unknown option '{arg}' for sinew {verb}; arguments for the script go after --", 2);
                    }

                    if (file is not null)
                    {
                        return Fail($"'{arg}' looks like an argument for the script; put it after --: sinew {verb} {file} -- {arg}", 2);
                    }

                    file = arg;
                    break;
            }
        }

        if (snapshot && replay is not null)
        {
            return Fail("use --snapshot or --replay, not both", 2);
        }

        if (file is null && replay is not null)
        {
            try
            {
                file = SinewEngine.SnapshotScript(replay);
            }
            catch (FileNotFoundException ex)
            {
                return Fail(ex.Message, 2);
            }
        }

        if (file is null)
        {
            file = ProjectEntry(out string? problem);
            if (file is null)
            {
                return Fail(problem!, problem!.StartsWith("this is", StringComparison.Ordinal) || problem.StartsWith("no file", StringComparison.Ordinal) ? 2 : 1);
            }
        }

        if (!File.Exists(file))
        {
            return Fail($"file not found: {file}", 2);
        }

        bool stdinPiped = Console.IsInputRedirected;
        bool interactive = !noInput && !stdinPiped;
        string? snapshotFolder = null;
        if (snapshot)
        {
            string root = Workspace.Find(Path.GetDirectoryName(Path.GetFullPath(file))!)?.SinewDirectory ?? Path.Combine(Directory.GetCurrentDirectory(), ".sinew");
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
            snapshotFolder = Path.Combine(root, "snapshots", $"{stamp}-{Path.GetFileNameWithoutExtension(file)}");
            for (int n = 2; Directory.Exists(snapshotFolder); n++)
            {
                snapshotFolder = Path.Combine(root, "snapshots", $"{stamp}-{Path.GetFileNameWithoutExtension(file)}-{n}");
            }
        }

        if (replay is not null && !File.Exists(Path.Combine(replay, "snapshot.json")))
        {
            return Fail($"{replay} is not a snapshot: it has no snapshot.json", 2);
        }

        using var engine = SinewEngine.Create(new SinewOptions
        {
            // The project around the script, not around the current folder: sinew run sales/src/main.snw from the
            // solution's folder uses the sales project's settings. Relative file names still start at the current folder.
            ProjectPath = Path.GetDirectoryName(Path.GetFullPath(file)),
            Snapshot = snapshotFolder,
            Replay = replay,
            RefreshCache = refresh,
            Environment = environment,
            Output = Console.Out,
            Notes = Console.Error,
            TerminalWidth = TerminalWidth,
            TerminalColor = TerminalColor,
            TerminalGraphics = TerminalGraphics,
            Arguments = scriptArguments,
            Input = interactive ? new ConsoleInput() : null,
            Stdin = stdinPiped ? Console.In : null,
        });
        foreach (string warning in engine.Settings.Warnings)
        {
            Console.Error.WriteLine("warning: " + warning);
        }

        string display = Path.GetRelativePath(Directory.GetCurrentDirectory(), file).Replace('\\', '/');
        if (replay is not null)
        {
            Console.Error.WriteLine($"note: replaying the snapshot in {replay}: no file is read and no query is sent");
        }

        if (watch)
        {
            return WatchCommand.Run(engine, file, display);
        }

        var result = engine.RunFile(file, display);
        if (snapshotFolder is not null)
        {
            Console.Error.WriteLine($"note: snapshot saved in {Path.GetRelativePath(Directory.GetCurrentDirectory(), snapshotFolder).Replace('\\', '/')}; replay it with sinew run --replay <that folder>");
        }

        if (result.Error is { } error)
        {
            Console.Out.Flush();
            Console.Error.WriteLine(error.Formatted);
            return 1;
        }

        return result.ExitCode ?? 0;
    }

    /// <summary>The entry file of the project in this folder, or null with the reason.</summary>
    internal static string? ProjectEntry(out string? problem)
    {
        Workspace? workspace;
        try
        {
            workspace = Workspace.Find(Directory.GetCurrentDirectory());
        }
        catch (FormatException ex)
        {
            problem = ex.Message;
            return null;
        }

        string? entry = workspace?.Project?.Get("project", "entry");
        if (workspace?.Project is not { } project || entry is null)
        {
            problem = workspace?.Solution is { } solution && workspace.Project is null
                ? $"this is the solution {solution.Name}; cd into one of its projects ({string.Join(", ", solution.Members)}) or give a file"
                : "no file given and no sinew.toml with a [project] entry found here";
            return null;
        }

        problem = null;
        return Path.Combine(project.Directory, entry);
    }

    private static int CheckCommand(string[] args)
    {
        if (args.Length == 0)
        {
            var workspace = Workspace.Find(Directory.GetCurrentDirectory());
            if (workspace is null)
            {
                return Fail("usage: sinew check <file.snw>..., or run it in a project to check all of its src/ files", 2);
            }

            args = [.. workspace.Projects
                .Select(p => Path.Combine(p.Directory, "src"))
                .Where(Directory.Exists)
                .SelectMany(src => Directory.EnumerateFiles(src, "*.snw", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
                .Select(f => Path.GetRelativePath(Directory.GetCurrentDirectory(), f))];
            if (args.Length == 0)
            {
                return Fail("no .snw files under src/ in this project", 2);
            }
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

            var error = SinewEngine.Check(SinewEngine.ReadProgram(file), file, Path.GetDirectoryName(Path.GetFullPath(file)), out var warnings);
            foreach (var warning in warnings)
            {
                Console.Error.WriteLine(warning.Formatted);
            }

            if (error is not null)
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

        if (kind == ScaffoldKind.Project && Workspace.Find(Directory.GetCurrentDirectory()) is { Project: null, Solution: { } solution })
        {
            // Made inside a solution's folder (not inside one of its projects): it becomes a member, so the
            // solution's settings apply to it.
            if (Workspace.AddMember(solution.Directory, Path.Combine(Directory.GetCurrentDirectory(), name)) is { } member)
            {
                Console.WriteLine($"Added \"{member}\" to the members of the solution '{solution.Name}'; its settings apply unless the project sets its own.");
            }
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

    /// <summary>
    /// How charts are drawn: as text when the output is not a terminal; otherwise as SINEW_GRAPHICS says
    /// (auto, blocks, kitty or sixel), and "auto" lets sinew.toml or the terminal decide.
    /// </summary>
    internal static string? TerminalGraphics
    {
        get
        {
            if (Console.IsOutputRedirected || System.Environment.GetEnvironmentVariable("TERM") == "dumb")
            {
                return null;
            }

            string? requested = System.Environment.GetEnvironmentVariable("SINEW_GRAPHICS")?.Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(requested))
            {
                return "auto";
            }

            if (!global::Sinew.Render.Terminal.TerminalGraphics.ModeNames.Contains(requested))
            {
                Console.Error.WriteLine($"note: SINEW_GRAPHICS={requested} is not a graphics mode (auto, blocks, kitty or sixel); detecting the terminal instead");
                return "auto";
            }

            return requested;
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
            Sinew {SinewEngine.Version}: a small language for data analysis and drawing the results.

            Usage:
              sinew                         open the REPL
              sinew repl                    open the REPL
              sinew run [file.snw] [-- args] run a file, or the entry of the project in this folder
              sinew run file.snw --help     show the arguments a script takes
              sinew watch [file.snw]        run, then redraw whenever a watched file or query changes
              sinew serve [file.snw]        show the file as a report in the browser; it reloads on changes
              sinew check [file.snw]...     check syntax, types and units without running
              sinew fmt [file.snw]... [--check] lay out files in the standard style
              sinew render notebook.snwnb   run a notebook and save it as HTML (--to md for Markdown)
              sinew lsp                     language server for editors, on stdin and stdout
              sinew mcp                     MCP server for AI agents: run and check code, read the reference
              sinew test [folder] [--update] run the tests in tests/: golden outputs and expect checks
              sinew new <kind> <name>       create a solution, project, package or plugin
              sinew task [name]             run a task from [tasks], or list them
              sinew build                   check every file of the project into .sinew/build
              sinew snapshots [--json]      list the snapshots of sinew run --snapshot; remove <folder> deletes one
              sinew sql [--json]            list the [databases]; tables <name> shows their tables; cache [clear] the cached queries

            Packages:
              sinew add <package>[@range]   add a dependency (sinew add common --path ../common for a local one)
              sinew add <owner/repo>[@range] add a package from the releases of a GitHub repository
              sinew remove <package>        remove a dependency
              sinew install [--locked]      install exactly what sinew.lock lists
              sinew upgrade [package]...    move to the newest versions the ranges allow
              sinew packages [--json]       list the dependencies with their locked and newest versions
              sinew search [text] [--json]  list the packages in the registry, filtered by name or description
              sinew pack [--registry dir]   build a package archive and its registry entry
              sinew secrets check           list the secrets the code uses and which are missing

              sinew update [--check]        update sinew itself to the latest release
              sinew --version               print the version
              sinew --help                  print this help

            Sinew checks for a new release once a day; set SINEW_NO_UPDATE_CHECK=1 to turn that off.
            Docs: https://barpos.github.io/Sinew
            """);
    }
}
