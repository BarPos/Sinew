using System.Text;

namespace Sinew.Syntax;

/// <summary>
/// <c>sinew fmt</c>: lays out a program in one style. Blocks are indented by two spaces, a line that goes on
/// with <c>|</c> or <c>+</c> one level more, and spaces are normalized around operators, commas and colons.
/// Comments, blank lines (at most one in a row) and line breaks stay where they are; nothing moves to
/// another line, so the formatted program has exactly the same tokens.
/// </summary>
public static class Formatter
{
    private const string Indent = "  ";

    private enum Frame
    {
        Block,
        Case,
        When,
        Bracket,
    }

    /// <summary>
    /// Formats <paramref name="text"/>. Throws a <see cref="SinewException"/> when it does not parse, since
    /// only a valid program can be laid out safely.
    /// </summary>
    public static string Format(string text, string name = "<input>")
    {
        bool crlf = text.Contains("\r\n", StringComparison.Ordinal);
        string normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        var source = new SourceText(normalized, name);
        Parser.ParseProgram(source); // refuse a program with a syntax error
        var all = Lexer.Tokenize(source);
        var tokens = all.Where(t => t.Kind is not (TokenKind.Newline or TokenKind.EndOfFile)).ToList();
        var endsStatement = new HashSet<Token>(); // tokens a statement ends after
        for (int i = 0; i + 1 < all.Count; i++)
        {
            if (all[i + 1].Kind is TokenKind.Newline or TokenKind.EndOfFile && all[i].Kind is not (TokenKind.Newline or TokenKind.Equal or TokenKind.Arrow))
            {
                endsStatement.Add(all[i]);
            }
        }


        var lines = normalized.Split('\n');
        var byLine = new List<Token>[lines.Length];
        for (int i = 0; i < lines.Length; i++)
        {
            byLine[i] = [];
        }

        foreach (var token in tokens)
        {
            byLine[source.GetPosition(token.Span.Start).Line - 1].Add(token);
        }

        var output = new List<(string Code, string? Comment, int CommentColumn)?>();
        var stack = new Stack<Frame>();
        bool elseIf = false;
        int hanging = 0;
        int index = 0; // position of the line's first token in tokens
        for (int l = 0; l < lines.Length; l++)
        {
            string line = lines[l];
            var lineTokens = byLine[l];
            int codeEnd = lineTokens.Count > 0 ? lineTokens[^1].Span.End - LineStart(source, l) : 0;
            int hash = line.IndexOf('#', codeEnd);
            string? comment = hash >= 0 ? line[hash..].TrimEnd() : null;

            if (lineTokens.Count == 0)
            {
                if (comment is null)
                {
                    output.Add(null); // blank line
                }
                else
                {
                    output.Add((Repeat(Math.Max(0, stack.Count + hanging)) + comment, null, 0));
                }

                continue;
            }

            // a line that goes on with | or + is one level in, like the value after a hanging =:
            // monthly =⏎  sales⏎  | where …
            int level = LevelOf(lineTokens[0], stack) +
                (lineTokens[0].Kind is TokenKind.Pipe or TokenKind.Plus ? 1 : hanging);

            var sb = new StringBuilder(Repeat(Math.Max(0, level)));
            for (int i = 0; i < lineTokens.Count; i++)
            {
                var token = lineTokens[i];
                if (i > 0)
                {
                    var previous = lineTokens[i - 1];
                    var beforePrevious = index + i - 2 >= 0 ? tokens[index + i - 2] : null;
                    int gap = token.Span.Start - previous.Span.End;
                    if (Space(beforePrevious, previous, token, gap))
                    {
                        sb.Append(' ');
                    }
                }

                sb.Append(token.Span.Text);
                Track(token, index + i, tokens, stack, ref elseIf);
            }

            index += lineTokens.Count;
            // monthly =⏎ sales | …: the value and the lines that go on with it are indented once more
            if (lineTokens[^1].Kind is TokenKind.Equal or TokenKind.Arrow)
            {
                hanging = 1;
            }
            else if (endsStatement.Contains(lineTokens[^1]))
            {
                hanging = 0;
            }

            output.Add((sb.ToString(), comment, hash));
        }

        return Join(output, crlf);
    }

    /// <summary>True when <paramref name="text"/> is already formatted.</summary>
    public static bool IsFormatted(string text, string name = "<input>") => Format(text, name) == text;

    private static int LineStart(SourceText source, int line)
    {
        int offset = 0;
        for (int i = 0; i < line; i++)
        {
            offset = source.Text.IndexOf('\n', offset) + 1;
        }

        return offset;
    }

    private static string Repeat(int level) => string.Concat(Enumerable.Repeat(Indent, level));

    /// <summary>The indentation of a line from the blocks around it, given its first token.</summary>
    private static int LevelOf(Token first, Stack<Frame> stack)
    {
        var top = stack.Count > 0 ? stack.Peek() : (Frame?)null;
        return first.Kind switch
        {
            TokenKind.End => stack.Count - (top == Frame.When ? 2 : 1),
            TokenKind.Else when top is Frame.When or Frame.Block => stack.Count - 1,
            TokenKind.Identifier when first.Text == "when" && top == Frame.When => stack.Count - 1,
            TokenKind.RParen or TokenKind.RBracket or TokenKind.RBrace when top == Frame.Bracket => stack.Count - 1,
            _ => stack.Count,
        };
    }

    /// <summary>Follows the blocks and brackets a token opens and closes.</summary>
    private static void Track(Token token, int at, List<Token> tokens, Stack<Frame> stack, ref bool elseIf)
    {
        var top = stack.Count > 0 ? stack.Peek() : (Frame?)null;
        switch (token.Kind)
        {
            case TokenKind.LParen or TokenKind.LBracket or TokenKind.LBrace:
                stack.Push(Frame.Bracket);
                break;
            case TokenKind.RParen or TokenKind.RBracket or TokenKind.RBrace when top == Frame.Bracket:
                stack.Pop();
                break;
            case TokenKind.Do:
                if (elseIf)
                {
                    elseIf = false; // else if … do: one end closes the whole chain
                }
                else
                {
                    stack.Push(top == Frame.Case ? Frame.When : Frame.Block);
                }

                break;
            case TokenKind.Else:
                if (top == Frame.When)
                {
                    stack.Pop();
                    stack.Push(Frame.When);
                }

                elseIf = at + 1 < tokens.Count && tokens[at + 1].Kind == TokenKind.If;
                break;
            case TokenKind.End:
                if (top == Frame.When)
                {
                    stack.Pop();
                }

                if (stack.Count > 0 && stack.Peek() is Frame.Block or Frame.Case)
                {
                    stack.Pop();
                }

                break;
            case TokenKind.Identifier when token.Text == "when" && top == Frame.When:
                stack.Pop();
                break;
            case TokenKind.Identifier when token.Text == "case" && at + 1 < tokens.Count && tokens[at + 1] is { Kind: TokenKind.Identifier, Text: "when" }:
                stack.Push(Frame.Case);
                break;
        }
    }

    private static bool IsBinaryOperator(TokenKind kind) => kind is
        TokenKind.Plus or TokenKind.EqualEqual or TokenKind.BangEqual or TokenKind.Less or TokenKind.LessEqual or
        TokenKind.Greater or TokenKind.GreaterEqual or TokenKind.Equal or TokenKind.Pipe or TokenKind.Arrow or TokenKind.PlusMinus;

    /// <summary>True when a minus after <paramref name="before"/> is a sign rather than a subtraction.</summary>
    private static bool IsSign(Token? before) => before is null || before.Kind is not (
        TokenKind.Identifier or TokenKind.Number or TokenKind.String or TokenKind.Date or TokenKind.DateTime or
        TokenKind.True or TokenKind.False or TokenKind.End or TokenKind.RParen or TokenKind.RBracket or TokenKind.RBrace or
        TokenKind.Question);

    /// <summary>Whether a space goes between two tokens on one line; <paramref name="gap"/> is how many characters were between them.</summary>
    private static bool Space(Token? beforePrevious, Token previous, Token current, int gap)
    {
        var p = previous.Kind;
        var c = current.Kind;
        if (c == TokenKind.RBrace)
        {
            return p != TokenKind.LBrace;
        }

        if (p == TokenKind.LBrace)
        {
            return true;
        }

        if (c is TokenKind.Comma or TokenKind.RParen or TokenKind.RBracket or TokenKind.Dot or TokenKind.Colon or TokenKind.Question)
        {
            return false;
        }

        if (p is TokenKind.LParen or TokenKind.LBracket or TokenKind.Dot or TokenKind.Dollar)
        {
            return false;
        }

        if (p is TokenKind.Comma or TokenKind.Colon)
        {
            return true;
        }

        if (p == TokenKind.Minus && IsSign(beforePrevious))
        {
            return false; // -1, x = -amount
        }

        if (c is TokenKind.LParen or TokenKind.LBracket &&
            p is TokenKind.Identifier or TokenKind.RParen or TokenKind.RBracket or TokenKind.String or TokenKind.Question)
        {
            return gap > 0; // f(x) and t[1], but map (a) => … as written
        }

        if (IsBinaryOperator(p) || IsBinaryOperator(c) || c == TokenKind.Minus || p == TokenKind.Minus)
        {
            return true;
        }

        if (p is TokenKind.Star or TokenKind.Slash or TokenKind.Percent || c is TokenKind.Star or TokenKind.Slash or TokenKind.Percent)
        {
            return gap > 0; // kg*m and zl/kg stay tight when written so
        }

        return gap > 0;
    }

    private static string Join(List<(string Code, string? Comment, int CommentColumn)?> lines, bool crlf)
    {
        // trailing comments of consecutive lines that were aligned stay aligned
        var texts = new List<string?>();
        for (int i = 0; i < lines.Count; i++)
        {
            if (lines[i] is not { Comment: not null } first)
            {
                texts.Add(lines[i]?.Code);
                continue;
            }

            int j = i;
            while (j + 1 < lines.Count && lines[j + 1] is { Comment: not null })
            {
                j++;
            }

            var run = lines.Skip(i).Take(j - i + 1).Select(x => x!.Value).ToList();
            bool aligned = run.Count > 1 && run.All(x => x.CommentColumn == run[0].CommentColumn);
            int column = run.Max(x => x.Code.Length) + 2;
            foreach (var item in run)
            {
                texts.Add(item.Code + (aligned ? new string(' ', column - item.Code.Length) : "  ") + item.Comment);
            }

            i = j;
        }

        var sb = new StringBuilder();
        bool previousBlank = true; // drops blank lines at the start
        foreach (string? text in texts)
        {
            if (text is null)
            {
                if (!previousBlank)
                {
                    sb.Append('\n');
                }

                previousBlank = true;
                continue;
            }

            sb.Append(text).Append('\n');
            previousBlank = false;
        }

        string result = sb.ToString().TrimEnd('\n') + "\n";
        if (result == "\n")
        {
            result = "";
        }

        return crlf ? result.Replace("\n", "\r\n", StringComparison.Ordinal) : result;
    }
}
