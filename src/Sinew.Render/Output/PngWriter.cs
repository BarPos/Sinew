using System.Buffers.Binary;
using System.IO.Compression;

namespace Sinew.Render.Output;

/// <summary>Rasterises a scene and encodes it as an 8-bit RGB PNG.</summary>
public static class PngWriter
{
    /// <summary>PNGs are drawn at twice the scene size, so they stay sharp on high-density screens.</summary>
    public const double DefaultScale = 2;

    private static readonly uint[] CrcTable = BuildCrcTable();

    public static byte[] Write(Scene scene, double scale = DefaultScale)
    {
        var raster = new Rasterizer(scene, scale);
        return Encode(raster.ToRgb(), raster.Width, raster.Height);
    }

    public static byte[] Encode(byte[] rgb, int width, int height)
    {
        using var output = new MemoryStream();
        output.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);

        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8; // bit depth
        header[9] = 2; // truecolour
        Chunk(output, "IHDR", header);

        using (var compressed = new MemoryStream())
        {
            using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
            {
                int stride = width * 3;
                var row = new byte[stride + 1];
                var previous = new byte[stride];
                for (int y = 0; y < height; y++)
                {
                    // Filter "up" (2): charts have long runs of identical rows.
                    row[0] = 2;
                    var current = rgb.AsSpan(y * stride, stride);
                    for (int i = 0; i < stride; i++)
                    {
                        row[i + 1] = (byte)(current[i] - previous[i]);
                    }

                    zlib.Write(row);
                    current.CopyTo(previous);
                }
            }

            Chunk(output, "IDAT", compressed.ToArray());
        }

        Chunk(output, "IEND", []);
        return output.ToArray();
    }

    private static void Chunk(Stream output, string type, byte[] data)
    {
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
        output.Write(length);
        byte[] typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
        output.Write(typeBytes);
        output.Write(data);
        uint crc = Crc(Crc(0xFFFFFFFF, typeBytes), data) ^ 0xFFFFFFFF;
        Span<byte> crcBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBytes, crc);
        output.Write(crcBytes);
    }

    private static uint Crc(uint crc, byte[] data)
    {
        foreach (byte b in data)
        {
            crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        }

        return crc;
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            }

            table[n] = c;
        }

        return table;
    }
}
