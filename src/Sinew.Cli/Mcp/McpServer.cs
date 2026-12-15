using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BarPos.Sinew.Runtime;

namespace Sinew.Cli.Mcp;

/// <summary>
/// <c>sinew mcp</c>: a Model Context Protocol server on standard input and output, so that AI agents (Claude Code,
/// Sinew Studio's agent pane, other MCP clients) can run Sinew code in one session, check code, look at the
/// session's names and tables, and read the language reference. Messages are JSON-RPC 2.0, one per line.
/// </summary>
internal sealed partial class McpServer : IDisposable
{
    /// <summary>The protocol versions this server speaks, newest first.</summary>
    internal static readonly string[] ProtocolVersions = ["2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05"];

    private const int MaxText = 60_000;

    private readonly TextReader _input;
    private readonly TextWriter _output;
    private readonly string _baseDirectory;
    private readonly StringWriter _printed = new();
    private SinewEngine _engine;

    public McpServer(TextReader input, TextWriter output, string baseDirectory)
    {
        _input = input;
        _output = output;
        _baseDirectory = baseDirectory;
        _engine = NewEngine();
    }

    public static int Run(string[] args)
    {
        if (args.Any(a => a is "--help" or "-h"))
        {
            Console.WriteLine("""
                Usage: sinew mcp

                Runs a Model Context Protocol server on standard input and output, for AI agents. Its tools
                run Sinew code in one session (names stay bound between calls), check code without running
                it, list the session's names, show a table's rows, and read the language reference.
                Files are read relative to the folder it starts in, with that folder's project settings.

                Claude Code:  claude mcp add sinew -- sinew mcp
                """);
            return 0;
        }

        if (args.Length > 0)
        {
            Console.Error.WriteLine($"sinew: unknown argument '{args[0]}' for sinew mcp");
            return 2;
        }

        var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
        var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
        using var server = new McpServer(input, output, Directory.GetCurrentDirectory());
        server.Serve();
        return 0;
    }

    /// <summary>Answers messages until standard input closes.</summary>
    public void Serve()
    {
        while (_input.ReadLine() is { } line)
        {
            if (line.Trim().Length == 0)
            {
                continue;
            }

            JsonNode? message;
            try
            {
                message = JsonNode.Parse(line);
            }
            catch (System.Text.Json.JsonException)
            {
                Write(Error(null, -32700, "the message is not JSON"));
                continue;
            }

            if (message is JsonArray batch)
            {
                // Older clients may batch; answer each request in it.
                foreach (var item in batch)
                {
                    if (item is JsonObject request && Answer(request) is { } answer)
                    {
                        Write(answer);
                    }
                }
            }
            else if (message is JsonObject request && Answer(request) is { } answer)
            {
                Write(answer);
            }
        }
    }

    /// <summary>The response to one message, or null for a notification.</summary>
    internal JsonObject? Answer(JsonObject message)
    {
        string? method = message["method"]?.GetValue<string>();
        var id = message["id"];
        if (id is null)
        {
            return null; // notifications/initialized, notifications/cancelled and the like need no answer
        }

        try
        {
            JsonNode? result = method switch
            {
                "initialize" => Initialize(message["params"]),
                "ping" => new JsonObject(),
                "tools/list" => new JsonObject { ["tools"] = Tools() },
                "tools/call" => Call(message["params"]),
                "resources/list" => new JsonObject { ["resources"] = new JsonArray() },
                "prompts/list" => new JsonObject { ["prompts"] = new JsonArray() },
                _ => null,
            };
            return result is null
                ? Error(id, -32601, $"unknown method {method}")
                : new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id.DeepClone(), ["result"] = result };
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or FormatException)
        {
            return Error(id, -32602, ex.Message);
        }
    }

    private static JsonObject Initialize(JsonNode? parameters)
    {
        string? asked = parameters?["protocolVersion"]?.GetValue<string>();
        string version = asked is not null && ProtocolVersions.Contains(asked) ? asked : ProtocolVersions[0];
        return new JsonObject
        {
            ["protocolVersion"] = version,
            ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
            ["serverInfo"] = new JsonObject { ["name"] = "sinew", ["title"] = "Sinew", ["version"] = SinewEngine.Version },
            ["instructions"] = """
                Sinew is a small language for data analysis and charts. Before writing Sinew, read the reference
                with sinew_docs (start with "language" and "verbs"); Sinew is not Python or R. sinew_run runs code
                in one session, so names stay bound between calls; files are read relative to the server's folder.
                Use sinew_check to find errors without running, sinew_names to see what is bound, and
                sinew_table to look at a table's rows.
                """,
        };
    }

    // Built with the params constructor: a collection expression would call JsonArray.Add<T>, which AOT refuses.
    private static JsonArray Tools() => new(
        Tool("sinew_run", "Run Sinew code in the session and return what it printed, its value (a table or text, or a chart as a PNG image), or its error. Names bound here stay bound for later calls.",
            new JsonObject { ["code"] = Text("The Sinew code to run: one or more statements.") }, "code"),
        Tool("sinew_check", "Check Sinew code for syntax, type and unit errors without running it, using the names already bound in the session.",
            new JsonObject { ["code"] = Text("The Sinew code to check.") }, "code"),
        Tool("sinew_names", "List the names bound in the session with their types, units and a short preview; tables show their row count and columns.",
            new JsonObject()),
        Tool("sinew_table", "Show the rows of a table bound in the session.",
            new JsonObject
            {
                ["name"] = Text("The name the table is bound to."),
                ["rows"] = new JsonObject { ["type"] = "integer", ["description"] = "How many rows to show from the top, 20 by default, at most 500.", ["minimum"] = 1, ["maximum"] = 500 },
            }, "name"),
        Tool("sinew_docs", "Read a page of the Sinew language reference. Without a page, lists the pages.",
            new JsonObject { ["page"] = Text("The page, such as language, verbs, readers, charts or functions.") }),
        Tool("sinew_reset", "Start a fresh session: forget every name bound so far.", new JsonObject()));

    private static JsonObject Text(string description) => new() { ["type"] = "string", ["description"] = description };

    private static JsonObject Tool(string name, string description, JsonObject properties, params string[] required)
    {
        var schema = new JsonObject { ["type"] = "object", ["properties"] = properties };
        if (required.Length > 0)
        {
            schema["required"] = new JsonArray([.. required.Select(r => (JsonNode)JsonValue.Create(r))]);
        }

        return new JsonObject { ["name"] = name, ["description"] = description, ["inputSchema"] = schema };
    }

    private JsonObject Call(JsonNode? parameters)
    {
        string name = parameters?["name"]?.GetValue<string>() ?? throw new ArgumentException("tools/call needs a tool name");
        var arguments = parameters["arguments"] as JsonObject ?? [];
        string? Argument(string key) => arguments[key]?.GetValue<string>();
        string Required(string key) => Argument(key) ?? throw new ArgumentException($"{name} needs '{key}'");
        return name switch
        {
            "sinew_run" => RunCode(Required("code")),
            "sinew_check" => CheckCode(Required("code")),
            "sinew_names" => Names(),
            "sinew_table" => Table(Required("name"), arguments["rows"]?.GetValue<int>() ?? 20),
            "sinew_docs" => Docs(Argument("page")),
            "sinew_reset" => Reset(),
            _ => throw new ArgumentException($"unknown tool {name}"),
        };
    }

    private JsonObject RunCode(string code)
    {
        _printed.GetStringBuilder().Clear();
        SinewResult result;
        try
        {
            result = _engine.Run(code, "<agent>");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return Result(isError: true, TextContent(_printed + "error: " + ex.Message));
        }

        var text = new StringBuilder(_printed.ToString());
        foreach (var warning in _engine.Warnings)
        {
            text.Append(warning.Formatted).Append('\n');
        }

        if (result.Error is { } error)
        {
            text.Append(error.Formatted);
            return Result(isError: true, TextContent(text.ToString()));
        }

        var content = new List<JsonObject>();
        if (result.Display is { } display)
        {
            text.Append(display);
        }

        if (result.AsTable() is null && result.Display is not null && TryRender(result, OutputFormat.Png) is { } png)
        {
            content.Add(new JsonObject { ["type"] = "image", ["data"] = Convert.ToBase64String(png), ["mimeType"] = "image/png" });
        }

        string body = text.ToString().TrimEnd('\n');
        content.Insert(0, TextContent(body.Length == 0 ? "(done, nothing printed)" : body));
        return Result(isError: false, [.. content]);
    }

    private byte[]? TryRender(SinewResult result, OutputFormat format)
    {
        try
        {
            return _engine.Render(result, format);
        }
        catch (InvalidOperationException)
        {
            return null; // the value has no picture: text, numbers, reports
        }
    }

    private JsonObject CheckCode(string code)
    {
        var error = _engine.CheckCode(code, "<agent>");
        var text = new StringBuilder();
        foreach (var warning in _engine.Warnings)
        {
            text.Append(warning.Formatted).Append('\n');
        }

        if (error is not null)
        {
            text.Append(error.Formatted);
            return Result(isError: true, TextContent(text.ToString()));
        }

        return Result(isError: false, TextContent(text.Length == 0 ? "ok: no problems found" : "ok, with warnings:\n" + text));
    }

    private JsonObject Names()
    {
        var bindings = _engine.Bindings;
        if (bindings.Count == 0)
        {
            return Result(isError: false, TextContent("No names are bound yet."));
        }

        var text = new StringBuilder();
        foreach (var binding in bindings)
        {
            text.Append(binding.Name).Append(": ").Append(binding.Type);
            if (binding.Unit is { } unit)
            {
                text.Append(" (").Append(unit).Append(')');
            }

            if (binding.Columns is { } columns)
            {
                if (binding.Rows is { } rows)
                {
                    text.Append(", ").Append(rows.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append(rows == 1 ? " row" : " rows");
                }

                text.Append(", columns ").Append(string.Join(", ", columns.Select(c => $"{c.Name} {c.Type}")));
            }
            else
            {
                text.Append(" = ").Append(binding.Preview);
            }

            text.Append('\n');
        }

        return Result(isError: false, TextContent(text.ToString().TrimEnd('\n')));
    }

    private JsonObject Table(string name, int rows)
    {
        if (!Identifier().IsMatch(name))
        {
            return Result(isError: true, TextContent($"'{name}' is not a name"));
        }

        if (!_engine.Bindings.Any(b => b.Name == name && b.Columns is not null))
        {
            return Result(isError: true, TextContent($"no table is bound to '{name}'; sinew_names lists what is"));
        }

        rows = Math.Clamp(rows, 1, 500);
        return RunCode($"show {name} | head {rows.ToString(System.Globalization.CultureInfo.InvariantCulture)} as table");
    }

    private static JsonObject Docs(string? page)
    {
        var pages = DocPages();
        if (string.IsNullOrWhiteSpace(page))
        {
            return Result(isError: false, TextContent("Pages of the Sinew reference (pass one as page):\n" + string.Join("\n", pages.Keys.Order(StringComparer.Ordinal))));
        }

        string key = page.Trim().ToLowerInvariant().Replace(".md", "", StringComparison.Ordinal);
        if (!pages.TryGetValue(key, out string? resource))
        {
            return Result(isError: true, TextContent($"no page '{page}'; the pages are: {string.Join(", ", pages.Keys.Order(StringComparer.Ordinal))}"));
        }

        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource)!;
        using var reader = new StreamReader(stream);
        string text = reader.ReadToEnd();
        if (text.Length > MaxText)
        {
            text = text[..MaxText] + "\n… (the page goes on; it is cut here)";
        }

        return Result(isError: false, TextContent(text));
    }

    /// <summary>The reference pages built into sinew, by name (language, verbs, …) to their resource names.</summary>
    internal static Dictionary<string, string> DocPages()
        => Assembly.GetExecutingAssembly().GetManifestResourceNames()
            .Where(n => n.StartsWith("docs/", StringComparison.Ordinal) && n.EndsWith(".md", StringComparison.Ordinal))
            .ToDictionary(n => n["docs/".Length..^".md".Length], n => n, StringComparer.Ordinal);

    private JsonObject Reset()
    {
        _engine.Dispose();
        _engine = NewEngine();
        return Result(isError: false, TextContent("Started a fresh session."));
    }

    private SinewEngine NewEngine() => SinewEngine.Create(new SinewOptions
    {
        BaseDirectory = _baseDirectory,
        Output = _printed,
        Notes = _printed,
        AllowRebinding = true,
        TerminalWidth = 120,
    });

    private static JsonObject TextContent(string text)
        => new() { ["type"] = "text", ["text"] = text.Length > MaxText ? text[..MaxText] + "\n… (cut)" : text };

    private static JsonObject Result(bool isError, params JsonObject[] content)
        => new() { ["content"] = new JsonArray([.. content]), ["isError"] = isError };

    private static JsonObject Error(JsonNode? id, int code, string message) => new()
    {
        ["jsonrpc"] = "2.0",
        ["id"] = id?.DeepClone(),
        ["error"] = new JsonObject { ["code"] = code, ["message"] = message },
    };

    // Text such as table borders and units stays readable in the stream instead of becoming \u escapes.
    private static readonly System.Text.Json.JsonSerializerOptions JsonOptions = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private void Write(JsonObject message) => _output.WriteLine(message.ToJsonString(JsonOptions));

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*$")]
    private static partial Regex Identifier();

    public void Dispose() => _engine.Dispose();
}
