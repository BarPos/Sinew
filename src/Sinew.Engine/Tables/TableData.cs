using System.Collections.Immutable;
using System.Globalization;
using Apache.Arrow;
using Apache.Arrow.Types;
using Sinew.Syntax;
using ArrowSchema = Apache.Arrow.Schema;

namespace Sinew.Engine.Tables;

/// <summary>
/// A materialized table: an Arrow record batch plus the Sinew column types. Columns are read into
/// Sinew values on demand, and every executor step builds new Arrow arrays for its result.
/// </summary>
public sealed class TableData
{
    private const string PeriodKey = "sinew.period";
    private const string PlacesKey = "sinew.places";
    private const string RoundKey = "sinew.round";
    private const string UnitKey = "sinew.unit";
    private const string DurationKey = "sinew.duration";

    private readonly Value[]?[] _values;

    private TableData(Schema schema, RecordBatch batch, ImmutableArray<string> sources)
    {
        Schema = schema;
        Batch = batch;
        Sources = sources;
        _values = new Value[]?[schema.Count];
    }

    public Schema Schema { get; }

    /// <summary>The Arrow data. Decimals are Decimal128 (Decimal256 when 38 digits are not enough).</summary>
    public RecordBatch Batch { get; }

    /// <summary>The files this table was read from, for previews and, later, provenance.</summary>
    public ImmutableArray<string> Sources { get; }

    public int RowCount => Batch.Length;

    public Value[] Column(int index) => _values[index] ??= Read(Batch.Column(index), Schema.Columns[index].Type);

    public Value[] Column(string name) => Column(Schema.IndexOf(name));

    public Value Get(int row, string name) => Column(name)[row];

    /// <summary>Builds a table from columns of values. Types are inferred unless declared; mixed types are an error.</summary>
    public static TableData FromColumns(
        IReadOnlyList<string> names,
        IReadOnlyList<Value[]> columns,
        ImmutableArray<string> sources,
        IReadOnlyList<ColumnType?>? declared = null,
        int? rowCount = null)
    {
        int rows = rowCount ?? (columns.Count == 0 ? 0 : columns[0].Length);
        var infos = new List<ColumnInfo>(names.Count);
        var fields = new List<Field>(names.Count);
        var arrays = new List<IArrowArray>(names.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < names.Count; i++)
        {
            if (!seen.Add(names[i]))
            {
                throw SinewException.Runtime($"the result would have two columns named '{names[i]}'", null, "give one of them another name");
            }

            var type = declared?[i] is { Kind: not ColumnKind.Unknown } d ? d : InferType(names[i], columns[i]);
            bool nullable = columns[i].Any(v => v is MissingValue);
            var (field, array) = Build(names[i], type, nullable, columns[i]);
            infos.Add(new ColumnInfo(names[i], type, nullable));
            fields.Add(field);
            arrays.Add(array);
        }

        var schema = new ArrowSchema(fields, null);
        var table = new TableData(new Schema(infos), new RecordBatch(schema, arrays, rows), sources);
        for (int i = 0; i < names.Count; i++)
        {
            // Keep the values we already have, so the next step does not convert them back from Arrow.
            if (infos[i].Type.Kind is not ColumnKind.Number)
            {
                table._values[i] = columns[i];
            }
        }

        return table;
    }

    /// <summary>A table with the given rows of this one, in the given order.</summary>
    public TableData Take(int[] rows)
    {
        var columns = new List<Value[]>(Schema.Count);
        for (int c = 0; c < Schema.Count; c++)
        {
            var source = Column(c);
            var taken = new Value[rows.Length];
            for (int r = 0; r < rows.Length; r++)
            {
                taken[r] = source[rows[r]];
            }

            columns.Add(taken);
        }

        return FromColumns([.. Schema.Names], columns, Sources, [.. Schema.Columns.Select(c => (ColumnType?)c.Type)], rows.Length);
    }

    public static ColumnType InferType(string name, Value[] values)
    {
        ColumnType? type = null;
        foreach (var value in values)
        {
            if (value is MissingValue)
            {
                continue;
            }

            if (value is MixedMoneyValue mixed)
            {
                throw Operators.MixedColumn(name, mixed.Amounts[0].Unit!, null);
            }

            var current = ColumnType.Of(value);
            if (current.Kind == ColumnKind.Unknown)
            {
                throw SinewException.Runtime(
                    $"column '{name}' would hold a {value.TypeName}",
                    null,
                    "columns hold numbers, text, bools, dates, datetimes, durations, periods, records and lists");
            }

            if (type is null)
            {
                type = current;
            }
            else if (type.Kind is ColumnKind.Number or ColumnKind.Uncertain && current.Kind == type.Kind && type.Unit != current.Unit)
            {
                if (type.Unit is null || current.Unit is null || !type.Unit.SameDimension(current.Unit))
                {
                    throw SinewException.Runtime(
                        $"column '{name}' mixes {type.Name} and {current.Name} values",
                        null,
                        "every value in a column has the same unit");
                }
            }
            else if (type.Kind != current.Kind || type.Period != current.Period)
            {
                throw SinewException.Runtime(
                    $"column '{name}' mixes {type.Name} and {current.Name} values",
                    null,
                    type.Kind is ColumnKind.Number or ColumnKind.Float && current.Kind is ColumnKind.Number or ColumnKind.Float
                        ? "convert explicitly with float(x) or decimal(x)"
                        : "every value in a column has the same type");
            }
        }

        return type ?? ColumnType.Text;
    }

    private static (Field Field, IArrowArray Array) Build(string name, ColumnType type, bool nullable, Value[] values)
    {
        var metadata = new Dictionary<string, string>();
        IArrowArray array;
        switch (type.Kind)
        {
            case ColumnKind.Number:
                array = BuildDecimals(name, type, values);
                if (type.Unit is not null)
                {
                    metadata[UnitKey] = type.Unit.Name;
                }

                if (type.Decimal is { Places: int places } dec)
                {
                    metadata[PlacesKey] = places.ToString(CultureInfo.InvariantCulture);
                    metadata[RoundKey] = Sinew.Types.Rounding.Name(dec.Mode);
                }

                break;
            case ColumnKind.Uncertain:
            {
                // Arrow holds the printed form; the values themselves stay cached in the table
                var builder = new StringArray.Builder().Reserve(values.Length);
                foreach (var v in values)
                {
                    if (v is UncertainValue u)
                    {
                        builder.Append(ValueText.Repr(u));
                    }
                    else
                    {
                        Expect<UncertainValue>(name, type, v);
                        builder.AppendNull();
                    }
                }

                if (type.Unit is not null)
                {
                    metadata[UnitKey] = type.Unit.Name;
                }

                array = builder.Build();
                break;
            }

            case ColumnKind.Duration:
            {
                var builder = new Int64Array.Builder().Reserve(values.Length);
                foreach (var v in values)
                {
                    if (v is DurationValue d)
                    {
                        builder.Append(d.Value.Ticks);
                    }
                    else
                    {
                        Expect<DurationValue>(name, type, v);
                        builder.AppendNull();
                    }
                }

                metadata[DurationKey] = "ticks";
                array = builder.Build();
                break;
            }

            case ColumnKind.Record or ColumnKind.List:
            {
                // Arrow holds the printed form; the values themselves stay cached in the table
                var builder = new StringArray.Builder().Reserve(values.Length);
                foreach (var v in values)
                {
                    if (v is RecordValue or ListValue)
                    {
                        builder.Append(ValueText.Repr(v));
                    }
                    else
                    {
                        Expect<MissingValue>(name, type, v);
                        builder.AppendNull();
                    }
                }

                array = builder.Build();
                break;
            }

            case ColumnKind.Float:
            {
                var builder = new DoubleArray.Builder().Reserve(values.Length);
                foreach (var v in values)
                {
                    if (v is FloatValue f)
                    {
                        builder.Append(f.Value);
                    }
                    else
                    {
                        Expect<FloatValue>(name, type, v);
                        builder.AppendNull();
                    }
                }

                array = builder.Build();
                break;
            }

            case ColumnKind.Bool:
            {
                var builder = new BooleanArray.Builder().Reserve(values.Length);
                foreach (var v in values)
                {
                    if (v is BoolValue b)
                    {
                        builder.Append(b.Value);
                    }
                    else
                    {
                        Expect<BoolValue>(name, type, v);
                        builder.AppendNull();
                    }
                }

                array = builder.Build();
                break;
            }

            case ColumnKind.Date or ColumnKind.Period:
            {
                var builder = new Date32Array.Builder().Reserve(values.Length);
                foreach (var v in values)
                {
                    switch (v)
                    {
                        case DateValue d when type.Kind == ColumnKind.Date:
                            builder.Append(d.Value);
                            break;
                        case PeriodValue p when type.Kind == ColumnKind.Period && p.Kind == type.Period:
                            builder.Append(p.Start);
                            break;
                        default:
                            Expect<MissingValue>(name, type, v);
                            builder.AppendNull();
                            break;
                    }
                }

                if (type.Kind == ColumnKind.Period)
                {
                    metadata[PeriodKey] = type.Period.ToString().ToLowerInvariant();
                }

                array = builder.Build();
                break;
            }

            case ColumnKind.DateTime:
            {
                var builder = new TimestampArray.Builder(new TimestampType(TimeUnit.Microsecond, (string?)null)).Reserve(values.Length);
                foreach (var v in values)
                {
                    if (v is DateTimeValue dt)
                    {
                        builder.Append(new DateTimeOffset(DateTime.SpecifyKind(dt.Value, DateTimeKind.Unspecified), TimeSpan.Zero));
                    }
                    else
                    {
                        Expect<DateTimeValue>(name, type, v);
                        builder.AppendNull();
                    }
                }

                array = builder.Build();
                break;
            }

            default:
            {
                var builder = new StringArray.Builder().Reserve(values.Length);
                foreach (var v in values)
                {
                    if (v is TextValue t)
                    {
                        builder.Append(t.Value);
                    }
                    else
                    {
                        Expect<TextValue>(name, ColumnType.Text, v);
                        builder.AppendNull();
                    }
                }

                array = builder.Build();
                break;
            }
        }

        var field = new Field(name, array.Data.DataType, nullable, metadata.Count == 0 ? null : metadata);
        return (field, array);
    }

    private static void Expect<T>(string name, ColumnType type, Value value)
    {
        if (value is not MissingValue and not T)
        {
            throw SinewException.Runtime($"column '{name}' is {type.Name}, but a value is a {value.TypeName}", null);
        }
    }

    private static IArrowArray BuildDecimals(string name, ColumnType type, Value[] values)
    {
        values = InUnit(name, type, values);
        int scale = type.Decimal?.Places ?? 0;
        int integerDigits = 1;
        foreach (var v in values)
        {
            if (v is NumberValue n)
            {
                if (type.Decimal?.Places is null)
                {
                    scale = Math.Max(scale, n.Value.Scale);
                }

                integerDigits = Math.Max(integerDigits, IntegerDigits(n.Value));
            }
            else
            {
                Expect<NumberValue>(name, type, v);
            }
        }

        if (integerDigits + scale <= 38)
        {
            var builder = new Decimal128Array.Builder(new Decimal128Type(38, scale)).Reserve(values.Length);
            foreach (var v in values)
            {
                if (v is NumberValue n)
                {
                    builder.Append(type.Decimal is { } dec ? dec.Apply(n.Value) : n.Value);
                }
                else
                {
                    builder.AppendNull();
                }
            }

            return builder.Build();
        }

        var wide = new Decimal256Array.Builder(new Decimal256Type(76, scale)).Reserve(values.Length);
        foreach (var v in values)
        {
            if (v is NumberValue n)
            {
                wide.Append(type.Decimal is { } dec ? dec.Apply(n.Value) : n.Value);
            }
            else
            {
                wide.AppendNull();
            }
        }

        return wide.Build();
    }

    /// <summary>Numbers in the column's unit: 500 g in a kg column is stored as 0.5.</summary>
    private static Value[] InUnit(string name, ColumnType type, Value[] values)
    {
        Value[]? converted = null;
        for (int i = 0; i < values.Length; i++)
        {
            if (values[i] is not NumberValue n || n.Unit == type.Unit)
            {
                continue;
            }

            if (n.Unit is null || type.Unit is null || !n.Unit.SameDimension(type.Unit))
            {
                throw SinewException.Runtime(
                    $"column '{name}' is {type.Name}, but a value is {(n.Unit is null ? "a plain number" : "in " + n.Unit.Name)}",
                    null,
                    "every value in a column has the same unit");
            }

            converted ??= (Value[])values.Clone();
            converted[i] = new NumberValue(n.Unit.ConvertTo(n.Value, type.Unit), type.Unit);
        }

        return converted ?? values;
    }

    private static int IntegerDigits(decimal value)
    {
        value = Math.Abs(decimal.Truncate(value));
        int digits = 1;
        while (value >= 10)
        {
            value = decimal.Truncate(value / 10);
            digits++;
        }

        return digits;
    }

    private static Value[] Read(IArrowArray array, ColumnType type)
    {
        var values = new Value[array.Length];
        for (int i = 0; i < values.Length; i++)
        {
            if (array.IsNull(i))
            {
                values[i] = MissingValue.Instance;
                continue;
            }

            values[i] = array switch
            {
                Decimal128Array d => new NumberValue(d.GetValue(i)!.Value, type.Unit),
                Decimal256Array d => new NumberValue(d.GetValue(i)!.Value, type.Unit),
                DoubleArray d => new FloatValue(d.GetValue(i)!.Value),
                Int64Array d when type.Kind == ColumnKind.Duration => new DurationValue(new TimeSpan(d.GetValue(i)!.Value)),
                BooleanArray b => BoolValue.Of(b.GetValue(i)!.Value),
                Date32Array d when type.Kind == ColumnKind.Period => new PeriodValue(type.Period, d.GetDateOnly(i)!.Value),
                Date32Array d => new DateValue(d.GetDateOnly(i)!.Value),
                TimestampArray t => new DateTimeValue(t.GetTimestamp(i)!.Value.DateTime),
                StringArray s => new TextValue(s.GetString(i)),
                _ => MissingValue.Instance,
            };
        }

        return values;
    }
}
