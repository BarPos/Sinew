using Sinew.Render.Fonts;

namespace Sinew.Render.Output;

/// <summary>
/// Draws a <see cref="Scene"/> into pixels without any native library. Shapes become polygons (strokes
/// are widened into quads with round joins), and each polygon is filled with exact-area anti-aliasing
/// using a signed-area accumulation buffer. Text is drawn from the embedded font's outlines.
/// </summary>
public sealed class Rasterizer
{
    private readonly int _width;
    private readonly int _height;
    private readonly double _scale;
    private readonly float[] _pixels; // premultiplied-free RGB in 0..1, opaque canvas

    public Rasterizer(Scene scene, double scale)
    {
        scene = scene.Still();
        _scale = scale;
        _width = Math.Max(1, (int)Math.Ceiling(scene.Width * scale));
        _height = Math.Max(1, (int)Math.Ceiling(scene.Height * scale));
        _pixels = new float[_width * _height * 3];
        for (int i = 0; i < _width * _height; i++)
        {
            _pixels[i * 3] = scene.Background.R / 255f;
            _pixels[(i * 3) + 1] = scene.Background.G / 255f;
            _pixels[(i * 3) + 2] = scene.Background.B / 255f;
        }

        foreach (var shape in scene.Shapes)
        {
            Draw(shape);
        }
    }

    public int Width => _width;

    public int Height => _height;

    /// <summary>The image as 8-bit RGB rows.</summary>
    public byte[] ToRgb()
    {
        var bytes = new byte[_pixels.Length];
        for (int i = 0; i < _pixels.Length; i++)
        {
            bytes[i] = (byte)Math.Clamp((int)Math.Round(_pixels[i] * 255), 0, 255);
        }

        return bytes;
    }

    private void Draw(Shape shape)
    {
        switch (shape)
        {
            case RectShape rect:
                Fill([RectPolygon(rect)], rect.Fill, rect.Opacity);
                break;
            case LineShape line:
                Stroke([new Point(line.X1, line.Y1), new Point(line.X2, line.Y2)], line.Width, line.Dash, line.Stroke, roundCaps: false);
                break;
            case PolylineShape poly:
                Stroke(poly.Points, poly.Width, poly.Dash, poly.Stroke, roundCaps: true);
                break;
            case PolygonShape polygon:
                Fill([polygon.Points], polygon.Fill, polygon.Opacity);
                if (polygon.Stroke is { } stroke && polygon.StrokeWidth > 0)
                {
                    Stroke([.. polygon.Points, polygon.Points[0]], polygon.StrokeWidth, null, stroke, roundCaps: true);
                }

                break;
            case CircleShape circle:
                if (circle.Ring is { } ring && circle.RingWidth > 0)
                {
                    Fill([Circle(circle.X, circle.Y, circle.Radius + (circle.RingWidth / 2))], ring, 1);
                }

                Fill([Circle(circle.X, circle.Y, circle.Radius)], circle.Fill, 1);
                break;
            case TextShape text:
                DrawText(text);
                break;
        }
    }

    // ----- Geometry -----

    private static List<Point> Circle(double cx, double cy, double r)
    {
        int steps = Math.Clamp((int)(r * 4), 12, 64);
        var points = new List<Point>(steps);
        for (int i = 0; i < steps; i++)
        {
            double a = 2 * Math.PI * i / steps;
            points.Add(new Point(cx + (r * Math.Cos(a)), cy + (r * Math.Sin(a))));
        }

        return points;
    }

    private static List<Point> RectPolygon(RectShape r)
    {
        double x = r.X, y = r.Y, w = r.Width, h = r.Height, k = Math.Min(r.Radius, Math.Min(w, h) / 2);
        if (k <= 0)
        {
            return [new(x, y), new(x + w, y), new(x + w, y + h), new(x, y + h)];
        }

        // Corners in clockwise order from top-left; each is rounded or square.
        bool tl, tr, br, bl;
        (tl, tr, br, bl) = r.Rounded switch
        {
            RoundedEnd.Top => (true, true, false, false),
            RoundedEnd.Bottom => (false, false, true, true),
            RoundedEnd.Right => (false, true, true, false),
            RoundedEnd.Left => (true, false, false, true),
            _ => (true, true, true, true),
        };
        var points = new List<Point>();
        void Corner(bool round, double cx, double cy, double startAngle, double px, double py)
        {
            if (!round)
            {
                points.Add(new Point(px, py));
                return;
            }

            for (int i = 0; i <= 6; i++)
            {
                double a = startAngle + (Math.PI / 2 * i / 6);
                points.Add(new Point(cx + (k * Math.Cos(a)), cy + (k * Math.Sin(a))));
            }
        }

        Corner(tl, x + k, y + k, Math.PI, x, y);
        Corner(tr, x + w - k, y + k, Math.PI * 1.5, x + w, y);
        Corner(br, x + w - k, y + h - k, 0, x + w, y + h);
        Corner(bl, x + k, y + h - k, Math.PI / 2, x, y + h);
        return points;
    }

    /// <summary>Widens a path into polygons: a quad per segment, plus round joins (and caps).</summary>
    private void Stroke(IReadOnlyList<Point> points, double width, double[]? dash, Rgb color, bool roundCaps)
    {
        var segments = new List<(Point A, Point B)>();
        for (int i = 0; i + 1 < points.Count; i++)
        {
            segments.Add((points[i], points[i + 1]));
        }

        if (dash is { Length: >= 2 })
        {
            segments = Dashes(segments, dash);
        }

        double h = width / 2;
        var polygons = new List<IReadOnlyList<Point>>();
        foreach (var (a, b) in segments)
        {
            double dx = b.X - a.X, dy = b.Y - a.Y;
            double length = Math.Sqrt((dx * dx) + (dy * dy));
            if (length < 1e-9)
            {
                continue;
            }

            double nx = -dy / length * h, ny = dx / length * h;
            polygons.Add([new(a.X + nx, a.Y + ny), new(b.X + nx, b.Y + ny), new(b.X - nx, b.Y - ny), new(a.X - nx, a.Y - ny)]);
        }

        if (roundCaps && dash is null)
        {
            for (int i = 0; i < points.Count; i++)
            {
                if (i == 0 || i == points.Count - 1 || points.Count > 2)
                {
                    polygons.Add(Circle(points[i].X, points[i].Y, h));
                }
            }
        }

        Fill(polygons, color, 1);
    }

    private static List<(Point, Point)> Dashes(List<(Point A, Point B)> segments, double[] pattern)
    {
        var result = new List<(Point, Point)>();
        int index = 0;
        double left = pattern[0];
        bool on = true;
        foreach (var (a, b) in segments)
        {
            double dx = b.X - a.X, dy = b.Y - a.Y;
            double length = Math.Sqrt((dx * dx) + (dy * dy));
            double pos = 0;
            while (pos < length)
            {
                double step = Math.Min(left, length - pos);
                if (on)
                {
                    result.Add((
                        new Point(a.X + (dx * pos / length), a.Y + (dy * pos / length)),
                        new Point(a.X + (dx * (pos + step) / length), a.Y + (dy * (pos + step) / length))));
                }

                pos += step;
                left -= step;
                if (left <= 1e-9)
                {
                    index = (index + 1) % pattern.Length;
                    left = pattern[index];
                    on = !on;
                }
            }
        }

        return result;
    }

    private void DrawText(TextShape text)
    {
        var font = Font.For(text.Bold);
        double width = font.Measure(text.Text, text.Size);
        double x = text.Anchor switch
        {
            TextAnchor.Middle => text.X - (width / 2),
            TextAnchor.End => text.X - width,
            _ => text.X,
        };
        double unit = text.Size / font.UnitsPerEm;
        var contours = new List<IReadOnlyList<Point>>();
        foreach (var rune in text.Text.EnumerateRunes())
        {
            int glyph = font.GlyphIndex(rune.Value);
            foreach (var contour in font.Outline(glyph))
            {
                contours.Add(Flatten(contour, x, text.Y, unit));
            }

            x += font.Advance(glyph, text.Size);
        }

        Fill(contours, text.Color, 1, normalize: false);
    }

    /// <summary>Turns a TrueType contour (quadratic B-spline) into points in scene units.</summary>
    private static List<Point> Flatten(OutlinePoint[] contour, double originX, double baseline, double unit)
    {
        var points = new List<Point>();
        if (contour.Length == 0)
        {
            return points;
        }

        Point Map(double fx, double fy) => new(originX + (fx * unit), baseline - (fy * unit));

        // Start at an on-curve point (or the midpoint of the first two off-curve points).
        int start = Array.FindIndex(contour, p => p.OnCurve);
        OutlinePoint first = start >= 0
            ? contour[start]
            : new OutlinePoint((contour[0].X + contour[1 % contour.Length].X) / 2, (contour[0].Y + contour[1 % contour.Length].Y) / 2, true);
        if (start < 0)
        {
            start = 0;
        }

        var current = first;
        points.Add(Map(current.X, current.Y));
        OutlinePoint? control = null;
        for (int i = 1; i <= contour.Length; i++)
        {
            var p = contour[(start + i) % contour.Length];
            if (i == contour.Length)
            {
                p = first;
            }

            if (p.OnCurve)
            {
                if (control is { } c)
                {
                    Quad(points, current, c, p, Map);
                }
                else
                {
                    points.Add(Map(p.X, p.Y));
                }

                current = p;
                control = null;
            }
            else if (control is { } c)
            {
                var mid = new OutlinePoint((c.X + p.X) / 2, (c.Y + p.Y) / 2, true);
                Quad(points, current, c, mid, Map);
                current = mid;
                control = p;
            }
            else
            {
                control = p;
            }
        }

        if (control is { } last)
        {
            Quad(points, current, last, first, Map);
        }

        return points;
    }

    private static void Quad(List<Point> points, OutlinePoint a, OutlinePoint c, OutlinePoint b, Func<double, double, Point> map)
    {
        const int steps = 6;
        for (int s = 1; s <= steps; s++)
        {
            double t = s / (double)steps, u = 1 - t;
            points.Add(map((u * u * a.X) + (2 * u * t * c.X) + (t * t * b.X), (u * u * a.Y) + (2 * u * t * c.Y) + (t * t * b.Y)));
        }
    }

    // ----- Filling -----

    /// <summary>
    /// Fills polygons together. Coverage is the absolute accumulated signed area, capped at 1, so
    /// overlapping polygons of the same orientation form a union, and holes in glyphs stay open.
    /// Polygons of strokes and shapes are made counter-clockwise first so they never cancel out.
    /// </summary>
    private void Fill(IReadOnlyList<IReadOnlyList<Point>> polygons, Rgb color, double opacity, bool normalize = true)
    {
        if (opacity <= 0)
        {
            return;
        }

        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        foreach (var polygon in polygons)
        {
            foreach (var p in polygon)
            {
                minX = Math.Min(minX, p.X * _scale);
                minY = Math.Min(minY, p.Y * _scale);
                maxX = Math.Max(maxX, p.X * _scale);
                maxY = Math.Max(maxY, p.Y * _scale);
            }
        }

        int x0 = Math.Max(0, (int)Math.Floor(minX));
        int y0 = Math.Max(0, (int)Math.Floor(minY));
        int x1 = Math.Min(_width, (int)Math.Ceiling(maxX) + 1);
        int y1 = Math.Min(_height, (int)Math.Ceiling(maxY) + 1);
        int w = x1 - x0, h = y1 - y0;
        if (w <= 0 || h <= 0)
        {
            return;
        }

        var acc = new float[(w * h) + 2];
        foreach (var polygon in polygons)
        {
            if (polygon.Count < 3)
            {
                continue;
            }

            // A glyph's contours keep their winding (holes); other shapes are made consistent.
            var ring = normalize && SignedArea(polygon) < 0 ? polygon.Reverse().ToList() : polygon;
            for (int i = 0; i < ring.Count; i++)
            {
                var a = ring[i];
                var b = ring[(i + 1) % ring.Count];
                Line(acc, w, h, (a.X * _scale) - x0, (a.Y * _scale) - y0, (b.X * _scale) - x0, (b.Y * _scale) - y0);
            }
        }

        float r = color.R / 255f, g = color.G / 255f, bl = color.B / 255f;
        float sum = 0;
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                sum += acc[(y * w) + x];
                float coverage = Math.Min(1f, Math.Abs(sum)) * (float)opacity;
                if (coverage <= 0.0005f)
                {
                    continue;
                }

                int i = (((y + y0) * _width) + x + x0) * 3;
                _pixels[i] += (r - _pixels[i]) * coverage;
                _pixels[i + 1] += (g - _pixels[i + 1]) * coverage;
                _pixels[i + 2] += (bl - _pixels[i + 2]) * coverage;
            }
        }
    }

    private static double SignedArea(IReadOnlyList<Point> polygon)
    {
        double area = 0;
        for (int i = 0; i < polygon.Count; i++)
        {
            var a = polygon[i];
            var b = polygon[(i + 1) % polygon.Count];
            area += (a.X * b.Y) - (b.X * a.Y);
        }

        return area;
    }

    /// <summary>Adds one edge's signed area to the accumulation buffer (the font-rs method).</summary>
    private static void Line(float[] acc, int w, int h, double x0, double y0, double x1, double y1)
    {
        if (Math.Abs(y0 - y1) < 1e-9)
        {
            return;
        }

        // Clamp x into the buffer: area beyond an edge folds onto it, which keeps coverage inside correct.
        x0 = Math.Clamp(x0, 0, w - 0.001);
        x1 = Math.Clamp(x1, 0, w - 0.001);

        double dir;
        if (y0 < y1)
        {
            dir = 1;
        }
        else
        {
            dir = -1;
            (x0, x1) = (x1, x0);
            (y0, y1) = (y1, y0);
        }

        double dxdy = (x1 - x0) / (y1 - y0);
        double x = x0;
        if (y0 < 0)
        {
            x -= y0 * dxdy;
        }

        int yStart = (int)Math.Max(0, y0);
        int yEnd = Math.Min(h, (int)Math.Ceiling(y1));
        for (int y = yStart; y < yEnd; y++)
        {
            int line = y * w;
            double dy = Math.Min(y + 1, y1) - Math.Max(y, y0);
            double xNext = x + (dxdy * dy);
            double d = dy * dir;
            double xa = Math.Min(x, xNext), xb = Math.Max(x, xNext);
            double xaFloor = Math.Floor(xa);
            int xai = (int)xaFloor;
            double xbCeil = Math.Ceiling(xb);
            int xbi = (int)xbCeil;
            if (xbi <= xai + 1)
            {
                double xmf = (0.5 * (x + xNext)) - xaFloor;
                acc[line + xai] += (float)(d - (d * xmf));
                acc[line + xai + 1] += (float)(d * xmf);
            }
            else
            {
                double s = 1 / (xb - xa);
                double xaf = xa - xaFloor;
                double a0 = 0.5 * s * (1 - xaf) * (1 - xaf);
                double xbf = xb - xbCeil + 1;
                double am = 0.5 * s * xbf * xbf;
                acc[line + xai] += (float)(d * a0);
                if (xbi == xai + 2)
                {
                    acc[line + xai + 1] += (float)(d * (1 - a0 - am));
                }
                else
                {
                    double a1 = s * (1.5 - xaf);
                    acc[line + xai + 1] += (float)(d * (a1 - a0));
                    for (int xi = xai + 2; xi < xbi - 1; xi++)
                    {
                        acc[line + xi] += (float)(d * s);
                    }

                    double a2 = a1 + ((xbi - xai - 3) * s);
                    acc[line + xbi - 1] += (float)(d * (1 - a2 - am));
                }

                acc[line + xbi] += (float)(d * am);
            }

            x = xNext;
        }
    }
}
