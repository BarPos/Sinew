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
/// <summary>A value <c>show</c> drew: its kind (chart, picture, table, report, a plugin's kind such as styled_table…), the name it was shown by, the text written, and the value in other formats.</summary>
public sealed record ShownValue(string Kind, string? Label, string Text, Func<string, byte[]?> Render);

public sealed class Pictures : IPictures
{
    public static readonly string[] Formats = [".svg", ".png", ".html", ".csv", ".md", ".xlsx"];

    private readonly Interpreter _interpreter;

    public Pictures(Interpreter interpreter)
    {
        _interpreter = interpreter;
    }

    /// <summary>Terminal columns available to charts.</summary>
    public int Width { get; init; } = 80;

    /// <summary>Use ANSI colours in terminal charts.</summary>
    public bool Color { get; init; }

    /// <summary>How charts are drawn at the terminal: as text, or as kitty or Sixel images.</summary>
    public GraphicsMode Graphics { get; set; } = GraphicsMode.Blocks;

    /// <summary>The Sinew version written in the footer of HTML reports, such as 2026.12.13.4.</summary>
    public string? Generator { get; init; }

    /// <summary>Called for each value show draws, besides the text it writes; embedding programs use it to draw pictures themselves.</summary>
    public Action<ShownValue>? Shown { get; set; }

    public string Show(Value value, string? label, string? representation, TextSpan? representationSpan)
    {
        if (value is Engine.Reports.ReportValue report)
        {
            string reportText = ReportRenderer.Terminal(report, this, Width);
            Shown?.Invoke(new ShownValue("report", label, reportText, format => RenderAs(report, format)));
            return reportText;
        }

        var chosen = representation is null
            ? ShowRules.Pick(value, label, _interpreter.Tables)
            : ShowRules.Named(value, representation, label, _interpreter.Tables, representationSpan);
        string text = Draw(chosen, label);
        if (Shown is { } shown)
        {
            var (kind, drawn) = chosen switch
            {
                ChartRepresentation chart => ("chart", (Value?)chart.Chart),
                SparklineRepresentation spark => ("sparkline", ShowRules.IndexLine(spark, _interpreter.Tables)),
                PictureRepresentation picture => ("picture", picture.Picture),
                ObjectRepresentation plugin => (plugin.Value.Object.Kind, plugin.Value),
                TableRepresentation table => ("table", table.Table),
                _ => ("text", null),
            };
            shown(new ShownValue(kind, label, text, format => drawn is null ? null : RenderAs(drawn, format)));
        }

        return text;
    }

    /// <summary>A value saved as svg, png, html or md into memory; null when it has no such form.</summary>
    private byte[]? RenderAs(Value value, string format)
    {
        string folder = Path.Combine(Path.GetTempPath(), "sinew-shown-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(folder, "shown." + format);
        try
        {
            Directory.CreateDirectory(folder);
            Save(value, path, path, default, default);
            return File.Exists(path) ? File.ReadAllBytes(path) : null;
        }
        catch (SinewException)
        {
            return null;
        }
        finally
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    /// <summary>What the REPL echoes for a value.</summary>
    public string? Echo(Value value) => value is NothingValue ? null : Show(value, null, null, null);

    private string Draw(Representation representation, string? label) => representation switch
    {
        TextRepresentation text => text.Text,
        PictureRepresentation picture => DrawPicture(picture.Picture),
        ObjectRepresentation shown => Present(shown.Value, "terminal", TerminalOptions, default) is TextValue presented ? presented.Value : ValueText.Repr(shown.Value),
        TableRepresentation table => ShowRenderer.RenderTable(table.Table, label),
        SparklineRepresentation spark => Sparkline(spark, Width),
        ChartRepresentation chart when Graphics != GraphicsMode.Blocks => TerminalGraphics.Draw(ChartLayout.Draw(chart.Chart), Graphics, Width).TrimEnd('\n'),
        ChartRepresentation chart => new TerminalChart(Width, Color).Render(chart.Chart),
        _ => "",
    };

    /// <summary>A plugin's picture at the terminal: an image where the terminal shows PNG images, else its description.</summary>
    private string DrawPicture(PictureValue picture)
        => Graphics == GraphicsMode.Kitty && picture.Mime == PictureValue.Png
            ? TerminalGraphics.Kitty(picture.Data, Width).TrimEnd('\n')
            : picture.Describe();

    /// <summary>What a plugin is told when it presents a value at the terminal: how wide it is and whether it shows colours.</summary>
    private RecordValue TerminalOptions => new([new("width", new NumberValue(Width)), new("color", BoolValue.Of(Color))]);

    /// <summary>Asks a plugin to present one of its values, as <paramref name="format"/>; null when it cannot.</summary>
    internal static Value? Present(PluginObjectValue value, string format, RecordValue? options, TextSpan span)
        => value.CanPresent(format) ? value.Object.Present(format, options, span) : null;

    public string Save(Value value, string fullPath, string displayPath, TextSpan span, TextSpan pathSpan, RecordValue? options = null, TextSpan? optionsSpan = null)
    {
        string extension = Path.GetExtension(fullPath).ToLowerInvariant();
        if (value is PluginObjectValue plugin && Formats.Contains(extension))
        {
            return SaveObject(plugin, fullPath, displayPath, extension, span, options);
        }

        if (options is not null)
        {
            throw SinewException.Runtime($"Sinew's own {extension} files take no options", optionsSpan ?? span, "leave out 'with { … }'");
        }

        if (value is PictureValue drawn && Formats.Contains(extension))
        {
            return SavePicture(drawn, fullPath, displayPath, extension, span);
        }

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

        if (value is Engine.Reports.ReportValue report)
        {
            switch (extension)
            {
                case ".html":
                    File.WriteAllText(fullPath, ReportRenderer.Html(report, _interpreter.Tables, Generator));
                    return $"saved {displayPath} (report \"{report.Title}\")";
                case ".md":
                {
                    var pictures = new List<string>();
                    File.WriteAllText(fullPath, ReportRenderer.Markdown(report, _interpreter.Tables, fullPath, pictures));
                    return pictures.Count == 0
                        ? $"saved {displayPath} (report \"{report.Title}\")"
                        : $"saved {displayPath} (report \"{report.Title}\", with {string.Join(", ", pictures)})";
                }

                default:
                    throw SinewException.Runtime($"a report can be saved as .html or .md, not {extension}", pathSpan, "write: | save \"out/report.html\"");
            }
        }

        if (extension == ".xlsx")
        {
            var sheet = value as TableValue ?? throw SinewException.Runtime(
                $"only tables can be saved as .xlsx, and this is a {value.TypeName}", span, "save a chart as .svg, .png or .html");
            File.WriteAllBytes(fullPath, XlsxWriter.Write(sheet.Data, Path.GetFileNameWithoutExtension(fullPath)));
            return $"saved {displayPath} ({Schema.Plural(sheet.Data.RowCount, "row")})";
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
                File.WriteAllText(fullPath, Html.Page(null, table.Data, displayPath, SourceInfo.Collect(value), _interpreter.Clock()));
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
                File.WriteAllText(fullPath, Html.Page(scene, picture.Table.Data, displayPath, SourceInfo.Collect(value), _interpreter.Clock()));
                break;
        }

        return $"saved {displayPath} ({SvgWriter.N(scene.Width)} × {SvgWriter.N(scene.Height)})";
    }

    private static string SavePicture(PictureValue picture, string fullPath, string displayPath, string extension, TextSpan span)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath) is { Length: > 0 } folder ? folder : ".");
        switch (extension)
        {
            case ".svg" or ".png" when extension[1..] == picture.Format:
                File.WriteAllBytes(fullPath, picture.Data);
                break;
            case ".html":
            {
                var sb = new StringBuilder();
                Html.Head(sb, picture.Alt ?? Path.GetFileNameWithoutExtension(fullPath));
                sb.Append("<figure>\n").Append(Html.Picture(picture)).Append("</figure>\n</body>\n</html>\n");
                File.WriteAllText(fullPath, sb.ToString());
                break;
            }

            default:
                throw SinewException.Runtime($"this picture is {picture.Format}, so it saves as .{picture.Format} or .html, not {extension}", span);
        }

        return string.Create(CultureInfo.InvariantCulture, $"saved {displayPath} ({SvgWriter.N(picture.Width)} × {SvgWriter.N(picture.Height)})");
    }

    private static string SaveObject(PluginObjectValue value, string fullPath, string displayPath, string extension, TextSpan span, RecordValue? options)
    {
        string format = extension switch
        {
            ".md" => "markdown",
            ".html" => "html",
            _ => extension[1..],
        };
        if (value.CanWrite(format) && value.Object.Write(format, options, span) is { } bytes)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath) is { Length: > 0 } written ? written : ".");
            File.WriteAllBytes(fullPath, bytes);
            return $"saved {displayPath} ({value.TypeName})";
        }

        if (!value.CanPresent(format))
        {
            throw SinewException.Runtime(
                $"a {value.TypeName} from {value.Object.Plugin} cannot be saved as {extension}",
                span,
                "it can be shown as: " + string.Join(", ", value.Object.Formats.Concat(value.Object.Writes).Distinct()));
        }

        Directory.CreateDirectory(Path.GetDirectoryName(fullPath) is { Length: > 0 } folder ? folder : ".");
        switch (value.Object.Present(format, options, span))
        {
            case PictureValue picture:
                return SavePicture(picture, fullPath, displayPath, extension, span);
            case TextValue text when format == "html" && !text.Value.TrimStart().StartsWith("<!DOCTYPE", StringComparison.OrdinalIgnoreCase):
            {
                var sb = new StringBuilder();
                Html.Head(sb, Path.GetFileNameWithoutExtension(fullPath));
                sb.Append(text.Value).Append("\n</body>\n</html>\n");
                File.WriteAllText(fullPath, sb.ToString());
                break;
            }

            case TextValue text:
                File.WriteAllText(fullPath, text.Value);
                break;
            case var other:
                throw SinewException.Runtime($"{value.Object.Plugin} presented a {value.TypeName} as {format} with a {other.TypeName}, not text or a picture", span);
        }

        return $"saved {displayPath} ({value.TypeName})";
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
        bool[] numeric = [.. data.Schema.Columns.Select(c => c.Type.Kind is ColumnKind.Number or ColumnKind.Float or ColumnKind.Uncertain)];
        sb.Append("| ").Append(string.Join(" | ", data.Schema.Names.Select(Escape))).Append(" |\n");
        sb.Append("| ").Append(string.Join(" | ", numeric.Select(n => n ? "---:" : "---"))).Append(" |\n");
        for (int r = 0; r < data.RowCount; r++)
        {
            sb.Append("| ").Append(string.Join(" | ", Enumerable.Range(0, data.Schema.Count).Select(c => Escape(Cell(data.Column(c)[r]))))).Append(" |\n");
        }

        return sb.ToString();
    }

    /// <summary>A table cell as text, as Sinew writes it in HTML and Markdown tables.</summary>
    public static string CellText(Value value) => Cell(value);

    private static string Cell(Value value) => value switch
    {
        MissingValue => "",
        _ => Plot.Key(value),
    };

    private static string CsvField(string text)
        => text.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + text.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : text;

    /// <summary>Self-contained HTML: a chart (with hover values) and its data, or a report; both end with their sources.</summary>
    internal static class Html
    {
        public static string Page(Scene? scene, TableData data, string name, IReadOnlyList<SourceInfo> sources, DateTime created)
        {
            string title = scene?.Title ?? Path.GetFileNameWithoutExtension(name);
            var sb = new StringBuilder();
            Head(sb, title);
            if (scene is not null)
            {
                sb.Append("<figure>\n").Append(SvgWriter.Write(scene, standalone: false)).Append("</figure>\n");
                sb.Append("<details>\n<summary>Data</summary>\n");
            }

            Table(sb, data, int.MaxValue);
            if (scene is not null)
            {
                sb.Append("</details>\n");
            }

            Footer(sb, sources, created, null);
            sb.Append("</body>\n</html>\n");
            return sb.ToString();
        }

        /// <summary>A plugin's picture inside a page: SVG inline, PNG as a data address.</summary>
        public static string Picture(PictureValue picture)
            => picture.IsSvg
                ? StripXmlDeclaration(System.Text.Encoding.UTF8.GetString(picture.Data)) + "\n"
                : $"<img src=\"data:{picture.Mime};base64,{Convert.ToBase64String(picture.Data)}\" width=\"{SvgWriter.N(picture.Width)}\" height=\"{SvgWriter.N(picture.Height)}\" alt=\"{SvgWriter.Escape(picture.Alt ?? "")}\">\n";

        private static string StripXmlDeclaration(string svg)
        {
            string trimmed = svg.TrimStart('\uFEFF', ' ', '\n', '\r', '\t');
            return trimmed.StartsWith("<?xml", StringComparison.Ordinal) && trimmed.IndexOf("?>", StringComparison.Ordinal) is int end and > 0
                ? trimmed[(end + 2)..].TrimStart()
                : trimmed;
        }

        public static void Head(StringBuilder sb, string title)
        {
            sb.Append("<!DOCTYPE html>\n<html lang=\"en\">\n<head>\n<meta charset=\"utf-8\">\n");
            sb.Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n");
            sb.Append("<title>").Append(SvgWriter.Escape(title)).Append("</title>\n");
            sb.Append("""
                <style>
                  body { margin: 0; padding: 24px; background: #f9f9f9; color: #191919; font-family: system-ui, -apple-system, "Segoe UI", sans-serif; line-height: 1.5; }
                  main { max-width: 880px; }
                  h1 { font-size: 28px; margin: 0 0 16px; }
                  h2 { font-size: 21px; margin: 32px 0 8px; }
                  h3, h4 { font-size: 16px; margin: 24px 0 8px; }
                  h4.label { color: #666666; font-weight: 600; }
                  p { max-width: 70ch; }
                  p.big { font-size: 32px; font-weight: 600; margin: 8px 0; font-variant-numeric: tabular-nums; }
                  figure { margin: 0 0 16px; display: inline-block; background: #ffffff; border-radius: 8px; box-shadow: 0 0 0 1px rgba(11,11,11,0.10); overflow: hidden; }
                  svg { display: block; max-width: 100%; height: auto; }
                  details { margin-top: 8px; }
                  summary { cursor: pointer; color: #666666; }
                  table { border-collapse: collapse; margin-top: 8px; font-variant-numeric: tabular-nums; background: #ffffff; }
                  th, td { padding: 4px 10px; border-bottom: 1px solid #e7e7e7; text-align: left; }
                  td.n { text-align: right; }
                  .more { color: #666666; font-size: 13px; }
                  footer { margin-top: 32px; padding-top: 8px; border-top: 1px solid #e7e7e7; color: #666666; font-size: 12px; }
                  footer table { background: transparent; margin: 4px 0 8px; }
                  footer th, footer td { padding: 2px 12px 2px 0; border: 0; }
                  code { font-family: ui-monospace, "SF Mono", Menlo, Consolas, monospace; }
                </style>

                """);
            sb.Append("</head>\n<body>\n");
        }

        public static void Table(StringBuilder sb, TableData data, int maxRows)
        {
            sb.Append("<table>\n<thead><tr>");
            foreach (string column in data.Schema.Names)
            {
                sb.Append("<th>").Append(SvgWriter.Escape(column)).Append("</th>");
            }

            sb.Append("</tr></thead>\n<tbody>\n");
            int rows = Math.Min(data.RowCount, maxRows);
            for (int r = 0; r < rows; r++)
            {
                sb.Append("<tr>");
                for (int c = 0; c < data.Schema.Count; c++)
                {
                    bool numeric = data.Schema.Columns[c].Type.Kind is ColumnKind.Number or ColumnKind.Float or ColumnKind.Uncertain;
                    sb.Append(numeric ? "<td class=\"n\">" : "<td>").Append(SvgWriter.Escape(Cell(data.Column(c)[r]))).Append("</td>");
                }

                sb.Append("</tr>\n");
            }

            sb.Append("</tbody>\n</table>\n");
            if (data.RowCount > rows)
            {
                sb.Append("<p class=\"more\">First ").Append(rows.ToString(CultureInfo.InvariantCulture)).Append(" of ")
                  .Append(Schema.Plural(data.RowCount, "row")).Append(".</p>\n");
            }
        }

        /// <summary>The sources footer: every file or query the page was drawn from, with its SHA-256 and read time.</summary>
        public static void Footer(StringBuilder sb, IReadOnlyList<SourceInfo> sources, DateTime created, string? generator)
        {
            sb.Append("<footer>\n");
            if (sources.Count > 0)
            {
                sb.Append("Sources\n<table>\n<thead><tr><th>Source</th><th>SHA-256</th><th>Read</th><th>Rows</th></tr></thead>\n<tbody>\n");
                foreach (var source in sources)
                {
                    sb.Append("<tr><td>").Append(SvgWriter.Escape(source.Name)).Append("</td><td><code title=\"").Append(source.Sha256).Append("\">")
                      .Append(source.Sha256[..12]).Append("…</code></td><td>")
                      .Append(source.ReadAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)).Append("</td><td class=\"n\">")
                      .Append(source.Rows.ToString(CultureInfo.InvariantCulture)).Append("</td></tr>\n");
                }

                sb.Append("</tbody>\n</table>\n");
            }

            sb.Append("Made with Sinew").Append(generator is null ? "" : " " + SvgWriter.Escape(generator)).Append(" on ")
              .Append(created.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)).Append(".\n</footer>\n");
        }
    }

    internal static string Invariant(double value) => value.ToString(CultureInfo.InvariantCulture);
}
