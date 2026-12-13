using System.Globalization;
using System.Text.RegularExpressions;
using Tomlyn;
using Tomlyn.Model;
using Tomlyn.Serialization;

namespace Sinew.Packages;

/// <summary>
/// A dependency from <c>[dependencies]</c>: a version range from the registry, a version range from the
/// releases of a GitHub repository (<paramref name="GitHub"/> is owner/repo), or a local path.
/// </summary>
public sealed record DependencySpec(string Name, string? Range, string? Path, string? GitHub = null)
{
    /// <summary>The name Sinew code uses after <c>use</c>: <c>charts-extra</c> becomes <c>charts_extra</c>.</summary>
    public string ModuleName => Packages.ModuleName.Of(Name);

    public bool IsPath => Path is not null;

    public bool IsGitHub => GitHub is not null;
}

/// <summary>Turns package names into the names Sinew code uses for them.</summary>
public static class ModuleName
{
    public static string Of(string packageName) => packageName.Replace('-', '_');
}

/// <summary>A sinew.toml file: a solution, project, package or plugin, read with Tomlyn.</summary>
public sealed partial class ProjectFile
{
    public const string FileName = "sinew.toml";

    private static readonly string[] Kinds = ["solution", "project", "package", "plugin"];

    private ProjectFile(string path, string text, TomlTable root)
    {
        Path = path;
        Text = text;
        Root = root;
    }

    public string Path { get; }

    /// <summary>The file's text as read, so edits can keep its layout and comments.</summary>
    public string Text { get; }

    public TomlTable Root { get; }

    public string Directory => System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(Path))!;

    public bool HasTable(string name) => Root.TryGetValue(name, out var value) && value is TomlTable;

    /// <summary>A table such as <c>[settings]</c>, or null.</summary>
    public TomlTable? Table(string name) => Root.TryGetValue(name, out var value) ? value as TomlTable : null;

    /// <summary>A scalar value as text (numbers and booleans in their TOML spelling), or null.</summary>
    public string? Get(string table, string key)
        => Table(table) is { } values && values.TryGetValue(key, out var value) ? ScalarText(value) : null;

    /// <summary>The kind of folder this file describes: solution, project, package or plugin.</summary>
    public string? Kind => Kinds.FirstOrDefault(HasTable);

    /// <summary>The name from the <c>[solution]</c>, <c>[project]</c>, <c>[package]</c> or <c>[plugin]</c> table.</summary>
    public string? Name => Kind is { } kind ? Get(kind, "name") : null;

    public string? Version => Kind is { } kind ? Get(kind, "version") : null;

    /// <summary>The member folders of a solution.</summary>
    public IReadOnlyList<string> Members
        => Table("solution") is { } solution && solution.TryGetValue("members", out var members) && members is TomlArray array
            ? [.. array.OfType<string>()]
            : [];

    /// <summary>The entries of <c>[dependencies]</c>, in file order.</summary>
    public IReadOnlyList<DependencySpec> Dependencies
    {
        get
        {
            if (Table("dependencies") is not { } table)
            {
                return [];
            }

            var list = new List<DependencySpec>();
            foreach (var (name, value) in table)
            {
                list.Add(value switch
                {
                    string range => new DependencySpec(name, range, null),
                    TomlTable { } inline when inline.TryGetValue("path", out var p) && p is string path => new DependencySpec(name, null, path),
                    TomlTable { } inline when inline.TryGetValue("github", out var g) && g is string repository => GitHubSpec(name, repository, inline),
                    TomlTable { } inline when inline.TryGetValue("version", out var v) && v is string range => new DependencySpec(name, range, null),
                    _ => throw new FormatException(
                        $"{Path}: dependency '{name}' must be a version range such as \"^1.2\", {{ github = \"owner/repo\", version = \"^1.2\" }}, or {{ path = \"../folder\" }}"),
                });
            }

            return list;
        }
    }

    private DependencySpec GitHubSpec(string name, string repository, TomlTable inline)
    {
        if (!GitHubRepository.IsValidName(repository))
        {
            throw new FormatException($"{Path}: dependency '{name}': github must be owner/repo, such as \"someone/their-package\"");
        }

        string range = inline.TryGetValue("version", out var v) && v is string text ? text : "*";
        return new DependencySpec(name, range, null, repository);
    }

    /// <summary>The named tasks from <c>[tasks]</c>.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Tasks
        => Table("tasks") is { } tasks
            ? [.. tasks.Select(t => new KeyValuePair<string, string>(t.Key, t.Value as string
                ?? throw new FormatException($"{Path}: task '{t.Key}' must be text, such as \"run src/main.snw\"")))]
            : [];

    public static ProjectFile Load(string path) => Parse(File.ReadAllText(path), path);

    public static ProjectFile Parse(string text, string path = FileName)
    {
        TomlTable? root;
        try
        {
            root = TomlSerializer.Deserialize(text, ProjectFileContext.Default.TomlTable);
        }
        catch (TomlException ex)
        {
            throw new FormatException($"{path}:{Describe(ex)}", ex);
        }

        return new ProjectFile(path, text, root ?? []);
    }

    /// <summary>Walks up from <paramref name="directory"/> to find the nearest sinew.toml.</summary>
    public static ProjectFile? FindNearest(string directory)
    {
        for (var dir = new DirectoryInfo(directory); dir is not null; dir = dir.Parent)
        {
            string candidate = System.IO.Path.Combine(dir.FullName, FileName);
            if (File.Exists(candidate))
            {
                return Load(candidate);
            }
        }

        return null;
    }

    /// <summary>A TOML scalar as text: strings as they are, numbers and booleans as TOML writes them.</summary>
    internal static string? ScalarText(object? value) => value switch
    {
        string s => s,
        bool b => b ? "true" : "false",
        long l => l.ToString(CultureInfo.InvariantCulture),
        double d => d.ToString(CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => null,
    };

    /// <summary>"line:column: message" from a Tomlyn error, without its wrapping text.</summary>
    private static string Describe(TomlException ex)
    {
        var matches = DiagnosticPattern().Matches(ex.Message);
        if (matches.Count > 0)
        {
            var last = matches[^1];
            return $"{last.Groups[1].Value}:{last.Groups[2].Value}: {last.Groups[3].Value.Trim().TrimEnd('.')}";
        }

        return $"{ex.Line}:{ex.Column}: {ex.Message}";
    }

    [GeneratedRegex(@"\((\d+),(\d+)\) : error : (?!Exception while)([^\r\n]+?)(?=\s*$|\s*\(\d+,\d+\) :)", RegexOptions.Multiline)]
    private static partial Regex DiagnosticPattern();
}

[TomlSerializable(typeof(TomlTable))]
internal sealed partial class ProjectFileContext : TomlSerializerContext
{
}
