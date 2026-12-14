using System.Globalization;
using Sinew.Types;

namespace Sinew.Engine.Tables;

public enum ColumnKind
{
    Number,
    Float,
    Text,
    Bool,
    Date,
    DateTime,
    Period,

    /// <summary>Numbers with an error margin, <c>12.0 ± 0.4</c>; the unit is the unit of the values.</summary>
    Uncertain,

    /// <summary>Spans of time, <c>90 min</c>.</summary>
    Duration,

    /// <summary>Records, such as nested objects read from JSON; <c>unnest</c> turns their fields into columns.</summary>
    Record,

    /// <summary>Lists, such as arrays read from JSON; <c>unnest</c> gives each item a row of its own.</summary>
    List,

    /// <summary>Not known until the plan runs, such as a column computed by a user function.</summary>
    Unknown,
}

/// <summary>
/// The type of a column. Numbers may carry a fixed number of places (<c>dec(2)</c>) and a unit
/// (<c>zl</c>); periods carry their kind.
/// </summary>
public sealed record ColumnType(ColumnKind Kind, DecimalType? Decimal = null, PeriodKind Period = PeriodKind.Day, Unit? Unit = null)
{
    public static readonly ColumnType Number = new(ColumnKind.Number);
    public static readonly ColumnType Float = new(ColumnKind.Float);
    public static readonly ColumnType Text = new(ColumnKind.Text);
    public static readonly ColumnType Bool = new(ColumnKind.Bool);
    public static readonly ColumnType Date = new(ColumnKind.Date);
    public static readonly ColumnType DateTime = new(ColumnKind.DateTime);
    public static readonly ColumnType Duration = new(ColumnKind.Duration);
    public static readonly ColumnType Record = new(ColumnKind.Record);
    public static readonly ColumnType List = new(ColumnKind.List);
    public static readonly ColumnType Unknown = new(ColumnKind.Unknown);

    public string Name => Kind switch
    {
        ColumnKind.Number when Unit is not null && Decimal is { Places: not null } dec => Unit.Name + " " + dec.Name,
        ColumnKind.Number when Unit is not null => Unit.Name,
        ColumnKind.Number when Decimal is { Places: not null } dec => dec.Name,
        ColumnKind.Number => "number",
        ColumnKind.Float => "float",
        ColumnKind.Text => "text",
        ColumnKind.Bool => "bool",
        ColumnKind.Date => "date",
        ColumnKind.DateTime => "datetime",
        ColumnKind.Duration => "duration",
        ColumnKind.Record => "record",
        ColumnKind.List => "list",
        ColumnKind.Period => Period.ToString().ToLowerInvariant(),
        ColumnKind.Uncertain => Unit is null ? "number ± error" : Unit.Name + " ± error",
        _ => "?",
    };

    public static ColumnType Of(Value value) => value switch
    {
        NumberValue { Unit: null } => Number,
        NumberValue n => new ColumnType(ColumnKind.Number, Unit: n.Unit),
        UncertainValue u => new ColumnType(ColumnKind.Uncertain, Unit: u.Center.Unit),
        FloatValue => Float,
        TextValue => Text,
        BoolValue => Bool,
        DateValue => Date,
        DateTimeValue => DateTime,
        DurationValue => Duration,
        RecordValue => Record,
        ListValue => List,
        PeriodValue p => new ColumnType(ColumnKind.Period, Period: p.Kind),
        _ => Unknown,
    };

    /// <summary>The column type for a declared Sinew type, as in <c>as { amount: dec(2) }</c>.</summary>
    public static ColumnType? FromSinewType(SinewType type) => type switch
    {
        OptionalType optional => FromSinewType(optional.Inner),
        QuantityType quantity => FromSinewType(quantity.Number) is { } number ? number with { Unit = quantity.Unit } : null,
        DecimalType dec => new ColumnType(ColumnKind.Number, dec.Places is null ? null : dec),
        IntType => new ColumnType(ColumnKind.Number, new DecimalType(0, RoundingMode.Nearest)),
        FloatType => Float,
        PathType => Text,
        SimpleType { TypeName: "text" } => Text,
        SimpleType { TypeName: "bool" } => Bool,
        SimpleType { TypeName: "date" } => Date,
        SimpleType { TypeName: "datetime" } => DateTime,
        SimpleType { TypeName: "duration" } => Duration,
        SimpleType { TypeName: "record" } => Record,
        SimpleType { TypeName: "list" } => List,
        _ => null,
    };

    public override string ToString() => Name;
}

public sealed record ColumnInfo(string Name, ColumnType Type, bool Nullable = false)
{
    public string TypeLabel => Type.Name + (Nullable ? "?" : "");
}

/// <summary>The names and types of a table's columns, in order.</summary>
public sealed class Schema
{
    private readonly Dictionary<string, int> _index;

    public Schema(IEnumerable<ColumnInfo> columns)
    {
        Columns = [.. columns];
        _index = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < Columns.Count; i++)
        {
            _index.TryAdd(Columns[i].Name, i);
        }
    }

    public IReadOnlyList<ColumnInfo> Columns { get; }

    public IEnumerable<string> Names => Columns.Select(c => c.Name);

    public int Count => Columns.Count;

    public bool Has(string name) => _index.ContainsKey(name);

    public int IndexOf(string name) => _index.TryGetValue(name, out int i) ? i : -1;

    public ColumnInfo this[string name] => Columns[_index[name]];

    public string Describe() => string.Join(", ", Names);

    public static string Plural(long count, string word)
        => $"{count.ToString(CultureInfo.InvariantCulture)} {word}{(count == 1 ? "" : "s")}";
}
