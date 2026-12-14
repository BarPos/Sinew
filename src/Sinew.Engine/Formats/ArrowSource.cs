using Apache.Arrow;
using Apache.Arrow.Ipc;
using Apache.Arrow.Types;
using Sinew.Syntax;

namespace Sinew.Engine.Formats;

/// <summary>
/// <c>read arrow</c>: Arrow IPC files (.arrow, .feather version 2) and streams. Integers, floats and decimals
/// become numbers, timestamps datetimes, durations durations, structs records and lists lists.
/// </summary>
public static class ArrowSource
{
    private static readonly byte[] FileMagic = "ARROW1"u8.ToArray();

    public static (IReadOnlyList<string> Names, IReadOnlyList<Value[]> Columns, int Rows) Read(byte[] bytes, string name, TextSpan span)
    {
        var batches = new List<RecordBatch>();
        Apache.Arrow.Schema? schema;
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            if (bytes.AsSpan().StartsWith(FileMagic))
            {
                using var reader = new ArrowFileReader(stream);
                schema = reader.Schema;
                while (reader.ReadNextRecordBatch() is { } batch)
                {
                    batches.Add(batch);
                }
            }
            else
            {
                using var reader = new ArrowStreamReader(stream);
                while (reader.ReadNextRecordBatch() is { } batch)
                {
                    batches.Add(batch);
                }

                schema = reader.Schema; // a stream's schema is known once reading starts
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or ArgumentException or InvalidOperationException or NotSupportedException or IndexOutOfRangeException)
        {
            throw SinewException.Runtime($"{name} is not an Arrow file Sinew can read: {ex.Message}", span,
                "read arrow takes Arrow IPC files and streams (also Feather version 2) without compression");
        }

        if (schema is null)
        {
            throw SinewException.Runtime($"{name} holds no Arrow schema", span);
        }

        var names = schema.FieldsList.Select(f => f.Name).ToList();
        int rows = batches.Sum(b => b.Length);
        var columns = new List<Value[]>();
        for (int c = 0; c < names.Count; c++)
        {
            var values = new List<Value>(rows);
            foreach (var batch in batches)
            {
                var array = batch.Column(c);
                for (int i = 0; i < array.Length; i++)
                {
                    values.Add(Convert(array, i, name, span));
                }
            }

            columns.Add([.. values]);
        }

        return (names, columns, rows);
    }

    /// <summary>One cell of an Arrow array as a Sinew value.</summary>
    public static Value Convert(IArrowArray array, int i, string name, TextSpan span)
    {
        if (array.IsNull(i))
        {
            return MissingValue.Instance;
        }

        return array switch
        {
            BooleanArray a => BoolValue.Of(a.GetValue(i)!.Value),
            Int8Array a => new NumberValue(a.GetValue(i)!.Value),
            Int16Array a => new NumberValue(a.GetValue(i)!.Value),
            Int32Array a => new NumberValue(a.GetValue(i)!.Value),
            Int64Array a => new NumberValue(a.GetValue(i)!.Value),
            UInt8Array a => new NumberValue(a.GetValue(i)!.Value),
            UInt16Array a => new NumberValue(a.GetValue(i)!.Value),
            UInt32Array a => new NumberValue(a.GetValue(i)!.Value),
            UInt64Array a => new NumberValue(a.GetValue(i)!.Value),
            HalfFloatArray a => FromDouble((double)a.GetValue(i)!.Value),
            FloatArray a => FromDouble(a.GetValue(i)!.Value),
            DoubleArray a => FromDouble(a.GetValue(i)!.Value),
            Decimal128Array a => new NumberValue(a.GetValue(i)!.Value),
            Decimal256Array a => new NumberValue(a.GetValue(i)!.Value),
            StringArray a => new TextValue(a.GetString(i)),
            LargeStringArray a => new TextValue(a.GetString(i)),
            Date32Array a => new DateValue(a.GetDateOnly(i)!.Value),
            Date64Array a => new DateValue(a.GetDateOnly(i)!.Value),
            TimestampArray a => new DateTimeValue(((TimestampType)a.Data.DataType).Timezone is null
                ? a.GetTimestamp(i)!.Value.DateTime
                : a.GetTimestamp(i)!.Value.UtcDateTime),
            DurationArray a => new DurationValue(a.GetTimeSpan(i)!.Value),
            Time32Array a => new DurationValue(a.GetTime(i)!.Value.ToTimeSpan()),
            Time64Array a => new DurationValue(a.GetTime(i)!.Value.ToTimeSpan()),
            StructArray a => new RecordValue([.. ((StructType)a.Data.DataType).Fields.Select((f, k) =>
                new KeyValuePair<string, Value>(f.Name, Convert(a.Fields[k], i, name, span)))]),
            ListArray a => List(a.GetSlicedValues(i), name, span),
            LargeListArray a => List(a.GetSlicedValues(i), name, span),
            FixedSizeListArray a => List(a.GetSlicedValues(i), name, span),
            DictionaryArray a => Convert(a.Dictionary, Index(a.Indices, i), name, span),
            BinaryArray a => new TextValue(System.Convert.ToHexString(a.GetBytes(i)).ToLowerInvariant()),
            NullArray => MissingValue.Instance,
            _ => throw SinewException.Runtime($"{name} has a column of Arrow type {array.Data.DataType.Name}, which Sinew cannot read yet", span),
        };
    }

    private static ListValue List(IArrowArray values, string name, TextSpan span)
        => new([.. Enumerable.Range(0, values.Length).Select(k => Convert(values, k, name, span))]);

    private static int Index(IArrowArray indices, int i) => indices switch
    {
        Int8Array a => a.GetValue(i)!.Value,
        Int16Array a => a.GetValue(i)!.Value,
        Int32Array a => a.GetValue(i)!.Value,
        Int64Array a => (int)a.GetValue(i)!.Value,
        UInt8Array a => a.GetValue(i)!.Value,
        UInt16Array a => a.GetValue(i)!.Value,
        UInt32Array a => (int)a.GetValue(i)!.Value,
        _ => throw new InvalidOperationException("unknown dictionary index type"),
    };

    /// <summary>A binary float read as an exact decimal (to the 15 significant digits it holds); NaN is missing.</summary>
    public static Value FromDouble(double value)
    {
        if (double.IsNaN(value))
        {
            return MissingValue.Instance;
        }

        if (double.IsInfinity(value) || Math.Abs(value) > 7.9e28)
        {
            return new FloatValue(value);
        }

        return new NumberValue((decimal)value);
    }
}
