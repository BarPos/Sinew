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
    public const int MaxRows = ReportDocument.MaxRows;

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

    /// <summary>The report as one HTML page, drawn from its document model.</summary>
    public static string Html(ReportValue report, TableEngine engine, string? generator)
    {
        var document = ReportDocument.FromReport(report, engine);
        var sb = new StringBuilder();
        Pictures.Html.Head(sb, document.Title);
        sb.Append("<main>\n<h1>").Append(Esc(document.Title)).Append("</h1>\n");
        DocumentHtml.Blocks(sb, document.Blocks, 2);
        sb.Append("</main>\n");
        Pictures.Html.Footer(sb, SourceInfo.Collect(report), report.CreatedAt, generator);
        sb.Append("</body>\n</html>\n");
        return sb.ToString();
    }

    /// <summary>The report as Markdown, drawn from its document model; pictures go next to it as files, named in <paramref name="written"/>.</summary>
    public static string Markdown(ReportValue report, TableEngine engine, string fullPath, List<string> written)
    {
        var document = ReportDocument.FromReport(report, engine);
        var writer = new DocumentMarkdown(fullPath, written);
        writer.Blocks(document.Blocks, 2);
        var sb = new StringBuilder();
        sb.Append("# ").Append(document.Title).Append("\n\n").Append(writer);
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
    }

    private static string Esc(string text) => SvgWriter.Escape(text);
}
