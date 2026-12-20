using System.Collections.Immutable;
using Sinew.Engine.Tables;
using Sinew.Syntax;
using Sinew.Types;

namespace Sinew.Engine.Checking;

/// <summary>
/// A type as the checker sees it. The checker is gradual: <see cref="UnknownT"/> stands for anything it
/// cannot work out before running (a column whose type only the data shows), and nothing unknown is an error.
/// </summary>
public abstract record CType
{
    public abstract string Name { get; }

    public override string ToString() => Name;

    /// <summary>The type of a value that already exists, such as a builtin or an earlier REPL binding.</summary>
    public static CType Of(Value value) => value switch
    {
        NumberValue n => new NumberT(n.Unit),
        FloatValue => NumberT.Float,
        TextValue => SimpleT.Text,
        BoolValue => SimpleT.Bool,
        DateValue => SimpleT.Date,
        DateTimeValue => SimpleT.DateTime,
        DurationValue => SimpleT.Duration,
        MissingValue => SimpleT.Missing,
        MixedMoneyValue mixed => new MixedT(mixed.Amounts[0].Unit!),
        ListValue list => new ListT(Join(list.Items.Take(100).Select(Of))),
        RecordValue record => new RecordT([.. record.Fields.Select(f => (f.Key, Of(f.Value)))]),
        TableValue table => new TableT(
            [.. table.Schema.Columns.Select(c => new ColumnT(c.Name, Of(c.Type), c.Nullable))],
            table.IsGrouped ? table.GroupKeys : []),
        ColumnRefValue column => new ColumnRefT(column.Column),
        UserFunction user => new FunctionT(null, user.Declaration),
        FunctionValue function => new FunctionT(function, null),
        ModuleValue module => new ModuleT(module),
        SchemaValue schema => new SchemaT(schema),
        _ => UnknownT.Instance,
    };

    public static CType Of(ColumnType type) => type.Kind switch
    {
        ColumnKind.Number => new NumberT(type.Unit),
        ColumnKind.Float => NumberT.Float,
        ColumnKind.Text => SimpleT.Text,
        ColumnKind.Bool => SimpleT.Bool,
        ColumnKind.Date => SimpleT.Date,
        ColumnKind.DateTime => SimpleT.DateTime,
        ColumnKind.Duration => SimpleT.Duration,
        _ => UnknownT.Instance,
    };

    /// <summary>The type a declared type gives a value; <paramref name="nullable"/> is true for <c>T?</c>.</summary>
    public static CType Of(SinewType type, out bool nullable)
    {
        nullable = false;
        if (type is OptionalType optional)
        {
            nullable = true;
            type = optional.Inner;
        }

        return type switch
        {
            QuantityType quantity => new NumberT(quantity.Unit),
            DecimalType or IntType => NumberT.Plain,
            FloatType => NumberT.Float,
            ColumnParameterType => new ColumnRefT(null),
            SimpleType { TypeName: "text" } => SimpleT.Text,
            SimpleType { TypeName: "bool" } => SimpleT.Bool,
            SimpleType { TypeName: "date" } => SimpleT.Date,
            SimpleType { TypeName: "datetime" } => SimpleT.DateTime,
            SimpleType { TypeName: "duration" } => SimpleT.Duration,
            _ => UnknownT.Instance,
        };
    }

    /// <summary>The type that covers both: the same type, the larger of two units of one kind, or unknown.</summary>
    public static CType Join(CType a, CType b)
    {
        if (a == b)
        {
            return a;
        }

        if (a is NumberT { Kind: NumberKind.Decimal, UnitKnown: true } x && b is NumberT { Kind: NumberKind.Decimal, UnitKnown: true } y &&
            x.Unit is not null && y.Unit is not null && x.Unit.SameDimension(y.Unit))
        {
            return new NumberT(Unit.Larger(x.Unit, y.Unit));
        }

        if (a is SimpleT { Name: "missing" })
        {
            return b;
        }

        return b is SimpleT { Name: "missing" } ? a : UnknownT.Instance;
    }

    public static CType Join(IEnumerable<CType> types)
    {
        CType? result = null;
        foreach (var type in types)
        {
            result = result is null ? type : Join(result, type);
        }

        return result ?? UnknownT.Instance;
    }
}

/// <summary>A package brought in with use; its members have the types of their values.</summary>
/// <summary>A named schema, <c>type Sale = { … }</c>.</summary>
public sealed record SchemaT(SchemaValue Schema) : CType
{
    public override string Name => "schema";
}

public sealed record ModuleT(ModuleValue Module) : CType
{
    public override string Name => "package";
}

public sealed record UnknownT : CType
{
    public static readonly UnknownT Instance = new();

    public override string Name => "any";
}

public enum NumberKind
{
    Decimal,
    Float,
    Unknown,
}

/// <summary>A number. <see cref="UnitKnown"/> is false when the unit (or its absence) is not known.</summary>
public sealed record NumberT(Unit? Unit, NumberKind Kind = NumberKind.Decimal, bool UnitKnown = true) : CType
{
    public static readonly NumberT Plain = new((Unit?)null);
    public static readonly NumberT Float = new((Unit?)null, NumberKind.Float);
    public static readonly NumberT Any = new((Unit?)null, NumberKind.Unknown, UnitKnown: false);

    /// <summary>True when this is a decimal number whose unit (or lack of one) is known.</summary>
    public bool Certain => Kind == NumberKind.Decimal && UnitKnown;

    public override string Name => Kind == NumberKind.Float ? "float" : Unit?.Name ?? "number";
}

/// <summary>A sum of amounts in different currencies, allowed only on its way into <c>to</c>. <see cref="First"/> is the first currency.</summary>
public sealed record MixedT(Unit First) : CType
{
    public override string Name => "mixed currencies";
}

/// <summary>Text, bool, date, datetime or missing.</summary>
public sealed record SimpleT(string TypeName) : CType
{
    public static readonly SimpleT Text = new("text");
    public static readonly SimpleT Bool = new("bool");
    public static readonly SimpleT Date = new("date");
    public static readonly SimpleT DateTime = new("datetime");
    public static readonly SimpleT Missing = new("missing");
    public static readonly SimpleT Duration = new("duration");

    public override string Name => TypeName;
}

public sealed record ListT(CType Item) : CType
{
    public override string Name => "list";
}

/// <summary>A record. <see cref="Fields"/> is default when its fields are not known.</summary>
public sealed record RecordT(ImmutableArray<(string Name, CType Type)> Fields) : CType
{
    public override string Name => "record";

    public CType? Field(string name) => Fields.IsDefault ? null : Fields.FirstOrDefault(f => f.Name == name).Type;
}

/// <summary>A column of a table as the checker knows it.</summary>
public sealed record ColumnT(string Name, CType Type, bool Nullable = false);

/// <summary>A table whose columns are known before running.</summary>
public sealed record TableT(ImmutableArray<ColumnT> Columns, ImmutableArray<string> GroupKeys) : CType
{
    public override string Name => "table";

    public bool IsGrouped => !GroupKeys.IsDefaultOrEmpty;

    public ColumnT? Column(string name) => Columns.FirstOrDefault(c => c.Name == name);

    public bool Has(string name) => Column(name) is not null;

    public IEnumerable<string> Names => Columns.Select(c => c.Name);

    public TableT With(string name, CType type)
    {
        var column = new ColumnT(name, type);
        int at = Columns.Select(c => c.Name).ToList().IndexOf(name);
        return this with { Columns = at >= 0 ? Columns.SetItem(at, column) : Columns.Add(column) };
    }

    public bool Equals(TableT? other) => other is not null && Columns.SequenceEqual(other.Columns) && GroupKeys.SequenceEqual(other.GroupKeys);

    public override int GetHashCode() => Columns.Length;
}

/// <summary>The value of a <c>column</c> parameter: the name of a column, or null when it is not known.</summary>
public sealed record ColumnRefT(string? Column) : CType
{
    public override string Name => "column";
}

/// <summary>A function: a built-in one (<see cref="Builtin"/>) or one written in the program (<see cref="Declaration"/>).</summary>
public sealed record FunctionT(FunctionValue? Builtin, FunctionStatement? Declaration) : CType
{
    public override string Name => "function";
}

/// <summary>Names in scope while checking, with their types.</summary>
public sealed class CheckScope
{
    private readonly Dictionary<string, CType> _names = new(StringComparer.Ordinal);

    public CheckScope(CheckScope? parent = null)
    {
        Parent = parent;
    }

    public CheckScope? Parent { get; }

    public IEnumerable<string> LocalNames => _names.Keys;

    public void Define(string name, CType type) => _names[name] = type;

    /// <summary>The scope, this one or an outer one, where <paramref name="name"/> is bound; null when it is not.</summary>
    public CheckScope? Owner(string name)
    {
        for (var scope = this; scope is not null; scope = scope.Parent)
        {
            if (scope._names.ContainsKey(name))
            {
                return scope;
            }
        }

        return null;
    }

    public bool TryGet(string name, out CType type)
    {
        for (var scope = this; scope is not null; scope = scope.Parent)
        {
            if (scope._names.TryGetValue(name, out type!))
            {
                return true;
            }
        }

        type = UnknownT.Instance;
        return false;
    }

    public IEnumerable<string> AllNames()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var scope = this; scope is not null; scope = scope.Parent)
        {
            foreach (string name in scope._names.Keys)
            {
                if (seen.Add(name))
                {
                    yield return name;
                }
            }
        }
    }
}
