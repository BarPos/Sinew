using System.Text.Json;
using Sinew.Packages;

namespace Sinew.Cli;

/// <summary>
/// <c>sinew packages</c> lists the project's dependencies with what is pinned and what is published, and
/// <c>sinew search</c> lists the packages in the registry. Both also write JSON for editors.
/// </summary>
internal static class PackageCommands
{
    private const string PackagesUsage = "sinew packages [--json] [--offline]";
    private const string SearchUsage = "sinew search [text] [--json]";

    public static int Packages(string[] args)
    {
        bool json = args.Contains("--json");
        bool offline = args.Contains("--offline");
        args = [.. args.Where(a => a is not "--json" and not "--offline")];
        if (args is ["--help" or "-h"])
        {
            Console.WriteLine(PackagesUsage);
            return 0;
        }

        if (args.Length != 0)
        {
            Console.Error.WriteLine("usage: " + PackagesUsage);
            return 2;
        }

        Workspace? workspace;
        try
        {
            workspace = Workspace.Find(Directory.GetCurrentDirectory());
        }
        catch (FormatException ex)
        {
            Console.Error.WriteLine("error: " + ex.Message);
            return 1;
        }

        if (workspace?.Manifest is null)
        {
            Console.Error.WriteLine("error: no project here; run sinew packages in a project folder (one whose sinew.toml has [project] or [package])");
            return 1;
        }

        using var registry = Registry.Default();
        var manager = new PackageManager(workspace, registry, TextWriter.Null);
        return Packages(manager.Status(lookUp: !offline), json, Console.Out);
    }

    internal static int Packages(IReadOnlyList<DependencyStatus> list, bool json, TextWriter output)
    {
        if (json)
        {
            Write(output, writer =>
            {
                writer.WriteStartArray("packages");
                foreach (var package in list)
                {
                    writer.WriteStartObject();
                    writer.WriteString("name", package.Name);
                    writer.WriteString("module", ModuleName.Of(package.Name));
                    writer.WriteString("source", package.Source);
                    Text(writer, "range", package.Range);
                    Text(writer, "path", package.Path);
                    writer.WriteString("kind", package.Kind);
                    Text(writer, "locked", package.Locked?.ToString());
                    Text(writer, "newest", package.Newest?.ToString());
                    Text(writer, "latest", package.Latest?.ToString());
                    writer.WriteBoolean("canUpgrade", package.CanUpgrade);
                    writer.WriteString("description", package.Description);
                    writer.WriteBoolean("approved", package.Approved);
                    Text(writer, "problem", package.Problem);
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
            });
            return 0;
        }

        if (list.Count == 0)
        {
            output.WriteLine("No dependencies. Add one with: sinew add <package>");
            return 0;
        }

        int width = list.Max(p => p.Name.Length);
        foreach (var package in list)
        {
            string wanted = package.Source == "path" ? "path " + package.Path : (package.Range ?? "any") + (package.Source == "registry" ? "" : " from " + package.Source);
            string pinned = package.Locked is { } locked ? locked.ToString() : "not installed";
            var notes = new List<string>();
            if (package.Kind == PackageKinds.Plugin)
            {
                notes.Add(package.Approved ? "plugin, allowed" : "plugin");
            }

            if (package.CanUpgrade)
            {
                notes.Add($"{package.Newest} available");
            }

            if (package.Latest is { } latest && package.Newest is { } newest && latest > newest)
            {
                notes.Add($"{latest} is outside the range");
            }

            if (package.Problem is { } problem)
            {
                notes.Add(problem);
            }

            output.WriteLine($"{package.Name.PadRight(width)}  {pinned,-13}  {wanted}{(notes.Count == 0 ? "" : "  (" + string.Join("; ", notes) + ")")}");
        }

        return 0;
    }

    public static int Search(string[] args)
    {
        bool json = args.Contains("--json");
        args = [.. args.Where(a => a != "--json")];
        if (args is ["--help" or "-h"])
        {
            Console.WriteLine(SearchUsage);
            return 0;
        }

        if (args.Length > 1 || args.Any(a => a.StartsWith('-')))
        {
            Console.Error.WriteLine("usage: " + SearchUsage);
            return 2;
        }

        using var registry = Registry.Default();
        try
        {
            return Search(registry, args.FirstOrDefault(), json, Console.Out);
        }
        catch (Exception ex) when (ex is PackageException or FormatException or IOException)
        {
            Console.Error.WriteLine("error: " + ex.Message);
            return 1;
        }
    }

    /// <summary>The registry's packages whose name or description contains <paramref name="text"/> (all when null).</summary>
    internal static int Search(Registry registry, string? text, bool json, TextWriter output)
    {
        var found = new List<IndexEntry>();
        foreach (string name in registry.List())
        {
            if (registry.Find(name) is not { } entry)
            {
                continue;
            }

            if (text is null || entry.Name.Contains(text, StringComparison.OrdinalIgnoreCase) || entry.Description.Contains(text, StringComparison.OrdinalIgnoreCase))
            {
                found.Add(entry);
            }
        }

        if (json)
        {
            Write(output, writer =>
            {
                writer.WriteString("registry", registry.Location);
                writer.WriteStartArray("packages");
                foreach (var entry in found)
                {
                    var published = entry.Versions.Where(v => !v.Yanked).Select(v => v.Version).OrderDescending().ToList();
                    writer.WriteStartObject();
                    writer.WriteString("name", entry.Name);
                    writer.WriteString("module", ModuleName.Of(entry.Name));
                    writer.WriteString("kind", entry.Kind);
                    writer.WriteString("description", entry.Description);
                    writer.WriteString("licence", entry.Licence);
                    Text(writer, "latest", Latest(entry)?.ToString());
                    writer.WriteStartArray("versions");
                    foreach (var version in published)
                    {
                        writer.WriteStringValue(version.ToString());
                    }

                    writer.WriteEndArray();
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
            });
            return 0;
        }

        if (found.Count == 0)
        {
            output.WriteLine(text is null ? "The registry has no packages." : $"No package matches '{text}'.");
            return 0;
        }

        int width = found.Max(e => e.Name.Length);
        foreach (var entry in found)
        {
            string version = Latest(entry)?.ToString() ?? "-";
            output.WriteLine($"{entry.Name.PadRight(width)}  {version,-8}  {(entry.Kind == PackageKinds.Plugin ? "plugin" : "sinew "),-6}  {entry.Description}");
        }

        return 0;
    }

    private static SemanticVersion? Latest(IndexEntry entry)
    {
        var published = entry.Versions.Where(v => !v.Yanked).Select(v => v.Version).ToList();
        return published.Where(v => !v.IsPreRelease).DefaultIfEmpty().Max() ?? published.DefaultIfEmpty().Max();
    }

    private static void Text(Utf8JsonWriter writer, string name, string? value)
    {
        if (value is null)
        {
            writer.WriteNull(name);
        }
        else
        {
            writer.WriteString(name, value);
        }
    }

    private static void Write(TextWriter output, Action<Utf8JsonWriter> body)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            body(writer);
            writer.WriteEndObject();
        }

        output.WriteLine(System.Text.Encoding.UTF8.GetString(stream.ToArray()));
    }
}
