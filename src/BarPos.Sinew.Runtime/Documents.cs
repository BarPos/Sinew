using BarPos.Sinew.Sdk;
using Sinew.Engine;
using Sinew.Engine.Charts;
using Sinew.Engine.Reports;
using Sinew.Engine.Tables;
using Sinew.Render;
using Sinew.Render.Charts;
using Sinew.Render.Output;

namespace BarPos.Sinew.Runtime;

/// <summary>Turns reports, tables and charts into the Sinew document model that plugins read (contract 3).</summary>
internal static class Documents
{
    /// <summary>Rows a table in a document keeps at most, as in HTML reports.</summary>
    public const int MaxRows = 500;

    /// <summary>The report as a document: its sections, paragraphs, and every shown value as a block.</summary>
    public static SinewDocument FromReport(ReportValue report, Interpreter interpreter, PluginProcess? target)
    {
        var meta = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["created"] = report.CreatedAt,
            ["sources"] = SourceInfo.Collect(report).Select(s => s.Describe()).ToList(),
        };
        return new SinewDocument(report.Title, Items(report.Items, interpreter, target), meta);
    }

    private static List<DocBlock> Items(IEnumerable<ReportItem> items, Interpreter interpreter, PluginProcess? target)
    {
        var blocks = new List<DocBlock>();
        foreach (var item in items)
        {
            switch (item)
            {
                case TextItem { Printed: true } printed:
                    blocks.Add(new DocCode("text", printed.Text));
                    break;
                case TextItem text:
                    // a blank line inside text starts a new paragraph
                    blocks.AddRange(text.Text.Split("\n\n").Where(p => p.Trim().Length > 0).Select(p => new DocParagraph(p.Trim())));
                    break;
                case MarkdownItem markdown:
                    blocks.Add(new DocMarkdown(markdown.Markdown));
                    break;
                case CodeItem code:
                    blocks.Add(new DocCode("sinew", code.Code));
                    break;
                case SectionItem section:
                    blocks.Add(new DocSection(section.Title, Items(section.Items, interpreter, target)));
                    break;
                case ShowItem shown:
                    blocks.AddRange(Shown(shown, interpreter, target));
                    break;
            }
        }

        return blocks;
    }

    private static IEnumerable<DocBlock> Shown(ShowItem shown, Interpreter interpreter, PluginProcess? target)
    {
        if (shown.Value is PluginObjectValue { Object: RuntimePluginObject plugin })
        {
            // another plugin's value: as that plugin presents it for documents, or as its HTML
            if (plugin.Formats.Contains("sdm"))
            {
                return Blocks(plugin.PresentClr("sdm", null));
            }

            if (plugin.Formats.Contains("html") && plugin.PresentClr("html", null) is string html)
            {
                return [new DocRaw("html", html)];
            }
        }

        var representation = shown.Representation is null
            ? ShowRules.Pick(shown.Value, shown.Label, interpreter.Tables)
            : ShowRules.Named(shown.Value, shown.Representation, shown.Label, interpreter.Tables, shown.RepresentationSpan);
        return representation switch
        {
            ChartRepresentation chart => [new DocFigure(new DocImage(ChartPicture(chart.Chart)), Caption(chart.Chart.Title ?? shown.Label))],
            SparklineRepresentation spark => [new DocFigure(new DocImage(ChartPicture(ShowRules.IndexLine(spark, interpreter.Tables))), Caption(shown.Label))],
            TableRepresentation table => [Table(table.Table.Data, shown.Label)],
            PictureRepresentation picture => [new DocImage(new SinewPicture(picture.Picture.Mime, picture.Picture.Data, picture.Picture.Width, picture.Picture.Height, picture.Picture.Alt))],
            ObjectRepresentation shownObject => [new DocCode("text", ValueText.Repr(shownObject.Value))],
            TextRepresentation text when shown.Value is NumberValue or FloatValue => [new DocParagraph([new DocStrong([new DocText(text.Text)])])],
            TextRepresentation text => [new DocCode("text", text.Text)],
            _ => [],
        };
    }

    private static IReadOnlyList<DocInline>? Caption(string? text) => text is null ? null : [new DocText(text)];

    /// <summary>A chart drawn as an SVG picture.</summary>
    public static SinewPicture ChartPicture(ChartValue chart)
    {
        var scene = ChartLayout.Draw(chart);
        return SinewPicture.FromSvg(SvgWriter.Write(scene), scene.Width, scene.Height, chart.Title);
    }

    /// <summary>A table with each cell formatted as Sinew shows it, numbers aligned right.</summary>
    public static DocTable Table(TableData data, string? title)
    {
        var columns = data.Schema.Columns.Select(c =>
        {
            bool numeric = c.Type.Kind is ColumnKind.Number or ColumnKind.Float or ColumnKind.Uncertain;
            return new DocColumn(
                c.Name,
                c.Name,
                c.Type.Kind switch
                {
                    ColumnKind.Number => "number",
                    ColumnKind.Float => "float",
                    ColumnKind.Bool => "bool",
                    ColumnKind.Date => "date",
                    ColumnKind.DateTime => "datetime",
                    _ => "text",
                },
                c.Type.Unit?.Name,
                c.Type.Decimal?.Places,
                numeric ? "right" : "left");
        }).ToList();
        int rows = Math.Min(data.RowCount, MaxRows);
        var values = Enumerable.Range(0, columns.Count).Select(data.Column).ToList();
        var body = Enumerable.Range(0, rows).Select(r => new DocRow(
            [.. values.Select(column => new DocCell(CellValue(column[r]), Pictures.CellText(column[r])))])).ToList();
        IReadOnlyList<string>? notes = data.RowCount > rows ? [$"First {rows} of {Schema.Plural(data.RowCount, "row")}."] : null;
        return new DocTable(columns, body, title, Notes: notes);
    }

    private static object? CellValue(Value value) => value is NumberValue n ? n.Value : PluginValues.ToClr(value);

    /// <summary>What a plugin presented as sdm, as blocks.</summary>
    public static IReadOnlyList<DocBlock> Blocks(object? presented) => presented switch
    {
        SinewDocument document => document.Blocks,
        DocBlock block => [block],
        IEnumerable<DocBlock> blocks => [.. blocks],
        string text => [new DocParagraph(text)],
        SinewPicture picture => [new DocImage(picture)],
        _ => [],
    };
}
