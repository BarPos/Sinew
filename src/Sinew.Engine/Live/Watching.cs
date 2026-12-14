using System.Globalization;
using System.Text;
using Sinew.Engine.Tables;
using Sinew.Syntax;

namespace Sinew.Engine.Live;

/// <summary>
/// A source named by <c>watch</c>: files (a path or a glob such as <c>logs/*.csv</c>) or a database query.
/// Files are checked by size and modification time; a query is read again every <see cref="Interval"/>.
/// </summary>
public sealed class WatchedSource
{
    internal WatchedSource(WatchStatement statement, string? pattern, TimeSpan? interval)
    {
        Statement = statement;
        Pattern = pattern;
        Interval = interval;
    }

    public WatchStatement Statement { get; }

    public string Name => Statement.Name;

    /// <summary>The full path or glob of the watched files; null for a database query.</summary>
    public string? Pattern { get; }

    /// <summary>How often to read again: required for queries, optional for files (which are also checked for changes).</summary>
    public TimeSpan? Interval { get; }

    /// <summary>What the files looked like when they were last read.</summary>
    internal string? Signature { get; set; }

    /// <summary>The signature seen at the last check, so a file is read only once it has stopped changing.</summary>
    internal string? Seen { get; set; }

    internal DateTime ReadAt { get; set; }

    /// <summary>Sizes and modification times of the matching files, in name order.</summary>
    internal string? CurrentSignature()
    {
        if (Pattern is null)
        {
            return null;
        }

        var sb = new StringBuilder();
        foreach (string file in Watching.Expand(Pattern))
        {
            try
            {
                var info = new FileInfo(file);
                sb.Append(file).Append('|').Append(info.Length.ToString(CultureInfo.InvariantCulture)).Append('|')
                  .Append(info.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture)).Append('\n');
            }
            catch (IOException)
            {
                sb.Append(file).Append("|?\n");
            }
        }

        return sb.ToString();
    }
}

/// <summary>What <c>watch</c> reads, and how its source is checked for changes.</summary>
public static class Watching
{
    public static (TableValue Table, WatchedSource Source) Open(Interpreter interpreter, WatchStatement watch, Environment env)
    {
        var interval = watch.Every is null ? (TimeSpan?)null : Interval(watch.Every);
        switch (watch.Source)
        {
            case ReadExpr { Format: "sql" } query:
            {
                var table = (TableValue)interpreter.Evaluate(query, env);
                return (table, new WatchedSource(watch, null, interval ?? TimeSpan.FromMinutes(1)));
            }

            case ReadExpr read:
            {
                if (read.Source is null)
                {
                    throw SinewException.Runtime("watch cannot follow stdin", read.Span, "watch a file: watch read csv \"sales.csv\" as sales");
                }

                string pattern = FullPath(interpreter, interpreter.Evaluate(read.Source, env), read.Source.Span);
                var table = (TableValue)interpreter.Evaluate(read, env);
                return (table, Watched(watch, pattern, interval));
            }

            default:
            {
                var value = interpreter.Evaluate(watch.Source, env);
                string pattern = FullPath(interpreter, value, watch.Source.Span);
                var table = ReadFiles(interpreter, pattern, ((TextValue)value).Value, watch.Source.Span);
                return (table, Watched(watch, pattern, interval));
            }
        }
    }

    private static WatchedSource Watched(WatchStatement watch, string pattern, TimeSpan? interval)
    {
        var source = new WatchedSource(watch, pattern, interval);
        source.Signature = source.Seen = source.CurrentSignature();
        return source;
    }

    private static string FullPath(Interpreter interpreter, Value value, TextSpan span)
    {
        if (value is not TextValue path)
        {
            throw SinewException.Runtime(
                $"watch needs a file name or a pattern such as \"logs/*.csv\", got a {value.TypeName}",
                span,
                "or watch a query: watch sql db \"select …\" as visits every 5 min");
        }

        return Path.GetFullPath(Path.Combine(interpreter.Tables.BaseDirectory, path.Value));
    }

    /// <summary>Reads every file that matches; several files become one table, so they must have the same columns.</summary>
    private static TableValue ReadFiles(Interpreter interpreter, string pattern, string written, TextSpan span)
    {
        var files = Expand(pattern);
        if (files.Count == 0)
        {
            throw SinewException.Runtime(
                IsPattern(pattern) ? $"no files match {written}" : $"file not found: {written}",
                span,
                "relative paths start from the folder sinew runs in");
        }

        if (files.Count == 1)
        {
            return ReadOne(interpreter, files[0], span);
        }

        var parts = files.Select(f => (File: f, Data: ReadOne(interpreter, f, span).Data)).ToList();
        var names = parts[0].Data.Schema.Names.ToList();
        foreach (var (file, data) in parts.Skip(1))
        {
            var other = data.Schema.Names.ToList();
            if (!other.ToHashSet(StringComparer.Ordinal).SetEquals(names))
            {
                throw SinewException.Runtime(
                    $"{Path.GetFileName(file)} has columns {string.Join(", ", other)}, but {Path.GetFileName(parts[0].File)} has {string.Join(", ", names)}",
                    span,
                    "files watched together must have the same columns");
            }
        }

        int rows = parts.Sum(p => p.Data.RowCount);
        var columns = new List<Value[]>(names.Count);
        foreach (string name in names)
        {
            var values = new Value[rows];
            int at = 0;
            foreach (var (_, data) in parts)
            {
                data.Column(name).CopyTo(values, at);
                at += data.RowCount;
            }

            columns.Add(values);
        }

        List<SourceInfo> origins = [.. files.Select((f, i) => Origin(interpreter, f, parts[i].Data.RowCount))];
        var combined = TableData.FromColumns(names, columns, [.. origins.Select(o => o.Name)]);
        return new TableValue(new DataNode(span, combined) { Origins = origins }, interpreter.Tables);
    }

    private static SourceInfo Origin(Interpreter interpreter, string file, int rows)
        => new(Path.GetFileName(file), SourceInfo.Hash(File.ReadAllBytes(file)), interpreter.Clock(), rows);

    private static TableValue ReadOne(Interpreter interpreter, string file, TextSpan span)
    {
        string extension = Path.GetExtension(file).ToLowerInvariant();
        switch (extension)
        {
            case ".csv" or ".tsv" or ".txt":
            {
                var source = CsvSource.FromFile(file, Path.GetFileName(file), new CsvOptions(DecimalComma: interpreter.CsvDecimalComma), [], span, interpreter.Tables.Notes);
                source.ReadAt = interpreter.Clock();
                _ = source.Schema;
                return new TableValue(new ScanNode(span, source), interpreter.Tables);
            }

            case ".xlsx":
                return interpreter.ReadXlsxFile(file, null, null, [], span);
            default:
                throw SinewException.Runtime(
                    $"watch reads .csv and .xlsx files by their name, and {Path.GetFileName(file)} is neither",
                    span,
                    "for other formats write the reader: watch read csv \"data.txt\" with { sep: \";\" } as data");
        }
    }

    private static bool IsPattern(string path) => Path.GetFileName(path).IndexOfAny(['*', '?']) >= 0;

    /// <summary>The files a path or glob names, sorted. Wildcards (* and ?) are allowed in the file name only.</summary>
    public static IReadOnlyList<string> Expand(string pattern)
    {
        if (!IsPattern(pattern))
        {
            return File.Exists(pattern) ? [pattern] : [];
        }

        string? folder = Path.GetDirectoryName(pattern);
        if (folder is null || !Directory.Exists(folder))
        {
            return [];
        }

        var options = new EnumerationOptions { MatchType = MatchType.Simple, RecurseSubdirectories = false, IgnoreInaccessible = true };
        return [.. Directory.EnumerateFiles(folder, Path.GetFileName(pattern), options).Order(StringComparer.Ordinal)];
    }

    /// <summary><c>every 5 min</c>: seconds (s), minutes (min), hours (h) or days.</summary>
    public static TimeSpan Interval(Expr every)
    {
        if (every is not NumberExpr { Unit: { Factors: [{ Power: 1 } factor] } } number)
        {
            throw SinewException.Syntax("every needs a number and a time unit", every.Span, "write: every 30 s, every 5 min or every 1 h");
        }

        double seconds = factor.Name switch
        {
            "s" or "sec" or "second" or "seconds" => 1,
            "min" or "minute" or "minutes" => 60,
            "h" or "hour" or "hours" => 3600,
            "d" or "day" or "days" => 86400,
            _ => throw SinewException.Syntax($"'{factor.Name}' is not a time unit for every", factor.Span, "use s, min, h or days"),
        };
        var interval = TimeSpan.FromSeconds((double)number.Value * seconds);
        return interval < TimeSpan.FromSeconds(1)
            ? throw SinewException.Syntax("every must be at least 1 s", every.Span)
            : interval;
    }
}
