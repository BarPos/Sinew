using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Sinew.Syntax;

namespace Sinew.Cli.Lsp;

/// <summary>
/// <c>sinew lsp</c>: a language server over standard input and output. It checks each open file as it
/// changes and reports errors and warnings, completes names, verbs and column names, shows the type of a
/// name on hover, and formats with <see cref="Formatter"/>.
/// </summary>
internal sealed class LanguageServer
{
    private readonly Stream _input;
    private readonly Stream _output;
    private readonly Dictionary<string, Document> _documents = new(StringComparer.Ordinal);
    private bool _shutdown;

    public LanguageServer(Stream input, Stream output)
    {
        _input = input;
        _output = output;
    }

    public static int Run(string[] args)
    {
        if (args.Any(a => a is "--help" or "-h"))
        {
            Console.WriteLine("""
                Usage: sinew lsp

                Runs the Sinew language server on standard input and output, for editors. It reports
                errors and warnings as you type, completes names and column names, and formats files.
                """);
            return 0;
        }

        // Editors talk to the server only through standard input and output.
        using var input = Console.OpenStandardInput();
        using var output = Console.OpenStandardOutput();
        return new LanguageServer(input, output).Serve();
    }

    /// <summary>Answers messages until the editor sends exit. Returns 0 after a shutdown request, else 1.</summary>
    public int Serve()
    {
        while (ReadMessage() is { } message)
        {
            string? method = message["method"]?.GetValue<string>();
            var id = message["id"];
            if (method == "exit")
            {
                return _shutdown ? 0 : 1;
            }

            JsonNode? result;
            try
            {
                result = Handle(method, message["params"]);
            }
            catch (Exception ex) when (id is not null)
            {
                WriteMessage(new JsonObject
                {
                    ["jsonrpc"] = "2.0",
                    ["id"] = id.DeepClone(),
                    ["error"] = new JsonObject { ["code"] = ex is LspError lsp ? lsp.Code : -32603, ["message"] = ex.Message },
                });
                continue;
            }

            if (id is not null)
            {
                var response = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id.DeepClone() };
                if (result is null && method is not null && !Known(method))
                {
                    response["error"] = new JsonObject { ["code"] = -32601, ["message"] = $"unknown method {method}" };
                }
                else
                {
                    response["result"] = result;
                }

                WriteMessage(response);
            }
        }

        return _shutdown ? 0 : 1;
    }

    private static bool Known(string method) => method is "initialize" or "shutdown" or "textDocument/completion" or "textDocument/formatting" or "textDocument/hover"
        or "textDocument/references" or "textDocument/documentHighlight" or "textDocument/definition" or "textDocument/prepareRename" or "textDocument/rename";

    private JsonNode? Handle(string? method, JsonNode? parameters)
    {
        switch (method)
        {
            case "initialize":
                return new JsonObject
                {
                    ["capabilities"] = new JsonObject
                    {
                        ["textDocumentSync"] = new JsonObject { ["openClose"] = true, ["change"] = 1, ["save"] = true },
                        ["completionProvider"] = new JsonObject { ["triggerCharacters"] = new JsonArray("|", ".") },
                        ["documentFormattingProvider"] = true,
                        ["hoverProvider"] = true,
                        ["referencesProvider"] = true,
                        ["documentHighlightProvider"] = true,
                        ["definitionProvider"] = true,
                        ["renameProvider"] = new JsonObject { ["prepareProvider"] = true },
                    },
                    ["serverInfo"] = new JsonObject { ["name"] = "sinew", ["version"] = BarPos.Sinew.Runtime.SinewEngine.Version },
                };
            case "shutdown":
                _shutdown = true;
                return null;
            case "textDocument/didOpen":
            {
                var item = parameters!["textDocument"]!;
                Update(item["uri"]!.GetValue<string>(), item["text"]!.GetValue<string>());
                return null;
            }

            case "textDocument/didChange":
            {
                string uri = parameters!["textDocument"]!["uri"]!.GetValue<string>();
                if (parameters["contentChanges"] is JsonArray { Count: > 0 } changes && changes[^1]?["text"] is { } text)
                {
                    Update(uri, text.GetValue<string>());
                }

                return null;
            }

            case "textDocument/didSave":
            {
                string uri = parameters!["textDocument"]!["uri"]!.GetValue<string>();
                if (_documents.TryGetValue(uri, out var document))
                {
                    Update(uri, parameters["text"]?.GetValue<string>() ?? document.Text);
                }

                return null;
            }

            case "textDocument/didClose":
            {
                string uri = parameters!["textDocument"]!["uri"]!.GetValue<string>();
                _documents.Remove(uri);
                Publish(uri, []);
                return null;
            }

            case "textDocument/completion":
            {
                var (document, offset) = At(parameters!);
                return document is null ? new JsonArray() : Completion(document, offset);
            }

            case "textDocument/hover":
            {
                var (document, offset) = At(parameters!);
                return document is null ? null : Hover(document, offset);
            }

            case "textDocument/references":
            {
                var (document, offset) = At(parameters!);
                bool declaration = parameters!["context"]?["includeDeclaration"]?.GetValue<bool>() ?? true;
                return document?.SymbolAt(offset) is { } symbol
                    ? Locations(document, symbol.Places.Where(p => declaration || !p.IsDefinition))
                    : new JsonArray();
            }

            case "textDocument/documentHighlight":
            {
                var (document, offset) = At(parameters!);
                var list = new JsonArray();
                if (document?.SymbolAt(offset) is { } symbol)
                {
                    foreach (var place in symbol.Places.OrderBy(p => p.Start))
                    {
                        // 3 = write (where it is bound), 2 = read
                        list.Add((JsonNode)new JsonObject { ["range"] = RangeOf(document, place.Start, place.Length), ["kind"] = place.IsDefinition ? 3 : 2 });
                    }
                }

                return list;
            }

            case "textDocument/definition":
            {
                var (document, offset) = At(parameters!);
                if (document?.SymbolAt(offset) is not { } symbol)
                {
                    return null;
                }

                // The binding in force at the cursor: the last one before it, else the first.
                var definitions = symbol.Places.Where(p => p.IsDefinition).OrderBy(p => p.Start).ToList();
                var place = definitions.LastOrDefault(p => p.Start <= offset);
                if (place == default)
                {
                    place = definitions.FirstOrDefault();
                }

                return place == default ? null : Locations(document, [place]);
            }

            case "textDocument/prepareRename":
            {
                var (document, offset) = At(parameters!);
                if (document?.SymbolAt(offset) is not { } symbol)
                {
                    throw new LspError(-32602, "Only names this file binds can be renamed: variables, functions, parameters and arguments.");
                }

                var place = symbol.Places.First(p => p.Start <= offset && offset <= p.Start + p.Length);
                return new JsonObject { ["range"] = RangeOf(document, place.Start, place.Length), ["placeholder"] = symbol.Name };
            }

            case "textDocument/rename":
            {
                var (document, offset) = At(parameters!);
                string newName = parameters!["newName"]?.GetValue<string>()?.Trim() ?? "";
                if (document?.SymbolAt(offset) is not { } symbol)
                {
                    throw new LspError(-32602, "Only names this file binds can be renamed: variables, functions, parameters and arguments.");
                }

                if (document.HasError)
                {
                    throw new LspError(-32603, "Fix the error in this file first: names after it cannot be found yet.");
                }

                if (RenameProblem(newName) is { } problem)
                {
                    throw new LspError(-32602, problem);
                }

                var edits = new JsonArray();
                foreach (var place in symbol.Places.OrderBy(p => p.Start))
                {
                    edits.Add((JsonNode)new JsonObject { ["range"] = RangeOf(document, place.Start, place.Length), ["newText"] = newName });
                }

                return new JsonObject { ["changes"] = new JsonObject { [document.Uri] = edits } };
            }

            case "textDocument/formatting":
            {
                string uri = parameters!["textDocument"]!["uri"]!.GetValue<string>();
                return _documents.TryGetValue(uri, out var document) ? Format(document) : new JsonArray();
            }

            default:
                return null;
        }
    }

    private (Document? Document, int Offset) At(JsonNode parameters)
    {
        string uri = parameters["textDocument"]!["uri"]!.GetValue<string>();
        if (!_documents.TryGetValue(uri, out var document))
        {
            return (null, 0);
        }

        var position = parameters["position"]!;
        return (document, document.OffsetOf(position["line"]!.GetValue<int>(), position["character"]!.GetValue<int>()));
    }

    private void Update(string uri, string text)
    {
        var document = new Document(uri, text, _documents.TryGetValue(uri, out var previous) ? previous.LastGood : null);
        _documents[uri] = document;
        Publish(uri, document.Analyze());
    }

    private void Publish(string uri, IEnumerable<Diagnostic> diagnostics)
    {
        var list = new JsonArray();
        foreach (var d in diagnostics)
        {
            list.Add((JsonNode)new JsonObject
            {
                ["range"] = Range(d.StartLine, d.StartCharacter, d.EndLine, d.EndCharacter),
                ["severity"] = d.IsWarning ? 2 : 1,
                ["source"] = "sinew",
                ["message"] = d.Message,
            });
        }

        WriteMessage(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["method"] = "textDocument/publishDiagnostics",
            ["params"] = new JsonObject { ["uri"] = uri, ["diagnostics"] = list },
        });
    }

    private static JsonArray Completion(Document document, int offset)
    {
        var items = new JsonArray();
        foreach (var c in document.Complete(offset))
        {
            var item = new JsonObject { ["label"] = c.Label, ["kind"] = (int)c.Kind, ["sortText"] = $"{c.Rank}{c.Label}" };
            if (c.Detail is not null)
            {
                item["detail"] = c.Detail;
            }

            items.Add((JsonNode)item);
        }

        return items;
    }

    private static JsonObject? Hover(Document document, int offset)
        => document.Describe(offset) is { } text
            ? new JsonObject { ["contents"] = new JsonObject { ["kind"] = "markdown", ["value"] = $"```\n{text}\n```" } }
            : null;

    private static JsonArray Format(Document document)
    {
        if (Notebook.IsNotebookPath(document.Uri))
        {
            return []; // formatting a notebook would rewrite its Markdown too
        }

        string formatted;
        try
        {
            formatted = Formatter.Format(document.Text, document.Path ?? document.Uri);
        }
        catch (SinewException)
        {
            return [];
        }

        if (formatted == document.Text)
        {
            return [];
        }

        var (endLine, endCharacter) = document.PositionOf(document.Text.Length);
        return new JsonArray(new JsonObject { ["range"] = Range(0, 0, endLine, endCharacter), ["newText"] = formatted });
    }

    /// <summary>Why <paramref name="name"/> cannot be a Sinew name, or null when it can.</summary>
    internal static string? RenameProblem(string name)
    {
        if (name.Length == 0)
        {
            return "The new name is empty.";
        }

        if (!(char.IsLetter(name[0]) || name[0] == '_') || !name.All(c => char.IsLetterOrDigit(c) || c == '_'))
        {
            return $"'{name}' is not a name: use letters, digits and _, starting with a letter.";
        }

        return Keywords.All.Contains(name) ? $"'{name}' is a keyword." : null;
    }

    private static JsonArray Locations(Document document, IEnumerable<(int Start, int Length, bool IsDefinition)> places)
    {
        var list = new JsonArray();
        foreach (var place in places.OrderBy(p => p.Start))
        {
            list.Add((JsonNode)new JsonObject { ["uri"] = document.Uri, ["range"] = RangeOf(document, place.Start, place.Length) });
        }

        return list;
    }

    private static JsonObject RangeOf(Document document, int start, int length)
    {
        var (startLine, startCharacter) = document.PositionOf(start);
        var (endLine, endCharacter) = document.PositionOf(start + length);
        return Range(startLine, startCharacter, endLine, endCharacter);
    }

    private static JsonObject Range(int startLine, int startCharacter, int endLine, int endCharacter) => new()
    {
        ["start"] = new JsonObject { ["line"] = startLine, ["character"] = startCharacter },
        ["end"] = new JsonObject { ["line"] = endLine, ["character"] = endCharacter },
    };

    // ----- Messages: a Content-Length header, a blank line, then UTF-8 JSON -----

    private JsonNode? ReadMessage()
    {
        while (true)
        {
            int length = -1;
            while (ReadHeaderLine() is { } line)
            {
                if (line.Length == 0)
                {
                    break;
                }

                int colon = line.IndexOf(':', StringComparison.Ordinal);
                if (colon > 0 && line[..colon].Trim().Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
                {
                    length = int.Parse(line[(colon + 1)..].Trim(), System.Globalization.CultureInfo.InvariantCulture);
                }
            }

            if (length < 0)
            {
                return null; // end of input
            }

            byte[] body = new byte[length];
            _input.ReadExactly(body);
            try
            {
                return JsonNode.Parse(body);
            }
            catch (JsonException)
            {
                continue; // a message that is not JSON is skipped
            }
        }
    }

    private string? ReadHeaderLine()
    {
        var bytes = new List<byte>();
        while (true)
        {
            int b = _input.ReadByte();
            if (b < 0)
            {
                return bytes.Count == 0 ? null : Encoding.ASCII.GetString([.. bytes]);
            }

            if (b == '\n')
            {
                return Encoding.ASCII.GetString([.. bytes]).TrimEnd('\r');
            }

            bytes.Add((byte)b);
        }
    }

    private void WriteMessage(JsonObject message)
    {
        byte[] body = Encoding.UTF8.GetBytes(message.ToJsonString());
        byte[] header = Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n");
        _output.Write(header);
        _output.Write(body);
        _output.Flush();
    }
}

/// <summary>An error answer to a request, with the protocol's code.</summary>
internal sealed class LspError(int code, string message) : Exception(message)
{
    public int Code { get; } = code;
}
