using System.Text.RegularExpressions;

namespace Sinew.Packages;

public enum ScaffoldKind
{
    Solution,
    Project,
    Package,
    Plugin,
}

/// <summary>Creates new solutions, projects, packages and plugins for <c>sinew new</c>.</summary>
public static partial class Scaffolder
{
    /// <summary>Lines every Sinew folder keeps out of git: secrets and the package and build cache.</summary>
    public static readonly IReadOnlyList<string> IgnoredPaths = [".sinew/", ".env", ".env.*", "!.env.example"];

    public static bool TryParseKind(string text, out ScaffoldKind kind) => Enum.TryParse(text, ignoreCase: true, out kind) &&
        Enum.IsDefined(kind) && !int.TryParse(text, out _);

    public static bool IsValidName(string name) => NamePattern().IsMatch(name);

    /// <summary>Creates <paramref name="name"/> inside <paramref name="parentDirectory"/> and returns the files written.</summary>
    public static IReadOnlyList<string> Create(ScaffoldKind kind, string name, string parentDirectory)
    {
        if (!IsValidName(name))
        {
            throw new ArgumentException($"'{name}' is not a valid name: use letters, digits, '-' and '_', starting with a letter", nameof(name));
        }

        string root = Path.Combine(parentDirectory, name);
        if (Directory.Exists(root) && Directory.EnumerateFileSystemEntries(root).Any())
        {
            throw new IOException($"the folder '{name}' already exists and is not empty");
        }

        Directory.CreateDirectory(root);
        var written = new List<string>();
        void Write(string relativePath, string content)
        {
            string path = Path.Combine(root, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content.ReplaceLineEndings("\n"));
            written.Add(path);
        }

        string identifier = name.Replace('-', '_');
        switch (kind)
        {
            case ScaffoldKind.Solution:
                Write(ProjectFile.FileName, $"""
                    [solution]
                    name    = "{name}"
                    members = []

                    [settings]
                    locale   = "en-US"
                    timezone = "UTC"

                    [numbers]
                    round = "nearest"

                    """);
                break;

            case ScaffoldKind.Project:
                Write(ProjectFile.FileName, $"""
                    [project]
                    name    = "{name}"
                    version = "0.1.0"
                    entry   = "src/main.snw"

                    [dependencies]

                    [tasks]

                    """);
                Write("src/main.snw", $"""
                    # {name}: run with `sinew run`

                    fn greet(who) = "Hello, {"{who}"}!"

                    print(greet("Sinew"))
                    show 0.1 + 0.2 == 0.3

                    """);
                break;

            case ScaffoldKind.Package:
                Write(ProjectFile.FileName, $"""
                    [package]
                    name        = "{name}"
                    version     = "0.1.0"
                    description = ""
                    licence     = "MIT"

                    [dependencies]

                    """);
                Write("src/lib.snw", $"""
                    # {name}: everything defined at top level is public, except names starting with _

                    fn {identifier}_version() = "0.1.0"

                    """);
                break;

            case ScaffoldKind.Plugin:
                string pascal = ToPascalCase(name);
                Write(ProjectFile.FileName, $"""
                    [plugin]
                    name        = "{name}"
                    version     = "0.1.0"
                    program     = "{name}"
                    description = ""
                    licence     = "MIT"

                    """);
                Write($"{pascal}.csproj", $"""
                    <Project Sdk="Microsoft.NET.Sdk">

                      <PropertyGroup>
                        <OutputType>Exe</OutputType>
                        <TargetFramework>net10.0</TargetFramework>
                        <Nullable>enable</Nullable>
                        <ImplicitUsings>enable</ImplicitUsings>
                        <AssemblyName>{name}</AssemblyName>
                        <PublishAot>true</PublishAot>
                        <InvariantGlobalization>true</InvariantGlobalization>
                      </PropertyGroup>

                      <ItemGroup>
                        <PackageReference Include="BarPos.Sinew.Sdk" Version="*" />
                      </ItemGroup>

                    </Project>

                    """);
                Write("Program.cs", $"""
                    using BarPos.Sinew.Sdk;

                    // sinew starts this program and talks to it over standard input and output.
                    // Write messages with Console.Error; standard output belongs to sinew.
                    return PluginHost.Run(new {pascal}.Plugin(), args);

                    """);
                Write("Plugin.cs", $$"""
                    using BarPos.Sinew.Sdk;

                    namespace {{pascal}};

                    public sealed class Plugin : ISinewPlugin
                    {
                        public string Name => "{{identifier}}";

                        public void Register(IPluginRegistry registry)
                        {
                            // In Sinew: use {{identifier}}, then {{identifier}}.hello("Ada")
                            registry.AddFunction(new PluginFunction("hello", ["name"], args => $"Hello, {args[0]}!"));
                        }
                    }

                    """);
                Write("README.md", $"""
                    # {name}

                    A Sinew plugin. Build it for each platform it should run on; sinew pack puts every build in bin/ into the archive:

                    ```sh
                    dotnet publish -c Release -r osx-arm64 -o bin/osx-arm64
                    dotnet publish -c Release -r linux-x64 -o bin/linux-x64
                    dotnet publish -c Release -r win-x64   -o bin/win-x64
                    sinew pack
                    ```

                    Native AOT builds a platform on that platform, so build each one on its own system (or in CI).
                    Try it in a project with `sinew add {name} --path ../{name}`.

                    """);
                Write(".gitignore", "bin/\nobj/\n");
                break;
        }

        written.Add(EnsureGitIgnore(root));
        string example = Path.Combine(root, ".env.example");
        if (!File.Exists(example))
        {
            Write(".env.example", "# Names of the secrets this folder needs, without values. Copy to .env and fill in.\n");
        }

        return written;
    }

    /// <summary>Adds .sinew/ and the .env files to .gitignore, keeping what is already there.</summary>
    public static string EnsureGitIgnore(string directory)
    {
        string path = Path.Combine(directory, ".gitignore");
        var lines = File.Exists(path) ? File.ReadAllLines(path).ToList() : [];
        var missing = IgnoredPaths.Where(p => !lines.Contains(p)).ToList();
        if (missing.Count > 0)
        {
            if (lines.Count > 0 && lines[^1].Length > 0)
            {
                lines.Add("");
            }

            lines.Add("# Sinew");
            lines.AddRange(missing);
            File.WriteAllText(path, string.Join("\n", lines) + "\n");
        }

        return path;
    }

    private static string ToPascalCase(string name)
        => string.Concat(name.Split('-', '_').Where(p => p.Length > 0).Select(p => char.ToUpperInvariant(p[0]) + p[1..]));

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9_-]*$")]
    private static partial Regex NamePattern();
}
