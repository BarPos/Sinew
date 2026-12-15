using Sinew.Syntax;

namespace Sinew.Tests.Unit;

/// <summary>PLANNED.md 8: sinew fmt.</summary>
public sealed class FormatterTests
{
    [Theory]
    [InlineData("x=1+2*3\n", "x = 1 + 2*3\n")]
    [InlineData("x = 1 + 2 * 3\n", "x = 1 + 2 * 3\n")]
    [InlineData("f( a ,b )\n", "f(a, b)\n")]
    [InlineData("r = {a:1,b : [1,2]}\n", "r = { a: 1, b: [1, 2] }\n")]
    [InlineData("e = {}\n", "e = {}\n")]
    [InlineData("y = -1\nz = 3 - -x\n", "y = -1\nz = 3 - -x\n")]
    [InlineData("t = s|where a>0|select a\n", "t = s | where a > 0 | select a\n")]
    [InlineData("v = $x .y\n", "v = $x.y\n")]
    [InlineData("n: text ? = missing\n", "n: text? = missing\n")]
    [InlineData("w = 3 kg*m\nq = 4 zl/kg\n", "w = 3 kg*m\nq = 4 zl/kg\n")]
    [InlineData("d = xs | map x=>x*2\n", "d = xs | map x => x*2\n")]
    [InlineData("u = 12.0 +/- 0.4\n", "u = 12.0 +/- 0.4\n")]
    public void Spaces_are_normalized(string input, string expected) => Assert.Equal(expected, Formatter.Format(input));

    [Fact]
    public void Blocks_are_indented_by_two_spaces()
    {
        const string input = "fn f(x) do\ny = x\nif y > 1 do\nprint(y)\nelse\nprint(0)\nend\nend\n";
        const string expected = "fn f(x) do\n  y = x\n  if y > 1 do\n    print(y)\n  else\n    print(0)\n  end\nend\n";
        Assert.Equal(expected, Formatter.Format(input));
    }

    [Fact]
    public void Else_if_chains_close_with_one_end()
    {
        const string input = "x = if a do\n1\nelse if b do\n2\nelse\n3\nend\nshow x\n";
        const string expected = "x = if a do\n  1\nelse if b do\n  2\nelse\n  3\nend\nshow x\n";
        Assert.Equal(expected, Formatter.Format(input));
    }

    [Fact]
    public void Case_branches_line_up()
    {
        const string input = "size = case\nwhen n > 100 do \"big\"\nwhen n > 10 do\n\"mid\"\nelse \"small\"\nend\nshow size\n";
        const string expected = "size = case\n  when n > 100 do \"big\"\n  when n > 10 do\n    \"mid\"\n  else \"small\"\nend\nshow size\n";
        Assert.Equal(expected, Formatter.Format(input));
    }

    [Fact]
    public void Pipelines_and_hanging_values_go_one_level_in()
    {
        const string input = "monthly =\nsales\n| where a > 0\n    | sort a\nother = sales\n| head 3\n";
        const string expected = "monthly =\n  sales\n  | where a > 0\n  | sort a\nother = sales\n  | head 3\n";
        Assert.Equal(expected, Formatter.Format(input));
    }

    [Fact]
    public void Brackets_over_several_lines_are_indented()
    {
        const string input = "xs = [\n1,\n2,\n]\nr = {\na: 1,\n}\n";
        const string expected = "xs = [\n  1,\n  2,\n]\nr = {\n  a: 1,\n}\n";
        Assert.Equal(expected, Formatter.Format(input));
    }

    [Fact]
    public void Comments_and_single_blank_lines_stay()
    {
        const string input = "\n\n# head\nx = 1   # one\n\n\n\ny = 2\n  # inside\n\n";
        const string expected = "# head\nx = 1  # one\n\ny = 2\n# inside\n";
        Assert.Equal(expected, Formatter.Format(input));
    }

    [Fact]
    public void Aligned_trailing_comments_stay_aligned()
    {
        const string input = "a: int = 1          # one\nlonger_name = 2     # two\n";
        const string expected = "a: int = 1       # one\nlonger_name = 2  # two\n";
        Assert.Equal(expected, Formatter.Format(input));
    }

    [Fact]
    public void Text_and_hashes_in_strings_are_left_alone()
    {
        const string input = "s = \"a  #  b {x+1}\"   # real comment\n";
        Assert.Equal("s = \"a  #  b {x+1}\"  # real comment\n", Formatter.Format(input));
    }

    [Fact]
    public void Windows_line_endings_are_kept()
        => Assert.Equal("x = 1\r\ny = 2\r\n", Formatter.Format("x=1\r\ny=2\r\n"));

    [Fact]
    public void A_program_with_a_syntax_error_is_refused()
        => Assert.Throws<SinewException>(() => Formatter.Format("fn f(x) do\n"));

    /// <summary>Every golden case and example: formatting keeps every token and is stable.</summary>
    [Fact]
    public void Formatting_keeps_the_tokens_and_is_stable()
    {
        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var files = Directory.EnumerateFiles(Path.Combine(root, "tests", "golden"), "*.snw", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(Path.Combine(root, "examples"), "*.snw", SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .ToList();
        Assert.NotEmpty(files);
        int formatted = 0;
        foreach (string file in files)
        {
            string text = File.ReadAllText(file);
            string once;
            try
            {
                once = Formatter.Format(text, file);
            }
            catch (SinewException)
            {
                continue; // the error cases
            }

            formatted++;
            Assert.Equal(once, Formatter.Format(once, file));
            Assert.Equal(Tokens(text), Tokens(once));
        }

        Assert.True(formatted > 50, $"only {formatted} files formatted");
    }

    private static List<string> Tokens(string text)
        => [.. Lexer.Tokenize(new SourceText(text.Replace("\r\n", "\n", StringComparison.Ordinal), "x")).Select(t => $"{t.Kind}:{(t.Kind == TokenKind.Newline ? "" : t.Text)}")];
}
