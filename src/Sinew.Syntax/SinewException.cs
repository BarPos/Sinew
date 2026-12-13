namespace Sinew.Syntax;

public enum ErrorKind
{
    Syntax,
    Type,
    Runtime,

    /// <summary>An expect check found data that breaks it.</summary>
    Check,
}

/// <summary>An error in a Sinew program, pointing at the place in the source where it happened.</summary>
public class SinewException : Exception
{
    public SinewException(ErrorKind kind, string message, TextSpan? span = null, string? hint = null, bool isIncompleteInput = false)
        : base(message)
    {
        Kind = kind;
        Span = span?.Source is null ? null : span; // a made-up value (a chart built by show) has no position
        Hint = hint;
        IsIncompleteInput = isIncompleteInput;
    }

    public ErrorKind Kind { get; }

    public TextSpan? Span { get; }

    /// <summary>A suggested fix, such as "did you mean 'amount'?".</summary>
    public string? Hint { get; }

    /// <summary>True when the input ended too early; the REPL then asks for another line.</summary>
    public bool IsIncompleteInput { get; }

    /// <summary>More lines printed after the location, such as the rows that broke an expect check.</summary>
    public string? Details { get; init; }

    public static SinewException Syntax(string message, TextSpan span, string? hint = null, bool incomplete = false)
        => new(ErrorKind.Syntax, message, span, hint, incomplete);

    public static SinewException Runtime(string message, TextSpan? span, string? hint = null)
        => new(ErrorKind.Runtime, message, span, hint);
}
