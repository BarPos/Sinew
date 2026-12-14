using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using Sinew.Syntax;

namespace Sinew.Engine.Formats;

/// <summary>
/// <c>read parquet</c>: a Parquet reader of Sinew's own, so sinew stays one file without native libraries.
/// It reads flat tables (no nested columns) with the common encodings (plain, dictionary, RLE, delta,
/// byte stream split) and compressions (none, snappy, gzip, brotli, LZ4). Floats become exact numbers,
/// timestamps datetimes, dates dates and decimals numbers.
/// </summary>
public static class ParquetSource
{
    private enum Physical
    {
        Boolean = 0,
        Int32 = 1,
        Int64 = 2,
        Int96 = 3,
        Float = 4,
        Double = 5,
        ByteArray = 6,
        FixedLenByteArray = 7,
    }

    private sealed record ColumnInfo(string Name, Physical Type, int TypeLength, bool Optional, ThriftStruct Element);

    public static (IReadOnlyList<string> Names, IReadOnlyList<Value[]> Columns, int Rows) Read(byte[] bytes, string name, TextSpan span)
    {
        try
        {
            return ReadCore(bytes, name, span);
        }
        catch (NotSupportedException ex)
        {
            throw SinewException.Runtime($"{name} uses {ex.Message}, which Sinew cannot read yet", span,
                "write the file with snappy or gzip compression and a flat schema, or save it as Arrow and use read arrow");
        }
        catch (Exception ex) when (ex is InvalidDataException or IndexOutOfRangeException or ArgumentOutOfRangeException or ArgumentException or OverflowException)
        {
            throw SinewException.Runtime($"{name} is not a Parquet file Sinew can read ({ex.Message})", span);
        }
    }

    private static (IReadOnlyList<string>, IReadOnlyList<Value[]>, int) ReadCore(byte[] bytes, string name, TextSpan span)
    {
        var magic = "PAR1"u8;
        if (bytes.Length < 12 || !bytes.AsSpan(0, 4).SequenceEqual(magic) || !bytes.AsSpan(bytes.Length - 4).SequenceEqual(magic))
        {
            throw SinewException.Runtime($"{name} is not a Parquet file", span, "Parquet files start and end with PAR1");
        }

        int footerLength = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(bytes.Length - 8, 4));
        if (footerLength <= 0 || footerLength > bytes.Length - 12)
        {
            throw new InvalidDataException("the footer length is wrong");
        }

        var footer = new ThriftReader(bytes.AsSpan(bytes.Length - 8 - footerLength, footerLength)).ReadStruct();
        var schema = footer.List(2).Cast<ThriftStruct>().ToList();
        if (schema.Count == 0)
        {
            throw new InvalidDataException("the file has no schema");
        }

        var columns = new List<ColumnInfo>();
        for (int i = 1; i < schema.Count; i++)
        {
            var element = schema[i];
            string column = element.String(4) ?? $"column{i}";
            if (element.Int(5) is > 0)
            {
                throw new NotSupportedException($"nested columns ('{column}' holds a list, map or struct)");
            }

            int repetition = element.Int(3) ?? 0;
            if (repetition == 2)
            {
                throw new NotSupportedException($"repeated columns ('{column}')");
            }

            columns.Add(new ColumnInfo(column, (Physical)(element.Int(1) ?? 0), element.Int(2) ?? 0, repetition == 1, element));
        }

        long rowCount = footer.Long(3) ?? 0;
        if (rowCount > int.MaxValue)
        {
            throw new NotSupportedException("more than 2 billion rows");
        }

        var values = columns.Select(_ => new List<Value>((int)rowCount)).ToList();
        foreach (var group in footer.List(4).Cast<ThriftStruct>())
        {
            var chunks = group.List(1).Cast<ThriftStruct>().ToList();
            if (chunks.Count != columns.Count)
            {
                throw new InvalidDataException("a row group has the wrong number of columns");
            }

            for (int c = 0; c < columns.Count; c++)
            {
                var meta = chunks[c].Struct(3) ?? throw new NotSupportedException("column data kept in another file");
                ReadChunk(bytes, meta, columns[c], values[c]);
            }
        }

        return ([.. columns.Select(c => c.Name)], [.. values.Select(v => v.ToArray())], (int)rowCount);
    }

    private static void ReadChunk(byte[] file, ThriftStruct meta, ColumnInfo column, List<Value> into)
    {
        int codec = meta.Int(4) ?? 0;
        long total = meta.Long(5) ?? 0;
        long dataOffset = meta.Long(9) ?? 0;
        long dictionaryOffset = meta.Long(11) ?? 0;
        long start = dictionaryOffset > 0 && dictionaryOffset < dataOffset ? dictionaryOffset : dataOffset;
        long length = meta.Long(7) ?? 0;
        int pos = checked((int)start);
        int end = checked((int)Math.Min(file.Length, start + length));

        Value[]? dictionary = null;
        long read = 0;
        while (read < total && pos < end)
        {
            var reader = new ThriftReader(file.AsSpan(pos, end - pos));
            var header = reader.ReadStruct();
            pos += reader.Position;
            int pageType = header.Int(1) ?? 0;
            int uncompressed = header.Int(2) ?? 0;
            int compressed = header.Int(3) ?? 0;
            var raw = file.AsSpan(pos, compressed);
            pos += compressed;

            switch (pageType)
            {
                case 2:
                {
                    var dictionaryHeader = header.Struct(7)!;
                    int count = dictionaryHeader.Int(1) ?? 0;
                    var page = Compression.Decompress(codec, raw, uncompressed);
                    int offset = 0;
                    dictionary = DecodePlain(page, ref offset, count, column);
                    break;
                }

                case 0:
                {
                    var dataHeader = header.Struct(5)!;
                    int count = dataHeader.Int(1) ?? 0;
                    int encoding = dataHeader.Int(2) ?? 0;
                    var page = Compression.Decompress(codec, raw, uncompressed);
                    int offset = 0;
                    bool[]? present = null;
                    if (column.Optional)
                    {
                        int levelsLength = BinaryPrimitives.ReadInt32LittleEndian(page.AsSpan(offset, 4));
                        offset += 4;
                        present = DefinitionLevels(page.AsSpan(offset, levelsLength), count);
                        offset += levelsLength;
                    }

                    AddValues(page, offset, page.Length, count, present, encoding, dictionary, column, into);
                    read += count;
                    break;
                }

                case 3:
                {
                    var v2 = header.Struct(8)!;
                    int count = v2.Int(1) ?? 0;
                    int encoding = v2.Int(4) ?? 0;
                    int definitionLength = v2.Int(5) ?? 0;
                    int repetitionLength = v2.Int(6) ?? 0;
                    bool isCompressed = v2.Bool(7) ?? true;
                    bool[]? present = column.Optional ? DefinitionLevels(raw.Slice(repetitionLength, definitionLength), count) : null;
                    int levels = repetitionLength + definitionLength;
                    var rest = raw[levels..];
                    var page = isCompressed && codec != 0 ? Compression.Decompress(codec, rest, uncompressed - levels) : rest.ToArray();
                    AddValues(page, 0, page.Length, count, present, encoding, dictionary, column, into);
                    read += count;
                    break;
                }

                default:
                    break; // index pages and others carry no values
            }
        }
    }

    private static bool[] DefinitionLevels(ReadOnlySpan<byte> data, int count)
    {
        var levels = new int[count];
        int offset = 0;
        Hybrid(data, ref offset, 1, levels, count);
        return [.. levels.Select(l => l == 1)];
    }

    private static void AddValues(byte[] page, int offset, int end, int count, bool[]? present, int encoding, Value[]? dictionary, ColumnInfo column, List<Value> into)
    {
        int nonNull = present?.Count(p => p) ?? count;
        Value[] decoded = encoding switch
        {
            0 => DecodePlain(page, ref offset, nonNull, column),
            2 or 8 => DecodeDictionary(page, offset, end, nonNull, dictionary ?? throw new InvalidDataException("a dictionary page is missing")),
            3 when column.Type == Physical.Boolean => DecodeRleBooleans(page, offset, nonNull),
            5 => DeltaIntegers(page, ref offset, nonNull, column),
            6 => DeltaLengthByteArray(page, ref offset, nonNull, column),
            7 => DeltaByteArray(page, ref offset, nonNull, column),
            9 => ByteStreamSplit(page, offset, end, nonNull, column),
            _ => throw new NotSupportedException($"the Parquet encoding {encoding}"),
        };

        if (present is null)
        {
            into.AddRange(decoded);
            return;
        }

        int k = 0;
        foreach (bool p in present)
        {
            into.Add(p ? decoded[k++] : MissingValue.Instance);
        }
    }

    private static Value[] DecodePlain(byte[] page, ref int offset, int count, ColumnInfo column)
    {
        var result = new Value[count];
        switch (column.Type)
        {
            case Physical.Boolean:
                for (int i = 0; i < count; i++)
                {
                    result[i] = BoolValue.Of((page[offset + (i >> 3)] >> (i & 7) & 1) == 1);
                }

                offset += (count + 7) / 8;
                break;
            case Physical.Int32:
                for (int i = 0; i < count; i++, offset += 4)
                {
                    result[i] = FromInt(BinaryPrimitives.ReadInt32LittleEndian(page.AsSpan(offset)), column);
                }

                break;
            case Physical.Int64:
                for (int i = 0; i < count; i++, offset += 8)
                {
                    result[i] = FromInt(BinaryPrimitives.ReadInt64LittleEndian(page.AsSpan(offset)), column);
                }

                break;
            case Physical.Int96:
                for (int i = 0; i < count; i++, offset += 12)
                {
                    long nanos = BinaryPrimitives.ReadInt64LittleEndian(page.AsSpan(offset));
                    int julian = BinaryPrimitives.ReadInt32LittleEndian(page.AsSpan(offset + 8));
                    result[i] = new DateTimeValue(DateTime.UnixEpoch.AddDays(julian - 2440588).AddTicks(nanos / 100));
                }

                break;
            case Physical.Float:
                for (int i = 0; i < count; i++, offset += 4)
                {
                    result[i] = ArrowSource.FromDouble(BinaryPrimitives.ReadSingleLittleEndian(page.AsSpan(offset)));
                }

                break;
            case Physical.Double:
                for (int i = 0; i < count; i++, offset += 8)
                {
                    result[i] = ArrowSource.FromDouble(BinaryPrimitives.ReadDoubleLittleEndian(page.AsSpan(offset)));
                }

                break;
            case Physical.ByteArray:
                for (int i = 0; i < count; i++)
                {
                    int length = BinaryPrimitives.ReadInt32LittleEndian(page.AsSpan(offset));
                    offset += 4;
                    result[i] = FromBytes(page.AsSpan(offset, length), column);
                    offset += length;
                }

                break;
            case Physical.FixedLenByteArray:
                for (int i = 0; i < count; i++, offset += column.TypeLength)
                {
                    result[i] = FromBytes(page.AsSpan(offset, column.TypeLength), column);
                }

                break;
        }

        return result;
    }

    private static Value[] DecodeDictionary(byte[] page, int offset, int end, int count, Value[] dictionary)
    {
        if (count == 0)
        {
            return [];
        }

        int bitWidth = page[offset++];
        var indexes = new int[count];
        Hybrid(page.AsSpan(0, end), ref offset, bitWidth, indexes, count);
        return [.. indexes.Select(i => dictionary[i])];
    }

    private static Value[] DecodeRleBooleans(byte[] page, int offset, int count)
    {
        int length = BinaryPrimitives.ReadInt32LittleEndian(page.AsSpan(offset));
        offset += 4;
        var bits = new int[count];
        int inner = 0;
        Hybrid(page.AsSpan(offset, length), ref inner, 1, bits, count);
        return [.. bits.Select(b => (Value)BoolValue.Of(b == 1))];
    }

    /// <summary>The RLE / bit-packing hybrid that Parquet uses for levels and dictionary indexes.</summary>
    private static void Hybrid(ReadOnlySpan<byte> data, ref int offset, int bitWidth, int[] output, int count)
    {
        int filled = 0;
        int byteWidth = (bitWidth + 7) / 8;
        while (filled < count)
        {
            ulong header = Varint(data, ref offset);
            if ((header & 1) == 0)
            {
                int run = (int)(header >> 1);
                int value = 0;
                for (int k = 0; k < byteWidth; k++)
                {
                    value |= data[offset++] << (8 * k);
                }

                for (int k = 0; k < run && filled < count; k++)
                {
                    output[filled++] = value;
                }
            }
            else
            {
                int values = (int)(header >> 1) * 8;
                int bytes = (int)(header >> 1) * bitWidth;
                var packed = data.Slice(offset, Math.Min(bytes, data.Length - offset));
                for (int k = 0; k < values && filled < count; k++)
                {
                    output[filled++] = (int)Bits(packed, k * bitWidth, bitWidth);
                }

                offset += bytes;
            }
        }
    }

    /// <summary><paramref name="width"/> bits from bit <paramref name="start"/>, least significant bit first.</summary>
    private static ulong Bits(ReadOnlySpan<byte> data, long start, int width)
    {
        ulong value = 0;
        for (int b = 0; b < width; b++)
        {
            long bit = start + b;
            int index = (int)(bit >> 3);
            if (index < data.Length && ((data[index] >> (int)(bit & 7)) & 1) == 1)
            {
                value |= 1UL << b;
            }
        }

        return value;
    }

    private static ulong Varint(ReadOnlySpan<byte> data, ref int offset)
    {
        ulong result = 0;
        int shift = 0;
        while (true)
        {
            byte b = data[offset++];
            result |= (ulong)(b & 0x7F) << shift;
            if ((b & 0x80) == 0)
            {
                return result;
            }

            shift += 7;
        }
    }

    private static long ZigZag(ulong n) => (long)(n >> 1) ^ -(long)(n & 1);

    /// <summary>DELTA_BINARY_PACKED: a first value, then blocks of deltas packed in miniblocks.</summary>
    private static long[] DeltaRaw(byte[] page, ref int offset, int? expected = null)
    {
        int blockSize = (int)Varint(page, ref offset);
        int miniblocks = (int)Varint(page, ref offset);
        int total = (int)Varint(page, ref offset);
        long value = ZigZag(Varint(page, ref offset));
        var result = new long[expected is int e ? Math.Min(e, total) : total];
        if (result.Length == 0)
        {
            return result;
        }

        result[0] = value;
        int filled = 1;
        int perMiniblock = blockSize / Math.Max(1, miniblocks);
        while (filled < total)
        {
            long minDelta = ZigZag(Varint(page, ref offset));
            var widths = page.AsSpan(offset, miniblocks).ToArray();
            offset += miniblocks;
            for (int m = 0; m < miniblocks && filled < total; m++)
            {
                int width = widths[m];
                var packed = page.AsSpan(offset);
                for (int k = 0; k < perMiniblock; k++)
                {
                    if (filled < total)
                    {
                        value += minDelta + (long)Bits(packed, (long)k * width, width);
                        if (filled < result.Length)
                        {
                            result[filled] = value;
                        }

                        filled++;
                    }
                }

                offset += perMiniblock * width / 8;
            }
        }

        return result;
    }

    private static Value[] DeltaIntegers(byte[] page, ref int offset, int count, ColumnInfo column)
        => [.. DeltaRaw(page, ref offset, count).Select(v => FromInt(v, column))];

    private static Value[] DeltaLengthByteArray(byte[] page, ref int offset, int count, ColumnInfo column)
    {
        var lengths = DeltaRaw(page, ref offset);
        var result = new Value[count];
        for (int i = 0; i < count; i++)
        {
            int length = (int)lengths[i];
            result[i] = FromBytes(page.AsSpan(offset, length), column);
            offset += length;
        }

        return result;
    }

    private static Value[] DeltaByteArray(byte[] page, ref int offset, int count, ColumnInfo column)
    {
        var prefixes = DeltaRaw(page, ref offset);
        var suffixLengths = DeltaRaw(page, ref offset);
        var result = new Value[count];
        byte[] previous = [];
        for (int i = 0; i < count; i++)
        {
            int prefix = (int)prefixes[i];
            int length = (int)suffixLengths[i];
            var current = new byte[prefix + length];
            previous.AsSpan(0, prefix).CopyTo(current);
            page.AsSpan(offset, length).CopyTo(current.AsSpan(prefix));
            offset += length;
            result[i] = FromBytes(current, column);
            previous = current;
        }

        return result;
    }

    private static Value[] ByteStreamSplit(byte[] page, int offset, int end, int count, ColumnInfo column)
    {
        int width = column.Type switch
        {
            Physical.Float or Physical.Int32 => 4,
            Physical.Double or Physical.Int64 => 8,
            Physical.FixedLenByteArray => column.TypeLength,
            _ => throw new NotSupportedException("byte stream split for this type"),
        };
        var joined = new byte[count * width];
        for (int i = 0; i < count; i++)
        {
            for (int b = 0; b < width; b++)
            {
                joined[i * width + b] = page[offset + b * count + i];
            }
        }

        int at = 0;
        return DecodePlain(joined, ref at, count, column);
    }

    // ----- logical types -----

    /// <summary>The logical type, from the newer LogicalType union or the older converted type.</summary>
    private static string Logical(ColumnInfo column, out int scale, out int unit)
    {
        scale = column.Element.Int(7) ?? 0;
        unit = 0;
        if (column.Element.Struct(10) is { } logical)
        {
            if (logical.Has(1) || logical.Has(4) || logical.Has(12))
            {
                return "string";
            }

            if (logical.Struct(5) is { } dec)
            {
                scale = dec.Int(1) ?? scale;
                return "decimal";
            }

            if (logical.Has(6))
            {
                return "date";
            }

            if (logical.Struct(7) is { } time)
            {
                unit = Unit(time.Struct(2));
                return "time";
            }

            if (logical.Struct(8) is { } timestamp)
            {
                unit = Unit(timestamp.Struct(2));
                return timestamp.Bool(1) == true ? "timestamp_utc" : "timestamp";
            }

            if (logical.Has(14))
            {
                return "uuid";
            }

            if (logical.Has(15))
            {
                return "float16";
            }
        }

        switch (column.Element.Int(6))
        {
            case 0 or 4 or 19:
                return "string";
            case 5:
                return "decimal";
            case 6:
                return "date";
            case 7:
                unit = 1;
                return "time";
            case 8:
                unit = 2;
                return "time";
            case 9:
                unit = 1;
                return "timestamp";
            case 10:
                unit = 2;
                return "timestamp";
            default:
                return "";
        }

        // 1 millis, 2 micros, 3 nanos
        static int Unit(ThriftStruct? unit) => unit is null ? 2 : unit.Has(1) ? 1 : unit.Has(2) ? 2 : 3;
    }

    private static Value FromInt(long value, ColumnInfo column)
    {
        switch (Logical(column, out int scale, out int unit))
        {
            case "date":
                return new DateValue(DateOnly.FromDayNumber(DateOnly.FromDateTime(DateTime.UnixEpoch).DayNumber + (int)value));
            case "decimal":
                return new NumberValue(Scaled(value, scale));
            case "time":
                return new DurationValue(Ticks(value, unit));
            case "timestamp" or "timestamp_utc":
                return new DateTimeValue(DateTime.UnixEpoch + Ticks(value, unit));
            default:
                return new NumberValue(column.Element.Int(6) == 14 ? (ulong)value : value);
        }
    }

    private static TimeSpan Ticks(long value, int unit) => unit switch
    {
        1 => TimeSpan.FromTicks(value * TimeSpan.TicksPerMillisecond),
        2 => TimeSpan.FromTicks(value * 10),
        _ => TimeSpan.FromTicks(value / 100),
    };

    private static Value FromBytes(ReadOnlySpan<byte> bytes, ColumnInfo column)
    {
        switch (Logical(column, out int scale, out _))
        {
            case "decimal":
            {
                var unscaled = new BigInteger(bytes, isUnsigned: false, isBigEndian: true);
                return new NumberValue((decimal)unscaled * Step(scale));
            }

            case "uuid" when bytes.Length == 16:
                return new TextValue(new Guid(bytes, bigEndian: true).ToString());
            case "float16" when bytes.Length == 2:
                return ArrowSource.FromDouble((double)BinaryPrimitives.ReadHalfLittleEndian(bytes));
            case "string":
                return new TextValue(Encoding.UTF8.GetString(bytes));
            default:
                return column.Type == Physical.ByteArray && Utf8(bytes) is { } text
                    ? new TextValue(text)
                    : new TextValue(Convert.ToHexString(bytes).ToLowerInvariant());
        }
    }

    private static string? Utf8(ReadOnlySpan<byte> bytes)
    {
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    private static decimal Scaled(long value, int scale) => scale == 0 ? value : value * Step(scale);

    /// <summary>0.01 for scale 2: multiplying by it keeps the places (1.10, not 1.1).</summary>
    private static decimal Step(int scale) => scale is >= 0 and <= 28 ? new decimal(1, 0, 0, false, (byte)scale) : 1 / Pow10(scale);

    private static decimal Pow10(int scale)
    {
        decimal result = 1;
        for (int i = 0; i < scale; i++)
        {
            result *= 10;
        }

        return result;
    }
}
