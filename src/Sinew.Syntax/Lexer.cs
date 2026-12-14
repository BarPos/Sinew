using System.Globalization;
using System.Text;

namespace Sinew.Syntax;

/// <summary>
/// Turns source text into tokens. A newline ends a statement, except inside brackets
/// or when the next line starts with <c>|</c> or <c>+</c>.
/// </summary>
public sealed class Lexer
{
    private readonly SourceText _source;
    private readonly string _text;
    private readonly int _end;
    private readonly List<Token> _tokens = [];
    private int _pos;
    private int _depth;

    private Lexer(SourceText source, int start, int end)
    {
        _source = source;
        _text = source.Text;
        _pos = start;
        _end = end;
    }

    public static IReadOnlyList<Token> Tokenize(SourceText source) => Tokenize(source, 0, source.Text.Length);

    public static IReadOnlyList<Token> Tokenize(SourceText source, int start, int end)
    {
        var lexer = new Lexer(source, start, end);
        lexer.Run();
        return JoinContinuationLines(lexer._tokens);
    }

    private char Current => _pos < _end ? _text[_pos] : '\0';

    private char PeekChar(int offset = 1) => _pos + offset < _end ? _text[_pos + offset] : '\0';

    private void Run()
    {
        while (_pos < _end)
        {
            char c = Current;
            if (c is ' ' or '\t' or '\r')
            {
                _pos++;
            }
            else if (c == '#')
            {
                while (_pos < _end && Current != '\n')
                {
                    _pos++;
                }
            }
            else if (c == '\n')
            {
                if (_depth == 0 && _tokens.Count > 0 && _tokens[^1].Kind != TokenKind.Newline)
                {
                    Add(TokenKind.Newline, _pos, _pos + 1);
                }

                _pos++;
            }
            else if (char.IsAsciiDigit(c))
            {
                LexNumber();
            }
            else if (c == '"')
            {
                LexString();
            }
            else if (c == '@')
            {
                LexDate();
            }
            else if (c == '`')
            {
                LexQuotedIdentifier();
            }
            else if (char.IsLetter(c) || c == '_')
            {
                LexWord();
            }
            else
            {
                LexOperator();
            }
        }

        if (_tokens.Count > 0 && _tokens[^1].Kind != TokenKind.Newline)
        {
            Add(TokenKind.Newline, _end, _end);
        }

        Add(TokenKind.EndOfFile, _end, _end);
    }

    /// <summary>Removes newlines that are followed by a line starting with | or +.</summary>
    private static List<Token> JoinContinuationLines(List<Token> tokens)
    {
        var result = new List<Token>(tokens.Count);
        for (int i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].Kind == TokenKind.Newline && i + 1 < tokens.Count &&
                tokens[i + 1].Kind is TokenKind.Pipe or TokenKind.Plus)
            {
                continue;
            }

            result.Add(tokens[i]);
        }

        return result;
    }

    private void Add(TokenKind kind, int start, int end, object? value = null)
        => _tokens.Add(new Token(kind, TextSpan.FromBounds(_source, start, end), _text[start..end], value));

    private SinewException Error(string message, int start, int end, string? hint = null, bool incomplete = false)
        => SinewException.Syntax(message, TextSpan.FromBounds(_source, start, end), hint, incomplete);

    private void LexNumber()
    {
        int start = _pos;
        ReadDigits();
        if (Current == '.' && char.IsAsciiDigit(PeekChar()))
        {
            _pos++;
            ReadDigits();
        }

        string raw = _text[start.._pos].Replace("_", "", StringComparison.Ordinal);
        if (!decimal.TryParse(raw, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal value))
        {
            throw Error("this number is too large; decimals hold up to about ±7.9 × 10^28", start, _pos);
        }

        Add(TokenKind.Number, start, _pos, value);
    }

    private void ReadDigits()
    {
        while (char.IsAsciiDigit(Current) || (Current == '_' && char.IsAsciiDigit(PeekChar())))
        {
            _pos++;
        }
    }

    private void LexString()
    {
        int start = _pos;
        _pos++; // opening quote
        var parts = new List<StringPart>();
        var literal = new StringBuilder();

        while (true)
        {
            if (_pos >= _end || Current == '\n')
            {
                throw Error("this text is missing its closing quote", start, _pos, "add a \" at the end");
            }

            char c = Current;
            if (c == '"')
            {
                _pos++;
                break;
            }

            if (c == '\\')
            {
                char next = PeekChar();
                char? escaped = next switch
                {
                    'n' => '\n',
                    't' => '\t',
                    'r' => '\r',
                    '"' => '"',
                    '\\' => '\\',
                    '{' => '{',
                    '}' => '}',
                    _ => null,
                };
                if (escaped is null)
                {
                    throw Error($"unknown escape '\\{next}'", _pos, Math.Min(_pos + 2, _end), "use \\n, \\t, \\\", \\\\, \\{ or \\}");
                }

                literal.Append(escaped.Value);
                _pos += 2;
                continue;
            }

            if (c == '{')
            {
                if (literal.Length > 0)
                {
                    parts.Add(new LiteralStringPart(literal.ToString()));
                    literal.Clear();
                }

                int exprStart = _pos + 1;
                int exprEnd = FindInterpolationEnd(exprStart);
                if (exprEnd == exprStart)
                {
                    throw Error("empty {} in text", _pos, exprEnd + 1, "put an expression inside, or write \\{ for a brace");
                }

                parts.Add(new InterpolationStringPart(exprStart, exprEnd));
                _pos = exprEnd + 1;
                continue;
            }

            literal.Append(c);
            _pos++;
        }

        if (literal.Length > 0 || parts.Count == 0)
        {
            parts.Add(new LiteralStringPart(literal.ToString()));
        }

        Add(TokenKind.String, start, _pos, parts);
    }

    private int FindInterpolationEnd(int pos)
    {
        int depth = 0;
        bool inString = false;
        while (pos < _end && _text[pos] != '\n')
        {
            char c = _text[pos];
            if (inString)
            {
                if (c == '\\')
                {
                    pos++;
                }
                else if (c == '"')
                {
                    inString = false;
                }
            }
            else if (c == '"')
            {
                inString = true;
            }
            else if (c == '{')
            {
                depth++;
            }
            else if (c == '}')
            {
                if (depth == 0)
                {
                    return pos;
                }

                depth--;
            }

            pos++;
        }

        throw Error("this { has no matching }", pos - 1 < 0 ? 0 : Math.Max(0, pos - 1), pos);
    }

    private void LexDate()
    {
        int start = _pos;
        _pos++;
        int bodyStart = _pos;
        while (_pos < _end && (char.IsAsciiDigit(Current) || Current is '-' or ':' or 'T'))
        {
            _pos++;
        }

        string body = _text[bodyStart.._pos];
        string[] dateFormats = ["yyyy-MM-dd"];
        string[] dateTimeFormats = ["yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd'T'HH:mm:ss"];
        if (DateOnly.TryParseExact(body, dateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            Add(TokenKind.Date, start, _pos, date);
        }
        else if (DateTime.TryParseExact(body, dateTimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dateTime))
        {
            Add(TokenKind.DateTime, start, _pos, dateTime);
        }
        else
        {
            throw Error($"'@{body}' is not a valid date", start, Math.Max(_pos, start + 1), "write dates as @2026-12-13 or @2026-12-13T08:30");
        }
    }

    private void LexQuotedIdentifier()
    {
        int start = _pos;
        _pos++;
        while (_pos < _end && Current != '`' && Current != '\n')
        {
            _pos++;
        }

        if (Current != '`')
        {
            throw Error("this name is missing its closing backtick", start, _pos);
        }

        string name = _text[(start + 1).._pos];
        _pos++;
        if (name.Length == 0)
        {
            throw Error("empty name between backticks", start, _pos);
        }

        Add(TokenKind.Identifier, start, _pos, name);
    }

    private void LexWord()
    {
        int start = _pos;
        while (_pos < _end && (char.IsLetterOrDigit(Current) || Current == '_'))
        {
            _pos++;
        }

        string word = _text[start.._pos];
        if (Keywords.TryGet(word, out var kind))
        {
            Add(kind, start, _pos, word);
        }
        else
        {
            Add(TokenKind.Identifier, start, _pos, word);
        }
    }

    private void LexOperator()
    {
        int start = _pos;
        char c = Current;
        char next = PeekChar();
        (TokenKind kind, int length) = c switch
        {
            '|' => (TokenKind.Pipe, 1),
            '+' when next == '/' && PeekChar(2) == '-' => (TokenKind.PlusMinus, 3),
            '+' => (TokenKind.Plus, 1),
            '±' => (TokenKind.PlusMinus, 1),
            '-' => (TokenKind.Minus, 1),
            '*' => (TokenKind.Star, 1),
            '/' => (TokenKind.Slash, 1),
            '%' => (TokenKind.Percent, 1),
            '=' when next == '=' => (TokenKind.EqualEqual, 2),
            '=' when next == '>' => (TokenKind.Arrow, 2),
            '=' => (TokenKind.Equal, 1),
            '!' when next == '=' => (TokenKind.BangEqual, 2),
            '<' when next == '=' => (TokenKind.LessEqual, 2),
            '<' => (TokenKind.Less, 1),
            '>' when next == '=' => (TokenKind.GreaterEqual, 2),
            '>' => (TokenKind.Greater, 1),
            '(' => (TokenKind.LParen, 1),
            ')' => (TokenKind.RParen, 1),
            '[' => (TokenKind.LBracket, 1),
            ']' => (TokenKind.RBracket, 1),
            '{' => (TokenKind.LBrace, 1),
            '}' => (TokenKind.RBrace, 1),
            ',' => (TokenKind.Comma, 1),
            '.' => (TokenKind.Dot, 1),
            ':' => (TokenKind.Colon, 1),
            '$' => (TokenKind.Dollar, 1),
            '?' => (TokenKind.Question, 1),
            _ => (TokenKind.EndOfFile, 0),
        };

        if (length == 0)
        {
            string? hint = c switch
            {
                '!' => "use 'not' for negation and != for not-equal",
                '&' => "use 'and'",
                '\'' => "text uses double quotes: \"like this\"",
                _ => null,
            };
            throw Error($"unexpected character '{c}'", start, start + 1, hint);
        }

        if (kind is TokenKind.LParen or TokenKind.LBracket or TokenKind.LBrace)
        {
            _depth++;
        }
        else if (kind is TokenKind.RParen or TokenKind.RBracket or TokenKind.RBrace && _depth > 0)
        {
            _depth--;
        }

        _pos += length;
        Add(kind, start, _pos);
    }
}
