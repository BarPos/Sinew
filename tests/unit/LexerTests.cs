using Sinew.Syntax;

namespace Sinew.Tests.Unit;

public class LexerTests
{
    private static List<TokenKind> Kinds(string text) => [.. Lexer.Tokenize(new SourceText(text)).Select(t => t.Kind)];

    [Fact]
    public void Numbers_allow_underscores_and_are_exact_decimals()
    {
        var tokens = Lexer.Tokenize(new SourceText("1_000 0.1"));
        Assert.Equal(1000m, tokens[0].Value);
        Assert.Equal(0.1m, tokens[1].Value);
    }

    [Fact]
    public void Newline_is_dropped_before_a_line_starting_with_pipe_or_plus()
    {
        Assert.Equal(
            [TokenKind.Identifier, TokenKind.Pipe, TokenKind.Identifier, TokenKind.Plus, TokenKind.Number, TokenKind.Newline, TokenKind.EndOfFile],
            Kinds("x\n  | f\n  + 1\n"));
    }

    [Fact]
    public void Newlines_inside_brackets_are_ignored()
    {
        Assert.Equal(
            [TokenKind.LBracket, TokenKind.Number, TokenKind.Comma, TokenKind.Number, TokenKind.RBracket, TokenKind.Newline, TokenKind.EndOfFile],
            Kinds("[1,\n 2\n]"));
    }

    [Fact]
    public void Identifiers_may_use_polish_letters_and_backticks()
    {
        var tokens = Lexer.Tokenize(new SourceText("ilość `order id`"));
        Assert.Equal("ilość", tokens[0].Value);
        Assert.Equal("order id", tokens[1].Value);
        Assert.All(tokens.Take(2), t => Assert.Equal(TokenKind.Identifier, t.Kind));
    }

    [Fact]
    public void Dates_and_datetimes_start_with_at()
    {
        var tokens = Lexer.Tokenize(new SourceText("@2026-12-13 @2026-12-13T08:30"));
        Assert.Equal(new DateOnly(2026, 12, 13), tokens[0].Value);
        Assert.Equal(new DateTime(2026, 12, 13, 8, 30, 0), tokens[1].Value);
    }

    [Fact]
    public void Comments_run_to_the_end_of_the_line()
    {
        Assert.Equal([TokenKind.Number, TokenKind.Newline, TokenKind.EndOfFile], Kinds("1 # one\n# only a comment\n"));
    }

    [Fact]
    public void Every_token_knows_its_line_and_column()
    {
        var tokens = Lexer.Tokenize(new SourceText("a = 1\n  b = 2"));
        var b = tokens.First(t => t.Text == "b");
        Assert.Equal((2, 3), b.Span.Source.GetPosition(b.Span.Start));
    }

    [Fact]
    public void Unterminated_text_is_an_error_at_the_opening_quote()
    {
        var ex = Assert.Throws<SinewException>(() => Lexer.Tokenize(new SourceText("x = \"abc")));
        Assert.Equal(4, ex.Span!.Value.Start);
    }

    [Fact]
    public void String_interpolation_records_expression_ranges()
    {
        var token = Lexer.Tokenize(new SourceText("\"a{x}b\""))[0];
        var parts = Assert.IsType<List<StringPart>>(token.Value);
        Assert.Equal(3, parts.Count);
        Assert.IsType<InterpolationStringPart>(parts[1]);
    }
}
