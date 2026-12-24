using System.Text;
using BarPos.Sinew.Runtime;
using BarPos.Sinew.Sdk;
using Sinew.Engine;
using Sinew.Render;
using Sinew.Syntax;

namespace Sinew.Tests.Unit;

/// <summary>Plugin contract 3: documents, pictures, plugin values with presenters, units and save options.</summary>
public sealed class PluginContract3Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sinew-c3-" + Guid.NewGuid().ToString("N"));
    private readonly Interpreter _interpreter;
    private readonly StringWriter _output = new();
    private readonly FakePlugin _plugin = new();

    public PluginContract3Tests()
    {
        Directory.CreateDirectory(_dir);
        _interpreter = new Interpreter(_output);
        _interpreter.Tables.BaseDirectory = _dir;
        _interpreter.Tables.Notes = TextWriter.Null;
        _interpreter.Pictures = new Pictures(_interpreter) { Width = 80 };
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private void Load(ISinewPlugin plugin, string name)
    {
        var span = new TextSpan(new SourceText("use", "test"), 0, 1);
        _interpreter.Globals.Define(name, PluginModule.Load(_interpreter, PluginProcess.InProcess(plugin, name), name, span));
    }

    private void Run(string code) => _interpreter.Execute(Parser.ParseProgram(code));

    [Fact]
    public void Describe_reports_contract_3_for_presenters_and_the_sdk_it_understands()
    {
        var output = new StringWriter();
        PluginHost.Serve(_plugin, new StringReader("{\"id\":1,\"method\":\"describe\"}\n"), output);
        var result = System.Text.Json.Nodes.JsonNode.Parse(output.ToString())!["result"]!;
        Assert.Equal(3, (int)result["contract"]!);
        Assert.Equal(SdkInfo.ContractVersion, (int)result["sdk"]!);
        Assert.Equal("boxed", (string?)result["presenters"]![0]!["kind"]);
    }

    [Fact]
    public void Plugin_values_are_shown_and_saved_through_their_presenter()
    {
        Load(_plugin, "fake");
        Run("b = fake.box(\"hello\")\nshow b\nb | save \"out/box.html\"\nb | save \"out/box.md\"");
        Assert.Contains("[hello]", _output.ToString(), StringComparison.Ordinal);
        Assert.Contains("<b>hello</b>", File.ReadAllText(Path.Combine(_dir, "out", "box.html")), StringComparison.Ordinal);
        Assert.Equal("**hello**", File.ReadAllText(Path.Combine(_dir, "out", "box.md")));

        // the value goes back to its plugin unchanged
        Run("print(fake.unbox(b))");
        Assert.Contains("hello", _output.ToString().ReplaceLineEndings("\n").Split('\n')[^2], StringComparison.Ordinal);
    }

    [Fact]
    public void A_value_without_a_format_says_which_formats_it_has()
    {
        Load(_plugin, "fake");
        var ex = Assert.Throws<SinewException>(() => Run("fake.box(\"x\") | save \"out/box.png\""));
        Assert.Contains("cannot be saved as .png", ex.Message, StringComparison.Ordinal);
        Assert.Contains("terminal, html, markdown, sdm", ex.Hint, StringComparison.Ordinal);
    }

    [Fact]
    public void Pictures_from_plugins_save_as_their_format_and_go_into_reports()
    {
        Load(_plugin, "fake");
        Run("""
            p = fake.picture()
            show p
            p | save "out/p.svg"
            r = report "With a picture" do
              show p
              show fake.box("inside")
            end
            r | save "out/r.html"
            """);
        Assert.Contains("<picture 20 × 10 svg: a square>", _output.ToString(), StringComparison.Ordinal);
        Assert.StartsWith("<svg", File.ReadAllText(Path.Combine(_dir, "out", "p.svg")), StringComparison.Ordinal);
        string html = File.ReadAllText(Path.Combine(_dir, "out", "r.html"));
        Assert.Contains("<rect", html, StringComparison.Ordinal);
        Assert.Contains("<b>inside</b>", html, StringComparison.Ordinal);
        Assert.Throws<SinewException>(() => Run("p | save \"out/p.png\""));
    }

    [Fact]
    public void Reports_reach_renderers_as_documents_with_save_options()
    {
        Load(_plugin, "fake");
        File.WriteAllText(Path.Combine(_dir, "t.csv"), "region,total\nNorth,12.50\nSouth,7\n");
        Run("""
            unit zl = currency "PLN"
            t = read csv "t.csv" as { total: zl dec(2) }
            r = report "Quarter" do
              text "First paragraph.\n\nSecond paragraph."
              section "Totals" do
                show t as table
                show fake.box("boxed")
              end
            end
            r | save "out/q.fake" with { paper: "A4" }
            """);
        var (value, options) = _plugin.Rendered!.Value;
        var document = Assert.IsType<SinewDocument>(value);
        Assert.Equal("Quarter", document.Title);
        Assert.Equal("A4", options["paper"]);
        Assert.Equal(2, document.Blocks.OfType<DocParagraph>().Count());
        var section = Assert.IsType<DocSection>(document.Blocks[^1]);
        var table = Assert.IsType<DocTable>(section.Blocks[0]);
        Assert.Equal("zl", table.Columns[1].Unit);
        Assert.Equal("right", table.Columns[1].Align);
        Assert.Equal(12.50m, table.Rows[0].Cells[1].Value);
        // a plugin value in a report reaches the renderer as its plugin presents it for documents
        Assert.Equal(new DocText("boxed"), Assert.IsType<DocParagraph>(section.Blocks[1]).Inlines.Single() is DocStrong strong ? strong.Inlines.Single() : null);
    }

    [Fact]
    public void Reports_are_written_as_html_and_markdown_from_the_document_model()
    {
        Load(_plugin, "fake");
        File.WriteAllText(Path.Combine(_dir, "t.csv"), "region,total\nNorth,12.50\nSouth,7\n");
        Run("""
            t = read csv "t.csv"
            r = report "Quarter" do
              text "First paragraph.\n\nSecond paragraph."
              show sum(t.total)
              section "Totals" do
                show t as table
                show chart(t, x: region, y: total) + bars()
                show fake.box("boxed")
              end
            end
            r | save "out/q.html"
            r | save "out/q.md"
            """);
        string html = File.ReadAllText(Path.Combine(_dir, "out", "q.html"));
        Assert.Contains("<p>First paragraph.</p>\n<p>Second paragraph.</p>", html, StringComparison.Ordinal);
        Assert.Contains("<p class=\"big\">19.50</p>", html, StringComparison.Ordinal);
        Assert.Contains("<h2>Totals</h2>", html, StringComparison.Ordinal);
        Assert.Contains("<td class=\"n\">12.50</td>", html, StringComparison.Ordinal);
        Assert.Contains("<figure>\n<svg", html, StringComparison.Ordinal);
        Assert.Contains("<b>boxed</b>", html, StringComparison.Ordinal); // the plugin's own html, not its document blocks

        string md = File.ReadAllText(Path.Combine(_dir, "out", "q.md"));
        Assert.Contains("## Totals", md, StringComparison.Ordinal);
        Assert.Contains("| region | total |\n| --- | ---: |", md, StringComparison.Ordinal);
        Assert.Contains("![chart](q-1.svg)", md, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(_dir, "out", "q-1.svg")));
        Assert.Contains("**boxed**", md, StringComparison.Ordinal);
    }

    [Fact]
    public void Styled_document_tables_keep_spanners_styles_and_notes_in_html()
    {
        var table = new DocTable(
            [new DocColumn("a", "A", "text"), new DocColumn("b", "B", "number", Align: "right")],
            [new DocRow([new DocCell("x", "x", new DocCellStyle(Background: "#ffeeee", Bold: true)), new DocCell(1m, "1")]),
             new DocRow([new DocCell(null, "Total", Span: 2)], "total")],
            Title: "T",
            Spanners: [new DocSpanner("Both", 0, 1)],
            Notes: ["a note"]);
        var sb = new StringBuilder();
        DocumentHtml.Table(sb, table);
        string html = sb.ToString();
        Assert.Contains("<th colspan=\"2\" style=\"text-align:center\">Both</th>", html, StringComparison.Ordinal);
        Assert.Contains("style=\"background:#ffeeee;font-weight:600\"", html, StringComparison.Ordinal);
        Assert.Contains("<tr class=\"total\"><td colspan=\"2\"", html, StringComparison.Ordinal);
        Assert.Contains("<p class=\"more\">a note</p>", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Numbers_with_units_reach_contract_3_plugins_as_quantities()
    {
        Load(_plugin, "fake");
        Run("unit zl = currency \"PLN\"\nprint(fake.describe(5 zl))\nprint(fake.describe(5))\nx = fake.money()\nprint(x + 1 zl)");
        var lines = _output.ToString().ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(["quantity 5 zl", "number 5", "3.5 zl"], lines);
    }

    [Fact]
    public void Older_plugins_still_get_text_for_charts_and_no_units()
    {
        var span = new TextSpan(new SourceText("use", "test"), 0, 1);
        var process = PluginProcess.InProcess(new OldPlugin(), "old");
        _interpreter.Globals.Define("old", PluginModule.Load(_interpreter, process, "old", span));
        process.Understands = 1; // as a plugin built before contract 3 reports
        Run("unit zl = currency \"PLN\"\nprint(old.describe(5 zl))");
        Assert.Equal("number 5", _output.ToString().Trim());
    }

    [Fact]
    public void Sinews_own_formats_refuse_options()
    {
        File.WriteAllText(Path.Combine(_dir, "t.csv"), "a\n1\n");
        Run("t = read csv \"t.csv\"");
        var ex = Assert.Throws<SinewException>(() => Run("t | save \"out/t.csv\" with { sep: \";\" }"));
        Assert.Contains("take no options", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Documents_round_trip_through_json()
    {
        var document = new SinewDocument("T",
        [
            new DocSection("S", [new DocParagraph([new DocText("a "), new DocStrong([new DocText("b")]), new DocRef("fig:x"), new DocInlineMath("x^2")])], "sec:s"),
            new DocTable([new DocColumn("n", "N", "number", "zl", 2, "right")], [new DocRow([new DocCell(1.5m, "1.50 zl", new DocCellStyle(Bold: true, Bar: 0.5))], "total")],
                Title: "Totals", Spanners: [new DocSpanner("All", 0, 0)], Notes: ["note"]),
            new DocFigure(new DocImage(SinewPicture.FromSvg("<svg/>", 1, 2, "alt")), [new DocText("cap")], "fig:x"),
            new DocList(true, [[new DocParagraph("one")], [new DocCode("sinew", "x = 1")]]),
            new DocMath("sum_(i=1)^n i", "eq:sum"),
            new DocPageBreak(),
            new DocContents(),
            new DocMarkdown("# hi"),
            new DocRaw("html", "<hr>"),
        ]);
        var back = Assert.IsType<SinewDocument>(PluginProtocol.FromJson(PluginProtocol.ToJson(document)));
        Assert.Equal(DocumentJson.ToJson(document).ToJsonString(), DocumentJson.ToJson(back).ToJsonString());
        var table = Assert.IsType<DocTable>(back.Blocks[1]);
        Assert.Equal(new DocCellStyle(Bold: true, Bar: 0.5), table.Rows[0].Cells[0].Style);
        Assert.Equal("total", table.Rows[0].Kind);
    }

    private sealed class FakePlugin : ISinewPlugin
    {
        public (object? Value, IReadOnlyDictionary<string, object?> Options)? Rendered { get; private set; }

        public string Name => "fake";

        public void Register(IPluginRegistry registry)
        {
            registry.AddFunction(new PluginFunction("box", ["text"], a => new SinewObject("boxed", new Dictionary<string, object?> { ["text"] = a[0] })));
            registry.AddFunction(new PluginFunction("unbox", ["box"], a => ((IReadOnlyDictionary<string, object?>)((SinewObject)a[0]!).Data!)["text"]));
            registry.AddFunction(new PluginFunction("picture", [], _ =>
                SinewPicture.FromSvg("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"20\" height=\"10\"><rect width=\"20\" height=\"10\"/></svg>", 20, 10, "a square")));
            registry.AddFunction(new PluginFunction("describe", ["x"], a => a[0] switch
            {
                SinewQuantity q => $"quantity {q.Value} {q.Unit}",
                decimal d => $"number {d}",
                var other => other?.GetType().Name,
            }));
            registry.AddFunction(new PluginFunction("money", [], _ => new SinewQuantity(2.5m, "zl")));
            registry.AddPresenter(new BoxPresenter());
            registry.AddRenderer(new Recorder(this));
        }

        private sealed class Recorder(FakePlugin owner) : IRenderer
        {
            public string Extension => "fake";

            public void Render(object? value, string path, IReadOnlyDictionary<string, object?> options) => owner.Rendered = (value, options);
        }
    }

    private sealed class BoxPresenter : IPresenter
    {
        public string Kind => "boxed";

        public IReadOnlyList<string> Formats => ["terminal", "html", "markdown", "sdm"];

        public object? Present(SinewObject value, string format, IReadOnlyDictionary<string, object?> options)
        {
            string text = (string)((IReadOnlyDictionary<string, object?>)value.Data!)["text"]!;
            return format switch
            {
                "terminal" => $"[{text}]",
                "html" => $"<b>{text}</b>",
                "markdown" => $"**{text}**",
                _ => new DocParagraph([new DocStrong([new DocText(text)])]),
            };
        }
    }

    /// <summary>A plugin that only has a function, standing in for one built before contract 3.</summary>
    private sealed class OldPlugin : ISinewPlugin
    {
        public string Name => "old";

        public void Register(IPluginRegistry registry)
            => registry.AddFunction(new PluginFunction("describe", ["x"], a => a[0] is decimal d ? $"number {d}" : a[0]?.GetType().Name));
    }
}
