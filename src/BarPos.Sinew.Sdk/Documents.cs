using System.Globalization;
using System.Text.Json.Nodes;

namespace BarPos.Sinew.Sdk;

/// <summary>
/// A document in the Sinew document model: what a <c>report</c> becomes when it is sent to a plugin, and what
/// plugins present their values as (<c>sdm</c>), so that one plugin can typeset another plugin's tables and
/// pictures. Needs plugin contract 3.
/// </summary>
/// <param name="Title">The title, such as the report's.</param>
/// <param name="Blocks">The contents, in order.</param>
/// <param name="Meta">Anything else about the document, such as an author; empty when nothing was given.</param>
public sealed record SinewDocument(string Title, IReadOnlyList<DocBlock> Blocks, IReadOnlyDictionary<string, object?>? Meta = null);

/// <summary>A block of a <see cref="SinewDocument"/>: a paragraph, a section, a table, a picture and so on.</summary>
public abstract record DocBlock;

/// <summary>A paragraph of text.</summary>
public sealed record DocParagraph(IReadOnlyList<DocInline> Inlines) : DocBlock
{
    /// <summary>A paragraph of plain text.</summary>
    public DocParagraph(string text)
        : this([new DocText(text)])
    {
    }
}

/// <summary>A section: a heading and what follows it. Sections nest; the outermost is level 1.</summary>
/// <param name="Title">The heading.</param>
/// <param name="Blocks">The section's contents.</param>
/// <param name="Label">A name that cross-references point to, such as <c>sec:method</c>.</param>
public sealed record DocSection(string Title, IReadOnlyList<DocBlock> Blocks, string? Label = null) : DocBlock;

/// <summary>A bulleted or numbered list; each item is a list of blocks.</summary>
public sealed record DocList(bool Ordered, IReadOnlyList<IReadOnlyList<DocBlock>> Items) : DocBlock;

/// <summary>Source code or preformatted text, shown as written.</summary>
/// <param name="Language">The language for highlighting, such as <c>sinew</c>, or <c>text</c>.</param>
/// <param name="Code">The text.</param>
public sealed record DocCode(string Language, string Code) : DocBlock;

/// <summary>A displayed equation, in Typst maths syntax such as <c>sum_(i=1)^n x_i</c>.</summary>
public sealed record DocMath(string Math, string? Label = null) : DocBlock;

/// <summary>A block quotation.</summary>
public sealed record DocQuote(IReadOnlyList<DocBlock> Blocks) : DocBlock;

/// <summary>A picture, such as a chart drawn as SVG.</summary>
public sealed record DocImage(SinewPicture Picture) : DocBlock
{
    /// <summary>
    /// The chart the picture was drawn from, when it is one: a plugin can draw it its own way, such as an editable
    /// Word chart. Sent only to plugins that understand contract 4.
    /// </summary>
    public SinewChart? Chart { get; init; }
}

/// <summary>A numbered figure: a picture or table with a caption that cross-references can point to.</summary>
public sealed record DocFigure(DocBlock Body, IReadOnlyList<DocInline>? Caption = null, string? Label = null) : DocBlock;

/// <summary>Markdown text, as written in notebooks; the renderer converts it.</summary>
public sealed record DocMarkdown(string Markdown) : DocBlock;

/// <summary>Text only one output format understands, such as raw HTML or Typst; other formats leave it out.</summary>
public sealed record DocRaw(string Format, string Text) : DocBlock;

/// <summary>Starts a new page in paged formats.</summary>
public sealed record DocPageBreak : DocBlock;

/// <summary>A table of contents of the document's sections.</summary>
public sealed record DocContents : DocBlock;

/// <summary>
/// A table ready to typeset: columns with labels and formats, rows of cells with the text to print, and optional
/// titles, column spanners and notes. Plain Sinew tables become one with every cell formatted the Sinew way.
/// </summary>
/// <param name="Columns">The columns, in order.</param>
/// <param name="Rows">The rows, in order; each has a cell per column (fewer when cells span columns).</param>
/// <param name="Title">A title above the table.</param>
/// <param name="Subtitle">A subtitle under the title.</param>
/// <param name="Spanners">Labels over groups of columns.</param>
/// <param name="Notes">Footnotes under the table.</param>
/// <param name="Source">A source note under the footnotes.</param>
/// <param name="Label">A name that cross-references point to, such as <c>tab:totals</c>.</param>
public sealed record DocTable(
    IReadOnlyList<DocColumn> Columns,
    IReadOnlyList<DocRow> Rows,
    string? Title = null,
    string? Subtitle = null,
    IReadOnlyList<DocSpanner>? Spanners = null,
    IReadOnlyList<string>? Notes = null,
    string? Source = null,
    string? Label = null) : DocBlock;

/// <summary>A column of a <see cref="DocTable"/>.</summary>
/// <param name="Name">The column's name in the data.</param>
/// <param name="Label">The header text.</param>
/// <param name="Type">number, float, text, bool, date or datetime.</param>
/// <param name="Unit">The unit of a number column, such as <c>zl</c>, or null.</param>
/// <param name="Places">Fixed decimal places of a number column, or null.</param>
/// <param name="Align">left, right or center.</param>
public sealed record DocColumn(string Name, string Label, string Type, string? Unit = null, int? Places = null, string Align = "left");

/// <summary>A label over columns <paramref name="First"/> to <paramref name="Last"/> (counted from 0); level 1 is nearest the headers.</summary>
public sealed record DocSpanner(string Label, int First, int Last, int Level = 1);

/// <summary>A row of a <see cref="DocTable"/>.</summary>
/// <param name="Cells">The cells.</param>
/// <param name="Kind">body, group (a group heading), subtotal or total.</param>
public sealed record DocRow(IReadOnlyList<DocCell> Cells, string Kind = "body");

/// <summary>A cell: its value, the text to print, and how it looks.</summary>
/// <param name="Value">The value, as in <see cref="SinewTable"/>.</param>
/// <param name="Text">The formatted text, such as <c>1,250.00 zl</c>.</param>
/// <param name="Style">Colours and emphasis, or null.</param>
/// <param name="Span">How many columns the cell covers.</param>
public sealed record DocCell(object? Value, string Text, DocCellStyle? Style = null, int Span = 1);

/// <summary>How a cell looks. Colours are #rrggbb.</summary>
/// <param name="Background">The fill colour.</param>
/// <param name="Color">The text colour.</param>
/// <param name="Bold">Bold text.</param>
/// <param name="Italic">Italic text.</param>
/// <param name="Bar">A bar drawn in the cell, from 0 (empty) to 1 (full width).</param>
/// <param name="Align">Overrides the column's alignment.</param>
public sealed record DocCellStyle(string? Background = null, string? Color = null, bool Bold = false, bool Italic = false, double? Bar = null, string? Align = null);

/// <summary>A piece of text inside a paragraph, caption or heading.</summary>
public abstract record DocInline;

/// <summary>Plain text.</summary>
public sealed record DocText(string Text) : DocInline;

/// <summary>Strong (bold) text.</summary>
public sealed record DocStrong(IReadOnlyList<DocInline> Inlines) : DocInline;

/// <summary>Emphasised (italic) text.</summary>
public sealed record DocEmphasis(IReadOnlyList<DocInline> Inlines) : DocInline;

/// <summary>Code inside a sentence.</summary>
public sealed record DocInlineCode(string Code) : DocInline;

/// <summary>A link.</summary>
public sealed record DocLink(string Url, IReadOnlyList<DocInline> Inlines) : DocInline;

/// <summary>Maths inside a sentence, in Typst maths syntax.</summary>
public sealed record DocInlineMath(string Math) : DocInline;

/// <summary>A cross-reference to a labelled section, figure, table or equation, such as <c>fig:revenue</c>.</summary>
public sealed record DocRef(string Label) : DocInline;

/// <summary>A citation of an entry in the bibliography.</summary>
public sealed record DocCite(string Key) : DocInline;

/// <summary>A footnote.</summary>
public sealed record DocFootnote(IReadOnlyList<DocBlock> Blocks) : DocInline;

/// <summary>Turns documents into JSON and back: blocks are objects with a <c>type</c>, inlines too, and plain text inlines are strings.</summary>
public static class DocumentJson
{
    /// <summary>The document as JSON.</summary>
    public static JsonObject ToJson(SinewDocument document) => new()
    {
        ["title"] = document.Title,
        ["meta"] = document.Meta is null ? null : PluginProtocol.ToJson(document.Meta),
        ["blocks"] = Blocks(document.Blocks),
    };

    /// <summary>The document a JSON object describes.</summary>
    public static SinewDocument FromJson(JsonNode node)
    {
        var obj = node.AsObject();
        return new SinewDocument(
            (string?)obj["title"] ?? "",
            ReadBlocks(obj["blocks"]),
            obj["meta"] is JsonObject meta ? PluginProtocol.FromJson(meta) as IReadOnlyDictionary<string, object?> : null);
    }

    /// <summary>Blocks as a JSON array.</summary>
    public static JsonArray Blocks(IEnumerable<DocBlock> blocks) => new([.. blocks.Select(Block)]);

    /// <summary>The blocks a JSON array describes; one block object is read as a list of one.</summary>
    public static IReadOnlyList<DocBlock> ReadBlocks(JsonNode? node) => node switch
    {
        null => [],
        JsonArray array => [.. array.Select(b => ReadBlock(b!))],
        _ => [ReadBlock(node)],
    };

    private static JsonNode Block(DocBlock block) => block switch
    {
        DocParagraph p => Typed("paragraph", ("inlines", Inlines(p.Inlines))),
        DocSection s => Typed("section", ("title", s.Title), ("label", s.Label), ("blocks", Blocks(s.Blocks))),
        DocList l => Typed("list", ("ordered", l.Ordered), ("items", new JsonArray([.. l.Items.Select(i => (JsonNode)Blocks(i))]))),
        DocCode c => Typed("code", ("language", c.Language), ("code", c.Code)),
        DocMath m => Typed("math", ("math", m.Math), ("label", m.Label)),
        DocQuote q => Typed("quote", ("blocks", Blocks(q.Blocks))),
        DocImage i => Typed("image", ("picture", PluginProtocol.ToJson(i.Picture)), ("chart", i.Chart is null ? null : ChartJson.ToJson(i.Chart))),
        DocFigure f => Typed("figure", ("body", Block(f.Body)), ("caption", f.Caption is null ? null : Inlines(f.Caption)), ("label", f.Label)),
        DocMarkdown md => Typed("markdown", ("markdown", md.Markdown)),
        DocRaw r => Typed("raw", ("format", r.Format), ("text", r.Text)),
        DocPageBreak => Typed("pagebreak"),
        DocContents => Typed("contents"),
        DocTable t => Table(t),
        _ => throw new SinewPluginException($"a {block.GetType().Name} is not a document block"),
    };

    private static JsonObject Table(DocTable t)
    {
        var table = Typed("table",
            ("columns", new JsonArray([.. t.Columns.Select(c => (JsonNode)Fields(
                ("name", c.Name), ("label", c.Label), ("type", c.Type), ("unit", c.Unit), ("places", c.Places), ("align", c.Align)))])),
            ("rows", new JsonArray([.. t.Rows.Select(r => (JsonNode)Fields(
                ("kind", r.Kind),
                ("cells", new JsonArray([.. r.Cells.Select(Cell)]))))])),
            ("title", t.Title),
            ("subtitle", t.Subtitle),
            ("notes", t.Notes is null ? null : new JsonArray([.. t.Notes.Select(n => (JsonNode)JsonValue.Create(n))])),
            ("source", t.Source),
            ("label", t.Label));
        if (t.Spanners is { Count: > 0 } spanners)
        {
            table["spanners"] = new JsonArray([.. spanners.Select(s => (JsonNode)Fields(("label", s.Label), ("first", s.First), ("last", s.Last), ("level", s.Level)))]);
        }

        return table;
    }

    private static JsonNode Cell(DocCell cell)
    {
        var obj = Fields(("value", PluginProtocol.ToJson(cell.Value)), ("text", cell.Text));
        if (cell.Span != 1)
        {
            obj["span"] = cell.Span;
        }

        if (cell.Style is { } s)
        {
            obj["style"] = Fields(("background", s.Background), ("color", s.Color), ("bold", s.Bold ? true : null),
                ("italic", s.Italic ? true : null), ("bar", s.Bar), ("align", s.Align));
        }

        return obj;
    }

    private static JsonArray Inlines(IEnumerable<DocInline> inlines) => new([.. inlines.Select(Inline)]);

    private static JsonNode Inline(DocInline inline) => inline switch
    {
        DocText t => JsonValue.Create(t.Text),
        DocStrong s => Typed("strong", ("inlines", Inlines(s.Inlines))),
        DocEmphasis e => Typed("emphasis", ("inlines", Inlines(e.Inlines))),
        DocInlineCode c => Typed("code", ("code", c.Code)),
        DocLink l => Typed("link", ("url", l.Url), ("inlines", Inlines(l.Inlines))),
        DocInlineMath m => Typed("math", ("math", m.Math)),
        DocRef r => Typed("ref", ("label", r.Label)),
        DocCite c => Typed("cite", ("key", c.Key)),
        DocFootnote f => Typed("footnote", ("blocks", Blocks(f.Blocks))),
        _ => throw new SinewPluginException($"a {inline.GetType().Name} is not a document inline"),
    };

    private static DocBlock ReadBlock(JsonNode node)
    {
        var obj = node as JsonObject ?? throw new SinewPluginException("a document block must be an object with a type");
        string type = (string?)obj["type"] ?? "";
        string Text(string key) => (string?)obj[key] ?? "";
        string? Optional(string key) => (string?)obj[key];
        return type switch
        {
            "paragraph" => new DocParagraph(ReadInlines(obj["inlines"])),
            "section" => new DocSection(Text("title"), ReadBlocks(obj["blocks"]), Optional("label")),
            "list" => new DocList((bool?)obj["ordered"] ?? false, [.. (obj["items"] as JsonArray ?? []).Select(i => ReadBlocks(i))]),
            "code" => new DocCode(Optional("language") ?? "text", Text("code")),
            "math" => new DocMath(Text("math"), Optional("label")),
            "quote" => new DocQuote(ReadBlocks(obj["blocks"])),
            "image" => new DocImage(PluginProtocol.FromJson(obj["picture"]) as SinewPicture
                ?? throw new SinewPluginException("an image block needs a picture"))
            {
                Chart = obj["chart"] is JsonObject chart ? ChartJson.FromJson(chart) : null,
            },
            "figure" => new DocFigure(ReadBlock(obj["body"] ?? throw new SinewPluginException("a figure needs a body")),
                obj["caption"] is null ? null : ReadInlines(obj["caption"]), Optional("label")),
            "markdown" => new DocMarkdown(Text("markdown")),
            "raw" => new DocRaw(Text("format"), Text("text")),
            "pagebreak" => new DocPageBreak(),
            "contents" => new DocContents(),
            "table" => ReadTable(obj),
            _ => throw new SinewPluginException($"unknown document block '{type}'"),
        };
    }

    private static DocTable ReadTable(JsonObject obj)
    {
        var columns = (obj["columns"] as JsonArray ?? []).Select(c => new DocColumn(
            (string?)c!["name"] ?? "",
            (string?)c["label"] ?? (string?)c["name"] ?? "",
            (string?)c["type"] ?? "text",
            (string?)c["unit"],
            (int?)c["places"],
            (string?)c["align"] ?? "left")).ToList();
        var rows = (obj["rows"] as JsonArray ?? []).Select(r => new DocRow(
            [.. (r!["cells"] as JsonArray ?? []).Select(ReadCell)],
            (string?)r["kind"] ?? "body")).ToList();
        var spanners = (obj["spanners"] as JsonArray)?.Select(s => new DocSpanner(
            (string?)s!["label"] ?? "", (int?)s["first"] ?? 0, (int?)s["last"] ?? 0, (int?)s["level"] ?? 1)).ToList();
        var notes = (obj["notes"] as JsonArray)?.Select(n => (string?)n ?? "").ToList();
        return new DocTable(columns, rows, (string?)obj["title"], (string?)obj["subtitle"], spanners, notes, (string?)obj["source"], (string?)obj["label"]);
    }

    private static DocCell ReadCell(JsonNode? node)
    {
        if (node is not JsonObject cell)
        {
            // a bare value: its text is the value as written
            object? value = PluginProtocol.FromJson(node);
            return new DocCell(value, Convert.ToString(value, CultureInfo.InvariantCulture) ?? "");
        }

        DocCellStyle? style = cell["style"] is JsonObject s
            ? new DocCellStyle((string?)s["background"], (string?)s["color"], (bool?)s["bold"] ?? false, (bool?)s["italic"] ?? false,
                (double?)s["bar"], (string?)s["align"])
            : null;
        return new DocCell(PluginProtocol.FromJson(cell["value"]), (string?)cell["text"] ?? "", style, (int?)cell["span"] ?? 1);
    }

    /// <summary>The inlines a JSON array (or one string) describes.</summary>
    public static IReadOnlyList<DocInline> ReadInlines(JsonNode? node) => node switch
    {
        null => [],
        JsonArray array => [.. array.Select(ReadInline)],
        _ => [ReadInline(node)],
    };

    private static DocInline ReadInline(JsonNode? node)
    {
        if (node is JsonValue value)
        {
            return new DocText(value.ToString());
        }

        var obj = node as JsonObject ?? throw new SinewPluginException("a document inline must be text or an object with a type");
        string type = (string?)obj["type"] ?? "";
        return type switch
        {
            "text" => new DocText((string?)obj["text"] ?? ""),
            "strong" => new DocStrong(ReadInlines(obj["inlines"])),
            "emphasis" => new DocEmphasis(ReadInlines(obj["inlines"])),
            "code" => new DocInlineCode((string?)obj["code"] ?? ""),
            "link" => new DocLink((string?)obj["url"] ?? "", ReadInlines(obj["inlines"])),
            "math" => new DocInlineMath((string?)obj["math"] ?? ""),
            "ref" => new DocRef((string?)obj["label"] ?? ""),
            "cite" => new DocCite((string?)obj["key"] ?? ""),
            "footnote" => new DocFootnote(ReadBlocks(obj["blocks"])),
            _ => throw new SinewPluginException($"unknown document inline '{type}'"),
        };
    }

    private static JsonObject Typed(string type, params (string Key, object? Value)[] fields)
    {
        var obj = new JsonObject { ["type"] = type };
        foreach (var (key, value) in fields)
        {
            Set(obj, key, value);
        }

        return obj;
    }

    private static JsonObject Fields(params (string Key, object? Value)[] fields)
    {
        var obj = new JsonObject();
        foreach (var (key, value) in fields)
        {
            Set(obj, key, value);
        }

        return obj;
    }

    private static void Set(JsonObject obj, string key, object? value)
    {
        switch (value)
        {
            case null:
                return;
            case JsonNode node:
                obj[key] = node;
                return;
            case string s:
                obj[key] = s;
                return;
            case bool b:
                obj[key] = b;
                return;
            case int i:
                obj[key] = i;
                return;
            case double d:
                obj[key] = d;
                return;
            default:
                throw new SinewPluginException($"cannot write a {value.GetType().Name} into a document");
        }
    }
}
