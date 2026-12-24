using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BarPos.Sinew.Sdk;

/// <summary>
/// Runs a plugin: reads requests from sinew on standard input and answers on standard output, one JSON
/// message per line. Anything the plugin writes with <c>Console.WriteLine</c> goes to standard error, which
/// sinew shows to the person running the script.
/// </summary>
public static class PluginHost
{
    /// <summary>Call this from the plugin's <c>Main</c>: <c>return PluginHost.Run(new MyPlugin(), args);</c></summary>
    public static int Run(ISinewPlugin plugin, string[] args)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        var protocolOut = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
        Console.SetOut(Console.Error); // plugin output must not mix with protocol messages
        if (args.Contains("--describe"))
        {
            protocolOut.WriteLine(Describe(Registry(plugin), plugin).ToJsonString());
            return 0;
        }

        return Serve(plugin, Console.In, protocolOut);
    }

    /// <summary>Answers requests from <paramref name="input"/> until it ends or sinew asks the plugin to exit.</summary>
    public static int Serve(ISinewPlugin plugin, TextReader input, TextWriter output)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        var registry = Registry(plugin);
        string? line;
        while ((line = input.ReadLine()) is not null)
        {
            if (line.Length == 0)
            {
                continue;
            }

            JsonNode? id = null;
            JsonObject reply;
            try
            {
                var request = JsonNode.Parse(line)!.AsObject();
                id = request["id"]?.DeepClone();
                string method = (string?)request["method"] ?? "";
                if (method == "exit")
                {
                    return 0;
                }

                reply = new JsonObject { ["id"] = id, ["result"] = Handle(plugin, registry, method, request) };
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                string message = ex is SinewPluginException ? ex.Message : $"{ex.GetType().Name}: {ex.Message}";
                reply = new JsonObject { ["id"] = id?.DeepClone(), ["error"] = message };
            }

            output.WriteLine(reply.ToJsonString());
            output.Flush();
        }

        return 0;
    }

    private static Registrations Registry(ISinewPlugin plugin)
    {
        var registry = new Registrations();
        plugin.Register(registry);
        return registry;
    }

    private static JsonNode? Handle(ISinewPlugin plugin, Registrations registry, string method, JsonObject request)
    {
        switch (method)
        {
            case "describe":
                return Describe(registry, plugin);
            case "call":
            {
                string name = (string?)request["function"] ?? "";
                var function = registry.Functions.FirstOrDefault(f => f.Name == name)
                    ?? throw new SinewPluginException($"the plugin has no function '{name}'");
                var arguments = (request["arguments"] as JsonArray ?? []).Select(PluginProtocol.FromJson).ToList();
                return PluginProtocol.ToJson(function.Invoke(arguments));
            }

            case "read":
            {
                string format = (string?)request["format"] ?? "";
                var reader = registry.Readers.FirstOrDefault(r => r.Format == format)
                    ?? throw new SinewPluginException($"the plugin cannot read '{format}'");
                return PluginProtocol.ToJson(reader.Read((string?)request["source"] ?? "", Options(request)));
            }

            case "render":
            {
                string extension = (string?)request["extension"] ?? "";
                var renderer = registry.Renderers.FirstOrDefault(r => r.Extension == extension)
                    ?? throw new SinewPluginException($"the plugin cannot write .{extension} files");
                renderer.Render(PluginProtocol.FromJson(request["value"]), (string?)request["path"] ?? "", Options(request));
                return null;
            }

            case "query":
            {
                string connection = (string?)request["connection"] ?? "";
                int colon = connection.IndexOf(':', StringComparison.Ordinal);
                string scheme = colon > 0 ? connection[..colon].ToLowerInvariant() : "";
                var database = registry.Databases.FirstOrDefault(d => d.Schemes.Contains(scheme, StringComparer.OrdinalIgnoreCase))
                    ?? throw new SinewPluginException($"the plugin has no database for '{scheme}:' connections");
                var parameters = request["parameters"] is JsonObject values
                    ? values.ToDictionary(o => o.Key, o => PluginProtocol.FromJson(o.Value), StringComparer.Ordinal)
                    : [];
                return PluginProtocol.ToJson(database.Query(connection, (string?)request["query"] ?? "", parameters));
            }

            case "present":
            {
                var value = PluginProtocol.FromJson(request["value"]) as SinewObject
                    ?? throw new SinewPluginException("present needs one of the plugin's own values");
                string format = (string?)request["format"] ?? "";
                var presenter = registry.Presenters.FirstOrDefault(p => p.Kind == value.Kind)
                    ?? throw new SinewPluginException($"the plugin cannot present a {value.Kind}");
                if (!presenter.Formats.Contains(format, StringComparer.OrdinalIgnoreCase))
                {
                    throw new SinewPluginException($"a {value.Kind} cannot be shown as {format}; it can be: {string.Join(", ", presenter.Formats)}");
                }

                return PluginProtocol.ToJson(presenter.Present(value, format, Options(request)));
            }

            case "mark":
            {
                string name = (string?)request["mark"] ?? "";
                var mark = registry.Marks.FirstOrDefault(m => m.Name == name)
                    ?? throw new SinewPluginException($"the plugin has no mark '{name}'");
                var rows = PluginProtocol.FromJson(request["rows"]) as SinewTable
                    ?? throw new SinewPluginException("a mark needs its rows as a table");
                return ChartJson.Layers(mark.Expand(rows, Options(request)));
            }

            case "chart":
            {
                string name = (string?)request["function"] ?? "";
                var function = registry.ChartFunctions.FirstOrDefault(f => f.Name == name)
                    ?? throw new SinewPluginException($"the plugin has no chart function '{name}'");
                var chart = PluginProtocol.FromJson(request["chart"]) as SinewChart
                    ?? throw new SinewPluginException($"{name} needs a chart");
                var arguments = (request["arguments"] as JsonArray ?? []).Select(PluginProtocol.FromJson).ToList();
                return ChartJson.Change(function.Change(chart, arguments));
            }

            default:
                throw new SinewPluginException($"unknown request '{method}'; the plugin may be older than this sinew");
        }
    }

    private static Dictionary<string, object?> Options(JsonObject request)
        => request["options"] is JsonObject options
            ? options.ToDictionary(o => o.Key, o => PluginProtocol.FromJson(o.Value), StringComparer.Ordinal)
            : [];

    private static JsonObject Describe(Registrations registry, ISinewPlugin plugin) => new()
    {
        ["name"] = plugin.Name,
        ["contract"] = registry.ChartFunctions.Count > 0 || registry.Shows.Count > 0 ? 4
            : registry.Presenters.Count > 0 || registry.Marks.Count > 0 ? 3
            : registry.Databases.Count > 0 ? 2 : 1,
        ["sdk"] = SdkInfo.ContractVersion,
        ["functions"] = new JsonArray([.. registry.Functions.Select(f => (JsonNode)new JsonObject
        {
            ["name"] = f.Name,
            ["parameters"] = new JsonArray([.. f.Parameters.Select(p => (JsonNode)JsonValue.Create(p))]),
        })]),
        ["readers"] = new JsonArray([.. registry.Readers.Select(r => (JsonNode)JsonValue.Create(r.Format))]),
        ["renderers"] = new JsonArray([.. registry.Renderers.Select(r => (JsonNode)JsonValue.Create(r.Extension))]),
        ["databases"] = new JsonArray([.. registry.Databases.Select(d => (JsonNode)new JsonObject
        {
            ["name"] = d.Name,
            ["schemes"] = new JsonArray([.. d.Schemes.Select(s => (JsonNode)JsonValue.Create(s.ToLowerInvariant()))]),
        })]),
        ["marks"] = new JsonArray([.. registry.Marks.Select(m => (JsonNode)new JsonObject
        {
            ["name"] = m.Name,
            ["channels"] = new JsonArray([.. m.Channels.Select(c => (JsonNode)JsonValue.Create(c))]),
        })]),
        ["presenters"] = new JsonArray([.. registry.Presenters.Select(p => (JsonNode)new JsonObject
        {
            ["kind"] = p.Kind,
            ["formats"] = new JsonArray([.. p.Formats.Select(f => (JsonNode)JsonValue.Create(f.ToLowerInvariant()))]),
        })]),
        ["chart_functions"] = new JsonArray([.. registry.ChartFunctions.Select(f => (JsonNode)new JsonObject
        {
            ["name"] = f.Name,
            ["parameters"] = new JsonArray([.. f.Parameters.Select(p => (JsonNode)JsonValue.Create(p))]),
        })]),
        ["shows"] = new JsonArray([.. registry.Shows.Select(s => (JsonNode)new JsonObject
        {
            ["name"] = s.Name,
            ["description"] = s.Description,
            ["mark"] = s.Mark,
            ["function"] = s.Function,
            ["channels"] = new JsonArray([.. s.Channels.Select(c => (JsonNode)JsonValue.Create(c))]),
        })]),
    };

    private sealed class Registrations : IPluginRegistry
    {
        public List<IFunction> Functions { get; } = [];

        public List<IReader> Readers { get; } = [];

        public List<IRenderer> Renderers { get; } = [];

        public List<IDatabase> Databases { get; } = [];

        public List<IPresenter> Presenters { get; } = [];

        public List<IMark> Marks { get; } = [];

        public void AddFunction(IFunction function) => Functions.Add(function);

        public void AddReader(IReader reader) => Readers.Add(reader);

        public void AddRenderer(IRenderer renderer) => Renderers.Add(renderer);

        public void AddDatabase(IDatabase database) => Databases.Add(database);

        public void AddPresenter(IPresenter presenter) => Presenters.Add(presenter);

        public List<IChartFunction> ChartFunctions { get; } = [];

        public List<ShowName> Shows { get; } = [];

        public void AddMark(IMark mark) => Marks.Add(mark);

        public void AddChartFunction(IChartFunction function) => ChartFunctions.Add(function);

        public void AddShow(ShowName show) => Shows.Add(show);
    }
}

/// <summary>
/// How values travel between sinew and plugins as JSON: numbers are exact JSON numbers, text is a string,
/// and dates, floats, tables and secrets are objects with one key starting with <c>$</c>.
/// </summary>
public static class PluginProtocol
{
    /// <summary>Turns a .NET value into its JSON form.</summary>
    public static JsonNode? ToJson(object? value) => value switch
    {
        null => null,
        bool b => JsonValue.Create(b),
        string s => JsonValue.Create(s),
        decimal d => JsonValue.Create(d),
        int i => JsonValue.Create((decimal)i),
        long l => JsonValue.Create((decimal)l),
        double f => new JsonObject { ["$float"] = double.IsFinite(f) ? JsonValue.Create(f) : JsonValue.Create(f.ToString(CultureInfo.InvariantCulture)) },
        float f => ToJson((double)f),
        DateOnly d => new JsonObject { ["$date"] = d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) },
        DateTime dt => new JsonObject { ["$datetime"] = dt.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture) },
        SinewSecret secret => new JsonObject { ["$secret"] = new JsonObject { ["name"] = secret.Name, ["value"] = secret.Reveal() } },
        SinewQuantity q => new JsonObject { ["$quantity"] = new JsonObject { ["value"] = q.Value, ["unit"] = q.Unit } },
        SinewPicture p => new JsonObject
        {
            ["$picture"] = new JsonObject
            {
                ["mime"] = p.Mime,
                ["data"] = Convert.ToBase64String(p.Data),
                ["width"] = p.Width,
                ["height"] = p.Height,
                ["alt"] = p.Alt,
            },
        },
        SinewObject o => new JsonObject
        {
            ["$object"] = new JsonObject
            {
                ["plugin"] = o.Plugin,
                ["kind"] = o.Kind,
                ["data"] = ToJson(o.Data),
                ["document"] = o.Document is null ? null : DocumentJson.Blocks(o.Document),
            },
        },
        SinewDocument d => new JsonObject { ["$doc"] = DocumentJson.ToJson(d) },
        SinewChart c => new JsonObject { ["$chart"] = ChartJson.ToJson(c) },
        DocBlock b => new JsonObject { ["$doc"] = DocumentJson.ToJson(new SinewDocument("", [b])) },
        IEnumerable<DocBlock> blocks => new JsonObject { ["$doc"] = DocumentJson.ToJson(new SinewDocument("", [.. blocks])) },
        SinewTable table => new JsonObject
        {
            ["$table"] = new JsonObject
            {
                ["columns"] = new JsonArray([.. table.Columns.Select(Column)]),
                ["rows"] = new JsonArray([.. table.Rows.Select(r => (JsonNode)new JsonArray([.. r.Select(ToJson)]))]),
            },
        },
        IReadOnlyDictionary<string, object?> record => new JsonObject(record.Select(f => KeyValuePair.Create(f.Key, ToJson(f.Value)))),
        System.Collections.IEnumerable list => new JsonArray([.. list.Cast<object?>().Select(ToJson)]),
        _ => throw new SinewPluginException($"a {value.GetType().Name} cannot be passed to Sinew"),
    };

    private static JsonNode Column(SinewColumn column)
    {
        var obj = new JsonObject { ["name"] = column.Name, ["type"] = column.Type };
        if (column.Unit is not null)
        {
            obj["unit"] = column.Unit;
        }

        if (column.Places is int places)
        {
            obj["places"] = places;
        }

        return obj;
    }

    /// <summary>Turns the JSON form back into a .NET value.</summary>
    public static object? FromJson(JsonNode? node)
    {
        switch (node)
        {
            case null:
                return null;
            case JsonArray array:
                return array.Select(FromJson).ToList();
            case JsonObject obj when obj.Count == 1 && obj.First().Key.StartsWith('$'):
            {
                var (key, value) = obj.First();
                switch (key)
                {
                    case "$float":
                        return value!.GetValueKind() == JsonValueKind.String
                            ? double.Parse((string)value!, CultureInfo.InvariantCulture)
                            : value!.GetValue<double>();
                    case "$date":
                        return DateOnly.ParseExact((string)value!, "yyyy-MM-dd", CultureInfo.InvariantCulture);
                    case "$datetime":
                        return DateTime.Parse((string)value!, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
                    case "$secret":
                        return new SinewSecret((string?)value!["name"] ?? "", (string?)value["value"] ?? "");
                    case "$table":
                    {
                        var columns = (value!["columns"] as JsonArray ?? [])
                            .Select(c => new SinewColumn((string?)c!["name"] ?? "", (string?)c["type"] ?? "text", (string?)c["unit"], (int?)c["places"])).ToList();
                        var rows = (value["rows"] as JsonArray ?? [])
                            .Select(r => (IReadOnlyList<object?>)(r as JsonArray ?? []).Select(FromJson).ToList()).ToList();
                        return new SinewTable(columns, rows);
                    }

                    case "$quantity":
                        return new SinewQuantity(value!["value"]!.GetValue<decimal>(), (string?)value["unit"] ?? "");
                    case "$picture":
                        return new SinewPicture(
                            (string?)value!["mime"] ?? SinewPicture.Png,
                            Convert.FromBase64String((string?)value["data"] ?? ""),
                            (double?)value["width"] ?? 0,
                            (double?)value["height"] ?? 0,
                            (string?)value["alt"]);
                    case "$object":
                        return new SinewObject(
                            (string?)value!["kind"] ?? "",
                            FromJson(value["data"]),
                            (string?)value["plugin"],
                            value["document"] is JsonNode document ? DocumentJson.ReadBlocks(document) : null);
                    case "$doc":
                        return DocumentJson.FromJson(value!);
                    case "$chart":
                        return ChartJson.FromJson(value!.AsObject());
                    default:
                        throw new SinewPluginException($"unknown value form '{key}'");
                }
            }

            case JsonObject obj:
                return obj.ToDictionary(f => f.Key, f => FromJson(f.Value), StringComparer.Ordinal);
            case JsonValue value:
                return value.GetValueKind() switch
                {
                    JsonValueKind.String => value.GetValue<string>(),
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    JsonValueKind.Number => value.TryGetValue(out decimal d) ? d : decimal.Parse(value.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture),
                    _ => null,
                };
            default:
                return null;
        }
    }
}
