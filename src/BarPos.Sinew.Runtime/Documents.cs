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
    public const int MaxRows = ReportDocument.MaxRows;

    /// <summary>The report as a document for a plugin: as Sinew's own writers see it, with other plugins' values as they present them.</summary>
    public static SinewDocument FromReport(ReportValue report, Interpreter interpreter, PluginProcess? target)
        => ReportDocument.FromReport(report, interpreter.Tables, value => ObjectBlocks(value), CellValue,
            target is { Understands: >= 4 } ? chart => ChartBridge.ToSinew(chart, target, interpreter) : null);

    /// <summary>A plugin's value inside a document: as its plugin presents it for documents, or as its HTML.</summary>
    private static IReadOnlyList<DocBlock>? ObjectBlocks(PluginObjectValue value)
    {
        if (value is not { Object: RuntimePluginObject plugin })
        {
            return null;
        }

        if (plugin.Formats.Contains("sdm"))
        {
            return Blocks(plugin.PresentClr("sdm", null));
        }

        return plugin.Formats.Contains("html") && plugin.PresentClr("html", null) is string html ? [new DocRaw("html", html)] : null;
    }

    /// <summary>A chart drawn as an SVG picture.</summary>
    public static SinewPicture ChartPicture(ChartValue chart) => ReportDocument.ChartPicture(chart);

    /// <summary>A table with each cell formatted as Sinew shows it, numbers aligned right.</summary>
    public static DocTable Table(TableData data, string? title) => ReportDocument.Table(data, title, CellValue);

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
