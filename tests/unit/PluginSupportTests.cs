using BarPos.Sinew.Runtime;
using BarPos.Sinew.Sdk;
using Sinew.Engine;
using Sinew.Render;
using Sinew.Syntax;

namespace Sinew.Tests.Unit;

/// <summary>Core support the plugin threads asked for: front matter options, a value's own html, and the show hook.</summary>
public sealed class PluginSupportTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sinew-ps-" + Guid.NewGuid().ToString("N"));
    private readonly Interpreter _interpreter;
    private readonly StringWriter _output = new();

    public PluginSupportTests()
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
    public void Front_matter_keeps_every_key_with_its_value()
    {
        var notebook = Notebook.Parse("""
            ---
            title: "Q4 review"
            author: Finance team
            template: report
            toc: true
            columns: 2
            date: 2026-12-23
            keywords: [sales, "north, south"]
            bibliography:
              - refs.bib
              - more.bib
            ---
            Text.
            """);
        Assert.Equal("Q4 review", notebook.Title);
        var keys = notebook.FrontMatter.ToDictionary(f => f.Key, f => f.Value);
        Assert.DoesNotContain("title", keys.Keys);
        Assert.Equal("Finance team", keys["author"]);
        Assert.Equal("report", keys["template"]);
        Assert.Equal(true, keys["toc"]);
        Assert.Equal(2m, keys["columns"]);
        Assert.Equal(new DateOnly(2026, 12, 23), keys["date"]);
        Assert.Equal(["sales", "north, south"], Assert.IsAssignableFrom<IEnumerable<object?>>(keys["keywords"]));
        Assert.Equal(["refs.bib", "more.bib"], Assert.IsAssignableFrom<IEnumerable<object?>>(keys["bibliography"]));
    }

    [Fact]
    public void A_plugin_value_keeps_its_own_html_when_another_plugin_writes_html()
    {
        var writer = new HtmlWriterPlugin();
        Load(new BoxPlugin(), "boxes");
        Load(writer, "pages");
        Run("boxes.box(\"hi\") | save \"out/box.html\"\n\"plain\" | save \"out/text.html\"");
        Assert.Contains("<b>hi</b>", File.ReadAllText(Path.Combine(_dir, "out", "box.html")), StringComparison.Ordinal);
        Assert.Equal("plain", writer.Written); // other values still go to the plugin that writes html
    }

    [Fact]
    public void The_show_hook_gets_each_shown_value_and_its_pictures()
    {
        var shown = new List<ShownValue>();
        ((Pictures)_interpreter.Pictures!).Shown = shown.Add;
        File.WriteAllText(Path.Combine(_dir, "t.csv"), "region,total\nNorth,12\nSouth,7\n");
        Load(new BoxPlugin(), "boxes");
        Run("""
            t = read csv "t.csv"
            show t
            show t as table
            show boxes.box("hi")
            show 5
            """);
        Assert.Equal(["chart", "table", "boxed", "text"], shown.Select(s => s.Kind));
        Assert.Equal("t", shown[0].Label);
        Assert.Contains("<svg", System.Text.Encoding.UTF8.GetString(shown[0].Render("svg")!), StringComparison.Ordinal);
        Assert.Equal([0x89, (byte)'P', (byte)'N', (byte)'G'], shown[0].Render("png")![..4]);
        Assert.Contains("<b>hi</b>", System.Text.Encoding.UTF8.GetString(shown[2].Render("html")!), StringComparison.Ordinal);
        Assert.Null(shown[2].Render("png"));
        Assert.Null(shown[3].Render("svg"));
    }

    [Fact]
    public void Tables_from_plugins_keep_list_and_record_cells()
    {
        Load(new BoxPlugin(), "boxes");
        Run("t = boxes.nested()\nprint(t.points)\nprint(t.info)");
        string printed = _output.ToString();
        Assert.DoesNotContain("System.Collections", printed, StringComparison.Ordinal);
        Assert.Contains("[1, 2, 3]", printed, StringComparison.Ordinal);
        Assert.Contains("a: 1", printed, StringComparison.Ordinal);
    }

    [Fact]
    public void Icons_written_by_plugins_become_part_of_the_xlsx_number_format()
    {
        var table = new DocTable(
            [new DocColumn("change", "Change", "number"), new DocColumn("rating", "Rating", "number")],
            [new DocRow([new DocCell(0.12m, "▲ 12%"), new DocCell(3m, "★★★☆☆")])]);
        byte[] xlsx = StyledXlsx.Write(table, "Sheet");
        using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(xlsx));
        using var reader = new StreamReader(zip.GetEntry("xl/styles.xml")!.Open());
        string styles = reader.ReadToEnd();
        Assert.Contains("formatCode=\"&quot;▲ &quot;0%\"", styles, StringComparison.Ordinal);
        Assert.Contains("formatCode=\"&quot;★★★☆☆&quot;\"", styles, StringComparison.Ordinal);
        using var sheetReader = new StreamReader(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open());
        Assert.Contains("<v>0.12</v>", sheetReader.ReadToEnd(), StringComparison.Ordinal);
    }

    private sealed class BoxPlugin : ISinewPlugin
    {
        public string Name => "boxes";

        public void Register(IPluginRegistry registry)
        {
            registry.AddFunction(new PluginFunction("box", ["text"], a => new SinewObject("boxed", a[0])));
            registry.AddFunction(new PluginFunction("nested", [], _ => new SinewTable(
                [new SinewColumn("points", "list"), new SinewColumn("info", "record")],
                [[new List<object?> { 1m, 2m, 3m }, new Dictionary<string, object?> { ["a"] = 1m }]])));
            registry.AddPresenter(new BoxPresenter());
        }
    }

    private sealed class BoxPresenter : IPresenter
    {
        public string Kind => "boxed";

        public IReadOnlyList<string> Formats => ["terminal", "html"];

        public object? Present(SinewObject value, string format, IReadOnlyDictionary<string, object?> options)
            => format == "html" ? $"<b>{value.Data}</b>" : $"[{value.Data}]";
    }

    private sealed class HtmlWriterPlugin : ISinewPlugin, IRenderer
    {
        public string? Written { get; private set; }

        public string Name => "pages";

        public string Extension => "html";

        public void Register(IPluginRegistry registry) => registry.AddRenderer(this);

        public void Render(object? value, string path, IReadOnlyDictionary<string, object?> options)
        {
            Written = value as string;
            File.WriteAllText(path, "written");
        }
    }
}
