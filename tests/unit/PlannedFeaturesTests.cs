using BarPos.Sinew.Runtime;
using Sinew.Engine;
using Sinew.Packages;
using Sinew.Render.Output;
using Sinew.Render.Terminal;
using Sinew.Syntax;
using static Sinew.Tests.Unit.TestHelpers;

namespace Sinew.Tests.Unit;

/// <summary>Lambdas, case, complete, error margins, decimal-comma settings, xlsx and terminal graphics.</summary>
public sealed class PlannedFeaturesTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sinew-planned-" + Guid.NewGuid().ToString("N"));

    public PlannedFeaturesTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private void Write(string name, string text)
    {
        string path = Path.Combine(_dir, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    // ----- lambdas (#3) -----

    [Fact]
    public void Lambdas_parse_with_one_or_more_parameters()
    {
        var one = Assert.IsType<LambdaExpr>(Assert.IsType<BindingStatement>(Parser.ParseProgram("f = x => x * 2").Statements[0]).Value);
        Assert.Equal(["x"], one.Parameters.Select(p => p.Name));
        Assert.IsType<BinaryExpr>(one.Body);

        var two = Assert.IsType<LambdaExpr>(Assert.IsType<BindingStatement>(Parser.ParseProgram("f = (a, b) => a + b").Statements[0]).Value);
        Assert.Equal(["a", "b"], two.Parameters.Select(p => p.Name));

        // parentheses that hold an expression stay an expression
        Assert.IsType<BinaryExpr>(Assert.IsType<BindingStatement>(Parser.ParseProgram("f = (a + b) * 2").Statements[0]).Value);
    }

    [Fact]
    public void A_loose_lambda_stops_at_the_next_pipe()
    {
        Assert.Equal("5", Eval("[1, 2] | map x => x + 1 | sum"));
        Assert.Equal("[\"A!\"]", Eval("[\"a\"] | map(x => x | upper | replace(\"A\", \"A!\"))"));
    }

    [Fact]
    public void Map_and_filter_take_lambdas_and_named_functions()
    {
        Assert.Equal("[2, 4, 6]", Eval("[1, 2, 3] | map(x => x * 2)"));
        Assert.Equal("[2]", Eval("[1, 2, 3] | filter(x => x % 2 == 0)"));
        Assert.Equal("[\"A\", \"B\"]", Eval("map([\"a\", \"b\"], upper)"));
        Assert.Equal("7", Eval("add = (a, b) => a + b\nadd(3, 4)"));
        Assert.Contains("needs a function", Error("[1] | map(5)").Message);
        Assert.Contains("needs a list", Error("map(5, x => x)").Message);
        Assert.Contains("missing its argument 'b'", Error("f = (a, b) => a\nf(1)").Message);
    }

    [Fact]
    public void Lambdas_close_over_their_scope()
        => Assert.Equal("[11, 12]", Eval("fn adder(n) = x => x + n\nadd10 = adder(10)\n[1, 2] | map(add10)"));

    // ----- case (#4) -----

    [Fact]
    public void Case_picks_the_first_branch_that_holds()
    {
        Assert.Equal("\"mid\"", Eval("n = 150\ncase when n > 1000 do \"big\" when n > 100 do \"mid\" else \"small\" end"));
        Assert.Equal("\"small\"", Eval("n = 1\ncase when n > 1000 do \"big\" when n > 100 do \"mid\" else \"small\" end"));
        Assert.Equal("\"two\"", Eval("n = 2\ncase\n  when n == 1 do \"one\"\n  when n == 2 do\n    x = \"two\"\n    x\nend"));
    }

    [Fact]
    public void Case_errors_name_when_and_need_a_branch()
    {
        Assert.Contains("'when' needs a bool condition", Error("case when 1 do 2 end").Message);
        Assert.Contains("matching 'end'", Error("case when true do 1").Message);
        Assert.Equal("\"case\"", Eval("case = \"case\"\ncase")); // case is still a usable name
    }

    // ----- complete (#6) -----

    [Fact]
    public void Complete_fills_gaps_per_group_over_the_whole_range()
    {
        Write("m.csv", "region,month,total\nN,2026-01-15,1\nN,2026-03-02,3\nS,2026-02-10,2\n");
        var engine = SinewEngine.Create(new SinewOptions { BaseDirectory = _dir });
        var result = engine.Run("""
            t = read csv "m.csv" | derive month = month(month)
            c = t | group by region | complete month fill total = 0
            [len(c), c.total]
            """);
        Assert.True(result.Success, result.Error?.Formatted);
        Assert.Equal("[6, [1, 0, 3, 0, 2, 0]]", result.Display);
    }

    [Fact]
    public void Complete_needs_a_column_it_can_step_through()
    {
        Write("t.csv", "name,n\na,1\nb,2\n");
        var engine = SinewEngine.Create(new SinewOptions { BaseDirectory = _dir });
        var result = engine.Run("t = read csv \"t.csv\"\nshow t | complete name");
        Assert.False(result.Success);
        Assert.Contains("cannot step through 'name'", result.Error!.Message);
    }

    // ----- error margins (#27) -----

    [Fact]
    public void Margins_propagate_through_arithmetic()
    {
        Assert.Equal("15.0 ± 0.5", Eval("(12.0 ± 0.3) + (3.0 ± 0.4)"));
        Assert.Equal("10.0 ± 0.6", Eval("(5.0 ± 0.3) * 2"));
        Assert.Equal("2.00 ± 0.13", Eval("(10.0 ± 0.5) / (5.0 ± 0.2)"));
        Assert.Equal("0.5", Eval("x = 10.0 ± 0.5\nx.error"));
        Assert.Equal("true", Eval("(10 ± 5) > (9 ± 5)"));
    }

    [Fact]
    public void Margins_are_printed_to_two_significant_digits()
    {
        Assert.Equal((24.00m, 0.57m), Uncertainty.Rounded(new UncertainValue(new NumberValue(24.0m), 0.565685m)));
        Assert.Equal((1235m, 57m), Uncertainty.Rounded(new UncertainValue(new NumberValue(1234.5m), 56.7m)));
        Assert.Equal((12350m, 450m), Uncertainty.Rounded(new UncertainValue(new NumberValue(12345m), 449m)));
        Assert.Equal("12.0", Uncertainty.Rounded(new UncertainValue(new NumberValue(12m), 0.4m)).Center.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void Margins_need_numbers_and_matching_units()
    {
        Assert.Contains("± needs numbers", Error("\"a\" ± 1").Message);
        Assert.Contains("cannot be negative", Error("1 ± -1").Message);
        Assert.Contains("already has an error margin", Error("(1 ± 1) ± 1").Message);
        Assert.Contains("% does not work", Error("(5 ± 1) % 2").Message);
    }

    // ----- decimal comma (#26) -----

    [Theory]
    [InlineData("pl-PL", true)]
    [InlineData("de_DE.UTF-8", true)]
    [InlineData("de-CH", false)]
    [InlineData("pt-BR", true)]
    [InlineData("en-US", false)]
    [InlineData("ja", false)]
    public void Locales_know_their_decimal_separator(string locale, bool comma)
        => Assert.Equal(comma, Settings.LocaleUsesDecimalComma(locale));

    [Fact]
    public void The_decimal_setting_beats_the_locale_and_detection()
    {
        Write("sinew.toml", "[project]\nname = \"p\"\n\n[settings]\nlocale = \"pl-PL\"\n");
        Assert.True(Workspace.Find(_dir)!.Settings.DecimalComma);

        Write("sinew.toml", "[project]\nname = \"p\"\n\n[settings]\nlocale = \"pl-PL\"\ndecimal = \"auto\"\n");
        Assert.Null(Workspace.Find(_dir)!.Settings.DecimalComma);

        Write("sinew.toml", "[project]\nname = \"p\"\n");
        Assert.Null(Workspace.Find(_dir)!.Settings.DecimalComma);

        Write("sinew.toml", "[project]\nname = \"p\"\n\n[settings]\ndecimal = \";\"\n");
        Assert.Throws<FormatException>(() => Workspace.Find(_dir));
    }

    [Fact]
    public void A_project_with_a_decimal_comma_reads_ambiguous_numbers_with_it()
    {
        // 1,500 alone could be one and a half or fifteen hundred; the project says which
        Write("sinew.toml", "[project]\nname = \"p\"\n\n[settings]\ndecimal = \",\"\n");
        Write("w.csv", "item;weight\na;1,500\nb;2,25\n");
        var engine = SinewEngine.Create(new SinewOptions { BaseDirectory = _dir });
        var result = engine.Run("t = read csv \"w.csv\"\nsum(t.weight)");
        Assert.True(result.Success, result.Error?.Formatted);
        Assert.Equal("3.750", result.Display);

        var point = engine.Run("u = read csv \"w.csv\" with { decimal: \".\" }\ntype_of(u.weight[1])");
        Assert.Equal("\"text\"", point.Display); // code beats the project: with a point, 2,25 is not a number
    }

    // ----- xlsx (#11) -----

    [Fact]
    public void Saved_xlsx_files_read_back_with_their_types()
    {
        Write("s.csv", "id,day,amount,ok\n1,2026-01-02,10.5,true\n2,2026-01-03,,false\n");
        var engine = SinewEngine.Create(new SinewOptions { BaseDirectory = _dir });
        var result = engine.Run("""
            t = read csv "s.csv"
            t | derive m = amount ± 0.5 | save "out/s.xlsx"
            back = read xlsx "out/s.xlsx"
            [columns(back), back.day[1], back.amount, back.ok[2], back["m ±"][1]]
            """);
        Assert.True(result.Success, result.Error?.Formatted);
        Assert.Equal("[[\"id\", \"day\", \"amount\", \"ok\", \"m\", \"m ±\"], @2026-01-02, [10.5, missing], false, 0.5]", result.Display);
    }

    [Fact]
    public void Xlsx_files_are_the_same_for_the_same_table()
    {
        Write("s.csv", "a,b\n1,x\n");
        var engine = SinewEngine.Create(new SinewOptions { BaseDirectory = _dir });
        Assert.True(engine.Run("t = read csv \"s.csv\"\nt | save \"one/t.xlsx\"\nt | save \"two/t.xlsx\"").Success);
        Assert.Equal(File.ReadAllBytes(Path.Combine(_dir, "one", "t.xlsx")), File.ReadAllBytes(Path.Combine(_dir, "two", "t.xlsx")));
    }

    // ----- terminal graphics (#25) -----

    [Theory]
    [InlineData("TERM=xterm-kitty", GraphicsMode.Kitty)]
    [InlineData("TERM_PROGRAM=WezTerm", GraphicsMode.Kitty)]
    [InlineData("TERM=foot", GraphicsMode.Sixel)]
    [InlineData("TERM_PROGRAM=iTerm.app", GraphicsMode.Sixel)]
    [InlineData("TERM=xterm-256color", GraphicsMode.Blocks)]
    [InlineData("TERM=xterm-kitty;TMUX=/tmp/tmux", GraphicsMode.Blocks)]
    public void Graphics_are_detected_from_the_environment(string variables, GraphicsMode expected)
    {
        var env = variables.Split(';').Select(v => v.Split('=')).ToDictionary(v => v[0], v => v[1]);
        Assert.Equal(expected, TerminalGraphics.Detect(name => env.GetValueOrDefault(name)));
        Assert.Equal(GraphicsMode.Sixel, TerminalGraphics.Parse("sixel", name => env.GetValueOrDefault(name)));
        Assert.Null(TerminalGraphics.Parse("png", _ => null));
    }

    [Fact]
    public void Kitty_images_are_sent_in_chunks()
    {
        var png = new byte[10_000];
        string text = TerminalGraphics.Kitty(png, 80);
        Assert.StartsWith("\u001b_Ga=T,f=100,q=2,c=80,m=1;", text, StringComparison.Ordinal);
        Assert.Equal(4, text.Split("\u001b_G").Length - 1); // 13,336 base64 characters in chunks of 4096
        Assert.EndsWith("m=0;" + Convert.ToBase64String(png)[12288..] + "\u001b\\\n", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Sixel_images_carry_their_size_palette_and_bands()
    {
        // 2 × 7 pixels: red on top, blue below; seven rows make two bands
        var rgb = new byte[2 * 7 * 3];
        for (int p = 0; p < 14; p++)
        {
            rgb[(p * 3) + (p < 8 ? 0 : 2)] = 255;
        }

        string text = TerminalGraphics.Sixel(rgb, 2, 7);
        Assert.StartsWith("\u001bP0;1;0q\"1;1;2;7", text, StringComparison.Ordinal);
        Assert.Contains(";2;100;0;0", text, StringComparison.Ordinal);
        Assert.Contains(";2;0;0;100", text, StringComparison.Ordinal);
        Assert.Equal(2, text.Count(c => c == '-'));
        Assert.EndsWith("\u001b\\\n", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Show_draws_charts_as_images_when_asked()
    {
        Write("c.csv", "x,y\n1,2\n2,3\n");
        var output = new StringWriter();
        var engine = SinewEngine.Create(new SinewOptions { BaseDirectory = _dir, Output = output, TerminalGraphics = "kitty" });
        Assert.True(engine.Run("t = read csv \"c.csv\"\nshow t as points").Success);
        Assert.Contains("\u001b_Ga=T,f=100", output.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("┤", output.ToString(), StringComparison.Ordinal);
        Assert.Throws<ArgumentException>(() => SinewEngine.Create(new SinewOptions { TerminalGraphics = "png" }));
    }
}
