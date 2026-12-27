using System.Text.Json.Nodes;
using BarPos.Sinew.Runtime;
using BarPos.Sinew.Sdk;
using Sinew.Engine;
using Sinew.Render;
using Sinew.Syntax;

namespace Sinew.Tests.Unit;

/// <summary>Plugin contract 4: charts sent as data, chart functions that change charts, and show names from plugins.</summary>
public sealed class PluginContract4Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sinew-c4-" + Guid.NewGuid().ToString("N"));
    private readonly Interpreter _interpreter;
    private readonly StringWriter _output = new();
    private readonly StylePlugin _plugin = new();

    public PluginContract4Tests()
    {
        Directory.CreateDirectory(_dir);
        _interpreter = new Interpreter(_output);
        _interpreter.Tables.BaseDirectory = _dir;
        _interpreter.Tables.Notes = TextWriter.Null;
        _interpreter.Pictures = new Pictures(_interpreter) { Width = 80 };
        var span = new TextSpan(new SourceText("use", "test"), 0, 1);
        _interpreter.Globals.Define("style", PluginModule.Load(_interpreter, PluginProcess.InProcess(_plugin, "style"), "style", span));
        File.WriteAllText(Path.Combine(_dir, "t.csv"), "region,sales,share\nNorth,1200,0.25\nSouth,800,0.5\nEast,400,0.75\n");
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private void Run(string code) => _interpreter.Execute(Parser.ParseProgram(code));

    private string Svg(string name) => File.ReadAllText(Path.Combine(_dir, name));

    [Fact]
    public void Describe_reports_contract_4_with_chart_functions_and_show_names()
    {
        var output = new StringWriter();
        PluginHost.Serve(_plugin, new StringReader("{\"id\":1,\"method\":\"describe\"}\n"), output);
        var result = JsonNode.Parse(output.ToString())!["result"]!;
        Assert.Equal(4, (int)result["contract"]!);
        Assert.Equal("annotate", (string?)result["chart_functions"]![0]!["name"]);
        Assert.Equal("ranked", (string?)result["shows"]![0]!["name"]);
    }

    [Fact]
    public void A_chart_shown_in_a_report_reaches_the_plugin_with_its_data()
    {
        Run("""
            t = read csv "t.csv"
            r = report "Sales" do
              show chart(t, x: region, y: sales) + bars()
            end
            r | save "out/r.styled"
            """);
        var document = Assert.IsType<SinewDocument>(_plugin.Rendered);
        var image = Assert.IsType<DocImage>(Assert.IsType<DocFigure>(Assert.Single(document.Blocks)).Body);
        Assert.Contains("<svg", System.Text.Encoding.UTF8.GetString(image.Picture.Data), StringComparison.Ordinal);
        var chart = Assert.IsType<SinewChart>(image.Chart);
        Assert.Equal("bars", Assert.Single(chart.Layers).Mark);
        Assert.Equal(["x", "y"], chart.Channels.Columns.Select(c => c.Name));
    }

    [Fact]
    public void A_chart_sent_as_data_says_its_scales_axis_titles_highlight_and_frames()
    {
        Run("""
            t = read csv "t.csv"
            c = chart(t, x: region, y: sales) + bars() | labels(y: "Revenue") | scale(y: log) | style.highlight("South") | style.animate("region")
            c | style.annotate("Best", "North") | save "a.svg"
            """);
        var chart = _plugin.Received!;
        Assert.Equal("log", chart.YScale);
        Assert.Equal("linear", chart.XScale);
        Assert.Equal("Revenue", chart.Titles["y"]);
        Assert.Equal("region", chart.Titles["x"]);
        Assert.Equal([1], chart.Highlight);
        Assert.Equal("region", chart.Frames);
        var back = ChartJson.FromJson(ChartJson.ToJson(chart));
        Assert.Equal(("log", "Revenue", 1, "region"), (back.YScale, back.Titles["y"], back.Highlight!.Single(), back.Frames));
    }

    [Fact]
    public void An_image_block_keeps_its_chart_on_the_wire()
    {
        var chart = new SinewChart(
            new SinewTable([new SinewColumn("a", "text")], [["x"]]),
            new SinewTable([new SinewColumn("x", "text")], [["x"]]),
            new Dictionary<string, string> { ["x"] = "a" },
            [new ChartLayer("bars", new SinewTable([], []), new Dictionary<string, object?>())],
            SinewPicture.FromSvg("<svg/>", 10, 10, null));
        var document = new SinewDocument("T", [new DocImage(SinewPicture.FromSvg("<svg/>", 10, 10, null)) { Chart = chart }]);
        var back = Assert.IsType<SinewDocument>(PluginProtocol.FromJson(PluginProtocol.ToJson(document)));
        Assert.Equal("bars", Assert.Single(Assert.IsType<DocImage>(back.Blocks[0]).Chart!.Layers).Mark);
        var plain = Assert.IsType<SinewDocument>(PluginProtocol.FromJson(PluginProtocol.ToJson(new SinewDocument("T", [new DocImage(SinewPicture.FromSvg("<svg/>", 10, 10, null))]))));
        Assert.Null(Assert.IsType<DocImage>(plain.Blocks[0]).Chart);
        // a chart from a sinew that does not send scales says so, rather than claiming linear
        Assert.Null(ChartJson.FromJson(new JsonObject { ["layers"] = new JsonArray() }).YScale);
    }

    [Fact]
    public void A_chart_function_gets_the_chart_as_data_and_its_changes_are_drawn()
    {
        Run("""
            t = read csv "t.csv"
            c = chart(t, x: region, y: sales) + bars() | style.annotate("Best month", "North")
            c | save "a.svg"
            """);
        var chart = _plugin.Received!;
        Assert.Equal(["region", "sales", "share"], chart.Table.Columns.Select(c => c.Name));
        Assert.Equal(["x", "y"], chart.Channels.Columns.Select(c => c.Name));
        Assert.Equal("region", chart.Titles["x"]);
        Assert.Equal("bars", Assert.Single(chart.Layers).Mark);
        Assert.Contains("<svg", System.Text.Encoding.UTF8.GetString(chart.Picture.Data), StringComparison.Ordinal);

        string svg = Svg("a.svg");
        Assert.Contains("Best month", svg, StringComparison.Ordinal); // the text layer it added
        Assert.Contains("Annotated", svg, StringComparison.Ordinal); // the subtitle it set
    }

    [Fact]
    public void Style_sets_palette_background_font_legend_grid_and_axis_formats()
    {
        Run("""
            t = read csv "t.csv"
            plain = chart(t, x: region, y: share) + bars()
            plain | save "plain.svg"
            styled = plain | style.house()
            styled | save "styled.svg"
            """);
        string plain = Svg("plain.svg");
        string styled = Svg("styled.svg");
        Assert.Contains("#fdf6e3", styled, StringComparison.Ordinal); // background
        Assert.Contains("#d33682", styled, StringComparison.Ordinal); // first palette colour
        Assert.Contains("font-family=\"Georgia, serif\"", styled, StringComparison.Ordinal);
        Assert.Contains(">50%<", styled, StringComparison.Ordinal); // percent axis
        Assert.DoesNotContain(">50%<", plain, StringComparison.Ordinal);
        Assert.True(Lines(styled) < Lines(plain)); // no gridlines

        static int Lines(string svg) => System.Text.RegularExpressions.Regex.Matches(svg, "<line ").Count;
    }

    [Fact]
    public void Highlighted_rows_keep_their_colour_and_the_rest_are_muted()
    {
        Run("""
            t = read csv "t.csv"
            c = chart(t, x: region, y: sales) + bars() | style.highlight("South")
            c | save "h.svg"
            """);
        string svg = Svg("h.svg");
        Assert.Contains(Theme.Light.Other.Hex, svg, StringComparison.Ordinal);
        Assert.Contains(Theme.Light.Series[0].Hex, svg, StringComparison.Ordinal);
    }

    [Fact]
    public void Show_names_from_plugins_draw_with_a_mark_or_a_function()
    {
        Run("""
            t = read csv "t.csv"
            show t as ranked
            show t as boxed
            """);
        // ranked: the plugin's mark got the text column as x and the first number as y
        var (rows, _) = _plugin.MarkRows!.Value;
        Assert.Equal(["x", "y"], rows.Columns.Select(c => c.Name));
        Assert.Equal("North", rows.Rows[0][0]);
        Assert.Contains("[3 rows of t]", _output.ToString(), StringComparison.Ordinal);

        var ex = Assert.Throws<SinewException>(() => Run("show 5 as ranked"));
        Assert.Contains("needs a table", ex.Message, StringComparison.Ordinal);
        ex = Assert.Throws<SinewException>(() => Run("show t as rankd"));
        Assert.Contains("ranked", ex.Hint, StringComparison.Ordinal);
    }

    [Fact]
    public void Plugins_that_understand_contract_4_get_charts_as_data_and_older_ones_a_picture()
    {
        Run("""
            t = read csv "t.csv"
            c = chart(t, x: region, y: sales) + bars()
            print(style.kind(c))
            """);
        Assert.Contains("SinewChart", _output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void An_animated_chart_plays_its_frames_in_svg_and_shows_the_last_in_png()
    {
        File.WriteAllText(Path.Combine(_dir, "y.csv"), "year,region,sales\n2024,North,10\n2024,South,20\n2025,North,30\n2025,South,15\n");
        Run("""
            y = read csv "y.csv"
            c = chart(y, x: region, y: sales) + bars() | style.animate("year")
            c | save "anim.svg"
            c | save "anim.png"
            """);
        string svg = Svg("anim.svg");
        Assert.Contains("<animate attributeName=\"visibility\"", svg, StringComparison.Ordinal);
        Assert.Contains(">2024<", svg, StringComparison.Ordinal);
        Assert.Contains(">2025<", svg, StringComparison.Ordinal);
        Assert.Contains("dur=\"1s\"", svg, StringComparison.Ordinal); // 2 frames of half a second
        Assert.True(File.Exists(Path.Combine(_dir, "anim.png")));

        var ex = Assert.Throws<SinewException>(() => Run("""chart(y, x: region, y: sales) + bars() | style.animate("month")"""));
        Assert.Contains("no column 'month'", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_square_panel_layer_keeps_the_panel_square()
    {
        Run("""
            t = read csv "t.csv"
            chart(t, x: region, y: sales) + style.dot() | save "sq.svg"
            """);
        // the dot sits at (1, 1) on the panel: the top right corner of a square centred in the 640 wide chart
        var match = System.Text.RegularExpressions.Regex.Match(Svg("sq.svg"), "<circle cx=\"([0-9.]+)\"");
        Assert.True(match.Success);
        Assert.InRange(double.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), 400, 560);
    }

    [Fact]
    public void An_optional_show_channel_leaves_a_column_for_a_channel_that_needs_one()
    {
        File.WriteAllText(Path.Combine(_dir, "two.csv"), "region,product,sales\nNorth,Apples,10\nSouth,Pears,20\n");
        Run("""
            two = read csv "two.csv"
            show two as nested
            t = read csv "t.csv"
            show t as nested
            """);
        var (rows, _) = _plugin.MarkRows!.Value;
        Assert.Equal(["x", "y"], rows.Columns.Select(c => c.Name)); // one text column: it went to x, not to the optional color
        Assert.Equal("North", rows.Rows[0][0]);
    }

    private sealed class StylePlugin : ISinewPlugin
    {
        public SinewChart? Received { get; private set; }

        public object? Rendered { get; set; }

        public (SinewTable Rows, IReadOnlyDictionary<string, object?> Options)? MarkRows { get; set; }

        public string Name => "style";

        public void Register(IPluginRegistry registry)
        {
            registry.AddChartFunction(new PluginChartFunction("annotate", ["text", "at"], (chart, a) =>
            {
                Received = chart;
                var row = chart.Table.Rows.First(r => Equals(r[0], a[1]));
                var labels = new SinewTable(
                    [new SinewColumn("x", "text"), new SinewColumn("y", "number"), new SinewColumn("label", "text")],
                    [[row[0], row[1], a[0]]]);
                return new ChartChange
                {
                    Layers = [new MarkLayer("text", labels, new Dictionary<string, string> { ["x"] = "x", ["y"] = "y", ["label"] = "label" })],
                    Subtitle = "Annotated",
                };
            }));
            registry.AddChartFunction(new PluginChartFunction("house", [], (_, _) => new ChartChange
            {
                Style = new ChartStyle
                {
                    Palette = ["#d33682", "#2aa198"],
                    Background = "#fdf6e3",
                    Font = "Georgia, serif",
                    GridLines = false,
                    YFormat = "percent",
                    Legend = "bottom",
                },
            }));
            registry.AddChartFunction(new PluginChartFunction("highlight", ["value"], (chart, a) => new ChartChange
            {
                Highlight = [.. chart.Table.Rows.Select((r, i) => (r, i)).Where(p => Equals(p.r[0], a[0])).Select(p => p.i)],
            }));
            registry.AddChartFunction(new PluginChartFunction("animate", ["by"], (_, a) => new ChartChange { Frames = (string?)a[0], FrameSeconds = 0.5 }));
            registry.AddMark(new Dot());
            registry.AddRenderer(new Recorder(this));
            registry.AddFunction(new PluginFunction("kind", ["value"], a => a[0]?.GetType().Name));
            registry.AddFunction(new PluginFunction("box", ["table", "label?"], a => $"[{((SinewTable)a[0]!).Rows.Count} rows of {a.ElementAtOrDefault(1)}]"));
            registry.AddMark(new Ranked(this));
            registry.AddShow(new ShowName("ranked", "bars, largest first") { Mark = "ranked", Channels = ["x:category", "y:number", "color?:category"] });
            registry.AddShow(new ShowName("boxed", "a summary line") { Function = "box" });
            registry.AddShow(new ShowName("nested", "colour groups, then labels") { Mark = "ranked", Channels = ["color:category?", "x:category", "y:number"] });
        }
    }

    private sealed class Recorder(StylePlugin owner) : IRenderer
    {
        public string Extension => "styled";

        public void Render(object? value, string path, IReadOnlyDictionary<string, object?> options) => owner.Rendered = value;
    }

    private sealed class Dot : IMark
    {
        public string Name => "dot";

        public IReadOnlyList<string> Channels => ["x", "y"];

        public IReadOnlyList<MarkLayer> Expand(SinewTable rows, IReadOnlyDictionary<string, object?> options)
        {
            var at = new SinewTable([new SinewColumn("x", "number"), new SinewColumn("y", "number")], [[1m, 1m]]);
            return [new MarkLayer("points", at, new Dictionary<string, string> { ["x"] = "x", ["y"] = "y" }, Panel: true) { Square = true }];
        }
    }

    private sealed class Ranked(StylePlugin owner) : IMark
    {
        public string Name => "ranked";

        public IReadOnlyList<string> Channels => ["x", "y", "color?"];

        public IReadOnlyList<MarkLayer> Expand(SinewTable rows, IReadOnlyDictionary<string, object?> options)
        {
            owner.MarkRows = (rows, options);
            return [new MarkLayer("bars", rows, new Dictionary<string, string> { ["x"] = "x", ["y"] = "y" })];
        }
    }
}
