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
