using BarPos.Sinew.Sdk;
using Sinew.Engine;
using Sinew.Engine.Charts;
using Sinew.Engine.Reports;
using Sinew.Engine.Tables;
using Sinew.Render.Charts;
using Sinew.Render.Output;
using Sinew.Syntax;

namespace Sinew.Render;

/// <summary>
/// Turns a report into the Sinew document model (<see cref="SinewDocument"/>): the one shape that Sinew's own HTML
/// and Markdown writers draw, and that plugins such as document writers read.
/// </summary>
public static class ReportDocument
{
    /// <summary>Rows a table in a document keeps at most, as in HTML reports.</summary>
    public const int MaxRows = 500;

    /// <summary>
    /// The report as a document: its sections, paragraphs, and every shown value as a block. A plugin's own value
    /// becomes the blocks <paramref name="objects"/> gives for it; when it gives none, or there is no
    /// <paramref name="objects"/>, a block that Sinew's writers present in their own format.
    /// <paramref name="clr"/> turns cell values into what plugins read.
    /// </summary>
    public static SinewDocument FromReport(
        ReportValue report,
        TableEngine engine,
        Func<PluginObjectValue, IReadOnlyList<DocBlock>?>? objects = null,
        Func<Value, object?>? clr = null,
        Func<ChartValue, SinewChart?>? charts = null)
    {
        var meta = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["created"] = report.CreatedAt,
            ["sources"] = SourceInfo.Collect(report).Select(s => s.Describe()).ToList(),
        };
        var builder = new Builder(engine, objects, clr ?? Clr, charts);
        return new SinewDocument(report.Title, builder.Items(report.Items), meta);
    }

    /// <summary>A chart drawn as an SVG picture.</summary>
    public static SinewPicture ChartPicture(ChartValue chart)
    {
        var scene = ChartLayout.Draw(chart);
        return SinewPicture.FromSvg(SvgWriter.Write(scene), scene.Width, scene.Height, chart.Title);
    }

    /// <summary>A table with each cell formatted as Sinew shows it, numbers aligned right.</summary>
    public static DocTable Table(TableData data, string? title, Func<Value, object?>? clr = null)
    {
        clr ??= Clr;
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
            [.. values.Select(column => new DocCell(clr(column[r]), Pictures.CellText(column[r])))])).ToList();
        IReadOnlyList<string>? notes = data.RowCount > rows ? [$"First {rows} of {Schema.Plural(data.RowCount, "row")}."] : null;
        return new DocTable(columns, body, title, Notes: notes);
    }

    /// <summary>A value as plugins read it, for the values Sinew's own writers need.</summary>
    private static object? Clr(Value value) => value switch
    {
        NumberValue n => n.Value,
        FloatValue f => f.Value,
        TextValue t => t.Value,
        BoolValue b => b.Value,
        DateValue d => d.Value,
        DateTimeValue dt => dt.Value,
        MissingValue or NothingValue => null,
        _ => ValueText.Repr(value),
    };

    private sealed class Builder(TableEngine engine, Func<PluginObjectValue, IReadOnlyList<DocBlock>?>? objects, Func<Value, object?> clr, Func<ChartValue, SinewChart?>? charts)
    {
        public List<DocBlock> Items(IEnumerable<ReportItem> items)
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
                        blocks.Add(new DocSection(section.Title, Items(section.Items)));
                        break;
                    case ShowItem shown:
                        blocks.AddRange(Shown(shown));
                        break;
                }
            }

            return blocks;
        }

        private IEnumerable<DocBlock> Shown(ShowItem shown)
        {
            var span = shown.RepresentationSpan ?? default;
            if (shown.Value is PluginObjectValue plugin && shown.Representation is null && objects?.Invoke(plugin) is { } own)
            {
                return own;
            }

            var representation = shown.Representation is null
                ? ShowRules.Pick(shown.Value, shown.Label, engine)
                : ShowRules.Named(shown.Value, shown.Representation, shown.Label, engine, shown.RepresentationSpan);
            return representation switch
            {
                ChartRepresentation chart => [Figure(chart.Chart, shown.Label)],
                SparklineRepresentation spark => [Figure(ShowRules.IndexLine(spark, engine), shown.Label)],
                TableRepresentation table => [Table(table.Table.Data, shown.Label, clr)],
                PictureRepresentation picture => [new DocImage(new SinewPicture(picture.Picture.Mime, picture.Picture.Data, picture.Picture.Width, picture.Picture.Height, picture.Picture.Alt ?? shown.Label))],
                ObjectRepresentation { Value: PluginObjectValue value } when objects is null => [new DocObject(value, span)],
                ObjectRepresentation shownObject => objects is not null && shownObject.Value is PluginObjectValue other && objects(other) is { } blocks
                    ? blocks
                    : [new DocCode("text", ValueText.Repr(shownObject.Value))],
                TextRepresentation text when shown.Value is NumberValue or FloatValue => [new DocParagraph([new DocStrong([new DocText(text.Text)])])],
                TextRepresentation text => [new DocCode("text", text.Text)],
                _ => [],
            };
        }

        /// <summary>A chart as a figure; its title is in the picture, so only an untitled chart gets the label as caption.</summary>
        private DocFigure Figure(ChartValue chart, string? label)
            => new(new DocImage(ChartPicture(chart)) { Chart = charts?.Invoke(chart) }, chart.Title is null && label is not null ? [new DocText(label)] : null);
    }
}

/// <summary>
/// A plugin's own value inside a report that Sinew writes itself: each writer asks the plugin to present it in
/// the writer's own format (HTML, Markdown, terminal text). Plugins never see this block.
/// </summary>
internal sealed record DocObject(PluginObjectValue Value, TextSpan Span) : DocBlock;
