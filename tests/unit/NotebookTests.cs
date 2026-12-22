using BarPos.Sinew.Runtime;
using Sinew.Cli;
using Sinew.Cli.Lsp;
using Sinew.Syntax;

namespace Sinew.Tests.Unit;

/// <summary>PLANNED.md 29: .snwnb notebooks.</summary>
public sealed class NotebookTests : IDisposable
{
    private const string Text = """
        ---
        title: Sales
        ---
        Intro with **bold** and a [link](https://example.com).

        ```sinew load
        x = 2
        y = x * 3
        ```

        ## Result

        ```sinew
        print("y is {y}")
        y + 1
        ```
        """;

    private readonly string _folder = Directory.CreateTempSubdirectory("sinew-nb-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void Cells_text_code_names_and_title_are_read()
    {
        var notebook = Notebook.Parse(Text);
        Assert.Equal("Sales", notebook.Title);
        Assert.Collection(
            notebook.Cells,
            c => { Assert.False(c.IsCode); Assert.StartsWith("Intro", c.Source, StringComparison.Ordinal); Assert.Equal(4, c.Line); },
            c => { Assert.True(c.IsCode); Assert.Equal("load", c.Name); Assert.Equal("x = 2\ny = x * 3", c.Source); Assert.Equal(7, c.Line); },
            c => { Assert.False(c.IsCode); Assert.Equal("## Result", c.Source); },
            c => { Assert.True(c.IsCode); Assert.Null(c.Name); Assert.Equal(14, c.Line); });
    }

    [Fact]
    public void Other_code_blocks_stay_text()
    {
        var notebook = Notebook.Parse("Look:\n\n```python\nprint(1)\n```\n");
        var cell = Assert.Single(notebook.Cells);
        Assert.False(cell.IsCode);
        Assert.Contains("print(1)", cell.Source, StringComparison.Ordinal);
    }

    [Fact]
    public void The_program_keeps_the_notebooks_line_numbers()
    {
        string program = Notebook.ToProgram(Text);
        string[] lines = program.ReplaceLineEndings("\n").Split('\n');
        Assert.Equal("x = 2", lines[6]);
        Assert.Equal("print(\"y is {y}\")", lines[13]);
        Assert.Equal("", lines[3]);
    }

    [Fact]
    public void Errors_point_at_the_notebook_line()
    {
        string file = Path.Combine(_folder, "bad.snwnb");
        File.WriteAllText(file, "Text\n\n```sinew\nx = 1\nnope + x\n```\n");
        using var engine = SinewEngine.Create(new SinewOptions { Output = TextWriter.Null, Notes = TextWriter.Null });
        var error = engine.RunFile(file).Error;
        Assert.NotNull(error);
        Assert.Equal(5, error.Line);
    }

    [Fact]
    public void A_notebook_runs_as_one_program()
    {
        string file = Path.Combine(_folder, "nb.snwnb");
        File.WriteAllText(file, Text);
        var output = new StringWriter();
        using var engine = SinewEngine.Create(new SinewOptions { Output = output, Notes = TextWriter.Null });
        Assert.Null(engine.RunFile(file).Error);
        Assert.Equal("y is 6", output.ToString().Trim());
    }

    [Fact]
    public void A_notebook_renders_to_html_with_text_code_and_outputs()
    {
        string target = Path.Combine(_folder, "nb.html");
        using var engine = SinewEngine.Create(new SinewOptions { Output = TextWriter.Null, Notes = TextWriter.Null });
        Assert.Empty(engine.SaveNotebook(Text, Path.Combine(_folder, "nb.snwnb"), target));
        string html = File.ReadAllText(target);
        Assert.Contains("<strong>bold</strong>", html, StringComparison.Ordinal);
        Assert.Contains("<a href=\"https://example.com\">link</a>", html, StringComparison.Ordinal);
        Assert.Contains("x = 2", html, StringComparison.Ordinal);
        Assert.Contains("y is 6", html, StringComparison.Ordinal);
        Assert.Contains(">7<", html, StringComparison.Ordinal);
        Assert.Contains("Sales", html, StringComparison.Ordinal);
    }

    [Fact]
    public void A_notebook_renders_to_a_format_a_plugin_writes()
    {
        using var engine = SinewEngine.Create(new SinewOptions { Output = TextWriter.Null, Notes = TextWriter.Null });
        Sinew.Engine.Value? rendered = null;
        engine.Interpreter.Renderers["fake"] = (value, path, options, span) => rendered = value;
        Assert.Empty(engine.SaveNotebook(Text, Path.Combine(_folder, "nb.snwnb"), Path.Combine(_folder, "nb.fake")));
        var report = Assert.IsType<Sinew.Engine.Reports.ReportValue>(rendered);
        Assert.Equal("Sales", report.Title);
    }

    [Fact]
    public void A_format_no_plugin_writes_says_which_plugin_to_add()
    {
        using var engine = SinewEngine.Create(new SinewOptions { Output = TextWriter.Null, Notes = TextWriter.Null });
        var error = Assert.Single(engine.SaveNotebook(Text, Path.Combine(_folder, "nb.snwnb"), Path.Combine(_folder, "nb.pdf")));
        Assert.Contains("no plugin of this project writes .pdf files", error.Message, StringComparison.Ordinal);
        Assert.Contains("sinew add documents", error.Hint, StringComparison.Ordinal);
    }

    [Fact]
    public void A_failing_cell_shows_its_error_and_the_rest_still_run()
    {
        const string text = "```sinew\nnope + 1\n```\n\n```sinew\nprint(\"after\")\n```\n";
        string target = Path.Combine(_folder, "nb.md");
        using var engine = SinewEngine.Create(new SinewOptions { Output = TextWriter.Null, Notes = TextWriter.Null });
        var error = Assert.Single(engine.SaveNotebook(text, Path.Combine(_folder, "nb.snwnb"), target));
        Assert.Equal(2, error.Line);
        string markdown = File.ReadAllText(target);
        Assert.Contains("```sinew\nnope + 1\n```", markdown, StringComparison.Ordinal);
        Assert.Contains("unknown name 'nope'", markdown, StringComparison.Ordinal);
        Assert.Contains("after", markdown, StringComparison.Ordinal);
    }

    [Fact]
    public void Text_cells_are_escaped_and_script_links_refused()
    {
        string target = Path.Combine(_folder, "nb.html");
        using var engine = SinewEngine.Create(new SinewOptions { Output = TextWriter.Null, Notes = TextWriter.Null });
        engine.SaveNotebook("A <b> & [x](javascript:alert(1))\n", Path.Combine(_folder, "nb.snwnb"), target);
        string html = File.ReadAllText(target);
        Assert.Contains("A &lt;b&gt; &amp;", html, StringComparison.Ordinal);
        Assert.DoesNotContain("href=\"javascript", html, StringComparison.Ordinal);
    }

    [Fact]
    public void The_language_server_checks_only_the_code_cells()
    {
        string uri = new Uri(Path.Combine(_folder, "nb.snwnb")).AbsoluteUri;
        var document = new Document(uri, "# Title with words that are not Sinew\n\n```sinew\nx = 1\ny = x + nope\n```\n");
        var diagnostic = Assert.Single(document.Analyze());
        Assert.False(diagnostic.IsWarning);
        Assert.Equal(4, diagnostic.StartLine);
    }

    [Fact]
    public void Sinew_test_runs_notebooks_against_their_golden_output()
    {
        string file = Path.Combine(_folder, "nb.snwnb");
        File.WriteAllText(file, Text);
        File.WriteAllText(Path.Combine(_folder, "nb.out"), "y is 6\n");
        Assert.Null(TestCommand.RunOne(file, update: false));
        File.WriteAllText(Path.Combine(_folder, "nb.out"), "y is 7\n");
        Assert.NotNull(TestCommand.RunOne(file, update: false));
    }
}
