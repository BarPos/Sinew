using System.IO.Compression;
using BarPos.Sinew.Runtime;
using BarPos.Sinew.Sdk;
using Sinew.Engine;
using Sinew.Render;
using Sinew.Syntax;

namespace Sinew.Tests.Unit;

/// <summary>Plugin values that present as tables: styled .xlsx and .csv written by Sinew, terminal options, unit columns.</summary>
public sealed class PluginTableValuesTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sinew-ptv-" + Guid.NewGuid().ToString("N"));
    private readonly Interpreter _interpreter;
    private readonly StringWriter _output = new();
    private readonly GridPlugin _plugin = new();

    public PluginTableValuesTests()
    {
        Directory.CreateDirectory(_dir);
        _interpreter = new Interpreter(_output);
        _interpreter.Tables.BaseDirectory = _dir;
        _interpreter.Tables.Notes = TextWriter.Null;
        _interpreter.Pictures = new Pictures(_interpreter) { Width = 72, Color = true };
        var span = new TextSpan(new SourceText("use", "test"), 0, 1);
        _interpreter.Globals.Define("grid", PluginModule.Load(_interpreter, PluginProcess.InProcess(_plugin, "grid"), "grid", span));
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private void Run(string code) => _interpreter.Execute(Parser.ParseProgram(code));

    private static string Entry(string path, string name)
    {
        using var zip = ZipFile.OpenRead(path);
        using var reader = new StreamReader(zip.GetEntry(name)!.Open());
        return reader.ReadToEnd();
    }

    [Fact]
    public void A_value_that_presents_a_table_saves_as_a_styled_workbook()
    {
        Run("grid.make() | save \"out/grid.xlsx\"");
        string path = Path.Combine(_dir, "out", "grid.xlsx");
        string sheet = Entry(path, "xl/worksheets/sheet1.xml");
        string styles = Entry(path, "xl/styles.xml");
        Assert.Contains("Revenue", sheet, StringComparison.Ordinal);                   // the title
        Assert.Contains("<mergeCell ref=\"B3:C3\"/>", sheet, StringComparison.Ordinal); // the spanner over two columns
        Assert.Contains("<v>1250.5</v>", sheet, StringComparison.Ordinal);              // numbers stay numbers
        Assert.Contains("#,##0.00&quot; zl&quot;", styles, StringComparison.Ordinal);           // with their unit and places
        Assert.Contains("FFFFF3BF", styles, StringComparison.Ordinal);                  // the cell fill
        Assert.Contains("Source: CRM", sheet, StringComparison.Ordinal);
        Assert.Contains("ySplit=\"4\"", sheet, StringComparison.Ordinal);               // the header stays in view
    }

    [Fact]
    public void A_value_that_presents_a_table_saves_as_csv_with_its_body_rows()
    {
        Run("grid.make() | save \"out/grid.csv\"");
        Assert.Equal("region,total,orders\nNorth,1250.5,12\nSouth,980,9\n", File.ReadAllText(Path.Combine(_dir, "out", "grid.csv")));
    }

    [Fact]
    public void Plugins_learn_the_terminal_width_and_whether_it_shows_colours()
    {
        Run("show grid.make()");
        Assert.Equal(72m, _plugin.TerminalOptions!["width"]);
        Assert.Equal(true, _plugin.TerminalOptions!["color"]);
    }

    [Fact]
    public void Formats_a_value_cannot_be_saved_in_list_what_sinew_writes_too()
    {
        var ex = Assert.Throws<SinewException>(() => Run("grid.make() | save \"out/grid.png\""));
        Assert.Contains("terminal, sdm, xlsx, csv", ex.Hint, StringComparison.Ordinal);
    }

    [Fact]
    public void Tables_from_plugins_keep_the_unit_of_their_columns()
    {
        Run("""
            unit zl = currency "PLN"
            t = grid.rows()
            print(sum(t.total))
            """);
        Assert.Equal("2230.50 zl", _output.ToString().ReplaceLineEndings("\n").Trim());
    }

    private sealed class GridPlugin : ISinewPlugin
    {
        public IReadOnlyDictionary<string, object?>? TerminalOptions { get; set; }

        public string Name => "grid";

        public static SinewTable Rows => new(
            [new SinewColumn("region", "text"), new SinewColumn("total", "number", "zl", 2), new SinewColumn("orders", "number")],
            [["North", 1250.5m, 12m], ["South", 980m, 9m]]);

        public void Register(IPluginRegistry registry)
        {
            registry.AddFunction(new PluginFunction("make", [], _ => new SinewObject("grid", new Dictionary<string, object?> { ["n"] = 1m })));
            registry.AddFunction(new PluginFunction("rows", [], _ => Rows));
            registry.AddPresenter(new GridPresenter(this));
        }
    }

    private sealed class GridPresenter(GridPlugin owner) : IPresenter
    {
        public string Kind => "grid";

        public IReadOnlyList<string> Formats => ["terminal", "sdm"];

        public object? Present(SinewObject value, string format, IReadOnlyDictionary<string, object?> options)
        {
            if (format == "terminal")
            {
                owner.TerminalOptions = options;
                return "grid";
            }

            var highlight = new DocCellStyle(Background: "#fff3bf", Bold: true);
            return new DocTable(
                [new DocColumn("region", "Region", "text"), new DocColumn("total", "Total", "number", "zl", 2, "right"), new DocColumn("orders", "Orders", "number", Align: "right")],
                [
                    new DocRow([new DocCell("North", "North"), new DocCell(1250.5m, "1,250.50 zl", highlight), new DocCell(12m, "12")]),
                    new DocRow([new DocCell("South", "South"), new DocCell(980m, "980.00 zl"), new DocCell(9m, "9")]),
                    new DocRow([new DocCell("Total", "Total"), new DocCell(2230.5m, "2,230.50 zl"), new DocCell(21m, "21")], "total"),
                ],
                Title: "Revenue",
                Subtitle: "2026",
                Spanners: [new DocSpanner("Totals", 1, 2)],
                Notes: ["¹ Paid orders only."],
                Source: "CRM");
        }
    }
}
