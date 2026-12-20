using Tomlyn.Model;

namespace Sinew.Packages;

/// <summary>
/// The settings in force for a project: Sinew's defaults, overridden by the solution's sinew.toml,
/// overridden by the project's. A value written in code (dec(2, round: up), using rates) beats them all.
/// </summary>
public sealed class Settings
{
    /// <summary>The keys each table may hold, for warnings about misspelt ones.</summary>
    public static readonly IReadOnlyDictionary<string, string[]> KnownKeys = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["settings"] = ["locale", "timezone", "decimal", "graphics"],
        ["numbers"] = ["round"],
        ["currency"] = ["base", "rates"],
        ["rules"] = ["strict", "repl_partial", "require_expect"],
        ["paths"] = ["packages", "build"],
    };

    public string Locale { get; private set; } = "en-US";

    public string Timezone { get; private set; } = "local";

    /// <summary><c>[settings] graphics</c>: how show draws charts at a terminal (auto, blocks, kitty or sixel). Null when not written.</summary>
    public string? Graphics { get; private set; }

    /// <summary><c>[settings] decimal</c>: ",", "." or "auto" (detect per file). Null when not written.</summary>
    public string? Decimal { get; private set; }

    /// <summary>
    /// The decimal separator of CSV files: true for a comma, false for a point, null to detect it per file.
    /// <c>decimal</c> decides; without it, a <c>locale</c> written in sinew.toml does.
    /// </summary>
    public bool? DecimalComma => Decimal switch
    {
        "," => true,
        "." => false,
        "auto" => null,
        _ => Sources.ContainsKey("settings.locale") ? LocaleUsesDecimalComma(Locale) : null,
    };

    /// <summary>True when numbers in <paramref name="locale"/> (such as "pl-PL") use a decimal comma.</summary>
    public static bool LocaleUsesDecimalComma(string locale) => Sinew.Types.Locales.UsesDecimalComma(locale);

    /// <summary>The rounding mode dec(n) uses when no round: is written.</summary>
    public string Round { get; private set; } = "nearest";

    public string? CurrencyBase { get; private set; }

    /// <summary>The exchange-rate file, as a full path.</summary>
    public string? CurrencyRates { get; private set; }

    /// <summary>A type error stops sinew run. When false it is printed as a warning and the program runs.</summary>
    public bool Strict { get; private set; } = true;

    /// <summary>The REPL runs a pipeline up to the step that failed and shows that result.</summary>
    public bool ReplPartial { get; private set; } = true;

    /// <summary>Every program that saves a file needs at least one expect.</summary>
    public bool RequireExpect { get; private set; }

    /// <summary>Where packages are unpacked, as a full path.</summary>
    public string? PackagesPath { get; private set; }

    /// <summary>Where sinew build caches checked programs, as a full path.</summary>
    public string? BuildPath { get; private set; }

    /// <summary>
    /// <c>[databases]</c>: names for <c>read sql name "…"</c>, as connection strings in which <c>${NAME}</c>
    /// is filled from secrets. A SQLite path is made absolute from the sinew.toml that names it.
    /// </summary>
    public Dictionary<string, string> Databases { get; } = new(StringComparer.Ordinal);

    /// <summary>Problems such as unknown keys; they do not stop a run.</summary>
    public List<string> Warnings { get; } = [];

    /// <summary>Which file each setting came from, as "table.key" → path.</summary>
    public Dictionary<string, string> Sources { get; } = new(StringComparer.Ordinal);

    /// <summary>Applies the settings of <paramref name="file"/> on top of the ones so far.</summary>
    public void Apply(ProjectFile file)
    {
        foreach (var (table, value) in file.Root)
        {
            if (table == "databases" && value is TomlTable databases)
            {
                foreach (var (name, raw) in databases)
                {
                    Databases[name] = Database(file, name, raw);
                    Sources["databases." + name] = file.Path;
                }

                continue;
            }

            if (value is not TomlTable values || !KnownKeys.TryGetValue(table, out var keys))
            {
                continue;
            }

            foreach (var (key, raw) in values)
            {
                if (!keys.Contains(key))
                {
                    Warnings.Add($"{file.Path}: unknown key '{key}' in [{table}]; known keys: {string.Join(", ", keys)}");
                    continue;
                }

                Set(file, table, key, raw);
            }
        }
    }

    private static string Database(ProjectFile file, string name, object? raw)
    {
        string where = $"{file.Path}: [databases] {name}";
        string text = raw as string ?? throw new FormatException($"{where} must be a connection string in quotes, such as \"${{DB_URL}}\"");
        string lower = text.ToLowerInvariant();
        bool literalPassword = !text.Contains("${", StringComparison.Ordinal) &&
            (lower.Contains("password=", StringComparison.Ordinal) || lower.Contains("pwd=", StringComparison.Ordinal) ||
             (Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.UserInfo.Contains(':', StringComparison.Ordinal)));
        if (literalPassword)
        {
            throw new FormatException($"{where} holds a password; put it in .env and write ${{NAME}} here, such as \"postgres://app:${{DB_PASSWORD}}@db.local/clinic\"");
        }

        if (text.StartsWith("duckdb:", StringComparison.OrdinalIgnoreCase))
        {
            // a DuckDB file (the duckdb plugin): relative to the sinew.toml that names it, like SQLite files
            string duckFile = text[7..];
            return duckFile.Length == 0 || duckFile == ":memory:" || duckFile.Contains("${", StringComparison.Ordinal) || duckFile.StartsWith("//", StringComparison.Ordinal) || duckFile.Contains('=', StringComparison.Ordinal)
                ? text
                : "duckdb:" + Path.GetFullPath(Path.Combine(file.Directory, duckFile));
        }

        string path = text.StartsWith("sqlite:", StringComparison.OrdinalIgnoreCase) ? text[7..] : text;
        bool sqliteFile = !path.Contains('=', StringComparison.Ordinal) && !path.Contains("${", StringComparison.Ordinal) &&
            (text.StartsWith("sqlite:", StringComparison.OrdinalIgnoreCase) ||
             new[] { ".db", ".sqlite", ".sqlite3", ".db3" }.Any(e => lower.EndsWith(e, StringComparison.Ordinal)));
        return sqliteFile && path != ":memory:" ? "sqlite:" + Path.GetFullPath(Path.Combine(file.Directory, path)) : text;
    }

    private void Set(ProjectFile file, string table, string key, object? raw)
    {
        string where = $"{file.Path}: [{table}] {key}";
        string Text() => raw as string ?? throw new FormatException($"{where} must be text in quotes");
        bool Flag() => raw is bool b ? b : throw new FormatException($"{where} must be true or false");
        string FullPath() => Path.GetFullPath(Path.Combine(file.Directory, Text()));

        switch (table + "." + key)
        {
            case "settings.locale":
                Locale = Text();
                break;
            case "settings.timezone":
                Timezone = Text();
                break;
            case "settings.graphics":
                string graphics = Text();
                if (graphics is not ("auto" or "blocks" or "kitty" or "sixel"))
                {
                    throw new FormatException($"{where} = \"{graphics}\" is not a graphics mode; use \"auto\", \"blocks\", \"kitty\" or \"sixel\"");
                }

                Graphics = graphics;
                break;
            case "settings.decimal":
                string separator = Text();
                if (separator is not ("," or "." or "auto"))
                {
                    throw new FormatException($"{where} = \"{separator}\" is not a decimal separator; use \",\", \".\" or \"auto\"");
                }

                Decimal = separator;
                break;
            case "numbers.round":
                string mode = Text();
                if (!Sinew.Types.Rounding.ModeNames.Contains(mode))
                {
                    throw new FormatException($"{where} = \"{mode}\" is not a rounding mode; use one of {string.Join(", ", Sinew.Types.Rounding.ModeNames)}");
                }

                Round = mode;
                break;
            case "currency.base":
                CurrencyBase = Text();
                break;
            case "currency.rates":
                CurrencyRates = FullPath();
                break;
            case "rules.strict":
                Strict = Flag();
                break;
            case "rules.repl_partial":
                ReplPartial = Flag();
                break;
            case "rules.require_expect":
                RequireExpect = Flag();
                break;
            case "paths.packages":
                PackagesPath = FullPath();
                break;
            case "paths.build":
                BuildPath = FullPath();
                break;
        }

        Sources[table + "." + key] = file.Path;
    }
}

/// <summary>
/// Where a program runs: the nearest project (or package) and the solution around it, with their merged
/// settings, the shared lockfile and the .sinew folder.
/// </summary>
public sealed class Workspace
{
    private Workspace(string directory, ProjectFile? project, ProjectFile? solution, ProjectFile? unlisted = null)
    {
        Project = project;
        Solution = solution;
        UnlistedIn = unlisted;
        RootDirectory = solution?.Directory ?? project?.Directory ?? directory;
        Settings = new Settings();
        if (solution is not null)
        {
            Settings.Apply(solution);
        }

        if (project is not null)
        {
            Settings.Apply(project);
        }

        if (project is not null && unlisted is not null)
        {
            string member = Path.GetRelativePath(unlisted.Directory, project.Directory).Replace('\\', '/');
            Settings.Warnings.Add($"{project.Path}: this {project.Kind} is inside the solution '{unlisted.Name}' but not in its members, " +
                $"so the solution's settings do not apply to it; add \"{member}\" to members in {unlisted.Path}");
        }
    }

    /// <summary>
    /// The solution whose folder holds the project although its <c>members</c> do not list it, or null. Its settings
    /// do not apply; <see cref="Settings"/> warns about it.
    /// </summary>
    public ProjectFile? UnlistedIn { get; }

    /// <summary>The nearest project, package or plugin file, or null when only a solution was found.</summary>
    public ProjectFile? Project { get; }

    /// <summary>The solution the project belongs to, or the solution whose folder this is.</summary>
    public ProjectFile? Solution { get; }

    /// <summary>The solution folder, or the project folder when there is no solution.</summary>
    public string RootDirectory { get; }

    public Settings Settings { get; }

    /// <summary>The file that holds dependencies: the project's.</summary>
    public ProjectFile? Manifest => Project;

    public string SinewDirectory => Path.Combine(RootDirectory, ".sinew");

    public string PackagesDirectory => Settings.PackagesPath ?? Path.Combine(SinewDirectory, "packages");

    public string BuildDirectory => Settings.BuildPath ?? Path.Combine(SinewDirectory, "build");

    /// <summary>One lockfile per solution, or per project without one.</summary>
    public string LockPath => Path.Combine(RootDirectory, LockFile.FileName);

    /// <summary>The folders whose .env files are read, solution first.</summary>
    public IEnumerable<string> SecretDirectories
    {
        get
        {
            yield return RootDirectory;
            if (Project is not null && Project.Directory != RootDirectory)
            {
                yield return Project.Directory;
            }
        }
    }

    /// <summary>The projects whose dependencies the lockfile covers: every solution member, or the project.</summary>
    public IReadOnlyList<ProjectFile> Projects
    {
        get
        {
            if (Solution is null)
            {
                return Project is null ? [] : [Project];
            }

            var projects = new List<ProjectFile>();
            foreach (string member in Solution.Members)
            {
                string path = Path.Combine(Solution.Directory, member, ProjectFile.FileName);
                if (!File.Exists(path))
                {
                    throw new FileNotFoundException($"{Solution.Path}: member '{member}' has no {ProjectFile.FileName}", path);
                }

                projects.Add(Project is not null && SamePath(Project.Path, path) ? Project : ProjectFile.Load(path));
            }

            return projects;
        }
    }

    /// <summary>Finds the workspace for <paramref name="directory"/>, or null when there is no sinew.toml above it.</summary>
    public static Workspace? Find(string directory)
    {
        var nearest = ProjectFile.FindNearest(Path.GetFullPath(directory));
        if (nearest is null)
        {
            return null;
        }

        if (nearest.Kind == "solution")
        {
            return new Workspace(directory, null, nearest);
        }

        var solution = FindSolution(nearest, out var unlisted);
        return new Workspace(directory, nearest, solution, nearest.Kind == "project" ? unlisted : null);
    }

    /// <summary>
    /// Adds <paramref name="projectDirectory"/> to the members of the solution in <paramref name="solutionDirectory"/>,
    /// as a path relative to it; returns that path, or null when the solution already lists it.
    /// </summary>
    public static string? AddMember(string solutionDirectory, string projectDirectory)
    {
        var solution = ProjectFile.Load(Path.Combine(solutionDirectory, ProjectFile.FileName));
        if (solution.Kind != "solution")
        {
            throw new FormatException($"{solution.Path} is not a solution");
        }

        if (solution.Members.Any(m => SamePath(Path.Combine(solution.Directory, m), projectDirectory)))
        {
            return null;
        }

        string member = Path.GetRelativePath(solution.Directory, projectDirectory).Replace('\\', '/');
        File.WriteAllText(solution.Path, ManifestEditor.SetMembers(File.ReadAllText(solution.Path), [.. solution.Members, member]));
        return member;
    }

    /// <summary>
    /// The solution above <paramref name="project"/> that lists it as a member. When the nearest sinew.toml above
    /// is a solution that does not list it, <paramref name="unlisted"/> is that solution.
    /// </summary>
    private static ProjectFile? FindSolution(ProjectFile project, out ProjectFile? unlisted)
    {
        unlisted = null;
        for (var dir = new DirectoryInfo(project.Directory).Parent; dir is not null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, ProjectFile.FileName);
            if (!File.Exists(candidate))
            {
                continue;
            }

            var file = ProjectFile.Load(candidate);
            if (file.Kind == "solution" &&
                file.Members.Any(m => SamePath(Path.Combine(dir.FullName, m), project.Directory)))
            {
                return file;
            }

            if (file.Kind == "solution")
            {
                unlisted = file;
            }

            return null; // the nearest sinew.toml above is not a solution that has this project
        }

        return null;
    }

    internal static bool SamePath(string a, string b)
        => string.Equals(Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
}
