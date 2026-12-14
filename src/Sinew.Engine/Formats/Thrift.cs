using System.Buffers.Binary;
using System.Text;

namespace Sinew.Engine.Formats;

/// <summary>
/// A reader for the Thrift compact protocol, which Parquet uses for its metadata. A struct is read into
/// a map from field id to value: long for integers, bool, double, byte[] for binary, List&lt;object&gt; for
/// lists and sets, and <see cref="ThriftStruct"/> for structs.
/// </summary>
internal sealed class ThriftStruct
{
    private readonly Dictionary<short, object> _fields = [];

    public object? this[short id]
    {
        get => _fields.GetValueOrDefault(id);
        set => _fields[id] = value!;
    }

    public bool Has(short id) => _fields.ContainsKey(id);

    public long? Long(short id) => _fields.TryGetValue(id, out var v) && v is long l ? l : null;

    public int? Int(short id) => Long(id) is long l ? (int)l : null;

    public bool? Bool(short id) => _fields.TryGetValue(id, out var v) && v is bool b ? b : null;

    public string? String(short id) => _fields.TryGetValue(id, out var v) && v is byte[] bytes ? Encoding.UTF8.GetString(bytes) : null;

    public ThriftStruct? Struct(short id) => _fields.GetValueOrDefault(id) as ThriftStruct;

    public List<object> List(short id) => _fields.GetValueOrDefault(id) as List<object> ?? [];
}

internal ref struct ThriftReader(ReadOnlySpan<byte> data)
{
    private readonly ReadOnlySpan<byte> _data = data;

    public int Position { get; private set; }

    public ThriftStruct ReadStruct()
    {
        var result = new ThriftStruct();
        short last = 0;
        while (true)
        {
            byte header = Byte();
            if (header == 0)
            {
                return result; // stop
            }

            int type = header & 0x0F;
            int delta = header >> 4;
            short id = delta != 0 ? (short)(last + delta) : (short)ZigZag(Varint());
            last = id;
            result[id] = Value(type);
        }
    }

    private object Value(int type)
    {
        switch (type)
        {
            case 1:
                return true;
            case 2:
                return false;
            case 3:
                return (long)(sbyte)Byte();
            case 4 or 5 or 6:
                return ZigZag(Varint());
            case 7:
            {
                double d = BinaryPrimitives.ReadDoubleLittleEndian(_data.Slice(Position, 8));
                Position += 8;
                return d;
            }

            case 8:
            {
                int length = (int)Varint();
                var bytes = _data.Slice(Position, length).ToArray();
                Position += length;
                return bytes;
            }

            case 9 or 10:
            {
                byte header = Byte();
                int count = header >> 4;
                int elementType = header & 0x0F;
                if (count == 15)
                {
                    count = (int)Varint();
                }

                var items = new List<object>(count);
                for (int i = 0; i < count; i++)
                {
                    // a bool inside a list is a whole byte: 1 is true
                    items.Add(elementType is 1 or 2 ? Byte() == 1 : Value(elementType));
                }

                return items;
            }

            case 11:
            {
                int count = (int)Varint();
                if (count == 0)
                {
                    return new List<object>();
                }

                byte types = Byte();
                var items = new List<object>(count * 2);
                for (int i = 0; i < count; i++)
                {
                    items.Add(Value(types >> 4));
                    items.Add(Value(types & 0x0F));
                }

                return items;
            }

            case 12:
                return ReadStruct();
            default:
                throw new InvalidDataException($"unknown Thrift type {type}");
        }
    }

    private byte Byte() => _data[Position++];

    public ulong Varint()
    {
        ulong result = 0;
        int shift = 0;
        while (true)
        {
            byte b = Byte();
            result |= (ulong)(b & 0x7F) << shift;
            if ((b & 0x80) == 0)
            {
                return result;
            }

            shift += 7;
            if (shift > 63)
            {
                throw new InvalidDataException("a Thrift number is too long");
            }
        }
    }

    private static long ZigZag(ulong n) => (long)(n >> 1) ^ -(long)(n & 1);
}
