using System.Globalization;
using System.Text;
using BarPos.Sinew.Sdk;
using Sinew.Engine;
using Sinew.Render.Output;

namespace Sinew.Render;

/// <summary>Writes a <see cref="SinewDocument"/> as the body of Sinew's own HTML pages.</summary>
internal static class DocumentHtml
{
    /// <summary>The blocks as HTML; sections start at heading <paramref name="level"/>.</summary>
    public static void Blocks(StringBuilder sb, IEnumerable<DocBlock> blocks, int level)
    {
        foreach (var block in blocks)
        {
            Block(sb, block, level);
        }
    }

    private static void Block(StringBuilder sb, DocBlock block, int level)
    {
        switch (block)
        {
            case DocParagraph { Inlines: [DocStrong { Inlines: [DocText big] }] }:
                // a value shown on its own, such as a total: large
                sb.Append("<p class=\"big\">").Append(Esc(big.Text)).Append("</p>\n");
                break;
            case DocParagraph paragraph:
                sb.Append("<p>").Append(Inlines(paragraph.Inlines)).Append("</p>\n");
                break;
            case DocSection section:
                int h = Math.Min(level, 6);
                sb.Append("<section>\n<h").Append(h);
                if (section.Label is { } id)
                {
                    sb.Append(" id=\"").Append(Esc(id)).Append('"');
                }

                sb.Append('>').Append(Esc(section.Title)).Append("</h").Append(h).Append(">\n");
                Blocks(sb, section.Blocks, level + 1);
                sb.Append("</section>\n");
                break;
            case DocCode { Language: "text" } text:
                sb.Append("<pre>").Append(Esc(text.Code)).Append("</pre>\n");
                break;
            case DocCode code:
                sb.Append("<pre class=\"code\"><code>").Append(Esc(code.Code)).Append("</code></pre>\n");
                break;
            case DocMarkdown markdown:
                sb.Append(MarkdownHtml.Convert(markdown.Markdown, headingOffset: level - 2));
                break;
            case DocList list:
                string tag = list.Ordered ? "ol" : "ul";
                sb.Append('<').Append(tag).Append(">\n");
                foreach (var item in list.Items)
                {
                    sb.Append("<li>");
                    if (item is [DocParagraph only])
                    {
                        sb.Append(Inlines(only.Inlines));
                    }
                    else
                    {
                        Blocks(sb, item, level);
                    }

                    sb.Append("</li>\n");
                }

                sb.Append("</").Append(tag).Append(">\n");
                break;
            case DocQuote quote:
                sb.Append("<blockquote>\n");
                Blocks(sb, quote.Blocks, level);
                sb.Append("</blockquote>\n");
                break;
            case DocMath math:
                sb.Append("<pre class=\"math\">").Append(Esc(math.Math)).Append("</pre>\n");
                break;
            case DocImage image:
                sb.Append("<figure>\n").Append(Picture(image.Picture)).Append("</figure>\n");
                break;
            case DocFigure figure:
                sb.Append("<figure>\n");
                if (figure.Body is DocImage body)
                {
                    sb.Append(Picture(body.Picture));
                }
                else
                {
                    Block(sb, figure.Body, level);
                }

                if (figure.Caption is { Count: > 0 } caption)
                {
                    sb.Append("<figcaption>").Append(Inlines(caption)).Append("</figcaption>\n");
                }

                sb.Append("</figure>\n");
                break;
            case DocTable table:
                Table(sb, table);
                break;
            case DocRaw { Format: "html" } raw:
                sb.Append(raw.Text.TrimEnd('\n')).Append('\n');
                break;
            case DocObject shown:
                if (Pictures.Present(shown.Value, "html", null, shown.Span) is TextValue html)
                {
                    sb.Append(html.Value).Append('\n');
                }
                else
                {
                    sb.Append("<pre>").Append(Esc(Pictures.Present(shown.Value, "terminal", null, shown.Span) is TextValue t ? t.Value : ValueText.Repr(shown.Value))).Append("</pre>\n");
                }

                break;
        }
    }

    /// <summary>A picture: SVG inline, other pictures as data.</summary>
    public static string Picture(SinewPicture picture)
        => Pictures.Html.Picture(new PictureValue(picture.Mime, picture.Data, picture.Width, picture.Height, picture.Alt)).TrimEnd('\n') + "\n";

    public static void Table(StringBuilder sb, DocTable table)
    {
        if (table.Title is { } title)
        {
            sb.Append("<h4 class=\"label\">").Append(Esc(title)).Append("</h4>\n");
        }

        if (table.Subtitle is { } subtitle)
        {
            sb.Append("<p class=\"more\">").Append(Esc(subtitle)).Append("</p>\n");
        }

        sb.Append("<table>\n<thead>");
        if (table.Spanners is { Count: > 0 } spanners)
        {
            foreach (var level in spanners.GroupBy(s => s.Level).OrderByDescending(g => g.Key))
            {
                sb.Append("<tr>");
                int at = 0;
                foreach (var spanner in level.OrderBy(s => s.First))
                {
                    for (; at < spanner.First; at++)
                    {
                        sb.Append("<th></th>");
                    }

                    int span = spanner.Last - spanner.First + 1;
                    sb.Append("<th colspan=\"").Append(span.ToString(CultureInfo.InvariantCulture)).Append("\" style=\"text-align:center\">").Append(Esc(spanner.Label)).Append("</th>");
                    at = spanner.Last + 1;
                }

                for (; at < table.Columns.Count; at++)
                {
                    sb.Append("<th></th>");
                }

                sb.Append("</tr>\n");
            }
        }

        sb.Append("<tr>");
        foreach (var column in table.Columns)
        {
            sb.Append("<th>").Append(Esc(column.Label)).Append("</th>");
        }

        sb.Append("</tr></thead>\n<tbody>\n");
        foreach (var row in table.Rows)
        {
            sb.Append(row.Kind == "body" ? "<tr>" : $"<tr class=\"{Esc(row.Kind)}\">");
            int column = 0;
            foreach (var cell in row.Cells)
            {
                string align = cell.Style?.Align ?? (column < table.Columns.Count ? table.Columns[column].Align : "left");
                var style = new List<string>();
                if (cell.Style is { } s)
                {
                    if (s.Background is { } background)
                    {
                        style.Add("background:" + background);
                    }

                    if (s.Color is { } color)
                    {
                        style.Add("color:" + color);
                    }

                    if (s.Bold || row.Kind is "group" or "total" or "subtotal")
                    {
                        style.Add("font-weight:600");
                    }

                    if (s.Italic)
                    {
                        style.Add("font-style:italic");
                    }
                }
                else if (row.Kind is "group" or "total" or "subtotal")
                {
                    style.Add("font-weight:600");
                }

                if (align == "center")
                {
                    style.Add("text-align:center");
                }

                sb.Append("<td");
                if (align == "right")
                {
                    sb.Append(" class=\"n\"");
                }

                if (cell.Span > 1)
                {
                    sb.Append(" colspan=\"").Append(cell.Span.ToString(CultureInfo.InvariantCulture)).Append('"');
                }

                if (style.Count > 0)
                {
                    sb.Append(" style=\"").Append(Esc(string.Join(';', style))).Append('"');
                }

                sb.Append('>').Append(Esc(cell.Text)).Append("</td>");
                column += Math.Max(1, cell.Span);
            }

            sb.Append("</tr>\n");
        }

        sb.Append("</tbody>\n</table>\n");
        foreach (string note in table.Notes ?? [])
        {
            sb.Append("<p class=\"more\">").Append(Esc(note)).Append("</p>\n");
        }

        if (table.Source is { } source)
        {
            sb.Append("<p class=\"more\">").Append(Esc(source)).Append("</p>\n");
        }
    }

    public static string Inlines(IEnumerable<DocInline> inlines)
    {
        var sb = new StringBuilder();
        foreach (var inline in inlines)
        {
            sb.Append(inline switch
            {
                DocText text => Esc(text.Text).Replace("\n", "<br>", StringComparison.Ordinal),
                DocStrong strong => $"<strong>{Inlines(strong.Inlines)}</strong>",
                DocEmphasis emphasis => $"<em>{Inlines(emphasis.Inlines)}</em>",
                DocInlineCode code => $"<code>{Esc(code.Code)}</code>",
                DocInlineMath math => $"<code>{Esc(math.Math)}</code>",
                DocLink link => $"<a href=\"{Esc(link.Url)}\">{Inlines(link.Inlines)}</a>",
                DocRef reference => $"<a href=\"#{Esc(reference.Label)}\">{Esc(reference.Label)}</a>",
                DocCite cite => $"[{Esc(cite.Key)}]",
                _ => "",
            });
        }

        return sb.ToString();
    }

    private static string Esc(string text) => SvgWriter.Escape(text);
}

/// <summary>Writes a <see cref="SinewDocument"/> as Markdown, with its pictures as files next to it.</summary>
internal sealed class DocumentMarkdown(string fullPath, List<string> written)
{
    private readonly StringBuilder _sb = new();
    private int _pictures;

    public override string ToString() => _sb.ToString();

    public void Blocks(IEnumerable<DocBlock> blocks, int level)
    {
        foreach (var block in blocks)
        {
            Block(block, level);
        }
    }

    private void Block(DocBlock block, int level)
    {
        switch (block)
        {
            case DocParagraph paragraph:
                _sb.Append(Inlines(paragraph.Inlines)).Append("\n\n");
                break;
            case DocSection section:
                _sb.Append(new string('#', Math.Min(level, 6))).Append(' ').Append(section.Title).Append("\n\n");
                Blocks(section.Blocks, level + 1);
                break;
            case DocCode code:
                _sb.Append("```").Append(code.Language == "text" ? "" : code.Language).Append('\n').Append(code.Code).Append("\n```\n\n");
                break;
            case DocMarkdown markdown:
                _sb.Append(markdown.Markdown).Append("\n\n");
                break;
            case DocList list:
                int number = 1;
                foreach (var item in list.Items)
                {
                    var inner = new DocumentMarkdown(fullPath, written) { _pictures = _pictures };
                    inner.Blocks(item, level);
                    _pictures = inner._pictures;
                    string text = inner.ToString().Trim().Replace("\n", "\n   ", StringComparison.Ordinal);
                    _sb.Append(list.Ordered ? $"{number++}. " : "- ").Append(text).Append('\n');
                }

                _sb.Append('\n');
                break;
            case DocQuote quote:
            {
                var inner = new DocumentMarkdown(fullPath, written) { _pictures = _pictures };
                inner.Blocks(quote.Blocks, level);
                _pictures = inner._pictures;
                _sb.Append("> ").Append(inner.ToString().Trim().Replace("\n", "\n> ", StringComparison.Ordinal)).Append("\n\n");
                break;
            }

            case DocMath math:
                _sb.Append("```\n").Append(math.Math).Append("\n```\n\n");
                break;
            case DocImage image:
                Picture(image.Picture, null);
                break;
            case DocFigure { Body: DocImage body } figure:
                Picture(body.Picture, figure.Caption is { Count: > 0 } c ? Inlines(c) : null);
                break;
            case DocFigure figure:
                Block(figure.Body, level);
                if (figure.Caption is { Count: > 0 } caption)
                {
                    _sb.Append('*').Append(Inlines(caption)).Append("*\n\n");
                }

                break;
            case DocTable table:
                Table(table);
                break;
            case DocRaw { Format: "markdown" or "html" } raw:
                _sb.Append(raw.Text.TrimEnd('\n')).Append("\n\n");
                break;
            case DocObject shown:
                if (Pictures.Present(shown.Value, "markdown", null, shown.Span) is TextValue md)
                {
                    _sb.Append(md.Value.TrimEnd('\n')).Append("\n\n");
                }
                else if (Pictures.Present(shown.Value, "html", null, shown.Span) is TextValue html)
                {
                    _sb.Append(html.Value.TrimEnd('\n')).Append("\n\n");
                }
                else
                {
                    _sb.Append("```\n").Append(Pictures.Present(shown.Value, "terminal", null, shown.Span) is TextValue t ? t.Value : ValueText.Repr(shown.Value)).Append("\n```\n\n");
                }

                break;
        }
    }

    /// <summary>A picture written next to the Markdown file, and a link to it.</summary>
    private void Picture(SinewPicture picture, string? caption)
    {
        _pictures++;
        string extension = picture.Mime switch
        {
            SinewPicture.Svg => "svg",
            "image/jpeg" => "jpg",
            "image/gif" => "gif",
            "image/webp" => "webp",
            _ => "png",
        };
        string name = $"{Path.GetFileNameWithoutExtension(fullPath)}-{_pictures.ToString(CultureInfo.InvariantCulture)}.{extension}";
        File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(fullPath) ?? ".", name), picture.Data);
        written.Add(name);
        string alt = picture.Alt ?? caption ?? (picture.Mime == SinewPicture.Svg ? "chart" : "picture");
        _sb.Append("![").Append(alt).Append("](").Append(name).Append(")\n\n");
    }

    private void Table(DocTable table)
    {
        static string Escape(string s) => s.Replace("|", "\\|", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal);
        if (table.Title is { } title)
        {
            _sb.Append("**").Append(Escape(title)).Append("**\n\n");
        }

        _sb.Append("| ").Append(string.Join(" | ", table.Columns.Select(c => Escape(c.Label)))).Append(" |\n");
        _sb.Append("| ").Append(string.Join(" | ", table.Columns.Select(c => c.Align switch { "right" => "---:", "center" => ":---:", _ => "---" }))).Append(" |\n");
        foreach (var row in table.Rows)
        {
            var cells = new List<string>();
            foreach (var cell in row.Cells)
            {
                string text = Escape(cell.Text);
                cells.Add(cell.Style?.Bold == true || row.Kind is "group" or "total" or "subtotal" ? (text.Length > 0 ? $"**{text}**" : text) : text);
                for (int i = 1; i < cell.Span; i++)
                {
                    cells.Add("");
                }
            }

            _sb.Append("| ").Append(string.Join(" | ", cells)).Append(" |\n");
        }

        _sb.Append('\n');
        foreach (string note in table.Notes ?? [])
        {
            _sb.Append(note).Append("\n\n");
        }

        if (table.Source is { } source)
        {
            _sb.Append(source).Append("\n\n");
        }
    }

    private static string Inlines(IEnumerable<DocInline> inlines)
    {
        var sb = new StringBuilder();
        foreach (var inline in inlines)
        {
            sb.Append(inline switch
            {
                DocText text => text.Text,
                DocStrong strong => $"**{Inlines(strong.Inlines)}**",
                DocEmphasis emphasis => $"*{Inlines(emphasis.Inlines)}*",
                DocInlineCode code => $"`{code.Code}`",
                DocInlineMath math => $"`{math.Math}`",
                DocLink link => $"[{Inlines(link.Inlines)}]({link.Url})",
                DocRef reference => $"[{reference.Label}](#{reference.Label})",
                DocCite cite => $"[{cite.Key}]",
                _ => "",
            });
        }

        return sb.ToString();
    }
}
