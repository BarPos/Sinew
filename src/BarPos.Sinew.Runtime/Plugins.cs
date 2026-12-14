using System.Collections.Immutable;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using BarPos.Sinew.Sdk;
using Sinew.Engine;
using Sinew.Engine.Tables;
using Sinew.Packages;
using Sinew.Syntax;
using Sinew.Types;

namespace BarPos.Sinew.Runtime;

/// <summary>A running plugin program that sinew talks to over its standard input and output.</summary>
internal sealed class PluginProcess : IDisposable
{
    private readonly Process _process;
    private readonly string _name;
    private int _nextId;

    private PluginProcess(Process process, string name)
    {
        _process = process;
        _name = name;
    }

    public string Name => _name;

    /// <summary>The platform folder plugins are published into, such as osx-arm64.</summary>
    public static string? CurrentPlatform()
    {
        string? os = OperatingSystem.IsWindows() ? "win" : OperatingSystem.IsMacOS() ? "osx" : OperatingSystem.IsLinux() ? "linux" : null;
        string? arch = RuntimeInformation.OSArchitecture switch
        {
            Architecture.X64 => "x64",
            Architecture.Arm64 => "arm64",
            _ => null,
        };
        return os is null || arch is null ? null : $"{os}-{arch}";
    }

    /// <summary>The plugin program for this computer: bin/&lt;platform&gt;/&lt;program&gt; inside the package folder.</summary>
    public static string FindProgram(string directory, string packageName)
    {
        string manifestPath = Path.Combine(directory, ProjectFile.FileName);
        var manifest = File.Exists(manifestPath) ? ProjectFile.Load(manifestPath) : null;
        string program = manifest?.Get("plugin", "program") ?? packageName;
        string platform = CurrentPlatform() ?? "unknown";
        string executable = Path.Combine(directory, "bin", platform, OperatingSystem.IsWindows() ? program + ".exe" : program);
        if (!File.Exists(executable))
        {
            string bin = Path.Combine(directory, "bin");
            string built = Directory.Exists(bin) ? string.Join(", ", Directory.EnumerateDirectories(bin).Select(Path.GetFileName)) : "none";
            throw new PackageException($"the plugin {packageName} has no build for this computer ({platform}); it has: {(built.Length > 0 ? built : "none")}");
        }

        return executable;
    }

    public static PluginProcess Start(string executable, string name)
    {
        if (!OperatingSystem.IsWindows())
        {
            try
            {
                var mode = File.GetUnixFileMode(executable);
                if (!mode.HasFlag(UnixFileMode.UserExecute))
                {
                    File.SetUnixFileMode(executable, mode | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute);
                }
            }
            catch (UnauthorizedAccessException)
            {
                // run it anyway; Process.Start reports a clear error
            }
        }

        var info = new ProcessStartInfo(executable)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = false, // plugin messages go straight to the terminal
            UseShellExecute = false,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            WorkingDirectory = Directory.GetCurrentDirectory(),
        };
        var process = Process.Start(info) ?? throw new PackageException($"could not start the plugin {name}");
        process.StandardInput.NewLine = "\n";
        return new PluginProcess(process, name);
    }

    /// <summary>Sends one request and waits for its answer. Plugin errors become <see cref="SinewPluginException"/>.</summary>
    public JsonNode? Request(string method, JsonObject? payload = null)
    {
        var request = payload ?? [];
        request["id"] = ++_nextId;
        request["method"] = method;
        try
        {
            _process.StandardInput.WriteLine(request.ToJsonString());
            _process.StandardInput.Flush();
            string? line = _process.StandardOutput.ReadLine();
            if (line is null)
            {
                throw new SinewPluginException($"the plugin {_name} stopped unexpectedly");
            }

            var reply = JsonNode.Parse(line)!.AsObject();
            if (reply["error"] is { } error)
            {
                throw new SinewPluginException((string?)error ?? "the plugin reported an error");
            }

            return reply["result"];
        }
        catch (IOException ex)
        {
            throw new SinewPluginException($"the plugin {_name} stopped unexpectedly: {ex.Message}");
        }
        catch (System.Text.Json.JsonException)
        {
            throw new SinewPluginException($"the plugin {_name} wrote something that is not a reply; plugins must print with Console.Error, not to standard output");
        }
    }

    public void Dispose()
    {
        try
        {
            if (!_process.HasExited)
            {
                _process.StandardInput.WriteLine("{\"method\":\"exit\"}");
                _process.StandardInput.Close();
                if (!_process.WaitForExit(2000))
                {
                    _process.Kill(entireProcessTree: true);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException)
        {
        }

        _process.Dispose();
    }
}

/// <summary>Turns a plugin into a package value: its functions become members, its readers and renderers join the engine.</summary>
internal static class PluginModule
{
    public static ModuleValue Load(Interpreter interpreter, PluginProcess process, string moduleName, TextSpan span)
    {
        JsonObject description;
        try
        {
            description = process.Request("describe")?.AsObject() ?? [];
        }
        catch (SinewPluginException ex)
        {
            throw SinewException.Runtime(ex.Message, span);
        }

        int contract = (int?)description["contract"] ?? 1;
        if (contract > SdkInfo.ContractVersion)
        {
            throw SinewException.Runtime(
                $"the plugin {process.Name} was built for a newer sinew (plugin contract {contract}, this sinew has {SdkInfo.ContractVersion})",
                span,
                "run sinew update");
        }

        var members = new List<KeyValuePair<string, Value>>();
        foreach (var function in description["functions"] as JsonArray ?? [])
        {
            string name = (string?)function!["name"] ?? "";
            var parameters = (function["parameters"] as JsonArray ?? []).Select(p => (string?)p ?? "").ToList();
            members.Add(new(name, new BuiltinFunction($"{moduleName}.{name}", parameters, ctx =>
            {
                var arguments = new JsonArray([.. ctx.Arguments.Select(a => PluginProtocol.ToJson(a is null ? null : PluginValues.ToClr(a))),
                    .. ctx.Rest.Select(a => PluginProtocol.ToJson(PluginValues.ToClr(a)))]);
                while (arguments.Count > 0 && arguments[^1] is null && ctx.Arguments.Length > 0)
                {
                    arguments.RemoveAt(arguments.Count - 1); // optional parameters that were left out
                }

                try
                {
                    var result = process.Request("call", new JsonObject { ["function"] = name, ["arguments"] = arguments });
                    return PluginValues.FromClr(PluginProtocol.FromJson(result), ctx.Interpreter, ctx.Span);
                }
                catch (SinewPluginException ex)
                {
                    throw ctx.Error($"{moduleName}.{name}: {ex.Message}");
                }
            })));
        }

        foreach (var reader in description["readers"] as JsonArray ?? [])
        {
            string format = (string?)reader ?? "";
            interpreter.Readers[format] = (source, options, readSpan) =>
            {
                try
                {
                    var result = process.Request("read", new JsonObject
                    {
                        ["format"] = format,
                        ["source"] = source,
                        ["options"] = PluginProtocol.ToJson(options is null ? new Dictionary<string, object?>() : PluginValues.ToClr(options)),
                    });
                    return PluginProtocol.FromJson(result) is SinewTable table
                        ? PluginValues.ToTableData(table, $"{format}:{Path.GetFileName(source)}")
                        : throw SinewException.Runtime($"the plugin {process.Name} did not return a table for read {format}", readSpan);
                }
                catch (SinewPluginException ex)
                {
                    throw SinewException.Runtime($"read {format}: {ex.Message}", readSpan);
                }
            };
        }

        foreach (var renderer in description["renderers"] as JsonArray ?? [])
        {
            string extension = (string?)renderer ?? "";
            interpreter.Renderers[extension] = (value, path, saveSpan) =>
            {
                try
                {
                    process.Request("render", new JsonObject
                    {
                        ["extension"] = extension,
                        ["value"] = PluginProtocol.ToJson(PluginValues.ToClr(value)),
                        ["path"] = path,
                        ["options"] = new JsonObject(),
                    });
                }
                catch (SinewPluginException ex)
                {
                    throw SinewException.Runtime($"save .{extension}: {ex.Message}", saveSpan);
                }
            };
        }

        foreach (var database in description["databases"] as JsonArray ?? [])
        {
            string databaseName = (string?)database!["name"] ?? process.Name;
            foreach (var schemeNode in database["schemes"] as JsonArray ?? [])
            {
                string scheme = ((string?)schemeNode ?? "").ToLowerInvariant();
                if (scheme.Length == 0)
                {
                    continue;
                }

                interpreter.SqlProviders[scheme] = new SqlProvider(databaseName, (connection, query, parameters, querySpan) =>
                {
                    try
                    {
                        var result = process.Request("query", new JsonObject
                        {
                            ["connection"] = connection,
                            ["query"] = query,
                            ["parameters"] = PluginProtocol.ToJson(parameters is null ? new Dictionary<string, object?>() : PluginValues.ToClr(parameters)),
                        });
                        return PluginProtocol.FromJson(result) is SinewTable table
                            ? PluginValues.ToTableData(table, databaseName)
                            : throw SinewException.Runtime($"the plugin {process.Name} did not return a table for the query", querySpan);
                    }
                    catch (SinewPluginException ex)
                    {
                        throw SinewException.Runtime($"{databaseName}: {ex.Message}", querySpan);
                    }
                });
            }
        }

        return new ModuleValue(moduleName, [.. members]);
    }
}

/// <summary>Converts between Sinew values and the .NET values plugins see.</summary>
internal static class PluginValues
{
    public static object? ToClr(Value value) => value switch
    {
        NumberValue n => n.Value,
        FloatValue f => f.Value,
        TextValue t => t.Value,
        BoolValue b => b.Value,
        DateValue d => d.Value,
        DateTimeValue dt => dt.Value,
        SecretValue s => new SinewSecret(s.Name, s.Secret),
        MissingValue or NothingValue => null,
        ListValue l => l.Items.Select(ToClr).ToList(),
        RecordValue r => r.Fields.ToDictionary(f => f.Key, f => ToClr(f.Value), StringComparer.Ordinal),
        TableValue t => ToTable(t.Data),
        PeriodValue p => p.ToString(),
        _ => ValueText.Repr(value),
    };

    private static SinewTable ToTable(TableData data)
    {
        var columns = data.Schema.Columns.Select(c => new SinewColumn(c.Name, c.Type.Kind switch
        {
            ColumnKind.Number => "number",
            ColumnKind.Float => "float",
            ColumnKind.Bool => "bool",
            ColumnKind.Date => "date",
            ColumnKind.DateTime => "datetime",
            _ => "text",
        })).ToList();
        var values = Enumerable.Range(0, columns.Count).Select(data.Column).ToList();
        var rows = Enumerable.Range(0, data.RowCount)
            .Select(r => (IReadOnlyList<object?>)values.Select(column => ToClr(column[r])).ToList())
            .ToList();
        return new SinewTable(columns, rows);
    }

    public static Value FromClr(object? value, Interpreter interpreter, TextSpan span) => value switch
    {
        null => MissingValue.Instance,
        decimal d => new NumberValue(d),
        double f => new FloatValue(f),
        string s => new TextValue(s),
        bool b => BoolValue.Of(b),
        DateOnly d => new DateValue(d),
        DateTime dt => new DateTimeValue(dt),
        SinewSecret s => new SecretValue(s.Name, s.Reveal()),
        SinewTable t => new TableValue(new DataNode(span, ToTableData(t, "plugin")), interpreter.Tables),
        IReadOnlyDictionary<string, object?> r => new RecordValue([.. r.Select(f => new KeyValuePair<string, Value>(f.Key, FromClr(f.Value, interpreter, span)))]),
        IEnumerable<object?> l => new ListValue([.. l.Select(i => FromClr(i, interpreter, span))]),
        _ => throw SinewException.Runtime($"a plugin returned a {value.GetType().Name}, which Sinew cannot use", span),
    };

    public static TableData ToTableData(SinewTable table, string source)
    {
        var names = table.Columns.Select(c => c.Name).ToList();
        var columns = new List<Value[]>();
        var declared = new List<ColumnType?>();
        for (int c = 0; c < table.Columns.Count; c++)
        {
            var column = new Value[table.Rows.Count];
            for (int r = 0; r < table.Rows.Count; r++)
            {
                object? cell = c < table.Rows[r].Count ? table.Rows[r][c] : null;
                column[r] = cell switch
                {
                    null => MissingValue.Instance,
                    decimal d => new NumberValue(d),
                    double f => new FloatValue(f),
                    bool b => BoolValue.Of(b),
                    DateOnly d => new DateValue(d),
                    DateTime dt => new DateTimeValue(dt),
                    _ => new TextValue(Convert.ToString(cell, System.Globalization.CultureInfo.InvariantCulture) ?? ""),
                };
            }

            columns.Add(column);
            declared.Add(table.Columns[c].Type switch
            {
                "number" => ColumnType.Number,
                "float" => ColumnType.Float,
                "bool" => ColumnType.Bool,
                "date" => ColumnType.Date,
                "datetime" => ColumnType.DateTime,
                "text" => ColumnType.Text,
                _ => null,
            });
        }

        return TableData.FromColumns(names, columns, ImmutableArray.Create(source), declared, table.Rows.Count);
    }
}
