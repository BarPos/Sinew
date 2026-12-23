using System.Globalization;
using System.IO.Compression;
using System.Text;
using BarPos.Sinew.Sdk;

namespace BarPos.Sinew.Runtime;

/// <summary>
/// Writes a document table, such as a plugin's styled table, as an Excel workbook that keeps its look: the
/// title and subtitle above, column spanners as merged cells, a bold header that stays in view, cell fills,
/// text colours and bold, group headings, subtotal and total rows, number formats with units and places,
/// and the notes and source below. Cells keep their values, so the numbers still add up in Excel.
/// </summary>
internal static class StyledXlsx
{
    private const int MaxRows = 1_048_000;

    /// <summary>Excel's day zero: serial 1 is 1900-01-01, counting the 1900 leap day Excel believes in.</summary>
    private static readonly DateOnly Epoch = new(1899, 12, 30);

    private static readonly Dictionary<string, string> Before = new(StringComparer.OrdinalIgnoreCase)
    {
        ["$"] = "$",
        ["usd"] = "$",
        ["€"] = "€",
        ["eur"] = "€",
        ["£"] = "£",
        ["gbp"] = "£",
        ["¥"] = "¥",
        ["jpy"] = "¥",
    };

    public static byte[] Write(DocTable table, string sheetName)
    {
        if (table.Rows.Count > MaxRows)
        {
            throw new SinewPluginException($"an Excel sheet holds about a million rows, and this table has {table.Rows.Count:N0}; save it as .csv instead");
        }

        int n = Math.Max(1, table.Columns.Count);
        var styles = new Styles();
        var formats = table.Columns.Select(c => NumberFormat(c, table)).ToList();
        var sheet = new StringBuilder();
        var merges = new List<string>();
        var widths = new double[n];
        for (int c = 0; c < table.Columns.Count; c++)
        {
            widths[c] = table.Columns[c].Label.Length + 2;
        }

        int row = 0;
        void Text(int r, int c, string text, Look look)
        {
            sheet.Append("<c r=\"").Append(Reference(c, r)).Append('"').Append(Style(styles, look)).Append(" t=\"inlineStr\"><is><t xml:space=\"preserve\">")
                .Append(Escape(text)).Append("</t></is></c>");
        }

        void Line(Action write, double? height = null)
        {
            row++;
            sheet.Append(CultureInfo.InvariantCulture, $"<row r=\"{row}\"");
            if (height is double h)
            {
                sheet.Append(CultureInfo.InvariantCulture, $" ht=\"{h}\" customHeight=\"1\"");
            }

            sheet.Append('>');
            write();
            sheet.Append("</row>");
        }

        if (table.Title is { } title)
        {
            Line(() => Text(row, 0, title, new Look(Bold: true, Size: 14)), 20);
            merges.Add($"{Reference(0, row)}:{Reference(n - 1, row)}");
        }

        if (table.Subtitle is { } subtitle)
        {
            Line(() => Text(row, 0, subtitle, new Look(Color: "#666666")));
            merges.Add($"{Reference(0, row)}:{Reference(n - 1, row)}");
        }

        if (table.Spanners is { Count: > 0 } spanners)
        {
            foreach (int level in spanners.Select(s => s.Level).Distinct().OrderDescending())
            {
                Line(() =>
                {
                    foreach (var spanner in spanners.Where(s => s.Level == level).OrderBy(s => s.First))
                    {
                        int first = Math.Clamp(spanner.First, 0, n - 1);
                        int last = Math.Clamp(spanner.Last, first, n - 1);
                        for (int c = first; c <= last; c++)
                        {
                            if (c == first)
                            {
                                Text(row, c, spanner.Label, new Look(Align: "center", Bottom: true));
                            }
                            else
                            {
                                sheet.Append("<c r=\"").Append(Reference(c, row)).Append('"').Append(Style(styles, new Look(Bottom: true))).Append("/>");
                            }
                        }

                        if (last > first)
                        {
                            merges.Add($"{Reference(first, row)}:{Reference(last, row)}");
                        }
                    }
                });
            }
        }

        Line(() =>
        {
            for (int c = 0; c < table.Columns.Count; c++)
            {
                Text(row, c, table.Columns[c].Label, new Look(Bold: true, Align: table.Columns[c].Align, Bottom: true));
            }
        });
        int header = row;

        foreach (var docRow in table.Rows)
        {
            Line(() =>
            {
                bool strong = docRow.Kind is "group" or "subtotal" or "total";
                int c = 0;
                foreach (var cell in docRow.Cells)
                {
                    if (c >= n)
                    {
                        break;
                    }

                    var column = c < table.Columns.Count ? table.Columns[c] : null;
                    var look = new Look(
                        Bold: strong || cell.Style?.Bold == true,
                        Italic: cell.Style?.Italic == true,
                        Color: cell.Style?.Color,
                        Fill: cell.Style?.Background,
                        Align: cell.Style?.Align ?? (docRow.Kind == "group" ? "left" : null),
                        Top: docRow.Kind == "total",
                        Format: IconFormat(cell, column, c < formats.Count ? formats[c] : null));
                    Cell(sheet, styles, Reference(c, row), cell, look, column);
                    widths[c] = Math.Max(widths[c], Math.Min(60, cell.Text.Length + 2));
                    if (cell.Span > 1)
                    {
                        int last = Math.Min(n - 1, c + cell.Span - 1);
                        if (last > c)
                        {
                            merges.Add($"{Reference(c, row)}:{Reference(last, row)}");
                        }

                        c = last + 1;
                    }
                    else
                    {
                        c++;
                    }
                }
            });
        }

        foreach (string note in table.Notes ?? [])
        {
            Line(() => Text(row, 0, note, new Look(Color: "#666666", Italic: true)));
        }

        if (table.Source is { } source)
        {
            Line(() => Text(row, 0, "Source: " + source, new Look(Color: "#666666", Italic: true)));
        }

        var xml = new StringBuilder();
        xml.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n");
        xml.Append("<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">");
        xml.Append(CultureInfo.InvariantCulture, $"<sheetViews><sheetView workbookViewId=\"0\" showGridLines=\"0\"><pane ySplit=\"{header}\" topLeftCell=\"A{header + 1}\" activePane=\"bottomLeft\" state=\"frozen\"/></sheetView></sheetViews>");
        xml.Append("<sheetFormatPr defaultRowHeight=\"15\"/><cols>");
        for (int c = 0; c < n; c++)
        {
            xml.Append(CultureInfo.InvariantCulture, $"<col min=\"{c + 1}\" max=\"{c + 1}\" width=\"{Math.Clamp(widths[c], 6, 60)}\" customWidth=\"1\"/>");
        }

        xml.Append("</cols><sheetData>").Append(sheet).Append("</sheetData>");
        if (merges.Count > 0)
        {
            xml.Append(CultureInfo.InvariantCulture, $"<mergeCells count=\"{merges.Count}\">");
            foreach (string merge in merges)
            {
                xml.Append("<mergeCell ref=\"").Append(merge).Append("\"/>");
            }

            xml.Append("</mergeCells>");
        }

        xml.Append("</worksheet>");

        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            string name = SheetName(sheetName);
            Add(zip, "[Content_Types].xml", ContentTypes);
            Add(zip, "_rels/.rels", RootRels);
            Add(zip, "xl/workbook.xml", $"<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets><sheet name=\"{Escape(name)}\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>");
            Add(zip, "xl/_rels/workbook.xml.rels", WorkbookRels);
            Add(zip, "xl/styles.xml", styles.Xml());
            Add(zip, "xl/worksheets/sheet1.xml", xml.ToString());
        }

        return stream.ToArray();
    }

    /// <summary>The table as CSV: a header of column names, then the body rows' values (group headings and totals left out).</summary>
    public static byte[] Csv(DocTable table)
    {
        var sb = new StringBuilder();
        sb.Append(string.Join(',', table.Columns.Select(c => Quote(c.Name)))).Append('\n');
        foreach (var row in table.Rows.Where(r => r.Kind == "body"))
        {
            sb.Append(string.Join(',', row.Cells.Select(c => Quote(c.Value switch
            {
                null => "",
                decimal d => d.ToString(CultureInfo.InvariantCulture),
                double f => f.ToString("R", CultureInfo.InvariantCulture),
                bool b => b ? "true" : "false",
                DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                DateTime dt => dt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                string s => s,
                _ => c.Text,
            })))).Append('\n');
        }

        return new UTF8Encoding(false).GetBytes(sb.ToString());
    }

    private static string Quote(string text)
        => text.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + text.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : text;

    private static readonly char[] Icons = ['▲', '▶', '▼', '●', '◐', '○', '✓', '!', '✗'];

    /// <summary>
    /// The format of a number cell that a plugin wrote with an icon, such as <c>▲ 12%</c> or <c>★★★☆☆</c>: the icon
    /// becomes a quoted part of the number format, so the cell stays a number. Other cells keep their column's format.
    /// </summary>
    private static string? IconFormat(DocCell cell, DocColumn? column, string? format)
    {
        if (cell.Value is not (decimal or double) || column?.Type is not ("number" or "float") || cell.Text.Length == 0)
        {
            return format;
        }

        string text = cell.Text;
        if (!text.Any(char.IsDigit) && !text.Any(char.IsLetter) && text.Trim().Length > 0)
        {
            return Quoted(text.Trim()); // only icons, such as a star rating
        }

        if (text.Length > 2 && Icons.Contains(text[0]) && text[1] == ' ')
        {
            return Quoted(text[..2]) + (format is null or "General" ? "General" : format);
        }

        return format;

        static string Quoted(string part) => "\"" + part.Replace("\"", "", StringComparison.Ordinal) + "\"";
    }

    /// <summary>The Excel number format of a column: its places and unit, or a percentage when its cells are written as one.</summary>
    private static string? NumberFormat(DocColumn column, DocTable table)
    {
        if (column.Type is "date")
        {
            return "yyyy-mm-dd";
        }

        if (column.Type is "datetime")
        {
            return "yyyy-mm-dd hh:mm";
        }

        if (column.Type is not ("number" or "float"))
        {
            return null;
        }

        int index = -1;
        for (int c = 0; c < table.Columns.Count; c++)
        {
            if (ReferenceEquals(table.Columns[c], column))
            {
                index = c;
                break;
            }
        }

        var texts = table.Rows.Where(r => r.Kind == "body" && index >= 0 && index < r.Cells.Count && r.Cells[index].Value is not null)
            .Select(r => r.Cells[index].Text).Take(20).ToList();
        if (texts.Count > 0 && texts.All(t => t.EndsWith('%')))
        {
            int places = texts.Max(t => t.Contains('.', StringComparison.Ordinal) ? t.Length - t.IndexOf('.', StringComparison.Ordinal) - 2 : 0);
            return places > 0 ? "0." + new string('0', places) + "%" : "0%";
        }

        string number = column.Places is int p ? (p == 0 ? "#,##0" : "#,##0." + new string('0', p)) : "#,##0.########";
        if (column.Unit is not { } unit)
        {
            return column.Places is null ? "General" : number;
        }

        string clean = unit.Replace("\"", "", StringComparison.Ordinal);
        return Before.TryGetValue(clean, out var symbol) ? $"\"{symbol}\"{number}" : $"{number}\" {clean}\"";
    }

    private static void Cell(StringBuilder sb, Styles styles, string reference, DocCell cell, Look look, DocColumn? column)
    {
        string style = Style(styles, look);
        switch (cell.Value)
        {
            case decimal d when column?.Type is "number" or "float":
                sb.Append("<c r=\"").Append(reference).Append('"').Append(style).Append("><v>").Append(d.ToString(CultureInfo.InvariantCulture)).Append("</v></c>");
                return;
            case double f when double.IsFinite(f) && column?.Type is "number" or "float":
                sb.Append("<c r=\"").Append(reference).Append('"').Append(style).Append("><v>").Append(f.ToString("R", CultureInfo.InvariantCulture)).Append("</v></c>");
                return;
            case DateOnly date when column?.Type is "date" or "datetime":
                sb.Append("<c r=\"").Append(reference).Append('"').Append(style).Append("><v>")
                    .Append((date.DayNumber - Epoch.DayNumber).ToString(CultureInfo.InvariantCulture)).Append("</v></c>");
                return;
            case DateTime dt when column?.Type is "date" or "datetime":
                sb.Append("<c r=\"").Append(reference).Append('"').Append(style).Append("><v>")
                    .Append((dt - Epoch.ToDateTime(TimeOnly.MinValue)).TotalDays.ToString("R", CultureInfo.InvariantCulture)).Append("</v></c>");
                return;
            case bool b:
                sb.Append("<c r=\"").Append(reference).Append('"').Append(style).Append(" t=\"b\"><v>").Append(b ? '1' : '0').Append("</v></c>");
                return;
            default:
                if (cell.Text.Length == 0)
                {
                    sb.Append("<c r=\"").Append(reference).Append('"').Append(style).Append("/>");
                    return;
                }

                sb.Append("<c r=\"").Append(reference).Append('"').Append(style).Append(" t=\"inlineStr\"><is><t xml:space=\"preserve\">")
                    .Append(Escape(cell.Text)).Append("</t></is></c>");
                return;
        }
    }

    private static string Style(Styles styles, Look look) => styles.For(look) is int s and > 0 ? $" s=\"{s}\"" : "";

    /// <summary>How a cell looks; each distinct look becomes one cell format.</summary>
    private sealed record Look(
        bool Bold = false,
        bool Italic = false,
        string? Color = null,
        string? Fill = null,
        string? Align = null,
        bool Top = false,
        bool Bottom = false,
        string? Format = null,
        double Size = 11);

    private sealed class Styles
    {
        private readonly List<Look> _looks = [new Look()];
        private readonly List<string> _formats = [];
        private readonly List<(bool Bold, bool Italic, string? Color, double Size)> _fonts = [(false, false, null, 11)];
        private readonly List<string?> _fills = [null, "gray125"];
        private readonly List<(bool Top, bool Bottom)> _borders = [(false, false)];

        public int For(Look look)
        {
            int index = _looks.IndexOf(look);
            if (index < 0)
            {
                _looks.Add(look);
                index = _looks.Count - 1;
            }

            return index;
        }

        public string Xml()
        {
            var xfs = new List<string>();
            foreach (var look in _looks)
            {
                int format = 0;
                if (look.Format is { } code && code != "General")
                {
                    int at = _formats.IndexOf(code);
                    if (at < 0)
                    {
                        _formats.Add(code);
                        at = _formats.Count - 1;
                    }

                    format = 164 + at;
                }

                var fontKey = (look.Bold, look.Italic, look.Color, look.Size);
                int font = _fonts.IndexOf(fontKey);
                if (font < 0)
                {
                    _fonts.Add(fontKey);
                    font = _fonts.Count - 1;
                }

                int fill = 0;
                if (look.Fill is { } color)
                {
                    fill = _fills.IndexOf(color);
                    if (fill < 0)
                    {
                        _fills.Add(color);
                        fill = _fills.Count - 1;
                    }
                }

                int border = _borders.IndexOf((look.Top, look.Bottom));
                if (border < 0)
                {
                    _borders.Add((look.Top, look.Bottom));
                    border = _borders.Count - 1;
                }

                var xf = new StringBuilder();
                xf.Append(CultureInfo.InvariantCulture, $"<xf numFmtId=\"{format}\" fontId=\"{font}\" fillId=\"{fill}\" borderId=\"{border}\" xfId=\"0\"");
                xf.Append(format > 0 ? " applyNumberFormat=\"1\"" : "").Append(font > 0 ? " applyFont=\"1\"" : "")
                    .Append(fill > 0 ? " applyFill=\"1\"" : "").Append(border > 0 ? " applyBorder=\"1\"" : "");
                if (look.Align is "right" or "center" or "left")
                {
                    xf.Append(" applyAlignment=\"1\"><alignment horizontal=\"").Append(look.Align).Append("\"/></xf>");
                }
                else
                {
                    xf.Append("/>");
                }

                xfs.Add(xf.ToString());
            }

            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n");
            sb.Append("<styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">");
            if (_formats.Count > 0)
            {
                sb.Append(CultureInfo.InvariantCulture, $"<numFmts count=\"{_formats.Count}\">");
                for (int i = 0; i < _formats.Count; i++)
                {
                    sb.Append(CultureInfo.InvariantCulture, $"<numFmt numFmtId=\"{164 + i}\" formatCode=\"").Append(Escape(_formats[i])).Append("\"/>");
                }

                sb.Append("</numFmts>");
            }

            sb.Append(CultureInfo.InvariantCulture, $"<fonts count=\"{_fonts.Count}\">");
            foreach (var (bold, italic, color, size) in _fonts)
            {
                sb.Append("<font>").Append(bold ? "<b/>" : "").Append(italic ? "<i/>" : "")
                    .Append(CultureInfo.InvariantCulture, $"<sz val=\"{size}\"/>")
                    .Append(color is null ? "" : $"<color rgb=\"FF{color.TrimStart('#').ToUpperInvariant()}\"/>")
                    .Append("<name val=\"Calibri\"/></font>");
            }

            sb.Append("</fonts>");
            sb.Append(CultureInfo.InvariantCulture, $"<fills count=\"{_fills.Count}\">");
            foreach (string? fill in _fills)
            {
                sb.Append(fill switch
                {
                    null => "<fill><patternFill patternType=\"none\"/></fill>",
                    "gray125" => "<fill><patternFill patternType=\"gray125\"/></fill>",
                    _ => $"<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FF{fill.TrimStart('#').ToUpperInvariant()}\"/><bgColor indexed=\"64\"/></patternFill></fill>",
                });
            }

            sb.Append("</fills>");
            sb.Append(CultureInfo.InvariantCulture, $"<borders count=\"{_borders.Count}\">");
            foreach (var (top, bottom) in _borders)
            {
                sb.Append("<border><left/><right/>")
                    .Append(top ? "<top style=\"thin\"><color rgb=\"FF191919\"/></top>" : "<top/>")
                    .Append(bottom ? "<bottom style=\"thin\"><color rgb=\"FF191919\"/></bottom>" : "<bottom/>")
                    .Append("<diagonal/></border>");
            }

            sb.Append("</borders>");
            sb.Append("<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>");
            sb.Append(CultureInfo.InvariantCulture, $"<cellXfs count=\"{xfs.Count}\">").Append(string.Concat(xfs)).Append("</cellXfs>");
            sb.Append("<cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles>");
            sb.Append("</styleSheet>");
            return sb.ToString();
        }
    }

    /// <summary>A1-style cell reference: column 0, row 1 is A1.</summary>
    private static string Reference(int column, int row)
    {
        var letters = new StringBuilder();
        for (int c = column + 1; c > 0; c = (c - 1) / 26)
        {
            letters.Insert(0, (char)('A' + ((c - 1) % 26)));
        }

        return letters.Append(row.ToString(CultureInfo.InvariantCulture)).ToString();
    }

    private static string SheetName(string name)
    {
        var sb = new StringBuilder();
        foreach (char c in name)
        {
            sb.Append(c is '[' or ']' or ':' or '*' or '?' or '/' or '\\' ? '_' : c);
        }

        string result = sb.ToString().Trim('\'').Trim();
        return result.Length == 0 ? "Sheet1" : result.Length > 31 ? result[..31] : result;
    }

    private static string Escape(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (char c in text)
        {
            switch (c)
            {
                case '&':
                    sb.Append("&amp;");
                    break;
                case '<':
                    sb.Append("&lt;");
                    break;
                case '>':
                    sb.Append("&gt;");
                    break;
                case '"':
                    sb.Append("&quot;");
                    break;
                case '\t' or '\n' or '\r':
                    sb.Append(c);
                    break;
                case < ' ':
                    break;
                default:
                    sb.Append(c);
                    break;
            }
        }

        return sb.ToString();
    }

    private static void Add(ZipArchive zip, string name, string content)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        entry.LastWriteTime = new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(content);
    }

    private const string ContentTypes =
        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n" +
        "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
        "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
        "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
        "<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>" +
        "<Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>" +
        "<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>" +
        "</Types>";

    private const string RootRels =
        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n" +
        "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
        "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/>" +
        "</Relationships>";

    private const string WorkbookRels =
        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n" +
        "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
        "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/>" +
        "<Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/>" +
        "</Relationships>";
}
