using System.Text.Json.Nodes;
using Sinew.Cli.Mcp;

namespace Sinew.Tests.Unit;

/// <summary>PLANNED.md 30: sinew mcp.</summary>
public sealed class McpServerTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("sinew-mcp-").FullName;
    private readonly McpServer _server;
    private int _id;

    public McpServerTests()
    {
        File.WriteAllText(Path.Combine(_folder, "sales.csv"), "region,amount\nNorth,10\nSouth,20\nNorth,5\n");
        _server = new McpServer(TextReader.Null, TextWriter.Null, _folder);
    }

    public void Dispose()
    {
        _server.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    private JsonObject Send(string method, JsonObject? parameters = null)
    {
        var message = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = ++_id, ["method"] = method };
        if (parameters is not null)
        {
            message["params"] = parameters;
        }

        return _server.Answer(message)!;
    }

    private (bool IsError, JsonArray Content) Call(string tool, JsonObject? arguments = null)
    {
        var result = Send("tools/call", new JsonObject { ["name"] = tool, ["arguments"] = arguments ?? [] })["result"]!;
        return (result["isError"]!.GetValue<bool>(), result["content"]!.AsArray());
    }

    private static string Text(JsonArray content) => content[0]!["text"]!.GetValue<string>();

    [Fact]
    public void Initialize_answers_with_the_clients_version_and_tools()
    {
        var result = Send("initialize", new JsonObject { ["protocolVersion"] = "2025-06-18" })["result"]!;
        Assert.Equal("2025-06-18", result["protocolVersion"]!.GetValue<string>());
        Assert.NotNull(result["capabilities"]!["tools"]);
        Assert.Equal("sinew", result["serverInfo"]!["name"]!.GetValue<string>());

        var unknown = Send("initialize", new JsonObject { ["protocolVersion"] = "1999-01-01" })["result"]!;
        Assert.Equal(McpServer.ProtocolVersions[0], unknown["protocolVersion"]!.GetValue<string>());
    }

    [Fact]
    public void Tools_are_listed_with_schemas()
    {
        var tools = Send("tools/list")["result"]!["tools"]!.AsArray();
        Assert.Equal(["sinew_run", "sinew_check", "sinew_names", "sinew_table", "sinew_docs", "sinew_reset"], tools.Select(t => t!["name"]!.GetValue<string>()));
        Assert.All(tools, t => Assert.Equal("object", t!["inputSchema"]!["type"]!.GetValue<string>()));
    }

    [Fact]
    public void Notifications_get_no_answer_and_unknown_methods_an_error()
    {
        Assert.Null(_server.Answer(new JsonObject { ["jsonrpc"] = "2.0", ["method"] = "notifications/initialized" }));
        Assert.Equal(-32601, Send("nope/nothing")["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public void Runs_keep_names_between_calls()
    {
        var (isError, content) = Call("sinew_run", new JsonObject { ["code"] = "sales = read csv \"sales.csv\"\nprint(\"read\")" });
        Assert.False(isError, Text(content));
        Assert.Contains("read", Text(content), StringComparison.Ordinal);

        (isError, content) = Call("sinew_run", new JsonObject { ["code"] = "sales | where region == \"North\" | count" });
        Assert.False(isError, Text(content));
        Assert.EndsWith("2", Text(content), StringComparison.Ordinal);
    }

    [Fact]
    public void Errors_come_back_as_tool_errors()
    {
        var (isError, content) = Call("sinew_run", new JsonObject { ["code"] = "nope + 1" });
        Assert.True(isError);
        Assert.Contains("unknown name 'nope'", Text(content), StringComparison.Ordinal);
    }

    [Fact]
    public void Charts_come_back_as_png_images()
    {
        var (isError, content) = Call("sinew_run", new JsonObject { ["code"] = "chart(read csv \"sales.csv\", x: region, y: amount) + bars()" });
        Assert.False(isError, Text(content));
        var image = Assert.Single(content, c => c!["type"]!.GetValue<string>() == "image")!;
        Assert.Equal("image/png", image["mimeType"]!.GetValue<string>());
        byte[] png = Convert.FromBase64String(image["data"]!.GetValue<string>());
        Assert.Equal((byte)'P', png[1]);
    }

    [Fact]
    public void Check_uses_the_sessions_names()
    {
        Assert.True(Call("sinew_check", new JsonObject { ["code"] = "total = sum(sales.amount)" }).IsError);
        Call("sinew_run", new JsonObject { ["code"] = "sales = read csv \"sales.csv\"" });
        var (isError, content) = Call("sinew_check", new JsonObject { ["code"] = "total = sum(sales.amount)" });
        Assert.False(isError, Text(content));
    }

    [Fact]
    public void Names_and_table_rows_are_shown()
    {
        Call("sinew_run", new JsonObject { ["code"] = "sales = read csv \"sales.csv\"\nlimit = 12" });
        string names = Text(Call("sinew_names").Content);
        Assert.StartsWith("limit: number = 12\nsales: table", names, StringComparison.Ordinal);
        Assert.Contains("columns region text, amount number", names, StringComparison.Ordinal);
        Assert.Contains("limit: number = 12", names, StringComparison.Ordinal);

        var (isError, content) = Call("sinew_table", new JsonObject { ["name"] = "sales", ["rows"] = 2 });
        Assert.False(isError, Text(content));
        Assert.Contains("South", Text(content), StringComparison.Ordinal);
        Assert.DoesNotContain("North,5", Text(content), StringComparison.Ordinal);
        Assert.True(Call("sinew_table", new JsonObject { ["name"] = "limit" }).IsError);
    }

    [Fact]
    public void Reset_forgets_names()
    {
        Call("sinew_run", new JsonObject { ["code"] = "x = 1" });
        Call("sinew_reset");
        Assert.True(Call("sinew_run", new JsonObject { ["code"] = "x" }).IsError);
    }

    [Fact]
    public void The_reference_is_built_in()
    {
        string pages = Text(Call("sinew_docs").Content);
        Assert.Contains("verbs", pages, StringComparison.Ordinal);
        Assert.Contains("language", pages, StringComparison.Ordinal);
        Assert.Contains("# Table verbs", Text(Call("sinew_docs", new JsonObject { ["page"] = "verbs" }).Content), StringComparison.Ordinal);
        Assert.True(Call("sinew_docs", new JsonObject { ["page"] = "nothing" }).IsError);
    }

    [Fact]
    public void Serve_reads_one_message_per_line()
    {
        var input = new StringReader("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\"}\n\nnot json\n");
        var output = new StringWriter();
        using var server = new McpServer(input, output, _folder);
        server.Serve();
        string[] lines = output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        Assert.Equal("{}", JsonNode.Parse(lines[0])!["result"]!.ToJsonString());
        Assert.Equal(-32700, JsonNode.Parse(lines[1])!["error"]!["code"]!.GetValue<int>());
    }
}
