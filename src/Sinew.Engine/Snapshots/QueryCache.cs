using Sinew.Engine.Tables;
using Sinew.Syntax;

namespace Sinew.Engine.Snapshots;

/// <summary>
/// <c>read sql db "select …" cache 1 h</c>: keeps a query's rows on disk, by a hash of the connection, the
/// query and its parameters, and gives them back while they are younger than the given age. Shares the
/// Arrow format with snapshots.
/// </summary>
public sealed class QueryCache(string directory)
{
    /// <summary>The cache folder, usually .sinew/cache/sql in the project.</summary>
    public string Directory { get; } = directory;

    /// <summary>When true (sinew run --refresh), every cached query runs again and its rows replace the old ones.</summary>
    public bool Refresh { get; set; }

    /// <summary>The kept rows when they are younger than <paramref name="maxAge"/>, else the rows of <paramref name="run"/>, kept for next time.</summary>
    public (TableData Data, DateTime? CachedAt) Get(string key, TimeSpan maxAge, DateTime now, string label, Func<TableData> run, TextSpan span)
        => Get(key, maxAge, now, label, run, span, database: "", query: "");

    /// <summary>
    /// As <see cref="Get(string, TimeSpan, DateTime, string, Func{TableData}, TextSpan)"/>, and keeps the database's
    /// name and the query next to the rows (in a .json file of the same name), so <see cref="List"/> can show them.
    /// </summary>
    public (TableData Data, DateTime? CachedAt) Get(string key, TimeSpan maxAge, DateTime now, string label, Func<TableData> run, TextSpan span, string database, string query)
    {
        string path = Path.Combine(Directory, InputStore.QueryId(key) + ".arrow");
        if (!Refresh && File.Exists(path))
        {
            var written = File.GetLastWriteTimeUtc(path);
            if (now.ToUniversalTime() - written < maxAge)
            {
                try
                {
                    return (TableFile.Read(path, label, span), written.ToLocalTime());
                }
                catch (SinewException)
                {
                    // a damaged cache file is read again from the database
                }
            }
        }

        var data = run();
        try
        {
            TableFile.Write(data, path);
            WriteEntry(Path.ChangeExtension(path, ".json"), database, query, data.RowCount, now);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // a cache that cannot be written only makes the next run slower
        }

        return (data, null);
    }

    /// <summary>Deletes every cached query; returns how many there were.</summary>
    public int Clear()
    {
        if (!System.IO.Directory.Exists(Directory))
        {
            return 0;
        }

        int count = 0;
        foreach (string file in System.IO.Directory.EnumerateFiles(Directory, "*.arrow"))
        {
            File.Delete(file);
            File.Delete(Path.ChangeExtension(file, ".json"));
            count++;
        }

        return count;
    }

    /// <summary>The queries kept in the cache, newest first. Rows kept by an older Sinew have no database or query ("").</summary>
    public IReadOnlyList<CachedQuery> List()
    {
        if (!System.IO.Directory.Exists(Directory))
        {
            return [];
        }

        var list = new List<CachedQuery>();
        foreach (string file in System.IO.Directory.EnumerateFiles(Directory, "*.arrow"))
        {
            var info = new FileInfo(file);
            string database = "", query = "";
            long rows = -1;
            string entry = Path.ChangeExtension(file, ".json");
            if (File.Exists(entry))
            {
                try
                {
                    using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(entry));
                    var root = doc.RootElement;
                    database = root.TryGetProperty("database", out var d) ? d.GetString() ?? "" : "";
                    query = root.TryGetProperty("query", out var q) ? q.GetString() ?? "" : "";
                    rows = root.TryGetProperty("rows", out var r) && r.TryGetInt64(out long n) ? n : -1;
                }
                catch (Exception ex) when (ex is System.Text.Json.JsonException or IOException or InvalidOperationException)
                {
                    // a damaged entry still lists the rows, without their query
                }
            }

            list.Add(new CachedQuery(file, database, query, info.LastWriteTimeUtc.ToLocalTime(), rows, info.Length));
        }

        return [.. list.OrderByDescending(c => c.CachedAt)];
    }

    private static void WriteEntry(string path, string database, string query, long rows, DateTime now)
    {
        using var stream = File.Create(path);
        using var writer = new System.Text.Json.Utf8JsonWriter(stream, new System.Text.Json.JsonWriterOptions { Indented = true });
        writer.WriteStartObject();
        writer.WriteString("database", database);
        writer.WriteString("query", query);
        writer.WriteNumber("rows", rows);
        writer.WriteString("cachedAt", now.ToString("O", System.Globalization.CultureInfo.InvariantCulture));
        writer.WriteEndObject();
    }

    public static string Age(DateTime cachedAt, DateTime now)
    {
        var age = now - cachedAt;
        return age.TotalMinutes < 1 ? "less than a minute"
            : age.TotalHours < 1 ? $"{(int)age.TotalMinutes} min"
            : age.TotalDays < 1 ? $"{(int)age.TotalHours} h"
            : $"{(int)age.TotalDays} days";
    }
}

/// <summary>One query kept by <c>read sql … cache</c>: the rows' file, the database and query ("" when unknown), when, how many rows (-1 when unknown), and the file's size.</summary>
public sealed record CachedQuery(string File, string Database, string Query, DateTime CachedAt, long Rows, long Bytes);
