using Sinew.Engine;

namespace Sinew.Render;

/// <summary>
/// Picks the representation <c>show</c> prints. In milestone 1 every value is a scalar, list or
/// record, shown in its source-like form; tables, sparklines and charts arrive in milestones 2 and 3.
/// </summary>
public static class ShowRenderer
{
    public static string Render(Value value) => value switch
    {
        NothingValue => "",
        _ => ValueText.Repr(value),
    };

    /// <summary>What the REPL echoes after an expression, or null to print nothing.</summary>
    public static string? Echo(Value value) => value is NothingValue ? null : Render(value);
}
