using Sinew.Engine;
using Sinew.Engine.Checking;
using BarPos.Sinew.Runtime;
using Sinew.Syntax;

namespace Sinew.Cli.Lsp;

/// <summary>A problem to show in the editor. Lines and characters count from 0, in UTF-16 units, as the protocol does.</summary>
internal sealed record Diagnostic(int StartLine, int StartCharacter, int EndLine, int EndCharacter, string Message, bool IsWarning);

/// <summary>What a completion item is, with the protocol's numbers.</summary>
internal enum CompletionKind
{
    Function = 3,
    Field = 5,
    Variable = 6,
    Keyword = 14,
    Constant = 21,
}

/// <summary>A completion item; lower ranks are listed first.</summary>
internal sealed record Completion(string Label, CompletionKind Kind, int Rank, string? Detail = null);

/// <summary>One open file: its text, and what the checker learned about it.</summary>
internal sealed class Document
{
    /// <summary>Put where the cursor is while checking for completion, so that a half-written line still parses.</summary>
    private const string Placeholder = "__sinew_cursor__";

    private static readonly string[] ContextualWords = ["case", "when", "type", "read", "write", "missing", "skip", "fill", "from", "to"];

    private readonly int[] _lineStarts;
    private CheckInsight? _insight;

    public Document(string uri, string text, CheckInsight? lastGood = null)
    {
        Uri = uri;
        // In a notebook only the code cells are Sinew; the other lines are left blank, so lines and columns still match the file.
        Text = Notebook.IsNotebookPath(uri) ? Notebook.ToProgram(text) : text;
        text = Text;
        Path = ToPath(uri);
        LastGood = lastGood;
        var starts = new List<int> { 0 };
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n')
            {
                starts.Add(i + 1);
            }
        }

        _lineStarts = [.. starts];
    }

    public string Uri { get; }

    public string Text { get; }

    /// <summary>The file's path, for file: addresses; relative file names in the script start from its folder.</summary>
    public string? Path { get; }

    /// <summary>Whether the last check stopped at an error, so names after it were not seen.</summary>
    public bool HasError { get; private set; }

    /// <summary>The name the program binds under <paramref name="offset"/>, with every place it is written; null for anything else.</summary>
    public SymbolInfo? SymbolAt(int offset)
    {
        if (_insight is null || InStringOrComment(offset))
        {
            return null;
        }

        return _insight.SymbolAt(offset) ?? (offset > 0 ? _insight.SymbolAt(offset - 1) : null);
    }

    /// <summary>What the checker learned from the last version of the file that parsed.</summary>
    public CheckInsight? LastGood { get; private set; }

    public int OffsetOf(int line, int character)
    {
        if (line >= _lineStarts.Length)
        {
            return Text.Length;
        }

        int start = _lineStarts[line];
        int end = line + 1 < _lineStarts.Length ? _lineStarts[line + 1] - 1 : Text.Length;
        return Math.Min(start + character, end);
    }

    public (int Line, int Character) PositionOf(int offset)
    {
        offset = Math.Clamp(offset, 0, Text.Length);
        int line = Array.BinarySearch(_lineStarts, offset);
        if (line < 0)
        {
            line = ~line - 1;
        }

        return (line, offset - _lineStarts[line]);
    }

    /// <summary>Checks the file and returns its problems: the first error, if any, and the warnings.</summary>
    public List<Diagnostic> Analyze()
    {
        var (error, warnings, insight) = Check(Text);
        _insight = insight;
        HasError = error is not null;
        if (insight.Builtins.Count > 0)
        {
            LastGood = insight;
        }

        var diagnostics = new List<Diagnostic>();
        foreach (var warning in warnings)
        {
            diagnostics.Add(ToDiagnostic(warning, isWarning: true));
        }

        if (error is not null)
        {
            diagnostics.Add(ToDiagnostic(error, isWarning: false));
        }

        return diagnostics;
    }

    /// <summary>The names worth offering at <paramref name="offset"/>.</summary>
    public List<Completion> Complete(int offset)
    {
        int wordStart = offset;
        while (wordStart > 0 && IsNameChar(Text[wordStart - 1]))
        {
            wordStart--;
        }

        if (InStringOrComment(wordStart))
        {
            return [];
        }

        var insight = InsightFor(offset);
        var items = new List<Completion>();

        // name. → the columns of a table or the fields of a record
        if (wordStart > 0 && Text[wordStart - 1] == '.')
        {
            int targetEnd = wordStart - 1;
            int targetStart = targetEnd;
            while (targetStart > 0 && IsNameChar(Text[targetStart - 1]))
            {
                targetStart--;
            }

            string target = Text[targetStart..targetEnd];
            switch (insight?.TypeOf(target, targetStart))
            {
                case TableT table:
                    items.AddRange(table.Columns.Select(c => new Completion(c.Name, CompletionKind.Field, 0, Detail(c.Type))));
                    break;
                case RecordT record:
                    items.AddRange(record.Fields.Select(f => new Completion(f.Name, CompletionKind.Field, 0, Detail(f.Type))));
                    break;
                case ModuleT module:
                    items.AddRange(module.Module.Members.Select(m => new Completion(
                        m.Key,
                        m.Value is FunctionValue ? CompletionKind.Function : CompletionKind.Constant,
                        0,
                        MemberSignature(module.Module.Name, m.Key, m.Value))));
                    break;
            }

            return items;
        }

        // show … as → the representations, and those plugins in use add
        if (System.Text.RegularExpressions.Regex.IsMatch(LineBefore(wordStart), @"^\s*show\b.*\bas\s+$"))
        {
            items.AddRange(Sinew.Render.ShowRules.Names.Select(n => new Completion(n, CompletionKind.Constant, 0)));
            if (insight is not null)
            {
                items.AddRange(insight.ShowNames.Select(s => new Completion(s.Name, CompletionKind.Constant, 0, s.Description)));
            }

            return items;
        }

        // use → the packages the project has installed
        if (LineBefore(wordStart).TrimEnd() == "use")
        {
            items.AddRange(Packages().Select(p => new Completion(p.Name, CompletionKind.Variable, 0, p.Kind == "plugin" ? "plugin" : "package")));
            return items;
        }

        int before = wordStart - 1;
        while (before >= 0 && Text[before] is ' ' or '\t')
        {
            before--;
        }

        bool afterPipe = before >= 0 && Text[before] == '|';
        if (insight is not null)
        {
            if (!afterPipe && insight.TableAt(offset) is { } table)
            {
                items.AddRange(table.Columns.Select(c => new Completion(c.Name, CompletionKind.Field, 0, Detail(c.Type))));
            }

            var seen = new HashSet<string>(items.Select(i => i.Label), StringComparer.Ordinal);
            foreach (var (name, at, type) in insight.Bindings.Where(b => b.Offset < wordStart).Reverse())
            {
                if (name.Contains(Placeholder, StringComparison.Ordinal) || !seen.Add(name) || afterPipe && type is not FunctionT)
                {
                    continue;
                }

                items.Add(new Completion(name, type is FunctionT ? CompletionKind.Function : CompletionKind.Variable, 1, Detail(type)));
            }

            foreach (var (name, type, isVerb) in insight.Builtins)
            {
                if (!seen.Add(name) || afterPipe && type is not FunctionT)
                {
                    continue;
                }

                var kind = type is FunctionT ? CompletionKind.Function : CompletionKind.Constant;
                items.Add(new Completion(name, kind, afterPipe && isVerb ? 0 : 2, isVerb ? "verb" : null));
            }
        }

        if (!afterPipe)
        {
            items.AddRange(Keywords.All.Concat(ContextualWords).Distinct().Select(k => new Completion(k, CompletionKind.Keyword, 3)));
        }

        return items;
    }

    /// <summary>The name under <paramref name="offset"/> and its type, for hover.</summary>
    public string? Describe(int offset)
    {
        int start = offset;
        while (start > 0 && IsNameChar(Text[start - 1]))
        {
            start--;
        }

        int end = offset;
        while (end < Text.Length && IsNameChar(Text[end]))
        {
            end++;
        }

        if (end == start || InStringOrComment(start))
        {
            return null;
        }

        string word = Text[start..end];
        var insight = _insight is { Builtins.Count: > 0 } ? _insight : LastGood;
        if (insight is null)
        {
            return null;
        }

        bool member = start > 0 && Text[start - 1] == '.';
        if (!member && insight.TableAt(start) is { } verbTable && verbTable.Column(word) is { } column)
        {
            return "column " + Typed(column.Name, column.Type);
        }

        if (member)
        {
            int targetEnd = start - 1;
            int targetStart = targetEnd;
            while (targetStart > 0 && IsNameChar(Text[targetStart - 1]))
            {
                targetStart--;
            }

            return insight.TypeOf(Text[targetStart..targetEnd], targetStart) is ModuleT module && module.Module.TryGet(word, out var memberValue)
                ? MemberSignature(module.Module.Name, word, memberValue)
                : null;
        }

        var type = insight.TypeOf(word, start + 1) ?? insight.Builtins.Where(b => b.Name == word).Select(b => b.Type).FirstOrDefault();
        return type switch
        {
            null => null,
            TableT table => $"{word}: table\n" + string.Join('\n', table.Columns.Select(c => "  " + Typed(c.Name, c.Type))),
            RecordT record => $"{word}: record\n" + string.Join('\n', record.Fields.Select(f => "  " + Typed(f.Name, f.Type))),
            _ => Typed(word, type),
        };
    }

    /// <summary>A package member as it is called, such as <c>charts.box(x, y, color?)</c>, or a chart mark's usage.</summary>
    private static string MemberSignature(string module, string name, Sinew.Engine.Value value) => value switch
    {
        Sinew.Engine.Charts.SyntaxFunction syntax => syntax.Usage,
        FunctionValue function => $"{module}.{name}({string.Join(", ", function.ParameterNames)})",
        _ => $"{module}.{name}: {value.TypeName}",
    };

    /// <summary>The text of the line before <paramref name="offset"/>.</summary>
    private string LineBefore(int offset)
    {
        var (line, _) = PositionOf(offset);
        return Text[_lineStarts[line]..offset];
    }

    private List<(string Name, string Kind)> Packages()
    {
        string? directory = Path is null ? null : System.IO.Path.GetDirectoryName(Path);
        using var engine = SinewEngine.Create(new SinewOptions { BaseDirectory = directory, Output = TextWriter.Null, Notes = TextWriter.Null });
        return [.. engine.AvailablePackages];
    }

    private CheckInsight? InsightFor(int offset)
    {
        var (_, _, insight) = Check(Text.Insert(offset, Placeholder));
        if (insight.Builtins.Count > 0)
        {
            return insight;
        }

        // A later line that does not parse yet: check only up to the end of this line.
        int lineEnd = Text.IndexOf('\n', offset);
        if (lineEnd >= 0)
        {
            (_, _, insight) = Check(Text[..offset] + Placeholder + Text[offset..lineEnd]);
            if (insight.Builtins.Count > 0)
            {
                return insight;
            }
        }

        return _insight is { Builtins.Count: > 0 } ? _insight : LastGood;
    }

    private (SinewError? Error, IReadOnlyList<SinewError> Warnings, CheckInsight Insight) Check(string text)
    {
        var insight = new CheckInsight();
        string? directory = Path is null ? null : System.IO.Path.GetDirectoryName(Path);
        using var engine = SinewEngine.Create(new SinewOptions
        {
            BaseDirectory = directory,
            Output = TextWriter.Null,
            Notes = TextWriter.Null,
        });
        var error = engine.CheckCode(text, Path ?? Uri, insight);
        return (error, error is null ? engine.Warnings : [], insight);
    }

    private Diagnostic ToDiagnostic(SinewError error, bool isWarning)
    {
        string message = error.Hint is null ? error.Message : $"{error.Message}\n{error.Hint}";
        if (error.Line == 0 || error.SourceName != (Path ?? Uri))
        {
            string where = error.Line == 0 ? "" : $"{error.SourceName}:{error.Line}:{error.Column}: ";
            return new Diagnostic(0, 0, 0, 0, where + message, isWarning);
        }

        int line = error.Line - 1;
        int character = error.Column - 1;
        int start = OffsetOf(line, character);
        var (endLine, endCharacter) = PositionOf(start + Math.Max(error.Length, 1));
        if (endLine != line)
        {
            (endLine, endCharacter) = PositionOf(OffsetOf(line, int.MaxValue / 2));
        }

        return new Diagnostic(line, character, endLine, Math.Max(endCharacter, character), message, isWarning);
    }

    private bool InStringOrComment(int offset)
    {
        var (line, _) = PositionOf(offset);
        bool inString = false;
        int braces = 0;
        for (int i = _lineStarts[line]; i < offset; i++)
        {
            char c = Text[i];
            if (inString)
            {
                if (c == '\\')
                {
                    i++;
                }
                else if (c == '{')
                {
                    braces++;
                }
                else if (c == '}' && braces > 0)
                {
                    braces--;
                }
                else if (c == '"' && braces == 0)
                {
                    inString = false;
                }
            }
            else if (c == '"')
            {
                inString = true;
            }
            else if (c == '#')
            {
                return true;
            }
        }

        return inString && braces == 0;
    }

    /// <summary>"name: type", or just the name when the checker cannot know the type before running.</summary>
    private static string Typed(string name, CType type) => type is UnknownT ? name : $"{name}: {type.Name}";

    /// <summary>A type for a completion item's detail, or null when it is not known.</summary>
    private static string? Detail(CType type) => type is UnknownT ? null : type.Name;

    private static bool IsNameChar(char c) => char.IsLetterOrDigit(c) || c == '_';

    private static string? ToPath(string uri)
        => System.Uri.TryCreate(uri, UriKind.Absolute, out var parsed) && parsed.IsFile ? parsed.LocalPath : null;
}
