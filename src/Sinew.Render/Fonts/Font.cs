using System.Buffers.Binary;

namespace Sinew.Render.Fonts;

/// <summary>A point of a glyph outline in font units; off-curve points are quadratic control points.</summary>
public readonly record struct OutlinePoint(double X, double Y, bool OnCurve);

/// <summary>
/// A small reader for the TrueType fonts embedded in Sinew.Render: character widths (for laying out
/// text in SVG and PNG alike) and glyph outlines (for drawing text in PNG). It reads cmap format 4,
/// hmtx, loca and glyf, including composite glyphs. Kerning is not applied.
/// </summary>
public sealed class Font
{
    private static readonly Lazy<Font> RegularFont = new(() => Load("DejaVuSans-Subset.ttf"));
    private static readonly Lazy<Font> BoldFont = new(() => Load("DejaVuSans-Bold-Subset.ttf"));

    private readonly byte[] _data;
    private readonly Dictionary<string, int> _tables = [];
    private readonly Dictionary<int, int> _cmap = [];
    private readonly ushort[] _advances;
    private readonly int[] _loca;
    private readonly int _glyf;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, IReadOnlyList<OutlinePoint[]>> _outlines = new();

    private Font(byte[] data)
    {
        _data = data;
        int numTables = U16(4);
        for (int i = 0; i < numTables; i++)
        {
            int record = 12 + (i * 16);
            string tag = System.Text.Encoding.ASCII.GetString(data, record, 4);
            _tables[tag] = (int)U32(record + 8);
        }

        int head = _tables["head"];
        UnitsPerEm = U16(head + 18);
        bool longLoca = I16(head + 50) == 1;

        int hhea = _tables["hhea"];
        Ascender = I16(hhea + 4);
        Descender = I16(hhea + 6);
        int metrics = U16(hhea + 34);

        int glyphCount = U16(_tables["maxp"] + 4);
        _advances = new ushort[glyphCount];
        int hmtx = _tables["hmtx"];
        for (int g = 0; g < glyphCount; g++)
        {
            _advances[g] = U16(hmtx + (Math.Min(g, metrics - 1) * 4));
        }

        int loca = _tables["loca"];
        _loca = new int[glyphCount + 1];
        for (int g = 0; g <= glyphCount; g++)
        {
            _loca[g] = longLoca ? (int)U32(loca + (g * 4)) : U16(loca + (g * 2)) * 2;
        }

        _glyf = _tables["glyf"];
        ReadCmap();
    }

    public static Font Regular => RegularFont.Value;

    public static Font Bold => BoldFont.Value;

    public int UnitsPerEm { get; }

    public int Ascender { get; }

    public int Descender { get; }

    public static Font For(bool bold) => bold ? Bold : Regular;

    /// <summary>The width of <paramref name="text"/> at <paramref name="size"/> pixels per em.</summary>
    public double Measure(string text, double size)
    {
        long units = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            units += _advances[GlyphIndex(rune.Value)];
        }

        return units * size / UnitsPerEm;
    }

    public double Advance(int glyph, double size) => _advances[glyph] * size / UnitsPerEm;

    public int GlyphIndex(int codePoint)
    {
        if (_cmap.TryGetValue(codePoint, out int glyph))
        {
            return glyph;
        }

        // Characters outside the subset fall back to a look-alike or a question mark.
        int fallback = codePoint switch
        {
            '−' => '-',
            ' ' or ' ' or ' ' => ' ',
            _ => '?',
        };
        return fallback != codePoint && _cmap.TryGetValue(fallback, out glyph) ? glyph : 0;
    }

    /// <summary>The contours of a glyph in font units (y up).</summary>
    public IReadOnlyList<OutlinePoint[]> Outline(int glyph)
    {
        return _outlines.GetOrAdd(glyph, g => ReadGlyph(g, 0));
    }

    private static Font Load(string name)
    {
        var assembly = typeof(Font).Assembly;
        using var stream = assembly.GetManifestResourceStream("Sinew.Render.Fonts." + name)
            ?? throw new InvalidOperationException($"embedded font {name} is missing");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return new Font(copy.ToArray());
    }

    private void ReadCmap()
    {
        int cmap = _tables["cmap"];
        int count = U16(cmap + 2);
        int subtable = -1;
        for (int i = 0; i < count; i++)
        {
            int record = cmap + 4 + (i * 8);
            int platform = U16(record);
            int encoding = U16(record + 2);
            int offset = cmap + (int)U32(record + 4);
            if (U16(offset) == 4 && ((platform == 3 && encoding == 1) || platform == 0))
            {
                subtable = offset;
                break;
            }
        }

        if (subtable < 0)
        {
            throw new InvalidDataException("the font has no Unicode cmap (format 4)");
        }

        int segCount = U16(subtable + 6) / 2;
        int ends = subtable + 14;
        int starts = ends + (segCount * 2) + 2;
        int deltas = starts + (segCount * 2);
        int rangeOffsets = deltas + (segCount * 2);
        for (int s = 0; s < segCount; s++)
        {
            int end = U16(ends + (s * 2));
            int start = U16(starts + (s * 2));
            int delta = I16(deltas + (s * 2));
            int rangeOffsetAt = rangeOffsets + (s * 2);
            int rangeOffset = U16(rangeOffsetAt);
            if (start == 0xFFFF)
            {
                continue;
            }

            for (int c = start; c <= end; c++)
            {
                int glyph;
                if (rangeOffset == 0)
                {
                    glyph = (c + delta) & 0xFFFF;
                }
                else
                {
                    int at = rangeOffsetAt + rangeOffset + ((c - start) * 2);
                    glyph = U16(at);
                    if (glyph != 0)
                    {
                        glyph = (glyph + delta) & 0xFFFF;
                    }
                }

                if (glyph != 0)
                {
                    _cmap[c] = glyph;
                }
            }
        }
    }

    private List<OutlinePoint[]> ReadGlyph(int glyph, int depth)
    {
        var contours = new List<OutlinePoint[]>();
        if (glyph < 0 || glyph >= _loca.Length - 1 || _loca[glyph] == _loca[glyph + 1] || depth > 8)
        {
            return contours;
        }

        int p = _glyf + _loca[glyph];
        int contourCount = I16(p);
        p += 10;
        if (contourCount >= 0)
        {
            var ends = new int[contourCount];
            for (int i = 0; i < contourCount; i++)
            {
                ends[i] = U16(p);
                p += 2;
            }

            int pointCount = contourCount == 0 ? 0 : ends[^1] + 1;
            p += 2 + U16(p); // instructions
            var flags = new byte[pointCount];
            for (int i = 0; i < pointCount;)
            {
                byte flag = _data[p++];
                flags[i++] = flag;
                if ((flag & 8) != 0)
                {
                    int repeat = _data[p++];
                    for (int r = 0; r < repeat && i < pointCount; r++)
                    {
                        flags[i++] = flag;
                    }
                }
            }

            var xs = new int[pointCount];
            var ys = new int[pointCount];
            p = ReadCoordinates(flags, xs, p, shortBit: 2, sameBit: 16);
            ReadCoordinates(flags, ys, p, shortBit: 4, sameBit: 32);

            int first = 0;
            foreach (int end in ends)
            {
                var contour = new OutlinePoint[end - first + 1];
                for (int i = first; i <= end; i++)
                {
                    contour[i - first] = new OutlinePoint(xs[i], ys[i], (flags[i] & 1) != 0);
                }

                contours.Add(contour);
                first = end + 1;
            }

            return contours;
        }

        // A composite glyph: other glyphs, each moved and possibly scaled.
        while (true)
        {
            int flags = U16(p);
            int component = U16(p + 2);
            p += 4;
            double dx, dy;
            if ((flags & 1) != 0)
            {
                dx = I16(p);
                dy = I16(p + 2);
                p += 4;
            }
            else
            {
                dx = (sbyte)_data[p];
                dy = (sbyte)_data[p + 1];
                p += 2;
            }

            double a = 1, b = 0, c = 0, d = 1;
            if ((flags & 8) != 0)
            {
                a = d = F2Dot14(p);
                p += 2;
            }
            else if ((flags & 0x40) != 0)
            {
                a = F2Dot14(p);
                d = F2Dot14(p + 2);
                p += 4;
            }
            else if ((flags & 0x80) != 0)
            {
                a = F2Dot14(p);
                b = F2Dot14(p + 2);
                c = F2Dot14(p + 4);
                d = F2Dot14(p + 6);
                p += 8;
            }

            foreach (var contour in ReadGlyph(component, depth + 1))
            {
                contours.Add([.. contour.Select(q => new OutlinePoint((a * q.X) + (c * q.Y) + dx, (b * q.X) + (d * q.Y) + dy, q.OnCurve))]);
            }

            if ((flags & 0x20) == 0)
            {
                return contours;
            }
        }
    }

    private int ReadCoordinates(byte[] flags, int[] values, int p, int shortBit, int sameBit)
    {
        int value = 0;
        for (int i = 0; i < flags.Length; i++)
        {
            int flag = flags[i];
            if ((flag & shortBit) != 0)
            {
                int delta = _data[p++];
                value += (flag & sameBit) != 0 ? delta : -delta;
            }
            else if ((flag & sameBit) == 0)
            {
                value += I16(p);
                p += 2;
            }

            values[i] = value;
        }

        return p;
    }

    private double F2Dot14(int at) => I16(at) / 16384.0;

    private ushort U16(int at) => BinaryPrimitives.ReadUInt16BigEndian(_data.AsSpan(at));

    private short I16(int at) => BinaryPrimitives.ReadInt16BigEndian(_data.AsSpan(at));

    private uint U32(int at) => BinaryPrimitives.ReadUInt32BigEndian(_data.AsSpan(at));
}
