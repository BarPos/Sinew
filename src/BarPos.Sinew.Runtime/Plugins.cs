using System.Collections.Immutable;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using BarPos.Sinew.Sdk;
using Sinew.Engine;
using Sinew.Engine.Charts;
using Sinew.Engine.Tables;
using Sinew.Packages;
using Sinew.Syntax;
using Sinew.Types;
using Encoding = Sinew.Engine.Charts.Encoding;

namespace BarPos.Sinew.Runtime;

/// <summary>A running plugin program that sinew talks to over its standard input and output.</summary>
internal sealed class PluginProcess : IDisposable
{
    private readonly Process? _process;
    private readonly Func<string, string?>? _inProcess;
    private readonly string _name;
    private int _nextId;

    /// <summary>
    /// The newest plugin contract the plugin understands, from its describe answer. From 3 it is sent reports,
    /// pictures, units and other plugins' values; before that they arrive as text.
    /// </summary>
    public int Understands { get; set; } = 1;

    /// <summary>The kinds of value the plugin presents, with their formats.</summary>
    public Dictionary<string, IReadOnlyList<string>> Presenters { get; } = new(StringComparer.Ordinal);

    private PluginProcess(Process process, string name)
    {
        _process = process;
        _name = name;
    }

    private PluginProcess(Func<string, string?> inProcess, string name)
    {
        _inProcess = inProcess;
        _name = name;
    }

    /// <summary>A plugin answered in this process, through the same protocol, for tests.</summary>
    public static PluginProcess InProcess(ISinewPlugin plugin, string name) => new(line =>
    {
        var output = new StringWriter();
        PluginHost.Serve(plugin, new StringReader(line + "\n"), output);
        return output.ToString().TrimEnd('\n');
    }, name);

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
            StandardOutputEncoding = System.Text.Encoding.UTF8,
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
            string? line;
            if (_inProcess is not null)
            {
                line = _inProcess(request.ToJsonString());
            }
            else
            {
                _process!.StandardInput.WriteLine(request.ToJsonString());
                _process.StandardInput.Flush();
                line = _process.StandardOutput.ReadLine();
            }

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
        if (_process is null)
        {
            return;
        }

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

        // plugins built before contract 3 do not say what they understand: as much as they need
        process.Understands = Math.Min((int?)description["sdk"] ?? contract, SdkInfo.ContractVersion);
        foreach (var presenter in description["presenters"] as JsonArray ?? [])
        {
            string kind = (string?)presenter!["kind"] ?? "";
            process.Presenters[kind] = [.. (presenter["formats"] as JsonArray ?? []).Select(f => (string?)f ?? "")];
        }

        var members = new List<KeyValuePair<string, Value>>();
        foreach (var function in description["functions"] as JsonArray ?? [])
        {
            string name = (string?)function!["name"] ?? "";
            var parameters = (function["parameters"] as JsonArray ?? []).Select(p => (string?)p ?? "").ToList();
            members.Add(new(name, new BuiltinFunction($"{moduleName}.{name}", parameters, ctx =>
            {
                try
                {
                    var arguments = new JsonArray([.. ctx.Arguments.Select(a => PluginProtocol.ToJson(a is null ? null : PluginValues.ToClr(a, process, ctx.Interpreter))),
                        .. ctx.Rest.Select(a => PluginProtocol.ToJson(PluginValues.ToClr(a, process, ctx.Interpreter)))]);
                    while (arguments.Count > 0 && arguments[^1] is null && ctx.Arguments.Length > 0)
                    {
                        arguments.RemoveAt(arguments.Count - 1); // optional parameters that were left out
                    }

                    var result = process.Request("call", new JsonObject { ["function"] = name, ["arguments"] = arguments });
                    return PluginValues.FromClr(PluginProtocol.FromJson(result), ctx.Interpreter, ctx.Span, process);
                }
                catch (SinewPluginException ex)
                {
                    throw ctx.Error($"{moduleName}.{name}: {ex.Message}");
                }
            })));
        }

        var marks = new Dictionary<string, RuntimePluginMark>(StringComparer.Ordinal);
        foreach (var markNode in description["marks"] as JsonArray ?? [])
        {
            string name = (string?)markNode!["name"] ?? "";
            var channels = (markNode["channels"] as JsonArray ?? []).Select(c => (string?)c ?? "").Where(c => c.Length > 0).ToList();
            var mark = new RuntimePluginMark(process, moduleName, name, channels, interpreter);
            marks[name] = mark;
            members.Add(new(name, Charts.PluginMarkFunction(mark, $"{moduleName}.{name}")));
            foreach (string channel in channels)
            {
                interpreter.PluginChannels.Add(channel.TrimEnd('?'));
            }
        }

        foreach (var function in description["chart_functions"] as JsonArray ?? [])
        {
            string name = (string?)function!["name"] ?? "";
            var parameters = (function["parameters"] as JsonArray ?? []).Select(p => (string?)p ?? "").ToList();
            members.Add(new(name, new BuiltinFunction($"{moduleName}.{name}", ["chart", .. parameters], ctx =>
            {
                if (ctx[0] is not global::Sinew.Engine.Charts.ChartValue chart)
                {
                    throw ctx.Error($"{moduleName}.{name} changes a chart, but got a {ctx[0]?.TypeName ?? "nothing"}", 0,
                        $"write: chart(t, x: …, y: …) + line() | {moduleName}.{name}(…)");
                }

                try
                {
                    var arguments = new JsonArray([.. ctx.Arguments.Skip(1).Select(a => PluginProtocol.ToJson(a is null ? null : PluginValues.ToClr(a, process, ctx.Interpreter))),
                        .. ctx.Rest.Select(a => PluginProtocol.ToJson(PluginValues.ToClr(a, process, ctx.Interpreter)))]);
                    while (arguments.Count > 0 && arguments[^1] is null)
                    {
                        arguments.RemoveAt(arguments.Count - 1);
                    }

                    var result = process.Request("chart", new JsonObject
                    {
                        ["function"] = name,
                        ["chart"] = PluginProtocol.ToJson(ChartBridge.ToSinew(chart, process, ctx.Interpreter)),
                        ["arguments"] = arguments,
                    });
                    return ChartBridge.Apply(chart, result as JsonObject ?? [], moduleName, name, ctx.Interpreter, ctx.Span);
                }
                catch (SinewPluginException ex)
                {
                    throw ctx.Error($"{moduleName}.{name}: {ex.Message}");
                }
            })));
        }

        foreach (var show in description["shows"] as JsonArray ?? [])
        {
            string name = (string?)show!["name"] ?? "";
            string description_ = (string?)show["description"] ?? "";
            string? markName = (string?)show["mark"];
            string? functionName = (string?)show["function"];
            var specs = (show["channels"] as JsonArray ?? []).Select(c => (string?)c ?? "").Where(c => c.Length > 0).ToList();
            if (name.Length == 0)
            {
                continue;
            }

            Func<Value, string?, TextSpan?, Value> make;
            if (markName is not null && marks.TryGetValue(markName, out var showMark))
            {
                make = (value, label, at) => ChartBridge.ShowWithMark(value, label, at, name, showMark, specs, interpreter);
            }
            else if (functionName is not null)
            {
                make = (value, label, at) =>
                {
                    try
                    {
                        var result = process.Request("call", new JsonObject
                        {
                            ["function"] = functionName,
                            ["arguments"] = new JsonArray(PluginProtocol.ToJson(PluginValues.ToClr(value, process, interpreter)), label is null ? null : JsonValue.Create(label)),
                        });
                        return PluginValues.FromClr(PluginProtocol.FromJson(result), interpreter, at ?? default, process);
                    }
                    catch (SinewPluginException ex)
                    {
                        throw SinewException.Runtime($"show as {name}: {ex.Message}", at);
                    }
                };
            }
            else
            {
                continue;
            }

            interpreter.PluginShows[name] = new global::Sinew.Engine.Charts.PluginShow(name, description_, moduleName, make);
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
                        ["options"] = PluginProtocol.ToJson(options is null ? new Dictionary<string, object?>() : PluginValues.ToClr(options, process, interpreter)),
                    });
                    return PluginProtocol.FromJson(result) is SinewTable table
                        ? PluginValues.ToTableData(table, $"{format}:{Path.GetFileName(source)}", interpreter)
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
            interpreter.Renderers[extension] = (value, path, options, saveSpan) =>
            {
                try
                {
                    process.Request("render", new JsonObject
                    {
                        ["extension"] = extension,
                        ["value"] = PluginProtocol.ToJson(PluginValues.ToClr(value, process, interpreter)),
                        ["path"] = path,
                        ["options"] = options is null ? new JsonObject() : PluginProtocol.ToJson(PluginValues.ToClr(options, process, interpreter)),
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
                            ["parameters"] = PluginProtocol.ToJson(parameters is null ? new Dictionary<string, object?>() : PluginValues.ToClr(parameters, process, interpreter)),
                        });
                        return PluginProtocol.FromJson(result) is SinewTable table
                            ? PluginValues.ToTableData(table, databaseName, interpreter)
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

/// <summary>A chart mark a plugin adds: the plugin turns the rows into layers, which Sinew draws.</summary>
internal sealed class RuntimePluginMark(PluginProcess process, string plugin, string name, IReadOnlyList<string> channels, Interpreter interpreter) : IPluginMark
{
    public string Name => name;

    public string Plugin => plugin;

    public IReadOnlyList<string> Channels => channels;

    public IReadOnlyList<LayerValue> Expand(TableData rows, RecordValue options, global::Sinew.Engine.Environment env, TextSpan span)
    {
        JsonNode? result;
        try
        {
            result = process.Request("mark", new JsonObject
            {
                ["mark"] = name,
                ["rows"] = PluginProtocol.ToJson(PluginValues.ToClr(new TableValue(new DataNode(span, rows), interpreter.Tables), process, interpreter)),
                ["options"] = PluginProtocol.ToJson(PluginValues.ToClr(options, process, interpreter)),
            });
        }
        catch (SinewPluginException ex)
        {
            throw SinewException.Runtime($"{plugin}.{name}: {ex.Message}", span);
        }

        return ChartBridge.ReadLayers(result as JsonArray, plugin, name, env, span, interpreter);
    }

}

/// <summary>A plugin's own value: its data, kept as the plugin returned it, and the plugin that presents it.</summary>
internal sealed class RuntimePluginObject(PluginProcess process, SinewObject value, Interpreter interpreter) : IPluginObject
{
    public SinewObject Value { get; } = value;

    public PluginProcess Process { get; } = process;

    public string Plugin => Value.Plugin ?? Process.Name;

    public string Kind => Value.Kind;

    public IReadOnlyList<string> Formats => Process.Presenters.TryGetValue(Kind, out var formats) ? formats : [];

    public IReadOnlyList<string> Writes => Formats.Contains("sdm") ? ["xlsx", "csv"] : [];

    public byte[]? Write(string format, RecordValue? options, TextSpan span)
    {
        object? presented;
        try
        {
            presented = PresentClr("sdm", options);
        }
        catch (SinewPluginException ex)
        {
            throw SinewException.Runtime($"{Plugin}: {ex.Message}", span);
        }

        var table = Documents.Blocks(presented).Select(FirstTable).FirstOrDefault(t => t is not null);
        if (table is null)
        {
            return null;
        }

        try
        {
            return format switch
            {
                "xlsx" => StyledXlsx.Write(table, table.Title ?? Kind.Replace('_', ' ')),
                "csv" => StyledXlsx.Csv(table),
                _ => null,
            };
        }
        catch (SinewPluginException ex)
        {
            throw SinewException.Runtime(ex.Message, span);
        }
    }

    private static DocTable? FirstTable(DocBlock block) => block switch
    {
        DocTable table => table,
        DocSection section => section.Blocks.Select(FirstTable).FirstOrDefault(t => t is not null),
        DocFigure figure => FirstTable(figure.Body),
        _ => null,
    };

    public Value Present(string format, RecordValue? options, TextSpan span)
    {
        try
        {
            return PluginValues.FromClr(PresentClr(format, options), interpreter, span, Process) switch
            {
                var presented when presented is TextValue or PictureValue => presented,
                var other => throw SinewException.Runtime($"{Plugin} presented a {Kind} as {format} with a {other.TypeName}", span),
            };
        }
        catch (SinewPluginException ex)
        {
            throw SinewException.Runtime($"{Plugin}: {ex.Message}", span);
        }
    }

    /// <summary>The plugin's answer to present, as .NET values.</summary>
    public object? PresentClr(string format, RecordValue? options) => PluginProtocol.FromJson(Process.Request("present", new JsonObject
    {
        ["value"] = PluginProtocol.ToJson(Value with { Plugin = Plugin }),
        ["format"] = format,
        ["options"] = options is null ? new JsonObject() : PluginProtocol.ToJson(PluginValues.ToClr(options, Process, interpreter)),
    }));
}

/// <summary>Converts between Sinew values and the .NET values plugins see.</summary>
internal static class PluginValues
{
    /// <summary>
    /// The value as <paramref name="target"/> sees it. Plugins that understand contract 3 get units, pictures, reports,
    /// charts (as SVG pictures) and other plugins' values; older plugins get those as text.
    /// </summary>
    public static object? ToClr(Value value, PluginProcess? target = null, Interpreter? interpreter = null)
    {
        bool rich = target is { Understands: >= 3 };
        return value switch
        {
            NumberValue { Unit: { } unit } n when rich => new SinewQuantity(n.Value, unit.Name),
            NumberValue n => n.Value,
            FloatValue f => f.Value,
            TextValue t => t.Value,
            BoolValue b => b.Value,
            DateValue d => d.Value,
            DateTimeValue dt => dt.Value,
            SecretValue s => new SinewSecret(s.Name, s.Secret),
            MissingValue or NothingValue => null,
            ListValue l => l.Items.Select(i => ToClr(i, target, interpreter)).ToList(),
            RecordValue r => r.Fields.ToDictionary(f => f.Key, f => ToClr(f.Value, target, interpreter), StringComparer.Ordinal),
            TableValue t => ToTable(t.Data, rich),
            PeriodValue p => p.ToString(),
            PictureValue p when rich => new SinewPicture(p.Mime, p.Data, p.Width, p.Height, p.Alt),
            PluginObjectValue { Object: RuntimePluginObject own } when own.Process == target => own.Value,
            PluginObjectValue { Object: RuntimePluginObject other } when rich => other.Value with
            {
                Plugin = other.Plugin,
                Document = other.Formats.Contains("sdm") ? Documents.Blocks(other.PresentClr("sdm", null)) : null,
            },
            global::Sinew.Engine.Reports.ReportValue report when rich && interpreter is not null => Documents.FromReport(report, interpreter, target),
            global::Sinew.Engine.Charts.ChartValue chart when target is { Understands: >= 4 } && interpreter is not null => ChartBridge.ToSinew(chart, target, interpreter),
            global::Sinew.Engine.Charts.ChartValue chart when rich => Documents.ChartPicture(chart),
            _ => ValueText.Repr(value),
        };
    }

    internal static SinewTable ToTable(TableData data, bool rich)
    {
        var columns = data.Schema.Columns.Select(c => new SinewColumn(
            c.Name,
            c.Type.Kind switch
            {
                ColumnKind.Number => "number",
                ColumnKind.Float => "float",
                ColumnKind.Bool => "bool",
                ColumnKind.Date => "date",
                ColumnKind.DateTime => "datetime",
                _ => "text",
            },
            rich ? c.Type.Unit?.Name : null,
            rich ? c.Type.Decimal?.Places : null)).ToList();
        var values = Enumerable.Range(0, columns.Count).Select(data.Column).ToList();
        var rows = Enumerable.Range(0, data.RowCount)
            .Select(r => (IReadOnlyList<object?>)values.Select(column => column[r] is NumberValue n ? n.Value : ToClr(column[r])).ToList())
            .ToList();
        return new SinewTable(columns, rows);
    }

    public static Value FromClr(object? value, Interpreter interpreter, TextSpan span, PluginProcess? source = null) => value switch
    {
        null => MissingValue.Instance,
        decimal d => new NumberValue(d),
        double f => new FloatValue(f),
        string s => new TextValue(s),
        bool b => BoolValue.Of(b),
        DateOnly d => new DateValue(d),
        DateTime dt => new DateTimeValue(dt),
        SinewSecret s => new SecretValue(s.Name, s.Reveal()),
        SinewQuantity q => new NumberValue(q.Value, UnitOf(q.Unit, interpreter)),
        SinewPicture p => new PictureValue(p.Mime, p.Data, p.Width, p.Height, p.Alt),
        SinewObject o when source is not null => new PluginObjectValue(new RuntimePluginObject(source, o, interpreter)),
        SinewTable t => new TableValue(new DataNode(span, ToTableData(t, "plugin", interpreter)), interpreter.Tables),
        SinewDocument => throw SinewException.Runtime("a plugin returned a document, which only plugins can read", span),
        IReadOnlyDictionary<string, object?> r => new RecordValue([.. r.Select(f => new KeyValuePair<string, Value>(f.Key, FromClr(f.Value, interpreter, span, source)))]),
        IEnumerable<object?> l => new ListValue([.. l.Select(i => FromClr(i, interpreter, span, source))]),
        _ => throw SinewException.Runtime($"a plugin returned a {value.GetType().Name}, which Sinew cannot use", span),
    };

    /// <summary>The unit a plugin named, when the program knows it; otherwise the number has no unit.</summary>
    private static Unit? UnitOf(string? name, Interpreter? interpreter)
        => name is not null && interpreter is not null && interpreter.Units.TryGet(name, out var definition) ? Unit.Of(definition) : null;

    public static TableData ToTableData(SinewTable table, string source, Interpreter? interpreter = null)
    {
        var names = table.Columns.Select(c => c.Name).ToList();
        var columns = new List<Value[]>();
        var declared = new List<ColumnType?>();
        for (int c = 0; c < table.Columns.Count; c++)
        {
            var column = new Value[table.Rows.Count];
            var unit = table.Columns[c] is { Type: "number", Unit: { } unitName } ? UnitOf(unitName, interpreter) : null;
            for (int r = 0; r < table.Rows.Count; r++)
            {
                object? cell = c < table.Rows[r].Count ? table.Rows[r][c] : null;
                column[r] = cell switch
                {
                    null => MissingValue.Instance,
                    decimal d => new NumberValue(d, unit),
                    SinewQuantity q => new NumberValue(q.Value, unit ?? UnitOf(q.Unit, interpreter)),
                    double f => new FloatValue(f),
                    bool b => BoolValue.Of(b),
                    DateOnly d => new DateValue(d),
                    DateTime dt => new DateTimeValue(dt),
                    string text => new TextValue(text),
                    // lists and records stay lists and records, as they were sent
                    System.Collections.IEnumerable or IReadOnlyDictionary<string, object?> when interpreter is not null
                        => FromClr(cell, interpreter, default),
                    _ => new TextValue(Convert.ToString(cell, System.Globalization.CultureInfo.InvariantCulture) ?? ""),
                };
            }

            columns.Add(column);
            var info = table.Columns[c];
            bool nested = column.Any(v => v is ListValue or RecordValue);
            declared.Add(nested ? null : info.Type switch
            {
                "number" when info.Unit is not null || info.Places is not null => new ColumnType(
                    ColumnKind.Number,
                    info.Places is int places ? new DecimalType(places, RoundingMode.Nearest) : null,
                    Unit: UnitOf(info.Unit, interpreter)),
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
