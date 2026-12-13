using System.Globalization;
using System.Text;
using Sinew.Engine;
using Sinew.Engine.Charts;
using Sinew.Engine.Tables;
using Sinew.Render.Charts;
using Sinew.Render.Output;
using Sinew.Render.Terminal;
using Sinew.Syntax;

namespace Sinew.Render;

/// <summary>
/// What show prints and what save writes. Show picks a representation (see <see cref="ShowRules"/>)
/// and draws it for the terminal; save picks the format from the file extension.
/// </summary>
public sealed class Pictures : IPictures
{
    public static readonly string[] Formats = [".svg", ".png", ".html", ".csv", ".md"];

    private readonly Interpreter _interpreter;

    public Pictures(Interpreter interpreter)
    {
        _interpreter = interpreter;
    }

    /// <summary>Terminal columns available to charts.</summary>
    public int Width { get; init; } = 80;

    /// <summary>Use ANSI colours in terminal charts.</summary>
    public bool Color { get; init; }

    public string Show(Value value, string? label, string? representation, TextSpan? representationSpan)
    {
        var chosen = representation is null
            ? ShowRules.Pick(value, label, _interpreter.Tables)
            : ShowRules.Named(value, representation, label, _interpreter.Tables, representationSpan);
        return Draw(chosen, label);
    }

    /// <summary>What the REPL echoes for a value.</summary>
    public string? Echo(Value value) => value is NothingValue ? null : Show(value, null, null, null);

    private string Draw(Representation representation, string? label) => representation switch
    {
        TextRepresentation text => text.Text,
        TableRepresentation table => ShowRenderer.RenderTable(table.Table, label),
        SparklineRepresentation spark => Sparkline(spark, Width),
        ChartRepresentation chart => new TerminalChart(Width, Color).Render(chart.Chart),
        _ => "",
    };

    public string Save(Value value, string fullPath, string displayPath, TextSpan span, TextSpan pathSpan)
    {
        string extension = Path.GetExtension(fullPath).ToLowerInvariant();
        if (!Formats.Contains(extension))
        {
            throw SinewException.Runtime(
                extension.Length == 0 ? "add an extension to say which format to save" : $"Sinew cannot save {extension} files",
                pathSpan,
                "formats: " + string.Join(", ", Formats));
        }

        string? folder = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(folder))
        {
            Directory.CreateDirectory(folder);
        }

        if (extension is ".csv" or ".md")
        {
            var table = value as TableValue ?? throw SinewException.Runtime(
                $"only tables can be saved as {extension}, and this is a {value.TypeName}", span, "save a chart as .svg, .png or .html");
            File.WriteAllText(fullPath, extension == ".csv" ? Csv(table.Data) : Markdown(table.Data));
            return $"saved {displayPath} ({Schema.Plural(table.Data.RowCount, "row")})";
        }

        var picture = value switch
        {
            ChartValue chart => chart,
            TableValue or ListValue => ShowRules.Pick(value, null, _interpreter.Tables) switch
            {
                ChartRepresentation c => c.Chart,
                SparklineRepresentation spark => ShowRules.IndexLine(spark, _interpreter.Tables),
                _ => null,
            },
            _ => null,
        };

        if (picture is null)
        {
            if (value is TableValue table && extension == ".html")
            {
                File.WriteAllText(fullPath, Html.Page(null, table.Data, displayPath));
                return $"saved {displayPath} (a table of {Schema.Plural(table.Data.RowCount, "row")})";
            }

            throw SinewException.Runtime(
                $"there is no picture of this {value.TypeName} to save as {extension}",
                span,
                value is TableValue ? "make one with chart(t, x: …, y: …) + line(), or save the table as .csv, .md or .html" : "save charts and tables");
        }

        var scene = ChartLayout.Draw(picture);
        switch (extension)
        {
            case ".svg":
                File.WriteAllText(fullPath, SvgWriter.Write(scene));
                break;
            case ".png":
                File.WriteAllBytes(fullPath, PngWriter.Write(scene));
                break;
            default:
                File.WriteAllText(fullPath, Html.Page(scene, picture.Table.Data, displayPath));
                break;
        }

        return $"saved {displayPath} ({SvgWriter.N(scene.Width)} × {SvgWriter.N(scene.Height)})";
    }

    /// <summary>▁▂▃▅▇ and the minimum, median and maximum.</summary>
    public static string Sparkline(SparklineRepresentation spark, int width)
    {
        var values = spark.Values.Where(v => !double.IsNaN(v)).ToList();
        if (values.Count == 0)
        {
            return $"{spark.Name}: no values";
        }

        const string levels = "▁▂▃▄▅▆▇█";
        double min = values.Min(), max = values.Max();
        int cells = Math.Min(spark.Values.Length, Math.Max(10, width - 2));
        var line = new StringBuilder();
        for (int c = 0; c < cells; c++)
        {
            // Average the values that fall into this cell.
            int from = c * spark.Values.Length / cells, to = Math.Max(from + 1, (c + 1) * spark.Values.Length / cells);
            var bucket = spark.Values[from..to].Where(v => !double.IsNaN(v)).ToList();
            if (bucket.Count == 0)
            {
                line.Append(' ');
                continue;
            }

            double t = max == min ? 0.5 : (bucket.Average() - min) / (max - min);
            line.Append(levels[Math.Clamp((int)Math.Round(t * 7), 0, 7)]);
        }

        var sorted = values.Order().ToList();
        double median = sorted.Count % 2 == 1 ? sorted[sorted.Count / 2] : (sorted[(sorted.Count / 2) - 1] + sorted[sorted.Count / 2]) / 2;
        int missing = spark.Values.Length - values.Count;
        string summary = $"{spark.Name} · {Schema.Plural(values.Count, "value")} · min {Format.Float(min)} · median {Format.Float(median)} · max {Format.Float(max)}";
        if (missing > 0)
        {
            summary += $" · {missing} missing";
        }

        return summary + "\n" + line;
    }

    public static string Csv(TableData data)
    {
        var sb = new StringBuilder();
        sb.Append(string.Join(",", data.Schema.Names.Select(CsvField))).Append('\n');
        for (int r = 0; r < data.RowCount; r++)
        {
            sb.Append(string.Join(",", Enumerable.Range(0, data.Schema.Count).Select(c => CsvField(Cell(data.Column(c)[r]))))).Append('\n');
        }

        return sb.ToString();
    }

    public static string Markdown(TableData data)
    {
        var sb = new StringBuilder();
        string Escape(string s) => s.Replace("|", "\\|", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal);
        bool[] numeric = [.. data.Schema.Columns.Select(c => c.Type.Kind is ColumnKind.Number or ColumnKind.Float)];
        sb.Append("| ").Append(string.Join(" | ", data.Schema.Names.Select(Escape))).Append(" |\n");
        sb.Append("| ").Append(string.Join(" | ", numeric.Select(n => n ? "---:" : "---"))).Append(" |\n");
        for (int r = 0; r < data.RowCount; r++)
        {
            sb.Append("| ").Append(string.Join(" | ", Enumerable.Range(0, data.Schema.Count).Select(c => Escape(Cell(data.Column(c)[r]))))).Append(" |\n");
        }

        return sb.ToString();
    }

    private static string Cell(Value value) => value switch
    {
        MissingValue => "",
        _ => Plot.Key(value),
    };

    private static string CsvField(string text)
        => text.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + text.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : text;

    /// <summary>One self-contained HTML page: the chart (with hover values) and its data as a table.</summary>
    private static class Html
    {
        public static string Page(Scene? scene, TableData data, string name)
        {
            string title = scene?.Title ?? Path.GetFileNameWithoutExtension(name);
            var sb = new StringBuilder();
            sb.Append("<!DOCTYPE html>\n<html lang=\"en\">\n<head>\n<meta charset=\"utf-8\">\n");
            sb.Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n");
            sb.Append("<title>").Append(SvgWriter.Escape(title)).Append("</title>\n");
            sb.Append("""
                <style>
                  body { margin: 0; padding: 24px; background: #f9f9f9; color: #191919; font-family: system-ui, -apple-system, "Segoe UI", sans-serif; }
                  figure { margin: 0 0 16px; display: inline-block; background: #ffffff; border-radius: 8px; box-shadow: 0 0 0 1px rgba(11,11,11,0.10); overflow: hidden; }
                  svg { display: block; max-width: 100%; height: auto; }
                  details { margin-top: 8px; }
                  summary { cursor: pointer; color: #666666; }
                  table { border-collapse: collapse; margin-top: 8px; font-variant-numeric: tabular-nums; background: #ffffff; }
                  th, td { padding: 4px 10px; border-bottom: 1px solid #e7e7e7; text-align: left; }
                  td.n { text-align: right; }
                  footer { margin-top: 16px; color: #666666; font-size: 12px; }
                </style>

                """);
            sb.Append("</head>\n<body>\n");
            if (scene is not null)
            {
                sb.Append("<figure>\n").Append(SvgWriter.Write(scene, standalone: false)).Append("</figure>\n");
                sb.Append("<details>\n<summary>Data</summary>\n");
            }

            sb.Append("<table>\n<thead><tr>");
            foreach (string column in data.Schema.Names)
            {
                sb.Append("<th>").Append(SvgWriter.Escape(column)).Append("</th>");
            }

            sb.Append("</tr></thead>\n<tbody>\n");
            for (int r = 0; r < data.RowCount; r++)
            {
                sb.Append("<tr>");
                for (int c = 0; c < data.Schema.Count; c++)
                {
                    bool numeric = data.Schema.Columns[c].Type.Kind is ColumnKind.Number or ColumnKind.Float;
                    sb.Append(numeric ? "<td class=\"n\">" : "<td>").Append(SvgWriter.Escape(Cell(data.Column(c)[r]))).Append("</td>");
                }

                sb.Append("</tr>\n");
            }

            sb.Append("</tbody>\n</table>\n");
            if (scene is not null)
            {
                sb.Append("</details>\n");
            }

            if (!data.Sources.IsDefaultOrEmpty)
            {
                sb.Append("<footer>Sources: ").Append(SvgWriter.Escape(string.Join(", ", data.Sources))).Append("</footer>\n");
            }

            sb.Append("</body>\n</html>\n");
            return sb.ToString();
        }
    }

    internal static string Invariant(double value) => value.ToString(CultureInfo.InvariantCulture);
}
