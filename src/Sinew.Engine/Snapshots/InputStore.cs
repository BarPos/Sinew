using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Sinew.Engine.Tables;
using Sinew.Syntax;

namespace Sinew.Engine.Snapshots;

/// <summary>
/// <c>sinew run --snapshot</c> and <c>--replay</c>: a snapshot keeps a copy of every file a run read, the
/// rows of every query, piped input, the script's arguments and the time it ran, each stored by the SHA-256
/// of its content. Replaying runs a script on exactly that data: reads come from the copies, queries are not
/// sent, and today() and now() return the time of the snapshot.
/// </summary>
public sealed class InputStore
{
    private const string ManifestName = "snapshot.json";
    private readonly Dictionary<string, string> _files = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _queries = new(StringComparer.Ordinal);
    private readonly List<string> _stdin = [];
    private int _stdinRead;

    private InputStore(string directory, bool replaying)
    {
        Directory = directory;
        IsReplay = replaying;
    }

    /// <summary>The snapshot's folder.</summary>
    public string Directory { get; }

    /// <summary>True when reads come from the snapshot; false while one is being recorded.</summary>
    public bool IsReplay { get; }

    /// <summary>When the snapshot was taken: today() and now() return it during a replay.</summary>
    public DateTime TakenAt { get; private set; }

    /// <summary>The script's arguments when the snapshot was taken.</summary>
    public IReadOnlyList<string> Arguments { get; private set; } = [];

    /// <summary>The script that was run, as it was named.</summary>
    public string Script { get; private set; } = "";

    /// <summary>The files the run read, as the script named them, in order.</summary>
    public IReadOnlyList<string> InputFiles => [.. _files.Keys.Order(StringComparer.Ordinal)];

    /// <summary>How many read sql queries the run sent.</summary>
    public int QueryCount => _queries.Count;

    /// <summary>How many times the run read piped input.</summary>
    public int PipedInputCount => _stdin.Count;

    /// <summary>Whether <paramref name="directory"/> holds a snapshot.</summary>
    public static bool IsSnapshot(string directory) => System.IO.File.Exists(Path.Combine(directory, ManifestName));

    /// <summary>Starts recording into <paramref name="directory"/>, which must not hold a snapshot yet.</summary>
    public static InputStore Record(string directory, string script, IReadOnlyList<string> arguments, DateTime takenAt)
    {
        if (System.IO.File.Exists(Path.Combine(directory, ManifestName)))
        {
            throw new InvalidOperationException($"{directory} already holds a snapshot");
        }

        System.IO.Directory.CreateDirectory(directory);
        return new InputStore(directory, replaying: false) { Script = script, Arguments = arguments, TakenAt = takenAt };
    }

    /// <summary>Opens a snapshot to replay. Throws <see cref="FileNotFoundException"/> when the folder holds none.</summary>
    public static InputStore Open(string directory)
    {
        string manifest = Path.Combine(directory, ManifestName);
        if (!System.IO.File.Exists(manifest))
        {
            throw new FileNotFoundException($"{directory} is not a snapshot: it has no {ManifestName}", manifest);
        }

        var store = new InputStore(directory, replaying: true);
        using var document = JsonDocument.Parse(System.IO.File.ReadAllBytes(manifest));
        var root = document.RootElement;
        store.Script = root.GetProperty("script").GetString() ?? "";
        store.TakenAt = DateTime.Parse(root.GetProperty("taken_at").GetString()!, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
        store.Arguments = [.. root.GetProperty("arguments").EnumerateArray().Select(a => a.GetString() ?? "")];
        foreach (var file in root.GetProperty("files").EnumerateObject())
        {
            store._files[file.Name] = file.Value.GetString()!;
        }

        foreach (var query in root.GetProperty("queries").EnumerateObject())
        {
            store._queries[query.Name] = query.Value.GetString()!;
        }

        store._stdin.AddRange(root.GetProperty("stdin").EnumerateArray().Select(s => s.GetString()!));
        return store;
    }

    /// <summary>
    /// The file to read for <paramref name="full"/>: while recording, the file itself after a copy is kept;
    /// during a replay, the copy. <paramref name="key"/> is how the script named it, relative to the base folder.
    /// </summary>
    public string File(string full, string key, TextSpan span)
    {
        if (IsReplay)
        {
            if (!_files.TryGetValue(key, out string? stored))
            {
                throw SinewException.Runtime(
                    $"the snapshot has no copy of {key}",
                    span,
                    "a replay reads only the files the snapshotted run read; take a new snapshot with sinew run --snapshot");
            }

            return Path.Combine(Directory, stored);
        }

        if (!_files.ContainsKey(key))
        {
            string hash = Convert.ToHexStringLower(SHA256.HashData(System.IO.File.ReadAllBytes(full)));
            string relative = Path.Combine("files", hash[..16], Path.GetFileName(full)).Replace('\\', '/');
            string target = Path.Combine(Directory, relative);
            if (!System.IO.File.Exists(target))
            {
                System.IO.Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                System.IO.File.Copy(full, target);
            }

            _files[key] = relative;
        }

        return full;
    }

    /// <summary>Piped input: recorded as it is read, and given back in the same order during a replay.</summary>
    public string Stdin(Func<string> read, TextSpan span)
    {
        if (IsReplay)
        {
            if (_stdinRead >= _stdin.Count)
            {
                throw SinewException.Runtime("the snapshotted run had no piped input here", span);
            }

            return System.IO.File.ReadAllText(Path.Combine(Directory, _stdin[_stdinRead++]));
        }

        string text = read();
        string relative = $"stdin/{_stdin.Count + 1}.txt";
        System.IO.Directory.CreateDirectory(Path.Combine(Directory, "stdin"));
        System.IO.File.WriteAllText(Path.Combine(Directory, relative), text);
        _stdin.Add(relative);
        return text;
    }

    /// <summary>
    /// The rows of a query: while recording, runs it and keeps the rows; during a replay, the kept rows.
    /// <paramref name="key"/> names the query without its connection's secrets.
    /// </summary>
    public TableData Query(string key, string label, Func<TableData> run, TextSpan span)
    {
        string id = QueryId(key);
        if (IsReplay)
        {
            if (!_queries.TryGetValue(id, out string? stored))
            {
                throw SinewException.Runtime(
                    "the snapshot has no rows for this query",
                    span,
                    "a replay sends no queries and has only the ones the snapshotted run sent, with the same parameters");
            }

            return TableFile.Read(Path.Combine(Directory, stored), label, span);
        }

        var data = run();
        string relative = $"queries/{id}.arrow";
        TableFile.Write(data, Path.Combine(Directory, relative));
        _queries[id] = relative;
        return data;
    }

    /// <summary>A short, stable name for a query key.</summary>
    public static string QueryId(string key) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..24];

    /// <summary>Names the script a recording is of, the first time it runs.</summary>
    public void SetScript(string script)
    {
        if (!IsReplay && Script.Length == 0)
        {
            Script = script;
        }
    }

    /// <summary>Writes snapshot.json. Only a recording has anything to save.</summary>
    public void Save()
    {
        if (IsReplay)
        {
            return;
        }

        using var stream = System.IO.File.Create(Path.Combine(Directory, ManifestName));
        using var json = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
        json.WriteStartObject();
        json.WriteString("script", Script);
        json.WriteString("taken_at", TakenAt.ToString("O", CultureInfo.InvariantCulture));
        json.WriteStartArray("arguments");
        foreach (string argument in Arguments)
        {
            json.WriteStringValue(argument);
        }

        json.WriteEndArray();
        WriteMap(json, "files", _files);
        WriteMap(json, "queries", _queries);
        json.WriteStartArray("stdin");
        foreach (string file in _stdin)
        {
            json.WriteStringValue(file);
        }

        json.WriteEndArray();
        json.WriteEndObject();
    }

    private static void WriteMap(Utf8JsonWriter json, string name, Dictionary<string, string> map)
    {
        json.WriteStartObject(name);
        foreach (var (key, value) in map.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            json.WriteString(key, value);
        }

        json.WriteEndObject();
    }
}
