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
