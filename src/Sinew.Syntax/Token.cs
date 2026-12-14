namespace Sinew.Syntax;

public enum TokenKind
{
    Number,
    String,
    Date,
    DateTime,
    Identifier,
    True,
    False,

    // Keywords
    And,
    Args,
    As,
    By,
    Do,
    Else,
    End,
    Expect,
    Fn,
    If,
    In,
    Is,
    Live,
    Not,
    Or,
    Report,
    Show,
    Unit,
    Use,
    Warn,
    Watch,
    Where,

    // Operators and punctuation
    Pipe,
    Plus,
    Minus,
    Star,
    Slash,
    Percent,
    EqualEqual,
    BangEqual,
    Less,
    LessEqual,
    Greater,
    GreaterEqual,
    Equal,
    LParen,
    RParen,
    LBracket,
    RBracket,
    LBrace,
    RBrace,
    Comma,
    Dot,
    Colon,
    Dollar,
    Question,
    Arrow,
    PlusMinus,

    Newline,
    EndOfFile,
}

/// <summary>A token. <see cref="Value"/> holds the parsed literal: decimal, string parts, DateOnly, DateTime or identifier name.</summary>
public sealed record Token(TokenKind Kind, TextSpan Span, string Text, object? Value = null)
{
    public string Describe() => Kind switch
    {
        TokenKind.Newline => "end of line",
        TokenKind.EndOfFile => "end of input",
        TokenKind.String => "text",
        TokenKind.Number => $"number {Text}",
        TokenKind.Identifier => $"name '{Text}'",
        _ when Keywords.IsKeyword(Kind) => $"keyword '{Text}'",
        _ => $"'{Text}'",
    };
}

/// <summary>A piece of a string literal: plain text, or an interpolated expression between braces.</summary>
public abstract record StringPart;

public sealed record LiteralStringPart(string Text) : StringPart;

/// <summary>An interpolation; <see cref="Start"/> and <see cref="End"/> are offsets of the expression inside the braces.</summary>
public sealed record InterpolationStringPart(int Start, int End) : StringPart;

public static class Keywords
{
    private static readonly Dictionary<string, TokenKind> Map = new(StringComparer.Ordinal)
    {
        ["and"] = TokenKind.And,
        ["args"] = TokenKind.Args,
        ["as"] = TokenKind.As,
        ["by"] = TokenKind.By,
        ["do"] = TokenKind.Do,
        ["else"] = TokenKind.Else,
        ["end"] = TokenKind.End,
        ["expect"] = TokenKind.Expect,
        ["fn"] = TokenKind.Fn,
        ["if"] = TokenKind.If,
        ["in"] = TokenKind.In,
        ["is"] = TokenKind.Is,
        ["live"] = TokenKind.Live,
        ["not"] = TokenKind.Not,
        ["or"] = TokenKind.Or,
        ["report"] = TokenKind.Report,
        ["show"] = TokenKind.Show,
        ["unit"] = TokenKind.Unit,
        ["use"] = TokenKind.Use,
        ["warn"] = TokenKind.Warn,
        ["watch"] = TokenKind.Watch,
        ["where"] = TokenKind.Where,
        ["true"] = TokenKind.True,
        ["false"] = TokenKind.False,
    };

    public static bool TryGet(string word, out TokenKind kind) => Map.TryGetValue(word, out kind);

    public static bool IsKeyword(TokenKind kind) => kind is >= TokenKind.And and <= TokenKind.Where;

    public static IEnumerable<string> All => Map.Keys;
}
