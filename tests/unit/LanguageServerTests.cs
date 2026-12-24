using System.Text;
using System.Text.Json.Nodes;
using Sinew.Cli.Lsp;

namespace Sinew.Tests.Unit;

/// <summary>PLANNED.md 9: sinew lsp.</summary>
public sealed class LanguageServerTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("sinew-lsp-").FullName;

    public LanguageServerTests()
    {
        File.WriteAllText(Path.Combine(_folder, "sales.csv"), "region,amount,date\nNorth,10,2026-01-02\nSouth,20,2026-01-03\n");
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Uri => new Uri(Path.Combine(_folder, "report.snw")).AbsoluteUri;

    private Document Open(string text) => new(Uri, text);

    private static int End(string text, string marker) => text.IndexOf(marker, StringComparison.Ordinal) + marker.Length;

    [Fact]
    public void A_used_package_completes_its_members_and_imported_names()
    {
        string lib = Path.Combine(_folder, "libs", "shapes");
        Directory.CreateDirectory(Path.Combine(lib, "src"));
        File.WriteAllText(Path.Combine(lib, "sinew.toml"), "[package]\nname = \"shapes\"\nversion = \"1.0.0\"\n");
        File.WriteAllText(Path.Combine(lib, "src", "lib.snw"), "fn circle(r) = 3.14 * r * r\nfn square(side) = side * side\n");
        File.WriteAllText(Path.Combine(_folder, "sinew.toml"), "[project]\nname = \"lsp\"\nversion = \"0.1.0\"\n\n[dependencies]\nshapes = { path = \"libs/shapes\" }\n");

        string text = "use shapes\nx = shapes.";
        Assert.Equal(["circle", "square"], Open(text).Complete(text.Length).Select(i => i.Label).Order());
        text = "use shapes as sh\ny = sh.";
        Assert.Equal(["circle", "square"], Open(text).Complete(text.Length).Select(i => i.Label).Order());
        text = "use shapes (square)\nz = squ";
        Assert.Contains(Open(text).Complete(text.Length), i => i.Label == "square");
    }

    [Fact]
    public void A_type_error_is_reported_where_it_is()
    {
        var document = Open("x = 1\ny = 2 kg + 3 zl\n");
        var diagnostic = Assert.Single(document.Analyze());
        Assert.False(diagnostic.IsWarning);
        Assert.Equal(1, diagnostic.StartLine);
        Assert.Contains("kg", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_syntax_error_is_reported()
    {
        var diagnostic = Assert.Single(Open("fn f(x) do\n").Analyze());
        Assert.False(diagnostic.IsWarning);
    }

    [Fact]
    public void Warnings_are_reported_as_warnings()
    {
        var diagnostic = Assert.Single(Open("count = 3\nprint(count)\n").Analyze());
        Assert.True(diagnostic.IsWarning);
        Assert.Equal((0, 0, 0, 5), (diagnostic.StartLine, diagnostic.StartCharacter, diagnostic.EndLine, diagnostic.EndCharacter));
    }

    [Fact]
    public void A_clean_file_has_no_problems()
        => Assert.Empty(Open("sales = read csv \"sales.csv\"\nshow sales | where amount > 10\n").Analyze());

    [Fact]
    public void Column_names_are_completed_inside_a_verb()
    {
        const string text = "sales = read csv \"sales.csv\"\nbig = sales | where am";
        var document = Open(text);
        document.Analyze();
        var items = document.Complete(text.Length);
        Assert.Equal(["amount", "date", "region"], items.Where(i => i.Rank == 0).Select(i => i.Label).Order());
        Assert.Contains(items, i => i.Label == "sales");
    }

    [Fact]
    public void Columns_follow_the_table_through_the_pipeline()
    {
        const string text = "sales = read csv \"sales.csv\"\nby_region = sales\n  | group by region\n  | summarize total = sum(amount)\n  | sort ";
        var document = Open(text);
        var columns = document.Complete(text.Length).Where(i => i.Kind == CompletionKind.Field).Select(i => i.Label).Order();
        Assert.Equal(["region", "total"], columns);
    }

    [Fact]
    public void Show_as_offers_the_representations()
    {
        const string text = "x = 1\nshow x as ";
        var labels = Open(text).Complete(text.Length).Select(i => i.Label).ToList();
        Assert.Contains("bars", labels);
        Assert.Contains("histogram", labels);
        Assert.DoesNotContain("filter", labels);
    }

    [Fact]
    public void Verbs_are_offered_after_a_pipe()
    {
        const string text = "sales = read csv \"sales.csv\"\nshow sales | ";
        var items = Open(text).Complete(text.Length);
        Assert.Contains(items, i => i.Label == "where" && i.Rank == 0);
        Assert.Contains(items, i => i.Label == "summarize");
        Assert.DoesNotContain(items, i => i.Label == "sales");
        Assert.DoesNotContain(items, i => i.Kind == CompletionKind.Keyword);
    }

    [Fact]
    public void Columns_are_offered_after_a_dot()
    {
        const string text = "sales = read csv \"sales.csv\"\nx = sales.amount\nr = {a: 1, b: 2}\ny = r.a";
        var document = Open(text);
        Assert.Equal(["amount", "date", "region"], document.Complete(End(text, "x = sales.")).Select(i => i.Label).Order());
        Assert.Equal(["a", "b"], document.Complete(End(text, "y = r.")).Select(i => i.Label).Order());
    }

    [Fact]
    public void Nothing_is_offered_inside_text_or_comments()
    {
        const string text = "x = \"abc\"  # a comment\n";
        var document = Open(text);
        Assert.Empty(document.Complete(End(text, "\"ab")));
        Assert.Empty(document.Complete(End(text, "a comm")));
        Assert.NotEmpty(document.Complete(End(text, "x = \"abc\" ")));
    }

    [Fact]
    public void Hover_shows_types_and_columns()
    {
        const string text = "sales = read csv \"sales.csv\"\nbig = sales | where amount > 10\n";
        var document = Open(text);
        document.Analyze();
        Assert.Equal("sales: table\n  region\n  amount\n  date", document.Describe(1));
        Assert.Equal("column amount", document.Describe(End(text, "where am")));
    }

    [Fact]
    public void The_server_answers_over_the_protocol()
    {
        const string text = "x=1+2\ny = 2 kg + 3 zl\n";
        var output = Exchange(
            new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "initialize", ["params"] = new JsonObject() },
            new JsonObject { ["jsonrpc"] = "2.0", ["method"] = "initialized", ["params"] = new JsonObject() },
            new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["method"] = "textDocument/didOpen",
                ["params"] = new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = Uri, ["languageId"] = "sinew", ["version"] = 1, ["text"] = text } },
            },
            new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 2,
                ["method"] = "textDocument/formatting",
                ["params"] = new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = Uri }, ["options"] = new JsonObject() },
            },
            new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 3, ["method"] = "shutdown" },
            new JsonObject { ["jsonrpc"] = "2.0", ["method"] = "exit" });

        Assert.Equal(0, output.ExitCode);
        var initialize = output.Messages.Single(m => (int?)m["id"] == 1);
        Assert.True((bool)initialize["result"]!["capabilities"]!["documentFormattingProvider"]!);
        var diagnostics = output.Messages.Single(m => (string?)m["method"] == "textDocument/publishDiagnostics");
        Assert.Equal(1, (int)diagnostics["params"]!["diagnostics"]![0]!["range"]!["start"]!["line"]!);
        var edits = output.Messages.Single(m => (int?)m["id"] == 2)["result"]!.AsArray();
        Assert.Equal("x = 1 + 2\ny = 2 kg + 3 zl\n", (string)edits[0]!["newText"]!);
        Assert.Contains(output.Messages, m => (int?)m["id"] == 3);
    }

    private static List<string> Places(Document document, string text, int offset)
        => document.SymbolAt(offset)?.Places.OrderBy(p => p.Start).Select(p => $"{p.Start}:{text.Substring(p.Start, p.Length)}{(p.IsDefinition ? "=" : "")}").ToList() ?? [];

    [Fact]
    public void References_cover_bindings_uses_calls_and_text()
    {
        const string text = "total = 10\ntotal = total + 1\nfn double(x) = x * 2\nprint(\"{total}\")\ny = double(total)\nz = total | double\n";
        var document = Open(text);
        Assert.Empty(document.Analyze());

        Assert.Equal(["0:total=", "11:total=", "19:total", "58:total", "78:total", "89:total"], Places(document, text, 2));
        Assert.Equal(["32:double=", "71:double", "97:double"], Places(document, text, text.IndexOf("double(total)", StringComparison.Ordinal) + 1));
        Assert.Equal(["39:x=", "44:x"], Places(document, text, 44));
        Assert.Empty(Places(document, text, text.IndexOf("print", StringComparison.Ordinal)));
    }

    [Fact]
    public void Columns_and_shadowing_names_are_kept_apart()
    {
        const string text = "amount = 5\nsales = read csv \"sales.csv\"\nbig = sales | where amount > amount_limit\n";
        var document = Open(text.Replace("amount_limit", "$amount", StringComparison.Ordinal));
        string code = document.Text;
        Assert.Empty(document.Analyze());

        // In the verb, amount is the column; $amount is the variable.
        Assert.Equal(["0:amount=", $"{code.IndexOf("$amount", StringComparison.Ordinal) + 1}:amount"], Places(document, code, 1));
        Assert.Empty(Places(document, code, code.IndexOf("where amount", StringComparison.Ordinal) + 7));

        const string inner = "x = 1\nfn f(x) = x + 1\nprint(x)\n";
        var shadow = Open(inner);
        shadow.Analyze();
        Assert.Equal(["0:x=", "28:x"], Places(shadow, inner, 0));
        Assert.Equal(["11:x=", "16:x"], Places(shadow, inner, 16));
    }

    [Fact]
    public void Rename_checks_the_new_name()
    {
        Assert.Null(LanguageServer.RenameProblem("net_total"));
        Assert.NotNull(LanguageServer.RenameProblem("2x"));
        Assert.NotNull(LanguageServer.RenameProblem("a-b"));
        Assert.NotNull(LanguageServer.RenameProblem("where"));
    }

    [Fact]
    public void Rename_and_references_over_the_protocol()
    {
        const string text = "rate = 2\nprint(rate * 3)\n";
        JsonObject Request(int id, string method, JsonObject extra)
        {
            var parameters = new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = Uri }, ["position"] = new JsonObject { ["line"] = 1, ["character"] = 7 } };
            foreach (var (key, value) in extra)
            {
                parameters[key] = value?.DeepClone();
            }

            return new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method, ["params"] = parameters };
        }

        var output = Exchange(
            new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "initialize", ["params"] = new JsonObject() },
            new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["method"] = "textDocument/didOpen",
                ["params"] = new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = Uri, ["languageId"] = "sinew", ["version"] = 1, ["text"] = text } },
            },
            Request(2, "textDocument/references", new JsonObject { ["context"] = new JsonObject { ["includeDeclaration"] = true } }),
            Request(3, "textDocument/rename", new JsonObject { ["newName"] = "price" }),
            Request(4, "textDocument/rename", new JsonObject { ["newName"] = "not a name" }),
            Request(5, "textDocument/definition", new JsonObject()),
            new JsonObject { ["jsonrpc"] = "2.0", ["method"] = "exit" });

        var initialize = output.Messages.Single(m => (int?)m["id"] == 1);
        Assert.True((bool)initialize["result"]!["capabilities"]!["referencesProvider"]!);
        var references = output.Messages.Single(m => (int?)m["id"] == 2)["result"]!.AsArray();
        Assert.Equal([0, 1], references.Select(r => (int)r!["range"]!["start"]!["line"]!));
        var edits = output.Messages.Single(m => (int?)m["id"] == 3)["result"]!["changes"]![Uri]!.AsArray();
        Assert.Equal(2, edits.Count);
        Assert.All(edits, e => Assert.Equal("price", (string)e!["newText"]!));
        Assert.Equal(-32602, (int)output.Messages.Single(m => (int?)m["id"] == 4)["error"]!["code"]!);
        var definition = output.Messages.Single(m => (int?)m["id"] == 5)["result"]!.AsArray();
        Assert.Equal(0, (int)definition[0]!["range"]!["start"]!["line"]!);
    }

    private static (int ExitCode, List<JsonNode> Messages) Exchange(params JsonObject[] messages)
    {
        var input = new MemoryStream();
        foreach (var message in messages)
        {
            byte[] body = Encoding.UTF8.GetBytes(message.ToJsonString());
            input.Write(Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n"));
            input.Write(body);
        }

        input.Position = 0;
        var output = new MemoryStream();
        int exit = new LanguageServer(input, output).Serve();
        output.Position = 0;
        var read = new List<JsonNode>();
        string all = Encoding.UTF8.GetString(output.ToArray());
        int at = 0;
        while (at < all.Length)
        {
            int headerEnd = all.IndexOf("\r\n\r\n", at, StringComparison.Ordinal);
            int length = int.Parse(all[(at + "Content-Length: ".Length)..headerEnd], System.Globalization.CultureInfo.InvariantCulture);
            read.Add(JsonNode.Parse(all.Substring(headerEnd + 4, length))!);
            at = headerEnd + 4 + length;
        }

        return (exit, read);
    }
}
