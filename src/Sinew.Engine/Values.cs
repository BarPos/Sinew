using System.Collections.Immutable;
using Sinew.Syntax;
using Sinew.Types;

namespace Sinew.Engine;

/// <summary>Every Sinew value is immutable.</summary>
public abstract record Value
{
    public abstract string TypeName { get; }
}

/// <summary>An exact decimal number, the default number type.</summary>
public sealed record NumberValue(decimal Value) : Value
{
    public override string TypeName => "number";
}

/// <summary>A binary floating-point number, used only when asked for.</summary>
public sealed record FloatValue(double Value) : Value
{
    public override string TypeName => "float";
}

public sealed record TextValue(string Value) : Value
{
    public override string TypeName => "text";
}

public sealed record BoolValue(bool Value) : Value
{
    public static readonly BoolValue True = new(true);
    public static readonly BoolValue False = new(false);

    public static BoolValue Of(bool value) => value ? True : False;

    public override string TypeName => "bool";
}

public sealed record DateValue(DateOnly Value) : Value
{
    public override string TypeName => "date";
}

public sealed record DateTimeValue(DateTime Value) : Value
{
    public override string TypeName => "datetime";
}

public sealed record ListValue(ImmutableArray<Value> Items) : Value
{
    public override string TypeName => "list";

    /// <summary>The column this list was taken from (<c>monthly.total</c>), so show can draw it as a column.</summary>
    public string? Column { get; init; }
}

/// <summary>A record keeps its fields in the order they were written.</summary>
public sealed record RecordValue(ImmutableArray<KeyValuePair<string, Value>> Fields) : Value
{
    public override string TypeName => "record";

    public bool TryGet(string name, out Value value)
    {
        foreach (var field in Fields)
        {
            if (field.Key == name)
            {
                value = field.Value;
                return true;
            }
        }

        value = NothingValue.Instance;
        return false;
    }
}

/// <summary>A missing value: a blank CSV cell, a left join with no match, or an optional argument that was not given.</summary>
public sealed record MissingValue : Value
{
    public static readonly MissingValue Instance = new();

    public override string TypeName => "missing";
}

public enum PeriodKind
{
    Day,
    Week,
    Month,
    Quarter,
    Year,
}

/// <summary>A calendar period such as 2026-11 (a month) or 2026-Q4. It sorts and prints as a period, not a number.</summary>
public sealed record PeriodValue(PeriodKind Kind, DateOnly Start) : Value
{
    public override string TypeName => "period";

    public static PeriodValue Of(PeriodKind kind, DateOnly date) => kind switch
    {
        PeriodKind.Day => new(kind, date),
        PeriodKind.Week => new(kind, date.AddDays(-(((int)date.DayOfWeek + 6) % 7))),
        PeriodKind.Month => new(kind, new DateOnly(date.Year, date.Month, 1)),
        PeriodKind.Quarter => new(kind, new DateOnly(date.Year, ((date.Month - 1) / 3 * 3) + 1, 1)),
        _ => new(kind, new DateOnly(date.Year, 1, 1)),
    };

    public override string ToString() => Kind switch
    {
        PeriodKind.Day => Start.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
        PeriodKind.Week => $"{System.Globalization.ISOWeek.GetYear(Start.ToDateTime(TimeOnly.MinValue))}-W{System.Globalization.ISOWeek.GetWeekOfYear(Start.ToDateTime(TimeOnly.MinValue)):00}",
        PeriodKind.Month => Start.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture),
        PeriodKind.Quarter => $"{Start.Year}-Q{(Start.Month - 1) / 3 + 1}",
        _ => Start.Year.ToString(System.Globalization.CultureInfo.InvariantCulture),
    };
}

/// <summary>What a <c>column</c> parameter holds: the name of a column, which behaves like the column inside verbs.</summary>
public sealed record ColumnRefValue(string Column) : Value
{
    public override string TypeName => "column";
}

/// <summary>A type used as a value, as in <c>ask("Rows?", type: int)</c>.</summary>
public sealed record TypeValue(SinewType Type) : Value
{
    public override string TypeName => "type";
}

/// <summary>The value of statements that produce nothing, such as print().</summary>
public sealed record NothingValue : Value
{
    public static readonly NothingValue Instance = new();

    public override string TypeName => "nothing";
}

public abstract record FunctionValue(string Name) : Value
{
    public override string TypeName => "function";

    public abstract IReadOnlyList<string> ParameterNames { get; }
}

public sealed record UserFunction(
    FunctionStatement Declaration,
    Environment Closure,
    IReadOnlyList<SinewType?> ParameterTypes) : FunctionValue(Declaration.Name)
{
    public override IReadOnlyList<string> ParameterNames => [.. Declaration.Parameters.Select(p => p.Name)];
}

/// <summary>
/// A function written in C#. Parameter names ending in '?' are optional; a name starting with '...' takes the rest.
/// </summary>
public sealed record BuiltinFunction(string FunctionName, IReadOnlyList<string> Parameters, Func<CallContext, Value> Body)
    : FunctionValue(FunctionName)
{
    public override IReadOnlyList<string> ParameterNames => Parameters;
}

/// <summary>What a built-in function receives: its arguments by parameter position, and where it was called from.</summary>
public sealed class CallContext
{
    public CallContext(Interpreter interpreter, TextSpan span, Value?[] arguments, TextSpan[] argumentSpans, ImmutableArray<Value> rest)
    {
        Interpreter = interpreter;
        Span = span;
        Arguments = arguments;
        ArgumentSpans = argumentSpans;
        Rest = rest;
    }

    public Interpreter Interpreter { get; }

    public TextSpan Span { get; }

    public Value?[] Arguments { get; }

    public TextSpan[] ArgumentSpans { get; }

    public ImmutableArray<Value> Rest { get; }

    public Value? this[int index] => Arguments[index];

    public TextSpan SpanOf(int index) => index < ArgumentSpans.Length && ArgumentSpans[index].Length > 0 ? ArgumentSpans[index] : Span;

    public SinewException Error(string message, int? argument = null, string? hint = null)
        => SinewException.Runtime(message, argument is int i ? SpanOf(i) : Span, hint);
}
