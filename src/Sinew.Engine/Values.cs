using System.Collections.Immutable;
using Sinew.Syntax;
using Sinew.Types;

namespace Sinew.Engine;

/// <summary>Every Sinew value is immutable.</summary>
public abstract record Value
{
    public abstract string TypeName { get; }
}

/// <summary>An exact decimal number, the default number type. With a <see cref="Unit"/> it is a quantity: 12.5 zl.</summary>
public sealed record NumberValue(decimal Value) : Value
{
    public NumberValue(decimal value, Unit? unit)
        : this(value)
    {
        Unit = unit;
    }

    /// <summary>The unit of a quantity, or null for a plain number.</summary>
    public Unit? Unit { get; init; }

    public override string TypeName => Unit?.Name ?? "number";

    /// <summary>The same unit with another value: round(12.345 zl) keeps zl.</summary>
    public NumberValue With(decimal value) => new(value, Unit);
}

/// <summary>
/// A sum of amounts in different currencies, such as 10 zl + 5 eur. It cannot be used until it is
/// converted with <c>| to zl using rates</c>; the type checker allows it only there.
/// </summary>
public sealed record MixedMoneyValue(ImmutableArray<NumberValue> Amounts) : Value
{
    public override string TypeName => "mixed currencies";
}

/// <summary>
/// A measured number with an error margin, <c>12.0 ± 0.4</c>. <see cref="Error"/> is in the unit of
/// <see cref="Center"/> and never negative. Arithmetic propagates the margin as if errors were independent.
/// </summary>
public sealed record UncertainValue(NumberValue Center, decimal Error) : Value
{
    public override string TypeName => "uncertain " + Center.TypeName;

    public NumberValue ErrorValue => Center.With(Error);
}

/// <summary>A unit used as a value, as in <c>to zl</c>.</summary>
public sealed record UnitValue(Unit Unit) : Value
{
    public override string TypeName => "unit";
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

    /// <summary>The table the column was taken from, so explain can trace it.</summary>
    public Tables.TableValue? Table { get; init; }
}

/// <summary>A record keeps its fields in the order they were written.</summary>
public sealed record RecordValue(ImmutableArray<KeyValuePair<string, Value>> Fields) : Value
{
    public override string TypeName => "record";

    /// <summary>For a row taken from a table (<c>monthly[1]</c>): the table and the 0-based row, so why can trace it.</summary>
    public (Tables.TableValue Table, int Row)? Origin { get; init; }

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

/// <summary>
/// A secret from .env, the environment or <c>ask secret</c>. It can be passed to readers but is never shown,
/// printed, joined into text or saved: anywhere it would appear, Sinew writes ****.
/// </summary>
public sealed record SecretValue(string Name, string Secret) : Value
{
    public const string Mask = "****";

    public override string TypeName => "secret";

    public override string ToString() => Mask;
}

/// <summary>A package brought in with <c>use</c>: its public top-level names.</summary>
public sealed record ModuleValue(string Name, ImmutableArray<KeyValuePair<string, Value>> Members) : Value
{
    public override string TypeName => "package";

    public bool TryGet(string name, out Value value)
    {
        foreach (var member in Members)
        {
            if (member.Key == name)
            {
                value = member.Value;
                return true;
            }
        }

        value = NothingValue.Instance;
        return false;
    }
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
    /// <summary>
    /// True for functions such as fill that handle missing values themselves. Inside table verbs, other
    /// built-in functions return missing when an argument is missing.
    /// </summary>
    public bool AcceptsMissing { get; init; }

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

/// <summary>
/// A span of time, <c>90 min</c> or <c>3 h</c>. Durations add to datetimes and dates, and the difference of
/// two datetimes is one. Divide by a unit of time for a plain number: <c>d / 1 h</c>.
/// </summary>
public sealed record DurationValue(TimeSpan Value) : Value
{
    public override string TypeName => "duration";
}

/// <summary>
/// <c>type Sale = { amount: zl dec(2), date: date }</c>: column types with a name, for <c>read … as Sale</c>.
/// </summary>
public sealed record SchemaValue(string Name, IReadOnlyList<ColumnTypeDecl> Columns) : Value
{
    public override string TypeName => "schema";

    public override string ToString()
        => $"type {Name} = {{ {string.Join(", ", Columns.Select(c => $"{c.Name}: {c.Type.Span.Text}"))} }}";
}
