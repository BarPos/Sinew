using BarPos.Sinew.Runtime;
using Sinew.Cli;
using Sinew.Engine;
using static Sinew.Tests.Unit.TestHelpers;

namespace Sinew.Tests.Unit;

/// <summary>
/// PLANNED.md 15–24: parsing helpers, sinew serve, read json and unnest, read parquet and arrow, durations,
/// statistics, text and date functions, rename, sample and schema, and exit.
/// </summary>
public sealed class PlannedFeatures2Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sinew-planned2-" + Guid.NewGuid().ToString("N"));

    public PlannedFeatures2Tests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Write(string name, string text)
    {
        string path = Path.Combine(_dir, name);
        File.WriteAllText(path, text);
        return path;
    }

    private SinewResult Run(string code, TextReader? stdin = null)
        => SinewEngine.Create(new SinewOptions { BaseDirectory = _dir, Stdin = stdin }).Run(code);

    private string Printed(string code)
    {
        var output = new StringWriter();
        var result = SinewEngine.Create(new SinewOptions { BaseDirectory = _dir, Output = output, Notes = TextWriter.Null }).Run(code);
        Assert.True(result.Success, result.Error?.Formatted);
        return output.ToString().ReplaceLineEndings("\n");
    }

    private string Display(string code)
    {
        var result = Run(code);
        Assert.True(result.Success, result.Error?.Formatted);
        return result.Display ?? "";
    }

    // ----- parsing helpers (#15) -----

    [Fact]
    public void Parse_helpers_give_missing_when_the_text_does_not_match()
    {
        Assert.Equal("@2026-12-14", Eval("parse_date(\"14.12.2026\", \"dd.MM.yyyy\")"));
        Assert.Equal("missing", Eval("parse_date(\"14.12.2026\")"));
        Assert.Equal("@2026-12-14T08:30", Eval("parse_datetime(\"2026-12-14 08:30\")"));
        Assert.Equal("1234.56", Eval("parse_number(\"1 234,56\", \"pl-PL\")"));
        Assert.Equal("1234.56", Eval("parse_number(\"1.234,56\", \"de\")"));
        Assert.Equal("-1234567.5", Eval("parse_number(\"-1,234,567.5\")"));
        Assert.Equal("missing", Eval("parse_number(\"12,5\")"));
        Assert.Equal("missing", Eval("parse_number(\"1,23,456\")"));
        Assert.Equal("\"4411\"", Eval("extract(\"order #4411\", \"#([0-9]+)\")"));
        Assert.Equal("\"#4411\"", Eval("extract(\"order #4411\", \"#([0-9]+)\", 0)"));
        Assert.Contains("not a valid pattern", Error("matches(\"x\", \"(\")").Message);
        Assert.Contains("group must be", Error("extract(\"ab\", \"(a)\", 5)").Message);
    }

    [Fact]
    public void Parse_number_without_a_locale_follows_the_decimal_setting()
    {
        Write("sinew.toml", "[project]\nname = \"p\"\n\n[settings]\ndecimal = \",\"\n");
        Assert.Equal("12.5", Display("parse_number(\"12,5\")"));
    }

    [Fact]
    public void Parse_helpers_work_per_row_inside_verbs()
    {
        Write("d.csv", "day,amount\n01.02.2026,\"1 200,50\"\n02.02.2026,oops\n");
        Assert.Equal("[@2026-02-01, @2026-02-02] [1200.50, missing]\n",
            Printed("t = read csv \"d.csv\" | derive d = parse_date(day, \"dd.MM.yyyy\"), n = parse_number(amount, \"pl\")\nprint(t.d, t.n)"));
    }

    // ----- sinew serve (#16) -----

    [Fact]
    public void Serve_turns_what_a_script_shows_and_prints_into_one_page()
    {
        Write("s.csv", "k,v\na,1\nb,2\n");
        string file = Write("r.snw", "t = read csv \"s.csv\"\nprint(\"rows\", len(t))\nprint(\"done\")\ntext \"A paragraph.\"\nshow t as table\n");
        string cwd = Directory.GetCurrentDirectory();
        Directory.SetCurrentDirectory(_dir);
        try
        {
            var (html, failed) = ServeCommand.Render(file, "r.snw", null, []);
            Assert.False(failed);
            Assert.Contains("<pre>rows 2\ndone</pre>", html);
            Assert.Contains("<p>A paragraph.</p>", html);
            Assert.Contains("<table", html);
            Assert.Contains("/__sinew/version", html);

            Write("r.snw", "x = nope\n");
            (html, failed) = ServeCommand.Render(file, "r.snw", null, []);
            Assert.True(failed);
            Assert.Contains("unknown name", html);
            Assert.Contains("/__sinew/version", html);
        }
        finally
        {
            Directory.SetCurrentDirectory(cwd);
        }
    }

    [Fact]
    public void A_script_that_shows_one_report_serves_that_report()
    {
        var engine = SinewEngine.Create(new SinewOptions { BaseDirectory = _dir });
        var result = engine.RunAsReport("r = report \"Monthly\" do\n  text \"Hi\"\nend\nshow r", "script");
        Assert.True(result.Success, result.Error?.Formatted);
        string html = System.Text.Encoding.UTF8.GetString(engine.Render(result, OutputFormat.Html));
        Assert.Contains("<h1>Monthly</h1>", html);
    }

    // ----- read json and unnest (#17) -----

    [Fact]
    public void Read_json_turns_objects_into_rows_and_nesting_into_record_and_list_columns()
    {
        Write("a.json", "[{\"id\": 1, \"who\": {\"name\": \"Ala\"}, \"tags\": [\"x\", \"y\"], \"on\": \"2026-01-02\"}, {\"id\": 2, \"who\": null, \"tags\": [], \"extra\": true}]");
        string shown = Display("t = read json \"a.json\"\nschema(t)");
        Assert.Contains("record", shown);
        Assert.Contains("list", shown);
        Assert.Contains("date", shown);
        Assert.Equal("[\"x\", \"y\", missing]", Display("(read json \"a.json\" | unnest tags).tags"));
        Assert.Equal("[\"Ala\", missing]", Display("(read json \"a.json\" | unnest who).who_name"));
        Assert.Equal("[missing, true]", Display("(read json \"a.json\").extra"));
    }

    [Fact]
    public void Read_json_reads_ndjson_paths_and_stdin()
    {
        Write("e.jsonl", "{\"n\": 1}\n{\"n\": 2}\n");
        Assert.Equal("3", Display("sum((read json \"e.jsonl\").n)"));
        Write("w.json", "{\"result\": {\"rows\": [{\"n\": 5}]}}");
        Assert.Equal("5", Display("sum((read json \"w.json\" with { path: \"result.rows\" }).n)"));
        Assert.Contains("nothing at 'rowz'", Run("read json \"w.json\" with { path: \"result.rowz\" }").Error!.Message);
        var piped = Run("sum((read json stdin).n)", new StringReader("[{\"n\": 4}, {\"n\": 6}]"));
        Assert.True(piped.Success, piped.Error?.Formatted);
        Assert.Equal(10m, piped.Value);
        Write("bad.json", "[{\"n\": 1},");
        Assert.Contains("not valid JSON", Run("read json \"bad.json\"").Error!.Message);
    }

    [Fact]
    public void A_json_column_with_mixed_types_becomes_text()
    {
        Write("m.json", "[{\"v\": 1}, {\"v\": \"two\"}, {\"v\": null}]");
        Assert.Equal("[\"1\", \"two\", missing]", Display("(read json \"m.json\").v"));
    }

    // ----- read parquet and arrow (#18) -----

    [Fact]
    public void Snappy_decompresses_literals_and_overlapping_copies()
    {
        // "abcabcabcabc": a literal "abc", then a copy of 9 bytes from 3 back
        byte[] compressed = [12, 0b0000_1000, (byte)'a', (byte)'b', (byte)'c', 0b0001_0101, 3];
        Assert.Equal("abcabcabcabc", System.Text.Encoding.ASCII.GetString(global::Sinew.Engine.Formats.Compression.Snappy(compressed)));
    }

    [Fact]
    public void Lz4_blocks_decompress()
    {
        // literal "ab", then a match of 6 bytes from 2 back
        byte[] block = [0x22, (byte)'a', (byte)'b', 2, 0, 0x10, (byte)'!'];
        Assert.Equal("abababab!", System.Text.Encoding.ASCII.GetString(global::Sinew.Engine.Formats.Compression.Lz4Block(block, 9)));
    }

    [Fact]
    public void Read_parquet_and_arrow_explain_files_they_cannot_read()
    {
        Write("x.parquet", "not parquet");
        Assert.Contains("is not a Parquet file", Run("read parquet \"x.parquet\"").Error!.Message);
        Write("x.arrow", "not arrow");
        Assert.Contains("not an Arrow file", Run("read arrow \"x.arrow\"").Error!.Message);
        Assert.Contains("needs a file name", Run("read parquet stdin").Error!.Message);
    }

    // ----- durations (#19) -----

    [Fact]
    public void Durations_work_with_datetimes_dates_and_numbers()
    {
        Assert.Equal("1 h 30 min", Eval("90 min"));
        Assert.Equal("2 d 1 h", Eval("49 h"));
        Assert.Equal("1.5", Eval("90 min / 1 h"));
        Assert.Equal("@2026-01-01T01:30", Eval("@2026-01-01 + 90 min"));
        Assert.Equal("@2026-01-03", Eval("@2026-01-01 + 2 days"));
        Assert.Equal("1 h 15 min", Eval("@2026-01-01T09:15 - @2026-01-01T08:00"));
        Assert.Equal("true", Eval("2 h > 90 min"));
        Assert.Equal("\"duration\"", Eval("type_of(1 s)"));
        Assert.Contains("cannot add a duration and a number", Error("1 h + 1").Message);
        Assert.Equal("\"kg\"", Eval("unit kg\ntype_of(2 kg)"));
    }

    [Fact]
    public void Duration_columns_sort_sum_and_read_from_csv()
    {
        Write("t.csv", "task,took\na,1:30\nb,45 min\nc,2 h\n");
        Assert.Equal("4 h 15 min", Display("sum((read csv \"t.csv\" as { took: duration }).took)"));
        string top = Display("read csv \"t.csv\" as { took: duration } | top 1 by took desc");
        Assert.Contains("2 h", top);
        Assert.Contains("duration", top);
    }

    [Fact]
    public void A_unit_declared_with_a_time_name_stays_a_quantity()
    {
        Assert.Equal("5 h", Eval("unit h\n2 h + 3 h"));
        Assert.Equal("\"duration\"", Eval("type_of(2 h)"));
    }

    // ----- statistics (#20) -----

    [Fact]
    public void Corr_and_linfit_work_on_lists_and_per_group()
    {
        Assert.Equal("1.0", Eval("corr([1, 2, 3], [2, 4, 6])"));
        Assert.Equal("{slope: 2, intercept: 1, r2: 1}", Eval("linfit([0, 1, 2], [1, 3, 5])"));
        Assert.Contains("same length", Error("corr([1, 2], [1])").Message);
        Assert.Contains("skip na", Error("corr([1, missing, 3], [1, 2, 3])").Hint);
        Assert.Equal("1.0", Eval("corr([1, missing, 3, 4], [2, 9, 6, 8], skip na)"));
        Write("p.csv", "g,x,y\na,1,2\na,2,4\nb,1,3\nb,2,1\n");
        Assert.Equal("[1.0, -1.0]\n", Printed("print((read csv \"p.csv\" | group by g | summarize r = corr(x, y)).r)"));
    }

    [Fact]
    public void Linfit_keeps_units()
    {
        Assert.Equal("{slope: 2 zl, intercept: 1 zl, r2: 1}", Eval("unit zl = currency \"PLN\"\nlinfit([0, 1, 2], [1 zl, 3 zl, 5 zl])"));
    }

    [Fact]
    public void Zscore_outliers_and_bins_give_a_value_per_row()
    {
        Write("v.csv", "v\n1\n2\n3\n4\n100\n");
        Assert.Equal("[false, false, false, false, true] [1.0, 1.0, 1.0, 1.0, 50.5] [0, 0, 0, 0, 100]\n",
            Printed("t = read csv \"v.csv\" | derive z = zscore(v), far = outliers(v), b = bins(v, 2), w = bins(v, width: 10)\nprint(t.far, t.b, t.w)"));
        Assert.Equal("[100]", Eval("outliers([1, 2, 3, 4, 100])"));
        Assert.Equal("[0, 0, 10]", Eval("bins([1, 9, 12], width: 10)"));
        Assert.Contains("not both", Error("bins([1], 2, width: 1)").Message);
        Assert.Contains("belongs in window", Run("read csv \"v.csv\" | summarize z = zscore(v)").Error!.Message);
    }

    // ----- text functions (#21) -----

    [Fact]
    public void Matches_pad_and_format()
    {
        Assert.Equal("true", Eval("matches(\"a1\", \"[0-9]\")"));
        Assert.Equal("\"007\"", Eval("pad(7, 3, \"0\")"));
        Assert.Equal("\"ab   \"", Eval("pad(\"ab\", 5, side: \"right\")"));
        Assert.Contains("side must be", Error("pad(\"ab\", 5, side: \"up\")").Message);
        Assert.Equal("\"1,234.50\"", Eval("format(1234.5, \"#,##0.00\")"));
        Assert.Equal("\"Dec 2026\"", Eval("format(@2026-12-14, \"MMM yyyy\")"));
        Assert.Contains("text is already text", Error("format(\"x\", \"0\")").Message);
    }

    // ----- date functions (#22) -----

    [Fact]
    public void Between_age_and_business_days()
    {
        Assert.Equal("true", Eval("between(@2026-12-14, @2026-12-01, @2026-12-31)"));
        Assert.Equal("false", Eval("between(\"b\", \"c\", \"d\")"));
        Assert.Equal("29", Eval("age(@1997-12-14, on: @2026-12-14)"));
        Assert.Equal("28", Eval("age(@1997-12-15, on: @2026-12-14)"));
        Assert.Equal("5", Eval("business_days(@2026-12-14, @2026-12-20)"));
        Assert.Equal("22", Eval("business_days(@2026-12-01, @2026-12-31, [@2026-12-25])"));
        Assert.Equal("-5", Eval("business_days(@2026-12-20, @2026-12-14)"));
        Assert.Equal("0", Eval("business_days(@2026-12-19, @2026-12-20)"));
    }

    // ----- table functions (#23) -----

    [Fact]
    public void Rename_sample_and_schema()
    {
        Write("r.csv", "a,b\n1,x\n2,y\n3,z\n4,w\n");
        Assert.Equal("[\"one\", \"b\"]", Display("columns(read csv \"r.csv\" | rename one = a)"));
        Assert.Contains("two columns named 'b'", Run("read csv \"r.csv\" | rename b = a").Error!.Message);
        Assert.Contains("unknown column 'c'", Run("read csv \"r.csv\" | rename d = c").Error!.Message);
        Assert.Equal("2", Display("len(read csv \"r.csv\" | sample 2)"));
        Assert.Equal("2", Display("len(read csv \"r.csv\" | sample 0.5)"));
        Assert.Equal(Display("(read csv \"r.csv\" | sample 2, seed: 9).a"), Display("(read csv \"r.csv\" | sample 2, seed: 9).a"));
        Assert.Contains("share between 0 and 1", Run("read csv \"r.csv\" | sample 1.5").Error!.Message);
        Assert.Equal("[\"a\", \"b\"]", Display("(schema(read csv \"r.csv\")).column"));
    }

    // ----- exit (#24) -----

    [Fact]
    public void Exit_stops_the_script_with_a_code()
    {
        var engine = SinewEngine.Create(new SinewOptions());
        var result = engine.Run("print(\"a\")\nexit(3)\nprint(\"b\")");
        Assert.True(result.Success);
        Assert.Equal(3, result.ExitCode);
        Assert.Equal("a\n", result.Output.ReplaceLineEndings("\n"));
        Assert.Equal(0, engine.Run("exit()").ExitCode);
        Assert.Null(engine.Run("1").ExitCode);
    }

    [Fact]
    public void Exit_inside_a_function_or_verb_still_ends_the_script()
    {
        var result = SinewEngine.Create().Run("fn stop(c) = exit(c)\nstop(4)\nprint(\"no\")");
        Assert.Equal(4, result.ExitCode);
    }
}
