using System.Buffers.Binary;
using System.IO.Compression;
using BarPos.Sinew.Runtime;
using Sinew.Render;
using Sinew.Render.Charts;
using Sinew.Render.Fonts;
using Sinew.Render.Output;
using static Sinew.Tests.Unit.TestHelpers;

namespace Sinew.Tests.Unit;

public class RenderTests
{
    [Fact]
    public void Embedded_font_measures_and_outlines_text()
    {
        var font = Font.Regular;
        Assert.Equal(2048, font.UnitsPerEm);
        Assert.True(font.Measure("Revenue", 12) > font.Measure("Rev", 12));
        Assert.Equal(font.Measure("ab", 10), font.Measure("a", 10) + font.Measure("b", 10), 6);
        Assert.NotEmpty(font.Outline(font.GlyphIndex('ł'))); // a composite or plain glyph from Latin Extended-A
        Assert.Equal(font.GlyphIndex('?'), font.GlyphIndex('\u6f22')); // characters outside the subset fall back to ?
    }

    [Fact]
    public void Rasterizer_fills_shapes_with_exact_coverage()
    {
        var scene = new Scene(10, 10, Rgb.Parse("#ffffff"));
        scene.Add(new RectShape(2, 2, 4, 4, Rgb.Parse("#000000")));
        scene.Add(new RectShape(7, 0, 0.5, 10, Rgb.Parse("#ff0000")));
        var raster = new Rasterizer(scene, 1);
        byte[] rgb = raster.ToRgb();
        byte[] Pixel(int x, int y) => rgb.AsSpan(((y * 10) + x) * 3, 3).ToArray();

        Assert.Equal(new byte[] { 0, 0, 0 }, Pixel(3, 3));         // inside the square
        Assert.Equal(new byte[] { 255, 255, 255 }, Pixel(1, 1));   // outside it
        Assert.Equal(new byte[] { 255, 128, 128 }, Pixel(7, 5));   // half a pixel of red
    }

    [Fact]
    public void Png_has_a_valid_header_and_decodes_to_the_pixels()
    {
        byte[] rgb = [255, 0, 0, 0, 255, 0, 0, 0, 255, 10, 20, 30];
        byte[] png = PngWriter.Encode(rgb, 2, 2);
        Assert.Equal(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G' }, png[..4]);
        Assert.Equal(2, BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16)));

        // Find IDAT, inflate it, and undo the "up" filter.
        int at = 8;
        byte[]? idat = null;
        while (at < png.Length)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(at));
            string type = System.Text.Encoding.ASCII.GetString(png, at + 4, 4);
            if (type == "IDAT")
            {
                idat = png[(at + 8)..(at + 8 + length)];
            }

            at += 12 + length;
        }

        using var inflated = new MemoryStream();
        using (var zlib = new ZLibStream(new MemoryStream(idat!), CompressionMode.Decompress))
        {
            zlib.CopyTo(inflated);
        }

        byte[] raw = inflated.ToArray();
        Assert.Equal(2 * 7, raw.Length);
        var decoded = new byte[12];
        for (int y = 0; y < 2; y++)
        {
            for (int i = 0; i < 6; i++)
            {
                decoded[(y * 6) + i] = (byte)(raw[(y * 7) + 1 + i] + (y == 0 ? 0 : decoded[((y - 1) * 6) + i]));
            }
        }

        Assert.Equal(rgb, decoded);
    }

    [Theory]
    [InlineData("184220.5", "184,220.5")]
    [InlineData("-1234567", "-1,234,567")]
    [InlineData("999.99", "999.99")]
    public void Numbers_get_thousands_separators(string value, string expected)
    {
        Assert.Equal(expected, Format.Number(decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture)));
    }

    [Fact]
    public void Linear_ticks_are_round_and_cover_the_data()
    {
        var scale = new Scale();
        Ticks.Linear(scale, 456.84, 1577.68, 5);
        Assert.Equal(400, scale.Min);
        Assert.Equal(1600, scale.Max);
        Assert.Equal(["400", "600", "800", "1,000", "1,200", "1,400", "1,600"], scale.Ticks.Select(t => t.Label));

        Ticks.Linear(scale, 0, 48_000, 4);
        Assert.Equal("10K", scale.Ticks[1].Label);
    }

    [Fact]
    public void Svg_numbers_are_short_and_never_negative_zero()
    {
        Assert.Equal("1.23", SvgWriter.N(1.23456));
        Assert.Equal("0", SvgWriter.N(-0.0001));
        Assert.Equal("12", SvgWriter.N(12));
    }

    [Fact]
    public void Embedding_api_renders_a_chart_as_svg_png_and_text()
    {
        string folder = Directory.CreateTempSubdirectory("sinew-render-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "points.csv"), "a,b\n1,2\n2,5\n3,4\n");
            var engine = SinewEngine.Create(new SinewOptions { BaseDirectory = folder });
            var result = engine.Run("chart(read csv \"points.csv\", x: a, y: b) + line() | title \"Points\"");
            Assert.True(result.Success, result.Error?.Formatted);

            string svg = System.Text.Encoding.UTF8.GetString(engine.Render(result, OutputFormat.Svg));
            Assert.StartsWith("<?xml", svg, StringComparison.Ordinal);
            Assert.Contains("<title>Points</title>", svg, StringComparison.Ordinal);
            Assert.Contains("<polyline", svg, StringComparison.Ordinal);

            byte[] png = engine.Render(result, OutputFormat.Png);
            Assert.Equal((byte)'P', png[1]);
            Assert.Equal(1280, BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16)));

            Assert.StartsWith("Points", result.Display, StringComparison.Ordinal);
            Assert.Throws<InvalidOperationException>(() => engine.Render(result, OutputFormat.Csv));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Charts_are_values_that_print_their_layers()
    {
        Assert.Equal("layer line", Eval("line(color: \"gray\")"));
        Assert.Equal("fn chart(...)", Eval("chart"));
    }

    [Fact]
    public void Text_still_converts_values_to_text()
    {
        Assert.Equal("\"12\"", Eval("text(12)"));
        Assert.Equal("\"12\"", Eval("12 | text"));
    }

    [Fact]
    public void A_layer_cannot_come_first()
    {
        Assert.Contains("a layer is added to a chart", Error("line() + 1").Message, StringComparison.Ordinal);
    }
}
