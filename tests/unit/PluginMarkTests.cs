using BarPos.Sinew.Runtime;
using BarPos.Sinew.Sdk;
using Sinew.Engine;
using Sinew.Render;
using Sinew.Syntax;

namespace Sinew.Tests.Unit;

/// <summary>Plugin contract 3: chart marks that plugins add and Sinew draws.</summary>
public sealed class PluginMarkTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sinew-marks-" + Guid.NewGuid().ToString("N"));
    private readonly Interpreter _interpreter;
    private readonly StringWriter _output = new();
    private readonly MarksPlugin _plugin = new();

    public PluginMarkTests()
    {
        Directory.CreateDirectory(_dir);
        _interpreter = new Interpreter(_output);
        _interpreter.Tables.BaseDirectory = _dir;
        _interpreter.Tables.Notes = TextWriter.Null;
        _interpreter.Pictures = new Pictures(_interpreter) { Width = 80 };
        var span = new TextSpan(new SourceText("use", "test"), 0, 1);
        _interpreter.Globals.Define("marks", PluginModule.Load(_interpreter, PluginProcess.InProcess(_plugin, "marks"), "marks", span));
        File.WriteAllText(Path.Combine(_dir, "t.csv"), "region,sales,open\nNorth,1,2\nNorth,3,2\nNorth,9,2\nSouth,4,5\nSouth,6,5\nSouth,8,5\n");
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private void Run(string code) => _interpreter.Execute(Parser.ParseProgram(code));

    private string Svg(string name) => File.ReadAllText(Path.Combine(_dir, name));

    [Fact]
    public void Describe_lists_marks_and_reports_contract_3()
    {
        var output = new StringWriter();
        PluginHost.Serve(_plugin, new StringReader("{\"id\":1,\"method\":\"describe\"}\n"), output);
        var result = System.Text.Json.Nodes.JsonNode.Parse(output.ToString())!["result"]!;
        Assert.Equal(3, (int)result["contract"]!);
        Assert.Equal("spread", (string?)result["marks"]![0]!["name"]);
        Assert.Equal("color?", (string?)result["marks"]![0]!["channels"]![2]);
    }

    [Fact]
    public void A_plugin_mark_gets_the_rows_and_its_layers_are_drawn()
    {
        Run("""
            t = read csv "t.csv"
            c = chart(t, x: region, y: sales) + marks.spread(whisker: 2)
            c | save "spread.svg"
            show c
            """);
        var (rows, options) = _plugin.Received!.Value;
        Assert.Equal(["x", "y"], rows.Columns.Select(c => c.Name));
        Assert.Equal(6, rows.Rows.Count);
        Assert.Equal(2m, options["whisker"]);

        string svg = Svg("spread.svg");
        Assert.Contains("North", svg, StringComparison.Ordinal);
        Assert.Contains("South", svg, StringComparison.Ordinal);
        Assert.True(svg.Split("<rect").Length > 3, "the spreads are drawn as rectangles");
        // the y axis keeps the name of the column the person chose
        Assert.Contains(">sales<", svg, StringComparison.Ordinal);
        Assert.NotEmpty(_output.ToString());
    }

    [Fact]
    public void Small_multiples_send_the_facet_and_draw_each_panel()
    {
        Run("""
            t = read csv "t.csv"
            c = chart(t, x: region, y: sales) + marks.spread() | facet by region
            c | save "facets.svg"
            c | save "facets.png"
            show c
            """);
        Assert.Contains("facet", _plugin.Received!.Value.Rows.Columns.Select(c => c.Name));
        Assert.True(Svg("facets.svg").Split("<rect").Length > 3);
        Assert.True(new FileInfo(Path.Combine(_dir, "facets.png")).Length > 0);
    }

    [Fact]
    public void Layers_can_be_drawn_on_a_panel_without_axes()
    {
        Run("""
            t = read csv "t.csv"
            chart(t, x: region, y: sales) + marks.tiles() | save "tiles.svg"
            """);
        string svg = Svg("tiles.svg");
        Assert.Contains("tile A", svg, StringComparison.Ordinal);
        Assert.DoesNotContain(">region<", svg, StringComparison.Ordinal);
    }

    [Fact]
    public void Channels_a_plugin_adds_are_accepted_by_chart()
    {
        Run("""
            t = read csv "t.csv"
            chart(t, x: region, y: sales, open: open) + marks.spread() | save "open.svg"
            """);
        Assert.True(File.Exists(Path.Combine(_dir, "open.svg")));
    }

    [Fact]
    public void Channels_given_in_the_mark_are_columns_for_the_checker_too()
    {
        var program = Parser.ParseProgram("""
            t = read csv "t.csv"
            chart(t, x: region) + marks.spread(y: sales) | save "own.svg"
            """);
        Sinew.Engine.Checking.TypeChecker.Check(_interpreter, program);
        _interpreter.Execute(program);
        Assert.Equal(["x", "y"], _plugin.Received!.Value.Rows.Columns.Select(c => c.Name));
    }

    [Fact]
    public void A_misspelt_channel_is_not_taken_for_an_option()
    {
        var ex = Assert.Throws<SinewException>(() => Run("""
            t = read csv "t.csv"
            chart(t, x: region, y: sales) + marks.spread(colour: region) | save "bad.svg"
            """));
        Assert.Contains("marks.spread() has no channel 'colour'", ex.Message, StringComparison.Ordinal);
        Assert.Contains("color", ex.Hint, StringComparison.Ordinal);
    }

    [Fact]
    public void Axes_are_named_by_the_charts_own_layers_before_plugin_layers()
    {
        Run("""
            t = read csv "t.csv"
            chart(t, x: region, y: open) + marks.spread(y: sales) + points() | save "axes.svg"
            """);
        Assert.Contains(">open<", Svg("axes.svg"), StringComparison.Ordinal);
    }

    [Fact]
    public void Lines_from_plugins_draw_one_segment_per_group()
    {
        Run("""
            t = read csv "t.csv"
            chart(t, x: region, y: sales) + marks.segments() | save "segments.svg"
            """);
        string svg = Svg("segments.svg");
        Assert.Equal(2, svg.Split("<polyline").Length - 1);
        Assert.Contains("opacity=\"0.25\"", svg, StringComparison.Ordinal);
    }

    [Fact]
    public void A_missing_channel_says_where_to_give_it()
    {
        var ex = Assert.Throws<SinewException>(() => Run("""
            t = read csv "t.csv"
            chart(t, x: region) + marks.spread() | save "bad.svg"
            """));
        Assert.Contains("marks.spread() needs y:", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Plugin_errors_name_the_mark()
    {
        var ex = Assert.Throws<SinewException>(() => Run("""
            t = read csv "t.csv"
            chart(t, x: region, y: sales) + marks.spread(whisker: -1) | save "bad.svg"
            """));
        Assert.Contains("marks.spread: whisker must be positive", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_plugin_mark_is_a_layer_not_a_function_of_a_table()
    {
        var ex = Assert.Throws<SinewException>(() => Run("""
            t = read csv "t.csv"
            t | marks.spread()
            """));
        Assert.Contains("add it with +", ex.Message, StringComparison.Ordinal);
    }

    private sealed class MarksPlugin : ISinewPlugin
    {
        public (SinewTable Rows, IReadOnlyDictionary<string, object?> Options)? Received { get; set; }

        public string Name => "marks";

        public void Register(IPluginRegistry registry)
        {
            registry.AddMark(new Spread(this));
            registry.AddMark(new Tiles());
            registry.AddMark(new Segments());
        }
    }

    /// <summary>A small box plot: a rectangle from the lowest to the highest value of each category, and a point at the middle.</summary>
    private sealed class Spread(MarksPlugin owner) : IMark
    {
        public string Name => "spread";

        public IReadOnlyList<string> Channels => ["x", "y", "color?", "open?"];

        public IReadOnlyList<MarkLayer> Expand(SinewTable rows, IReadOnlyDictionary<string, object?> options)
        {
            owner.Received = (rows, options);
            if (options.TryGetValue("whisker", out var whisker) && Convert.ToDecimal(whisker) <= 0)
            {
                throw new SinewPluginException("whisker must be positive");
            }

            var groups = rows.Rows.GroupBy(r => (string)r[0]!).ToList();
            var boxes = new SinewTable(
                [new SinewColumn("x", "text"), new SinewColumn("low", "number"), new SinewColumn("high", "number")],
                [.. groups.Select(g => (IReadOnlyList<object?>)[g.Key, g.Min(r => Convert.ToDecimal(r[1])), g.Max(r => Convert.ToDecimal(r[1]))])]);
            var middles = new SinewTable(
                [new SinewColumn("x", "text"), new SinewColumn("y", "number")],
                [.. groups.Select(g => (IReadOnlyList<object?>)[g.Key, g.Average(r => Convert.ToDecimal(r[1]))])]);
            return
            [
                new MarkLayer("rect", boxes, new Dictionary<string, string> { ["x"] = "x", ["y"] = "low", ["y2"] = "high" },
                    new Dictionary<string, object?> { ["width"] = 0.5m }),
                new MarkLayer("points", middles, new Dictionary<string, string> { ["x"] = "x", ["y"] = "y" }),
            ];
        }
    }

    /// <summary>Two separate segments in one line layer, told apart by group, the second half see-through.</summary>
    private sealed class Segments : IMark
    {
        public string Name => "segments";

        public IReadOnlyList<string> Channels => ["x", "y"];

        public IReadOnlyList<MarkLayer> Expand(SinewTable rows, IReadOnlyDictionary<string, object?> options)
        {
            var lines = new SinewTable(
                [new SinewColumn("x", "text"), new SinewColumn("y", "number"), new SinewColumn("dx", "number"), new SinewColumn("group", "text")],
                [["North", 1m, -0.2m, "a"], ["North", 1m, 0.2m, "a"], ["South", 5m, -0.2m, "b"], ["South", 5m, 0.2m, "b"]]);
            var band = new SinewTable(
                [new SinewColumn("x", "text"), new SinewColumn("y", "number"), new SinewColumn("y2", "number")],
                [["North", 0m, 2m]]);
            return
            [
                new MarkLayer("line", lines, new Dictionary<string, string> { ["x"] = "x", ["y"] = "y", ["dx"] = "dx", ["group"] = "group" }),
                new MarkLayer("rect", band, new Dictionary<string, string> { ["x"] = "x", ["y"] = "y", ["y2"] = "y2" }, new Dictionary<string, object?> { ["opacity"] = 0.25m }),
            ];
        }
    }

    /// <summary>Two tiles side by side on a panel, as a treemap draws them.</summary>
    private sealed class Tiles : IMark
    {
        public string Name => "tiles";

        public IReadOnlyList<string> Channels => ["x", "y"];

        public IReadOnlyList<MarkLayer> Expand(SinewTable rows, IReadOnlyDictionary<string, object?> options)
        {
            var tiles = new SinewTable(
                [new SinewColumn("x0", "number"), new SinewColumn("x1", "number"), new SinewColumn("y0", "number"), new SinewColumn("y1", "number"),
                    new SinewColumn("name", "text"), new SinewColumn("cx", "number"), new SinewColumn("cy", "number")],
                [[0m, 0.6m, 0m, 1m, "tile A", 0.3m, 0.5m], [0.6m, 1m, 0m, 1m, "tile B", 0.8m, 0.5m]]);
            return
            [
                new MarkLayer("rect", tiles, new Dictionary<string, string> { ["x"] = "x0", ["x2"] = "x1", ["y"] = "y0", ["y2"] = "y1", ["color"] = "name" }, Panel: true),
                new MarkLayer("text", tiles, new Dictionary<string, string> { ["x"] = "cx", ["y"] = "cy", ["text"] = "name" }, Panel: true),
            ];
        }
    }
}
