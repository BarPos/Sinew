namespace Sinew.Syntax;

/// <summary>The text of one program or REPL input, with a name used in error messages.</summary>
public sealed class SourceText
{
    private readonly int[] _lineStarts;

    public SourceText(string text, string name = "<input>")
    {
        Text = text;
        Name = name;
        _lineStarts = ComputeLineStarts(text);
    }

    public string Text { get; }

    public string Name { get; }

    public int LineCount => _lineStarts.Length;

    /// <summary>Returns the 1-based line and column of an offset.</summary>
    public (int Line, int Column) GetPosition(int offset)
    {
        offset = Math.Clamp(offset, 0, Text.Length);
        int index = Array.BinarySearch(_lineStarts, offset);
        if (index < 0)
        {
            index = ~index - 1;
        }

        return (index + 1, offset - _lineStarts[index] + 1);
    }

    /// <summary>Returns the text of a 1-based line without its line break.</summary>
    public string GetLineText(int line)
    {
        int start = _lineStarts[line - 1];
        int end = line < _lineStarts.Length ? _lineStarts[line] : Text.Length;
        return Text[start..end].TrimEnd('\r', '\n');
    }

    private static int[] ComputeLineStarts(string text)
    {
        var starts = new List<int> { 0 };
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n')
            {
                starts.Add(i + 1);
            }
        }

        return [.. starts];
    }
}

/// <summary>A range of characters in a <see cref="SourceText"/>.</summary>
public readonly record struct TextSpan(SourceText Source, int Start, int Length)
{
    public int End => Start + Length;

    /// <summary>The source text this span covers.</summary>
    public string Text => Source.Text.Substring(Start, Length);

    public static TextSpan FromBounds(SourceText source, int start, int end) => new(source, start, end - start);

    /// <summary>A span from the start of this one to the end of <paramref name="other"/>.</summary>
    public TextSpan To(TextSpan other) => FromBounds(Source, Start, Math.Max(End, other.End));

    public override string ToString()
    {
        var (line, column) = Source.GetPosition(Start);
        return $"{Source.Name}:{line}:{column}";
    }
}
