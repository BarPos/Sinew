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
            count++;
        }

        return count;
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
