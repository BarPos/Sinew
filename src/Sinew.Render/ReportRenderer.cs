using System.Globalization;
using System.Text;
using Sinew.Engine;
using Sinew.Engine.Reports;
using Sinew.Engine.Tables;
using Sinew.Render.Charts;
using Sinew.Render.Output;

namespace Sinew.Render;

/// <summary>
/// Draws a <see cref="ReportValue"/>: as text and terminal pictures for show, as one self-contained HTML
/// page (charts as inline SVG with hover values, tables, a sources footer) or as Markdown for save.
/// </summary>
internal static class ReportRenderer
{
    /// <summary>Tables in HTML and Markdown reports show at most this many rows.</summary>
    public const int MaxRows = 500;

    public static string Terminal(ReportValue report, Pictures pictures, int width)
    {
        var sb = new StringBuilder();
        sb.Append(report.Title).Append('\n').Append(new string('═', Math.Clamp(report.Title.Length, 3, width))).Append('\n');
        Items(report.Items, 0);
        var sources = SourceInfo.Collect(report);
        if (sources.Count > 0)
        {
            sb.Append('\n').Append("Sources:\n");
            foreach (var source in sources)
            {
                sb.Append("  ").Append(source.Describe()).Append('\n');
            }
        }

        return sb.ToString().TrimEnd('\n');

        void Items(IEnumerable<ReportItem> items, int depth)
        {
            foreach (var item in items)
            {
                sb.Append('\n');
                switch (item)
                {
                    case TextItem { Printed: true } printed:
                        sb.Append(printed.Text).Append('\n');
                        break;
                    case TextItem text:
                        sb.Append(Wrap(text.Text, width)).Append('\n');
                        break;
                    case MarkdownItem markdown:
                        sb.Append(markdown.Markdown).Append('\n');
                        break;
                    case CodeItem code:
                        foreach (string line in code.Code.Split('\n'))
                        {
                            sb.Append("  ").Append(line).Append('\n');
                        }

                        break;
                    case ShowItem shown:
                        sb.Append(pictures.Show(shown.Value, shown.Label, shown.Representation, shown.RepresentationSpan)).Append('\n');
                        break;
                    case SectionItem section:
                        sb.Append(section.Title).Append('\n').Append(new string(depth == 0 ? '─' : '·', Math.Clamp(section.Title.Length, 3, width))).Append('\n');
                        Items(section.Items, depth + 1);
                        break;
                }
            }
        }
    }

    /// <summary>Breaks text into lines of at most <paramref name="width"/> characters, at spaces.</summary>
    public static string Wrap(string text, int width)
    {
        var lines = new List<string>();
        foreach (string paragraph in text.Split('\n'))
        {
            var line = new StringBuilder();
            foreach (string word in paragraph.Split(' '))
            {
                if (line.Length > 0 && line.Length + 1 + word.Length > width)
                {
                    lines.Add(line.ToString());
                    line.Clear();
                }

                if (line.Length > 0)
                {
                    line.Append(' ');
                }

                line.Append(word);
            }

            lines.Add(line.ToString());
        }

        return string.Join("\n", lines);
    }

    public static string Html(ReportValue report, TableEngine engine, string? generator)
    {
        var sb = new StringBuilder();
        Pictures.Html.Head(sb, report.Title);
        sb.Append("<main>\n<h1>").Append(Esc(report.Title)).Append("</h1>\n");
        HtmlItems(sb, report.Items, 2, engine);
        sb.Append("</main>\n");
        Pictures.Html.Footer(sb, SourceInfo.Collect(report), report.CreatedAt, generator);
        sb.Append("</body>\n</html>\n");
        return sb.ToString();
    }

    private static void HtmlItems(StringBuilder sb, IEnumerable<ReportItem> items, int level, TableEngine engine)
    {
        foreach (var item in items)
        {
            switch (item)
            {
                case TextItem { Printed: true } printed:
                    sb.Append("<pre>").Append(Esc(printed.Text)).Append("</pre>\n");
                    break;
                case TextItem text:
                    foreach (string paragraph in text.Text.Split("\n\n"))
                    {
                        sb.Append("<p>").Append(Esc(paragraph).Replace("\n", "<br>", StringComparison.Ordinal)).Append("</p>\n");
                    }

                    break;
                case MarkdownItem markdown:
                    sb.Append(MarkdownHtml.Convert(markdown.Markdown, headingOffset: level - 2));
                    break;
                case CodeItem code:
                    sb.Append("<pre class=\"code\"><code>").Append(Esc(code.Code)).Append("</code></pre>\n");
                    break;
                case ShowItem shown:
                    HtmlShown(sb, shown, engine);
                    break;
                case SectionItem section:
                    int h = Math.Min(level, 6);
                    sb.Append("<section>\n<h").Append(h).Append('>').Append(Esc(section.Title)).Append("</h").Append(h).Append(">\n");
                    HtmlItems(sb, section.Items, level + 1, engine);
                    sb.Append("</section>\n");
                    break;
            }
        }
    }

    private static void HtmlShown(StringBuilder sb, ShowItem shown, TableEngine engine)
    {
        var representation = shown.Representation is null
            ? ShowRules.Pick(shown.Value, shown.Label, engine)
            : ShowRules.Named(shown.Value, shown.Representation, shown.Label, engine, shown.RepresentationSpan);
        switch (representation)
        {
            case ChartRepresentation chart:
                sb.Append("<figure>\n").Append(SvgWriter.Write(ChartLayout.Draw(chart.Chart), standalone: false)).Append("</figure>\n");
                break;
            case SparklineRepresentation spark:
                sb.Append("<figure>\n").Append(SvgWriter.Write(ChartLayout.Draw(ShowRules.IndexLine(spark, engine)), standalone: false)).Append("</figure>\n");
                break;
            case TableRepresentation table:
                if (shown.Label is { } label)
                {
                    sb.Append("<h4 class=\"label\">").Append(Esc(label)).Append("</h4>\n");
                }

                Pictures.Html.Table(sb, table.Table.Data, MaxRows);
                break;
            case PictureRepresentation picture:
                sb.Append("<figure>\n").Append(Pictures.Html.Picture(picture.Picture)).Append("</figure>\n");
                break;
            case ObjectRepresentation plugin:
                if (Pictures.Present(plugin.Value, "html", null, shown.RepresentationSpan ?? default) is TextValue html)
                {
                    sb.Append(html.Value).Append('\n');
                }
                else
                {
                    sb.Append("<pre>").Append(Esc(Pictures.Present(plugin.Value, "terminal", null, shown.RepresentationSpan ?? default) is TextValue t
                        ? t.Value
                        : ValueText.Repr(plugin.Value))).Append("</pre>\n");
                }

                break;
            case TextRepresentation text:
                sb.Append(shown.Value is NumberValue or FloatValue
                    ? "<p class=\"big\">"
                    : "<pre>").Append(Esc(text.Text)).Append(shown.Value is NumberValue or FloatValue ? "</p>\n" : "</pre>\n");
                break;
        }
    }

    public static string Markdown(ReportValue report, TableEngine engine, string fullPath, List<string> written)
    {
        var sb = new StringBuilder();
        sb.Append("# ").Append(report.Title).Append("\n\n");
        int pictures = 0;
        MdItems(report.Items, 2);
        var sources = SourceInfo.Collect(report);
        if (sources.Count > 0)
        {
            sb.Append("---\n\nSources:\n\n");
            foreach (var source in sources)
            {
                sb.Append("- ").Append(source.Describe()).Append('\n');
            }
        }

        return sb.ToString();

        void MdItems(IEnumerable<ReportItem> items, int level)
        {
            foreach (var item in items)
            {
                switch (item)
                {
                    case TextItem { Printed: true } printed:
                        sb.Append("```\n").Append(printed.Text).Append("\n```\n\n");
                        break;
                    case TextItem text:
                        sb.Append(text.Text).Append("\n\n");
                        break;
                    case MarkdownItem markdown:
                        sb.Append(markdown.Markdown).Append("\n\n");
                        break;
                    case CodeItem code:
                        sb.Append("```sinew\n").Append(code.Code).Append("\n```\n\n");
                        break;
                    case SectionItem section:
                        sb.Append(new string('#', Math.Min(level, 6))).Append(' ').Append(section.Title).Append("\n\n");
                        MdItems(section.Items, level + 1);
                        break;
                    case ShowItem shown:
                    {
                        var representation = shown.Representation is null
                            ? ShowRules.Pick(shown.Value, shown.Label, engine)
                            : ShowRules.Named(shown.Value, shown.Representation, shown.Label, engine, shown.RepresentationSpan);
                        var chart = representation switch
                        {
                            ChartRepresentation c => c.Chart,
                            SparklineRepresentation s => ShowRules.IndexLine(s, engine),
                            _ => null,
                        };
                        if (chart is not null)
                        {
                            // charts go next to the Markdown file as SVG pictures
                            pictures++;
                            string name = $"{Path.GetFileNameWithoutExtension(fullPath)}-{pictures.ToString(CultureInfo.InvariantCulture)}.svg";
                            string target = Path.Combine(Path.GetDirectoryName(fullPath) ?? ".", name);
                            File.WriteAllText(target, SvgWriter.Write(ChartLayout.Draw(chart)));
                            written.Add(name);
                            sb.Append("![").Append(chart.Title ?? shown.Label ?? "chart").Append("](").Append(name).Append(")\n\n");
                        }
                        else if (representation is PictureRepresentation picture)
                        {
                            pictures++;
                            string name = $"{Path.GetFileNameWithoutExtension(fullPath)}-{pictures.ToString(CultureInfo.InvariantCulture)}.{picture.Picture.Format}";
                            File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(fullPath) ?? ".", name), picture.Picture.Data);
                            written.Add(name);
                            sb.Append("![").Append(picture.Picture.Alt ?? shown.Label ?? "picture").Append("](").Append(name).Append(")\n\n");
                        }
                        else if (representation is ObjectRepresentation plugin)
                        {
                            var span = shown.RepresentationSpan ?? default;
                            if (Pictures.Present(plugin.Value, "markdown", null, span) is TextValue md)
                            {
                                sb.Append(md.Value.TrimEnd('\n')).Append("\n\n");
                            }
                            else if (Pictures.Present(plugin.Value, "html", null, span) is TextValue html)
                            {
                                sb.Append(html.Value.TrimEnd('\n')).Append("\n\n");
                            }
                            else
                            {
                                sb.Append("```\n").Append(Pictures.Present(plugin.Value, "terminal", null, span) is TextValue t ? t.Value : ValueText.Repr(plugin.Value)).Append("\n```\n\n");
                            }
                        }
                        else if (representation is TableRepresentation table)
                        {
                            var data = table.Table.Data;
                            sb.Append(Pictures.Markdown(data.RowCount > MaxRows ? data.Take([.. Enumerable.Range(0, MaxRows)]) : data)).Append('\n');
                        }
                        else if (representation is TextRepresentation text)
                        {
                            sb.Append(shown.Value is NumberValue or FloatValue ? $"**{text.Text}**\n\n" : $"```\n{text.Text}\n```\n\n");
                        }

                        break;
                    }
                }
            }
        }
    }

    private static string Esc(string text) => SvgWriter.Escape(text);
}
