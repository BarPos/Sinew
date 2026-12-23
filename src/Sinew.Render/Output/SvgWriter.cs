using System.Globalization;
using System.Text;

namespace Sinew.Render.Output;

/// <summary>Writes a <see cref="Scene"/> as SVG, the reference output: crisp, editable, and with hover tooltips.</summary>
public static class SvgWriter
{
    public const string FontFamily = "'DejaVu Sans', system-ui, -apple-system, 'Segoe UI', Helvetica, Arial, sans-serif";

    public static string Write(Scene scene, bool standalone = true)
    {
        var sb = new StringBuilder();
        if (standalone)
        {
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n");
        }

        sb.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{N(scene.Width)}\" height=\"{N(scene.Height)}\" viewBox=\"0 0 {N(scene.Width)} {N(scene.Height)}\" role=\"img\" font-family=\"{Escape(scene.FontFamily ?? FontFamily).Replace("\"", "&quot;", StringComparison.Ordinal)}\">\n");
        if (scene.Title is { } title)
        {
            sb.Append("  <title>").Append(Escape(title)).Append("</title>\n");
        }

        sb.Append($"  <rect width=\"{N(scene.Width)}\" height=\"{N(scene.Height)}\" fill=\"{scene.Background.Hex}\"/>\n");
        int? group = null;
        foreach (var shape in scene.Shapes)
        {
            if (scene.Frames > 0 && shape.Frame != group)
            {
                if (group is not null)
                {
                    sb.Append("  </g>\n");
                }

                group = shape.Frame;
                if (group is int frame)
                {
                    sb.Append("  <g visibility=\"hidden\">").Append(FrameAnimation(frame, scene.Frames, scene.FrameSeconds)).Append('\n');
                }
            }

            sb.Append(group is null ? "  " : "    ");
            WriteShape(sb, shape);
            sb.Append('\n');
        }

        if (group is not null)
        {
            sb.Append("  </g>\n");
        }

        sb.Append("</svg>\n");
        return sb.ToString();
    }

    /// <summary>
    /// Shows a frame's group during its share of the loop, with SVG's own animation, so the picture plays in
    /// browsers without a script. Each frame shows for <paramref name="seconds"/>, and the loop repeats.
    /// </summary>
    private static string FrameAnimation(int frame, int frames, double seconds)
    {
        string At(int i) => N(i / (double)frames);
        string values, times;
        if (frame == 0)
        {
            (values, times) = frames == 1 ? ("visible", "0") : ("visible;hidden", $"0;{At(1)}");
        }
        else if (frame == frames - 1)
        {
            (values, times) = ("hidden;visible", $"0;{At(frame)}");
        }
        else
        {
            (values, times) = ("hidden;visible;hidden", $"0;{At(frame)};{At(frame + 1)}");
        }

        return $"<animate attributeName=\"visibility\" values=\"{values}\" keyTimes=\"{times}\" dur=\"{N(frames * seconds)}s\" calcMode=\"discrete\" repeatCount=\"indefinite\"/>";
    }

    private static void WriteShape(StringBuilder sb, Shape shape)
    {
        string? tip = shape.Tip is { Length: > 0 } t ? $"<title>{Escape(t)}</title>" : null;
        string close = tip is null ? "/>" : $">{tip}";

        switch (shape)
        {
            case RectShape rect when rect.Rounded != RoundedEnd.None && rect.Radius > 0:
                sb.Append($"<path d=\"{RoundedPath(rect)}\" fill=\"{rect.Fill.Hex}\"{Opacity(rect.Opacity)}{close}");
                if (tip is not null)
                {
                    sb.Append("</path>");
                }

                break;
            case RectShape rect:
                sb.Append($"<rect x=\"{N(rect.X)}\" y=\"{N(rect.Y)}\" width=\"{N(rect.Width)}\" height=\"{N(rect.Height)}\"");
                if (rect.Radius > 0)
                {
                    sb.Append($" rx=\"{N(rect.Radius)}\"");
                }

                sb.Append($" fill=\"{rect.Fill.Hex}\"{Opacity(rect.Opacity)}{close}");
                if (tip is not null)
                {
                    sb.Append("</rect>");
                }

                break;
            case LineShape line:
                sb.Append($"<line x1=\"{N(line.X1)}\" y1=\"{N(line.Y1)}\" x2=\"{N(line.X2)}\" y2=\"{N(line.Y2)}\" stroke=\"{line.Stroke.Hex}\" stroke-width=\"{N(line.Width)}\"{Dash(line.Dash)}{close}");
                if (tip is not null)
                {
                    sb.Append("</line>");
                }

                break;
            case PolylineShape poly:
                sb.Append($"<polyline points=\"{Points(poly.Points)}\" fill=\"none\" stroke=\"{poly.Stroke.Hex}\" stroke-width=\"{N(poly.Width)}\" stroke-linejoin=\"round\" stroke-linecap=\"round\"{Dash(poly.Dash)}{close}");
                if (tip is not null)
                {
                    sb.Append("</polyline>");
                }

                break;
            case PolygonShape polygon:
                sb.Append($"<polygon points=\"{Points(polygon.Points)}\" fill=\"{polygon.Fill.Hex}\"{Opacity(polygon.Opacity)}");
                if (polygon.Stroke is { } stroke)
                {
                    sb.Append($" stroke=\"{stroke.Hex}\" stroke-width=\"{N(polygon.StrokeWidth)}\" stroke-linejoin=\"round\"");
                }

                sb.Append(close);
                if (tip is not null)
                {
                    sb.Append("</polygon>");
                }

                break;
            case CircleShape circle:
                sb.Append($"<circle cx=\"{N(circle.X)}\" cy=\"{N(circle.Y)}\" r=\"{N(circle.Radius)}\" fill=\"{circle.Fill.Hex}\"");
                if (circle.Ring is { } ring)
                {
                    sb.Append($" stroke=\"{ring.Hex}\" stroke-width=\"{N(circle.RingWidth)}\"");
                }

                sb.Append(close);
                if (tip is not null)
                {
                    sb.Append("</circle>");
                }

                break;
            case HitShape hit:
                sb.Append($"<circle cx=\"{N(hit.X)}\" cy=\"{N(hit.Y)}\" r=\"{N(hit.Radius)}\" fill=\"transparent\"{close}");
                if (tip is not null)
                {
                    sb.Append("</circle>");
                }

                break;
            case TextShape text:
                string anchor = text.Anchor switch
                {
                    TextAnchor.Middle => " text-anchor=\"middle\"",
                    TextAnchor.End => " text-anchor=\"end\"",
                    _ => "",
                };
                string weight = text.Bold ? " font-weight=\"bold\"" : "";
                sb.Append($"<text x=\"{N(text.X)}\" y=\"{N(text.Y)}\" font-size=\"{N(text.Size)}\" fill=\"{text.Color.Hex}\"{anchor}{weight}>{tip}{Escape(text.Text)}</text>");
                break;
        }
    }

    /// <summary>A bar with its data end rounded and its baseline end square.</summary>
    private static string RoundedPath(RectShape r)
    {
        double x = r.X, y = r.Y, w = r.Width, h = r.Height, k = r.Radius;
        string arc = $"a{N(k)},{N(k)} 0 0 1 ";
        return r.Rounded switch
        {
            RoundedEnd.Top => $"M{N(x)},{N(y + h)}V{N(y + k)}{arc}{N(k)},{N(-k)}H{N(x + w - k)}{arc}{N(k)},{N(k)}V{N(y + h)}Z",
            RoundedEnd.Bottom => $"M{N(x)},{N(y)}H{N(x + w)}V{N(y + h - k)}{arc}{N(-k)},{N(k)}H{N(x + k)}{arc}{N(-k)},{N(-k)}Z",
            RoundedEnd.Right => $"M{N(x)},{N(y)}H{N(x + w - k)}{arc}{N(k)},{N(k)}V{N(y + h - k)}{arc}{N(-k)},{N(k)}H{N(x)}Z",
            _ => $"M{N(x + w)},{N(y)}V{N(y + h)}H{N(x + k)}{arc}{N(-k)},{N(-k)}V{N(y + k)}{arc}{N(k)},{N(-k)}Z",
        };
    }

    private static string Opacity(double opacity) => opacity < 1 ? $" fill-opacity=\"{N(opacity)}\"" : "";

    private static string Dash(double[]? dash) => dash is null ? "" : $" stroke-dasharray=\"{string.Join(" ", dash.Select(N))}\"";

    private static string Points(IReadOnlyList<Point> points) => string.Join(" ", points.Select(p => $"{N(p.X)},{N(p.Y)}"));

    /// <summary>A number with at most two decimals, so files are small and the same on every computer.</summary>
    public static string N(double value)
    {
        double rounded = Math.Round(value, 2);
        if (rounded == 0)
        {
            rounded = 0; // no "-0"
        }

        return rounded.ToString("0.##", CultureInfo.InvariantCulture);
    }

    public static string Escape(string text) => text
        .Replace("&", "&amp;", StringComparison.Ordinal)
        .Replace("<", "&lt;", StringComparison.Ordinal)
        .Replace(">", "&gt;", StringComparison.Ordinal)
        .Replace("\"", "&quot;", StringComparison.Ordinal);
}
