using System.Globalization;
using Sinew.Syntax;

namespace Sinew.Types;

/// <summary>A Sinew type as written in an annotation. The full type checker arrives in milestone 4.</summary>
public abstract record SinewType
{
    public abstract string Name { get; }

    public override string ToString() => Name;
}

public sealed record AnyType : SinewType
{
    public static readonly AnyType Instance = new();

    public override string Name => "any";
}

/// <summary>An exact decimal. With <see cref="Places"/> set, values are rounded once when stored.</summary>
public sealed record DecimalType(int? Places, RoundingMode Mode) : SinewType
{
    public static readonly DecimalType Unscaled = new(null, RoundingMode.Nearest);

    public override string Name => Places switch
    {
        null => "number",
        int p when Mode == RoundingMode.Nearest => $"dec({p.ToString(CultureInfo.InvariantCulture)})",
        int p => $"dec({p.ToString(CultureInfo.InvariantCulture)}, round: {Rounding.Name(Mode)})",
    };

    public decimal Apply(decimal value) => Places is int places ? Rounding.Round(value, places, Mode) : value;
}

public sealed record FloatType : SinewType
{
    public static readonly FloatType Instance = new();

    public override string Name => "float";
}

public sealed record SimpleType(string TypeName) : SinewType
{
    public override string Name => TypeName;
}

/// <summary>A whole number. Values are exact decimals with no fractional part; a fraction is an error, not rounded.</summary>
public sealed record IntType : SinewType
{
    public static readonly IntType Instance = new();

    public override string Name => "int";
}

/// <summary>A file or folder path. Its values are text.</summary>
public sealed record PathType : SinewType
{
    public static readonly PathType Instance = new();

    public override string Name => "path";
}

/// <summary>A column parameter: <c>fn f(t, value: column)</c> receives a column name, not a value.</summary>
public sealed record ColumnParameterType : SinewType
{
    public static readonly ColumnParameterType Instance = new();

    public override string Name => "column";
}

/// <summary><c>T?</c>: a value that may be missing.</summary>
public sealed record OptionalType(SinewType Inner) : SinewType
{
    public override string Name => Inner.Name + "?";
}

/// <summary>Turns a <see cref="TypeExpr"/> from the parser into a <see cref="SinewType"/>.</summary>
public static class TypeResolver
{
    private static readonly string[] SimpleNames = ["text", "bool", "date", "datetime", "list", "record", "function"];
    private static readonly string[] AllNames = ["any", "number", "decimal", "dec", "float", "int", "path", "column", .. SimpleNames];

    public static SinewType Resolve(TypeExpr type)
    {
        var resolved = ResolveRequired(type);
        if (type.Optional)
        {
            if (resolved is ColumnParameterType or AnyType)
            {
                throw Error($"'{type.Name}' cannot be marked optional with ?", type.Span);
            }

            return new OptionalType(resolved);
        }

        return resolved;
    }

    private static SinewType ResolveRequired(TypeExpr type)
    {
        switch (type.Name)
        {
            case "any":
                NoArguments(type);
                return AnyType.Instance;
            case "number" or "decimal":
                NoArguments(type);
                return DecimalType.Unscaled;
            case "float":
                NoArguments(type);
                return FloatType.Instance;
            case "dec":
                return ResolveDec(type);
            case "int":
                NoArguments(type);
                return IntType.Instance;
            case "path":
                NoArguments(type);
                return PathType.Instance;
            case "column":
                NoArguments(type);
                return ColumnParameterType.Instance;
            default:
                if (SimpleNames.Contains(type.Name))
                {
                    NoArguments(type);
                    return new SimpleType(type.Name);
                }

                throw new SinewException(
                    ErrorKind.Type,
                    $"unknown type '{type.Name}'",
                    type.Span,
                    Suggestions.DidYouMean(type.Name, AllNames) ?? "known types: " + string.Join(", ", AllNames));
        }
    }

    private static DecimalType ResolveDec(TypeExpr type)
    {
        int? places = null;
        var mode = RoundingMode.Nearest;
        foreach (var argument in type.Arguments)
        {
            if (argument.Name is null or "places")
            {
                if (places is not null)
                {
                    throw Error("dec() takes the number of places once", argument.Span);
                }

                if (argument.Value is not NumberExpr { Value: var value } || value != decimal.Truncate(value) ||
                    value < 0 || value > Rounding.MaxPlaces)
                {
                    throw Error($"decimal places must be a whole number from 0 to {Rounding.MaxPlaces}", argument.Value.Span);
                }

                places = (int)value;
            }
            else if (argument.Name == "round")
            {
                if (argument.Value is not NameExpr { Name: var modeName } || !Rounding.TryParseMode(modeName, out mode))
                {
                    string? written = (argument.Value as NameExpr)?.Name;
                    string? hint = written is null ? null : Suggestions.DidYouMean(written, Rounding.ModeNames);
                    throw Error("unknown rounding mode", argument.Value.Span, hint ?? "use one of: " + string.Join(", ", Rounding.ModeNames));
                }
            }
            else
            {
                throw Error($"dec() has no option '{argument.Name}'", argument.Span, "write dec(2) or dec(2, round: even)");
            }
        }

        if (places is null)
        {
            throw Error("dec() needs the number of decimal places", type.Span, "write dec(2) for two places");
        }

        return new DecimalType(places, mode);
    }

    private static void NoArguments(TypeExpr type)
    {
        if (type.Arguments.Count > 0)
        {
            throw Error($"type '{type.Name}' takes no arguments", type.Span);
        }
    }

    private static SinewException Error(string message, TextSpan span, string? hint = null)
        => new(ErrorKind.Type, message, span, hint);
}
