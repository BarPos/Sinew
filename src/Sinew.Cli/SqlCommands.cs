using System.Globalization;
using System.Text.Json;
using BarPos.Sinew.Runtime;

namespace Sinew.Cli;

/// <summary>
/// sinew sql: the databases a project names under [databases], their tables, and the rows that
/// <c>read sql … cache</c> keeps. For editors (--json) as much as for people.
/// </summary>
internal static class SqlCommands
{
    private const string Usage = "sinew sql [list] [--json] | sinew sql tables <name> [--json] | sinew sql cache [--json] | sinew sql cache clear";

    public static int Sql(string[] args)
    {
        bool json = args.Contains("--json");
        args = [.. args.Where(a => a != "--json")];
        string directory = Directory.GetCurrentDirectory();
        switch (args)
        {
            case [] or ["list"]:
                return List(directory, json, Console.Out);
            case ["tables", var name]:
                return Tables(directory, name, json, Console.Out, Console.Error);
            case ["cache"] or ["cache", "list"]:
                return Cache(directory, json, Console.Out);
            case ["cache", "clear"]:
                int cleared = SinewEngine.ClearQueryCache(directory);
                Console.WriteLine(cleared == 0 ? "The query cache is empty." : $"Removed {cleared} cached quer{(cleared == 1 ? "y" : "ies")}.");
                return 0;
            case ["--help" or "-h"]:
                Console.WriteLine(Usage);
                return 0;
            default:
                Console.Error.WriteLine("usage: " + Usage);
                return 2;
        }
    }

    private static SinewEngine Engine(string directory)
        => SinewEngine.Create(new SinewOptions { BaseDirectory = directory, Output = TextWriter.Null, Notes = TextWriter.Null });

    /// <summary>Writes the databases under [databases], as a table or as JSON.</summary>
    internal static int List(string directory, bool json, TextWriter output)
    {
        using var engine = Engine(directory);
        var databases = engine.Databases();
        if (json)
        {
            Write(output, writer =>
            {
                writer.WriteStartArray("databases");
                foreach (var database in databases)
                {
                    writer.WriteStartObject();
                    writer.WriteString("name", database.Name);
                    writer.WriteString("kind", database.Kind);
                    writer.WriteString("connection", database.Connection);
                    writer.WriteStartArray("missingSecrets");
                    foreach (string secret in database.MissingSecrets)
                    {
                        writer.WriteStringValue(secret);
                    }

                    writer.WriteEndArray();
                    if (database.Error is { } error)
                    {
                        writer.WriteString("error", error);
                    }
                    else
                    {
                        writer.WriteNull("error");
                    }

                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
            });
            return 0;
        }

        if (databases.Count == 0)
        {
            output.WriteLine("No databases: name one in sinew.toml under [databases], such as clinic = \"${CLINIC_DB}\".");
            return 0;
        }

        foreach (var database in databases)
        {
            output.WriteLine($"{database.Name}  {database.Kind}  {database.Connection}{(database.Error is { } error ? "  (" + error + ")" : "")}");
        }

        return 0;
    }

    /// <summary>Writes the tables and views of a database with their columns.</summary>
    internal static int Tables(string directory, string name, bool json, TextWriter output, TextWriter errors)
    {
        using var engine = Engine(directory);
        IReadOnlyList<DatabaseTable> tables;
        try
        {
            tables = engine.DatabaseSchema(name);
        }
        catch (InvalidOperationException ex)
        {
            errors.WriteLine(ex.Message);
            return 1;
        }

        if (json)
        {
            Write(output, writer =>
            {
                writer.WriteString("database", name);
                writer.WriteStartArray("tables");
                foreach (var table in tables)
                {
                    writer.WriteStartObject();
                    if (table.Schema is { } schema)
                    {
                        writer.WriteString("schema", schema);
                    }
                    else
                    {
                        writer.WriteNull("schema");
                    }

                    writer.WriteString("name", table.Name);
                    writer.WriteString("kind", table.Kind);
                    writer.WriteStartArray("columns");
                    foreach (var column in table.Columns)
                    {
                        writer.WriteStartObject();
                        writer.WriteString("name", column.Name);
                        writer.WriteString("type", column.Type);
                        writer.WriteEndObject();
                    }

                    writer.WriteEndArray();
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
            });
            return 0;
        }

        if (tables.Count == 0)
        {
            output.WriteLine($"{name} has no tables.");
            return 0;
        }

        foreach (var table in tables)
        {
            string shown = table.Schema is { } schema ? schema + "." + table.Name : table.Name;
            output.WriteLine($"{shown}{(table.Kind == "view" ? " (view)" : "")}: {string.Join(", ", table.Columns.Select(c => c.Type.Length > 0 ? $"{c.Name} {c.Type}" : c.Name))}");
        }

        return 0;
    }

    /// <summary>Writes the queries kept by read sql … cache, newest first.</summary>
    internal static int Cache(string directory, bool json, TextWriter output)
    {
        var queries = SinewEngine.CachedQueries(directory);
        if (json)
        {
            Write(output, writer =>
            {
                writer.WriteString("folder", SinewEngine.QueryCacheDirectory(directory));
                writer.WriteStartArray("queries");
                foreach (var query in queries)
                {
                    writer.WriteStartObject();
                    writer.WriteString("file", query.File);
                    writer.WriteString("database", query.Database);
                    writer.WriteString("query", query.Query);
                    writer.WriteString("cachedAt", query.CachedAt.ToString("O", CultureInfo.InvariantCulture));
                    writer.WriteNumber("rows", query.Rows);
                    writer.WriteNumber("bytes", query.Bytes);
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
            });
            return 0;
        }

        if (queries.Count == 0)
        {
            output.WriteLine("The query cache is empty: read sql db \"…\" cache 1 h keeps a query's rows.");
            return 0;
        }

        foreach (var query in queries)
        {
            string oneLine = string.Join(' ', query.Query.Split((char[])['\n', '\r', '\t', ' '], StringSplitOptions.RemoveEmptyEntries));
            string rows = query.Rows >= 0 ? $"{query.Rows} row{(query.Rows == 1 ? "" : "s")}" : "rows";
            output.WriteLine($"{query.CachedAt:yyyy-MM-dd HH:mm}  {(query.Database.Length > 0 ? query.Database : "?")}  {rows}  {(oneLine.Length > 0 ? oneLine : Path.GetFileName(query.File))}");
        }

        return 0;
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
