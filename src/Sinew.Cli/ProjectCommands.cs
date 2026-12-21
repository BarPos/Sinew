using BarPos.Sinew.Runtime;
using BarPos.Sinew.Sdk;
using Sinew.Packages;
using Sinew.Syntax;

namespace Sinew.Cli;

/// <summary>The project commands: add, remove, install, upgrade, pack, task, secrets and build.</summary>
internal static class ProjectCommands
{
    public static int Add(string[] args)
    {
        string? path = Option(ref args, "--path");
        bool yes = Flag(ref args, "--yes");
        if (args.Length != 1 || args[0].StartsWith('-'))
        {
            return Usage("sinew add <package>[@range] [--yes], sinew add <owner/repo>[@range] [--yes], or sinew add <name> --path <folder>");
        }

        string name = args[0];
        string? range = null;
        int at = name.IndexOf('@', StringComparison.Ordinal);
        if (at > 0)
        {
            range = name[(at + 1)..];
            name = name[..at];
        }

        if (path is null && name.Contains('/', StringComparison.Ordinal))
        {
            string repository = name;
            return WithManager(yes, manager =>
            {
                Console.Error.WriteLine($"Adding github.com/{repository}{(range is null ? "" : " " + range)}");
                var (added, _) = manager.AddFromGitHub(repository, range);
                Console.Error.WriteLine($"Use it with: use {ModuleName.Of(added)}");
            });
        }

        if (!Scaffolder.IsValidName(name))
        {
            return Fail($"'{name}' is not a valid package name");
        }

        return WithManager(yes, manager =>
        {
            Console.Error.WriteLine(path is null ? $"Adding {name}{(range is null ? "" : " " + range)}" : $"Adding {name} from {path}");
            manager.Add(name, range, path);
            Console.Error.WriteLine($"Use it with: use {ModuleName.Of(name)}");
        });
    }

    public static int Remove(string[] args)
    {
        if (args.Length != 1 || args[0].StartsWith('-'))
        {
            return Usage("sinew remove <package>");
        }

        return WithManager(false, manager => manager.Remove(args[0]));
    }

    public static int Install(string[] args)
    {
        bool yes = Flag(ref args, "--yes");
        bool locked = Flag(ref args, "--locked");
        if (args.Length != 0)
        {
            return Usage("sinew install [--locked] [--yes]");
        }

        return WithManager(yes, manager =>
        {
            var lockFile = manager.Install(locked);
            Console.Error.WriteLine(lockFile.Packages.Count == 0
                ? "No packages to install."
                : $"{lockFile.Packages.Count} package{(lockFile.Packages.Count == 1 ? "" : "s")} installed, as in {LockFile.FileName}.");
        });
    }

    public static int Upgrade(string[] args)
    {
        bool yes = Flag(ref args, "--yes");
        if (args.Any(a => a.StartsWith('-')))
        {
            return Usage("sinew upgrade [package...] [--yes]");
        }

        return WithManager(yes, manager =>
        {
            var before = LockFile.TryLoad(manager.Workspace.LockPath);
            var after = manager.Upgrade(args);
            if (before is not null && after.Packages.All(p => before.Find(p.Name)?.Version == p.Version))
            {
                Console.Error.WriteLine("Everything is already at the newest version its range allows.");
            }
        });
    }

    public static int Pack(string[] args)
    {
        string? url = Option(ref args, "--url");
        string? registry = Option(ref args, "--registry");
        if (args.Length != 0)
        {
            return Usage("sinew pack [--url <address with {name} and {version}>] [--registry <SinewPackages folder>]");
        }

        var workspace = FindWorkspace();
        if (workspace is null)
        {
            return Fail("no sinew.toml here; run sinew pack in a package folder");
        }

        try
        {
            if (workspace.Project?.Kind == "package")
            {
                // a package is checked before it is packed, like it will be on install
                foreach (string file in ModuleFiles.Of(workspace.Project.Directory))
                {
                    using var engine = SinewEngine.Create(new SinewOptions { BaseDirectory = workspace.Project.Directory, Notes = TextWriter.Null });
                    if (engine.CheckCode(File.ReadAllText(file), Path.GetRelativePath(Directory.GetCurrentDirectory(), file)) is { } error)
                    {
                        Console.Error.WriteLine(error.Formatted);
                        return 1;
                    }
                }
            }

            var result = Packer.Pack(workspace, url, registry);
            Console.WriteLine($"Packed {result.Name} {result.Version}");
            Console.WriteLine($"  archive  {Path.GetRelativePath(Directory.GetCurrentDirectory(), result.ArchivePath).Replace('\\', '/')}");
            Console.WriteLine($"  sha256   {result.Sha256}");
            Console.WriteLine($"  url      {result.Url}");
            foreach (var platform in result.Platforms)
            {
                Console.WriteLine($"  {platform.Platform,-11} {Path.GetRelativePath(Directory.GetCurrentDirectory(), platform.ArchivePath).Replace('\\', '/')}");
            }

            Console.WriteLine(registry is null
                ? "Registry entry (also saved next to the archive):"
                : $"Added to {Path.Combine(registry, "packages", result.Name, "package.toml")}:");
            Console.WriteLine(result.Entry.TrimEnd());
            Console.WriteLine(result.Platforms.Count == 0
                ? $"Upload the archive to {result.Url} before the registry entry is published."
                : $"Upload the archive and the {result.Platforms.Count} platform archives next to {result.Url} before the registry entry is published.");
            return 0;
        }
        catch (Exception ex) when (ex is PackageException or FormatException or IOException)
        {
            return Fail(ex.Message);
        }
    }

    /// <summary>sinew task [name]: runs a [tasks] entry; each part separated by &amp;&amp; is a sinew command.</summary>
    public static int Task(string[] args, Func<string[], int> run)
    {
        var workspace = FindWorkspace();
        var tasks = new List<KeyValuePair<string, string>>();
        try
        {
            if (workspace?.Project is { } project)
            {
                tasks.AddRange(project.Tasks);
            }

            if (workspace?.Solution is { } solution)
            {
                tasks.AddRange(solution.Tasks.Where(t => tasks.All(p => p.Key != t.Key)));
            }
        }
        catch (FormatException ex)
        {
            return Fail(ex.Message);
        }

        if (args.Length == 0)
        {
            if (tasks.Count == 0)
            {
                return Fail("no [tasks] in sinew.toml here", 2);
            }

            Console.WriteLine("Tasks:");
            int width = tasks.Max(t => t.Key.Length);
            foreach (var (name, command) in tasks)
            {
                Console.WriteLine($"  {name.PadRight(width)}  {command}");
            }

            return 0;
        }

        string wanted = args[0];
        var match = tasks.FirstOrDefault(t => t.Key == wanted);
        if (match.Key is null)
        {
            string? hint = Suggestions.DidYouMean(wanted, tasks.Select(t => t.Key));
            return Fail($"no task named '{wanted}'{(hint is null ? "" : "; " + hint)}" + (tasks.Count == 0 ? "" : $" (tasks: {string.Join(", ", tasks.Select(t => t.Key))})"), 2);
        }

        // tasks run from the folder of the file that defines them
        string folder = workspace!.Project?.Tasks.Any(t => t.Key == wanted) == true ? workspace.Project.Directory : workspace.RootDirectory;
        string previous = Directory.GetCurrentDirectory();
        Directory.SetCurrentDirectory(folder);
        try
        {
            foreach (string part in match.Value.Split("&&", StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                var words = SplitWords(part);
                if (words.Count > 0 && words[0] == "sinew")
                {
                    words.RemoveAt(0);
                }

                if (words.Count > 0 && words[0] == "task" && words.Count > 1 && words[1] == wanted)
                {
                    return Fail($"task '{wanted}' runs itself");
                }

                Console.Error.WriteLine($"> sinew {string.Join(' ', words)}");
                int code = run([.. words, .. args.Skip(1)]);
                if (code != 0)
                {
                    return code;
                }
            }

            return 0;
        }
        finally
        {
            Directory.SetCurrentDirectory(previous);
        }
    }

    private const string SecretsUsage = "sinew secrets check [--env <name>] [--json] | sinew secrets set <NAME> [--env <name>] | sinew secrets remove <NAME> [--env <name>]";

    /// <summary>
    /// sinew secrets check: the secrets the code uses, and which are missing. sinew secrets set and remove keep a
    /// secret in the OS keychain, for this project or solution (and one --env), so it never sits in a file.
    /// </summary>
    public static int Secrets(string[] args)
    {
        string? environment = Option(ref args, "--env");
        bool json = args.Contains("--json");
        args = [.. args.Where(a => a != "--json")];
        switch (args)
        {
            case ["check"] or ["list"]:
                return CheckSecrets(environment, json);
            case ["set", var name]:
                return SetSecret(name, environment, Console.IsInputRedirected ? Console.In.ReadToEnd().TrimEnd('\r', '\n') : ReadHidden($"Value of {name}: "));
            case ["remove", var name]:
                return RemoveSecret(name, environment);
            default:
                return Usage(SecretsUsage);
        }
    }

    /// <summary>Stores <paramref name="value"/> as the secret <paramref name="name"/> in the OS keychain.</summary>
    internal static int SetSecret(string name, string? environment, string? value, IKeychain? keychain = null)
    {
        if (!IsSecretName(name))
        {
            Console.Error.WriteLine($"'{name}' cannot name a secret: use letters, digits, _ . and -");
            return 2;
        }

        if (string.IsNullOrEmpty(value))
        {
            Console.Error.WriteLine("No value given; nothing stored.");
            return 1;
        }

        keychain ??= Keychain.Default;
        if (keychain is null)
        {
            Console.Error.WriteLine("There is no keychain here (or SINEW_KEYCHAIN=off): put the secret in .env instead.");
            return 1;
        }

        string root = FindWorkspace()?.RootDirectory ?? Directory.GetCurrentDirectory();
        try
        {
            keychain.Set(Keychain.ServiceFor(root), Keychain.AccountFor(name, environment), value);
        }
        catch (IOException ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }

        Console.WriteLine($"Stored {name}{(environment is null ? "" : $" for --env {environment}")} in the {keychain.Name} for {root}.");
        return 0;
    }

    /// <summary>Removes the secret <paramref name="name"/> from the OS keychain.</summary>
    internal static int RemoveSecret(string name, string? environment, IKeychain? keychain = null)
    {
        keychain ??= Keychain.Default;
        if (keychain is null)
        {
            Console.Error.WriteLine("There is no keychain here (or SINEW_KEYCHAIN=off).");
            return 1;
        }

        string root = FindWorkspace()?.RootDirectory ?? Directory.GetCurrentDirectory();
        try
        {
            bool removed = keychain.Remove(Keychain.ServiceFor(root), Keychain.AccountFor(name, environment));
            Console.WriteLine(removed ? $"Removed {name}{(environment is null ? "" : $" for --env {environment}")} from the {keychain.Name}." : $"{name} was not in the {keychain.Name}.");
            return 0;
        }
        catch (IOException ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    private static bool IsSecretName(string name) => name.Length > 0 && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '-');

    /// <summary>Reads a line at the terminal without showing it.</summary>
    private static string? ReadHidden(string prompt)
    {
        Console.Error.Write(prompt);
        var value = new System.Text.StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter)
            {
                Console.Error.WriteLine();
                return value.ToString();
            }

            if (key.Key == ConsoleKey.Backspace)
            {
                if (value.Length > 0)
                {
                    value.Length--;
                }
            }
            else if (!char.IsControl(key.KeyChar))
            {
                value.Append(key.KeyChar);
            }
        }
    }

    private static int CheckSecrets(string? environment, bool json, IKeychain? keychain = null)
    {
        var workspace = FindWorkspace();
        var roots = workspace is null ? [Directory.GetCurrentDirectory()] : workspace.Projects.Select(p => p.Directory).DefaultIfEmpty(workspace.RootDirectory).ToList();
        var used = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (string root in roots)
        {
            foreach (string file in Directory.EnumerateFiles(root, "*.snw", SearchOption.AllDirectories)
                         .Where(f => !f.Contains(Path.DirectorySeparatorChar + ".sinew" + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
            {
                ProgramSyntax program;
                try
                {
                    program = Parser.ParseProgram(new SourceText(File.ReadAllText(file), file));
                }
                catch (SinewException)
                {
                    continue; // sinew check reports syntax errors
                }

                foreach (var call in AstWalker.AllExpressions(program.Statements).OfType<CallExpr>())
                {
                    if (call.Callee is NameExpr { Name: "secret" } && call.Arguments is [{ Value: StringExpr { Segments: [TextSegment name] } }])
                    {
                        if (!used.TryGetValue(name.Text, out var files))
                        {
                            used[name.Text] = files = [];
                        }

                        string relative = Path.GetRelativePath(Directory.GetCurrentDirectory(), file).Replace('\\', '/');
                        if (!files.Contains(relative))
                        {
                            files.Add(relative);
                        }
                    }
                }
            }
        }

        // [databases] entries fill ${NAME} from secrets
        foreach (var (database, connection) in workspace?.Settings.Databases ?? [])
        {
            foreach (System.Text.RegularExpressions.Match match in System.Text.RegularExpressions.Regex.Matches(connection, @"\$\{([^}]+)\}"))
            {
                string name = match.Groups[1].Value;
                if (!used.TryGetValue(name, out var files))
                {
                    used[name] = files = [];
                }

                string where = $"[databases] {database}";
                if (!files.Contains(where))
                {
                    files.Add(where);
                }
            }
        }

        keychain ??= Keychain.Default;
        string folder = workspace?.RootDirectory ?? Directory.GetCurrentDirectory();
        var store = global::Sinew.Packages.Secrets.Load(workspace?.SecretDirectories ?? [Directory.GetCurrentDirectory()], environment, keychain: keychain, keychainService: Keychain.ServiceFor(folder));
        string? Shown(string? source) => source switch
        {
            null or "environment" or global::Sinew.Packages.Secrets.KeychainSource => source,
            _ => Path.GetRelativePath(Directory.GetCurrentDirectory(), source).Replace('\\', '/'),
        };

        if (json)
        {
            using var stream = Console.OpenStandardOutput();
            using var writer = new System.Text.Json.Utf8JsonWriter(stream, new System.Text.Json.JsonWriterOptions { Indented = true });
            writer.WriteStartObject();
            writer.WriteString("root", folder);
            writer.WriteString("environment", environment);
            writer.WriteString("keychain", keychain?.Name);
            writer.WriteStartArray("secrets");
            foreach (var (name, files) in used)
            {
                writer.WriteStartObject();
                writer.WriteString("name", name);
                string? source = Shown(store.SourceOf(name));
                writer.WriteBoolean("set", source is not null);
                writer.WriteString("source", source);
                writer.WriteStartArray("usedIn");
                foreach (string file in files)
                {
                    writer.WriteStringValue(file);
                }

                writer.WriteEndArray();
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
            writer.Flush();
            stream.WriteByte((byte)'\n');
            return used.Keys.All(n => store.SourceOf(n) is not null) ? 0 : 1;
        }

        if (used.Count == 0)
        {
            Console.WriteLine("The code uses no secrets.");
            return 0;
        }

        int missing = 0;
        int width = used.Keys.Max(k => k.Length);
        foreach (var (name, files) in used)
        {
            string? source = store.SourceOf(name);
            if (source is null)
            {
                missing++;
            }

            string where = source switch
            {
                null => "MISSING",
                "environment" => "set (environment variable)",
                global::Sinew.Packages.Secrets.KeychainSource => "set (keychain)",
                _ => "set (" + Shown(source) + ")",
            };
            Console.WriteLine($"  {name.PadRight(width)}  {where,-30}  used in {string.Join(", ", files)}");
        }

        if (missing > 0)
        {
            Console.Error.WriteLine($"{missing} secret{(missing == 1 ? " is" : "s are")} missing: add {(missing == 1 ? "it" : "them")} to .env (see .env.example), store {(missing == 1 ? "it" : "them")} with sinew secrets set NAME, or set the environment variable{(missing == 1 ? "" : "s")}.");
            return 1;
        }

        return 0;
    }

    /// <summary>sinew build: checks every program of the project and records what was checked in .sinew/build.</summary>
    public static int Build(string[] args)
    {
        if (args.Length != 0)
        {
            return Usage("sinew build");
        }

        var workspace = FindWorkspace();
        if (workspace is null)
        {
            return Fail("no sinew.toml here; sinew build works in a project or solution");
        }

        var projects = workspace.Projects;
        int failures = 0;
        int count = 0;
        var manifest = new List<string>();
        foreach (var project in projects)
        {
            string src = Path.Combine(project.Directory, "src");
            if (!Directory.Exists(src))
            {
                continue;
            }

            using var engine = SinewEngine.Create(new SinewOptions { BaseDirectory = project.Directory, Notes = TextWriter.Null, Output = TextWriter.Null });
            foreach (string file in Directory.EnumerateFiles(src, "*.snw", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            {
                count++;
                string relative = Path.GetRelativePath(Directory.GetCurrentDirectory(), file).Replace('\\', '/');
                string text = File.ReadAllText(file);
                var error = SinewEngine.Check(text, relative, project.Directory, out var warnings);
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
                    manifest.Add($"{Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)))}  {Path.GetRelativePath(workspace.RootDirectory, file).Replace('\\', '/')}");
                }
            }
        }

        Directory.CreateDirectory(workspace.BuildDirectory);
        File.WriteAllText(Path.Combine(workspace.BuildDirectory, "checked.txt"),
            $"# files that passed sinew check, with their SHA-256; written by sinew build {SinewEngine.Version}\n" + string.Join("\n", manifest) + "\n");
        if (failures > 0)
        {
            Console.Error.WriteLine($"{failures} of {count} file{(count == 1 ? "" : "s")} failed the check.");
            return 1;
        }

        Console.WriteLine($"Checked {count} file{(count == 1 ? "" : "s")}: ok.");
        return 0;
    }

    // ----- Helpers -----

    private static int WithManager(bool yes, Action<PackageManager> action)
    {
        Workspace? workspace;
        try
        {
            workspace = FindWorkspace();
        }
        catch (FormatException ex)
        {
            return Fail(ex.Message);
        }

        if (workspace is null)
        {
            return Fail("no sinew.toml here; create a project first: sinew new project <name>");
        }

        using var registry = Registry.Default();
        var manager = new PackageManager(workspace, registry, Console.Error)
        {
            SdkContract = SdkInfo.ContractVersion,
            ConfirmPlugin = (entry, version) => ConfirmPlugin(entry, version, yes),
            Verify = Verify,
        };
        try
        {
            action(manager);
            return 0;
        }
        catch (Exception ex) when (ex is PackageException or FormatException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return Fail(ex.Message);
        }
    }

    private static bool ConfirmPlugin(IndexEntry entry, IndexVersion version, bool yes)
    {
        Console.Error.WriteLine($"{entry.Name} {version.Version} is a plugin: it runs its own program on this computer.");
        Console.Error.WriteLine($"  from {version.Url}");
        if (entry.Description.Length > 0)
        {
            Console.Error.WriteLine($"  {entry.Description}");
        }

        if (yes)
        {
            Console.Error.WriteLine("  allowed by --yes");
            return true;
        }

        if (Console.IsInputRedirected)
        {
            Console.Error.WriteLine("  not allowed: there is no terminal to confirm; pass --yes to allow it (for example in CI)");
            return false;
        }

        Console.Error.Write("Allow it? [y/N]: ");
        string? answer = Console.ReadLine();
        return answer?.Trim().ToLowerInvariant() is "y" or "yes";
    }

    /// <summary>Type-checks a newly installed Sinew package with the packages it can use.</summary>
    private static void Verify(InstalledPackage package, IReadOnlyList<InstalledPackage> available)
    {
        using var engine = SinewEngine.Create(new SinewOptions { BaseDirectory = package.Directory, Output = TextWriter.Null, Notes = TextWriter.Null });
        if (engine.VerifyPackage(package, available) is { } error)
        {
            throw new PackageException($"{package.Name} {package.Version} does not pass the check, so it was not installed:\n{error.Formatted}");
        }
    }

    private static Workspace? FindWorkspace() => Workspace.Find(Directory.GetCurrentDirectory());

    private static string? Option(ref string[] args, string name)
    {
        int index = Array.IndexOf(args, name);
        if (index < 0)
        {
            return null;
        }

        if (index + 1 >= args.Length)
        {
            throw new ArgumentException($"{name} needs a value");
        }

        string value = args[index + 1];
        args = [.. args[..index], .. args[(index + 2)..]];
        return value;
    }

    private static bool Flag(ref string[] args, string name)
    {
        bool found = args.Contains(name);
        args = [.. args.Where(a => a != name)];
        return found;
    }

    /// <summary>Splits a task command into words, keeping "quoted parts" together.</summary>
    internal static List<string> SplitWords(string text)
    {
        var words = new List<string>();
        var current = new System.Text.StringBuilder();
        bool quoted = false;
        bool any = false;
        foreach (char c in text)
        {
            if (c == '"')
            {
                quoted = !quoted;
                any = true;
            }
            else if (char.IsWhiteSpace(c) && !quoted)
            {
                if (any)
                {
                    words.Add(current.ToString());
                    current.Clear();
                    any = false;
                }
            }
            else
            {
                current.Append(c);
                any = true;
            }
        }

        if (any)
        {
            words.Add(current.ToString());
        }

        return words;
    }

    private static int Usage(string usage)
    {
        Console.Error.WriteLine("usage: " + usage);
        return 2;
    }

    private static int Fail(string message, int code = 1)
    {
        Console.Error.WriteLine("sinew: " + message);
        return code;
    }
}
