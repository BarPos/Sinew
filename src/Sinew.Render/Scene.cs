using System.Globalization;

namespace Sinew.Render;

/// <summary>An sRGB colour.</summary>
public readonly record struct Rgb(byte R, byte G, byte B)
{
    public string Hex => $"#{R:x2}{G:x2}{B:x2}";

    public static Rgb Parse(string hex)
    {
        hex = hex.TrimStart('#');
        if (hex.Length == 3)
        {
            hex = string.Concat(hex.Select(c => $"{c}{c}"));
        }

        int value = int.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return new Rgb((byte)(value >> 16), (byte)(value >> 8), (byte)value);
    }

    public static bool TryParse(string text, out Rgb color)
    {
        color = default;
        string hex = text.TrimStart('#');
        if (!text.StartsWith('#') || hex.Length is not (3 or 6) || !hex.All(Uri.IsHexDigit))
        {
            return false;
        }

        color = Parse(hex);
        return true;
    }

    /// <summary>Relative luminance, for choosing a readable label colour on a fill.</summary>
    public double Luminance
    {
        get
        {
            static double Channel(byte c)
            {
                double v = c / 255.0;
                return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
            }

            return (0.2126 * Channel(R)) + (0.7152 * Channel(G)) + (0.0722 * Channel(B));
        }
    }

    public static Rgb Mix(Rgb a, Rgb b, double t) => new(
        (byte)Math.Round(a.R + ((b.R - a.R) * t)),
        (byte)Math.Round(a.G + ((b.G - a.G) * t)),
        (byte)Math.Round(a.B + ((b.B - a.B) * t)));
}

public readonly record struct Point(double X, double Y);

public enum TextAnchor
{
    Start,
    Middle,
    End,
}

/// <summary>Which end of a bar is rounded: the data end, never the baseline.</summary>
public enum RoundedEnd
{
    None,
    Top,
    Bottom,
    Left,
    Right,
}

/// <summary>Something drawn. <see cref="Tip"/> becomes a hover tooltip in SVG and HTML.</summary>
public abstract record Shape
{
    public string? Tip { get; init; }

    /// <summary>The frame of an animated picture the shape shows in, from 0; null when it shows in every frame.</summary>
    public int? Frame { get; init; }
}

public sealed record RectShape(double X, double Y, double Width, double Height, Rgb Fill, double Opacity = 1, RoundedEnd Rounded = RoundedEnd.None, double Radius = 0) : Shape;

public sealed record LineShape(double X1, double Y1, double X2, double Y2, Rgb Stroke, double Width, double[]? Dash = null) : Shape;

public sealed record PolylineShape(IReadOnlyList<Point> Points, Rgb Stroke, double Width, double[]? Dash = null) : Shape;

public sealed record PolygonShape(IReadOnlyList<Point> Points, Rgb Fill, double Opacity = 1, Rgb? Stroke = null, double StrokeWidth = 0) : Shape;

/// <summary>A filled circle; <see cref="Ring"/> is the surface-coloured ring that keeps overlapping dots apart.</summary>
public sealed record CircleShape(double X, double Y, double Radius, Rgb Fill, Rgb? Ring = null, double RingWidth = 0) : Shape;

/// <summary>An invisible hover target, so a line's points show their values. Only SVG and HTML use it.</summary>
public sealed record HitShape(double X, double Y, double Radius) : Shape;

/// <summary>Text with its baseline at <see cref="Y"/>.</summary>
public sealed record TextShape(double X, double Y, string Text, double Size, Rgb Color, TextAnchor Anchor = TextAnchor.Start, bool Bold = false) : Shape;

/// <summary>A drawing in pixels, written out as SVG or rasterised to PNG.</summary>
public sealed class Scene
{
    public Scene(double width, double height, Rgb background)
    {
        Width = width;
        Height = height;
        Background = background;
    }

    public double Width { get; }

    public double Height { get; }

    public Rgb Background { get; }

    /// <summary>The accessible title of the picture.</summary>
    public string? Title { get; set; }

    /// <summary>A font family for SVG in place of the default; PNG and terminals keep their own fonts.</summary>
    public string? FontFamily { get; set; }

    public List<Shape> Shapes { get; } = [];

    /// <summary>How many frames an animated picture has; 0 when it is still.</summary>
    public int Frames { get; set; }

    /// <summary>How long each frame shows, in seconds.</summary>
    public double FrameSeconds { get; set; } = 1;

    public void Add(Shape shape) => Shapes.Add(shape);

    /// <summary>The picture as one still: an animated one's last frame, for PNG and other formats that cannot move.</summary>
    public Scene Still()
    {
        if (Frames == 0)
        {
            return this;
        }

        var still = new Scene(Width, Height, Background) { Title = Title, FontFamily = FontFamily };
        still.Shapes.AddRange(Shapes.Where(s => s.Frame is null || s.Frame == Frames - 1));
        return still;
    }
}
