using System.Buffers.Binary;
using System.IO.Compression;

namespace Sinew.Engine.Formats;

/// <summary>The page compressions Parquet files use: snappy, gzip, brotli and LZ4 (raw blocks).</summary>
public static class Compression
{
    public static byte[] Decompress(int codec, ReadOnlySpan<byte> data, int uncompressedSize)
    {
        switch (codec)
        {
            case 0:
                return data.ToArray();
            case 1:
                return Snappy(data);
            case 2:
            {
                using var input = new MemoryStream(data.ToArray());
                using var gzip = new GZipStream(input, CompressionMode.Decompress);
                return ReadAll(gzip, uncompressedSize);
            }

            case 4:
            {
                var output = new byte[uncompressedSize];
                if (!BrotliDecoder.TryDecompress(data, output, out int written) || written != uncompressedSize)
                {
                    throw new InvalidDataException("a brotli page did not decompress");
                }

                return output;
            }

            case 7:
                return Lz4Block(data, uncompressedSize);
            case 5:
                return Lz4Hadoop(data, uncompressedSize);
            default:
                throw new NotSupportedException(codec switch
                {
                    3 => "LZO",
                    6 => "zstd",
                    _ => $"codec {codec}",
                });
        }
    }

    private static byte[] ReadAll(Stream stream, int size)
    {
        var output = new byte[size];
        int read = 0;
        while (read < size)
        {
            int n = stream.Read(output, read, size - read);
            if (n == 0)
            {
                throw new InvalidDataException("a compressed page ended early");
            }

            read += n;
        }

        return output;
    }

    /// <summary>The snappy raw format: a length, then literals and copies of earlier output.</summary>
    public static byte[] Snappy(ReadOnlySpan<byte> input)
    {
        int pos = 0;
        ulong length = 0;
        int shift = 0;
        while (true)
        {
            byte b = input[pos++];
            length |= (ulong)(b & 0x7F) << shift;
            if ((b & 0x80) == 0)
            {
                break;
            }

            shift += 7;
        }

        var output = new byte[checked((int)length)];
        int o = 0;
        while (pos < input.Length)
        {
            byte tag = input[pos++];
            int kind = tag & 3;
            if (kind == 0)
            {
                int len = tag >> 2;
                if (len >= 60)
                {
                    int bytes = len - 59;
                    len = 0;
                    for (int k = 0; k < bytes; k++)
                    {
                        len |= input[pos++] << (8 * k);
                    }
                }

                len++;
                input.Slice(pos, len).CopyTo(output.AsSpan(o));
                pos += len;
                o += len;
                continue;
            }

            int count;
            int offset;
            if (kind == 1)
            {
                count = ((tag >> 2) & 7) + 4;
                offset = ((tag >> 5) << 8) | input[pos++];
            }
            else if (kind == 2)
            {
                count = (tag >> 2) + 1;
                offset = BinaryPrimitives.ReadUInt16LittleEndian(input.Slice(pos, 2));
                pos += 2;
            }
            else
            {
                count = (tag >> 2) + 1;
                offset = (int)BinaryPrimitives.ReadUInt32LittleEndian(input.Slice(pos, 4));
                pos += 4;
            }

            if (offset == 0 || offset > o)
            {
                throw new InvalidDataException("a snappy page refers outside its data");
            }

            for (int k = 0; k < count; k++, o++)
            {
                output[o] = output[o - offset]; // copies may overlap
            }
        }

        if (o != output.Length)
        {
            throw new InvalidDataException("a snappy page has the wrong length");
        }

        return output;
    }

    /// <summary>One LZ4 block: sequences of literals followed by a copy of earlier output.</summary>
    public static byte[] Lz4Block(ReadOnlySpan<byte> input, int size)
    {
        var output = new byte[size];
        int written = Lz4Into(input, output, 0);
        return written == size ? output : throw new InvalidDataException("an LZ4 page has the wrong length");
    }

    private static int Lz4Into(ReadOnlySpan<byte> input, byte[] output, int o)
    {
        int pos = 0;
        while (pos < input.Length)
        {
            byte token = input[pos++];
            int literals = token >> 4;
            if (literals == 15)
            {
                byte b;
                do
                {
                    b = input[pos++];
                    literals += b;
                }
                while (b == 255);
            }

            input.Slice(pos, literals).CopyTo(output.AsSpan(o));
            pos += literals;
            o += literals;
            if (pos >= input.Length)
            {
                break; // the last sequence has only literals
            }

            int offset = BinaryPrimitives.ReadUInt16LittleEndian(input.Slice(pos, 2));
            pos += 2;
            int match = token & 15;
            if (match == 15)
            {
                byte b;
                do
                {
                    b = input[pos++];
                    match += b;
                }
                while (b == 255);
            }

            match += 4;
            if (offset == 0 || offset > o)
            {
                throw new InvalidDataException("an LZ4 page refers outside its data");
            }

            for (int k = 0; k < match; k++, o++)
            {
                output[o] = output[o - offset];
            }
        }

        return o;
    }

    /// <summary>The older Parquet LZ4 codec: blocks framed by big-endian sizes (as Hadoop writes them).</summary>
    private static byte[] Lz4Hadoop(ReadOnlySpan<byte> input, int size)
    {
        var output = new byte[size];
        int pos = 0;
        int o = 0;
        while (pos + 8 <= input.Length && o < size)
        {
            int total = BinaryPrimitives.ReadInt32BigEndian(input.Slice(pos, 4));
            pos += 4;
            int end = o + total;
            while (o < end)
            {
                int compressed = BinaryPrimitives.ReadInt32BigEndian(input.Slice(pos, 4));
                pos += 4;
                o = Lz4Into(input.Slice(pos, compressed), output, o);
                pos += compressed;
            }
        }

        return o == size ? output : Lz4Block(input, size); // some writers use plain blocks under this codec
    }
}
