using System.Globalization;
using System.IO.Compression;
using System.Text;
using Sinew.Engine;
using Sinew.Engine.Tables;
using Sinew.Syntax;

namespace Sinew.Render.Output;

/// <summary>
/// Writes a table as an Excel workbook (.xlsx) with one sheet: a bold header row that stays in view, a
/// filter on the header, and cells that keep their type. Numbers stay numbers (with their unit and places
/// as the number format), dates and datetimes become Excel dates, and bools stay bools. A column of values
/// with an error margin becomes two columns, the value and its margin.
/// </summary>
public static class XlsxWriter
{
    private const int MaxRows = 1_048_575; // Excel's limit, less the header

    public static byte[] Write(TableData data, string sheetName)
    {
        if (data.RowCount > MaxRows)
        {
            throw SinewException.Runtime($"an Excel sheet holds at most {MaxRows:N0} rows, and this table has {data.RowCount:N0}", null, "save it as .csv instead");
        }

        var columns = Columns(data);
        var styles = new Styles();
        foreach (var column in columns)
        {
            column.Style = styles.For(column.Format);
        }

        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            string sheet = SheetName(sheetName);
            Add(zip, "[Content_Types].xml", ContentTypes);
            Add(zip, "_rels/.rels", RootRels);
            Add(zip, "xl/workbook.xml", Workbook(sheet, columns.Count, data.RowCount));
            Add(zip, "xl/_rels/workbook.xml.rels", WorkbookRels);
            Add(zip, "xl/styles.xml", styles.Xml());
            Add(zip, "xl/worksheets/sheet1.xml", Sheet(data, columns));
        }

        return stream.ToArray();
    }

    /// <summary>One column of the sheet: a table column, or the margin half of an uncertain one.</summary>
    private sealed class Column(string header, Func<int, Value> cell, string? format, bool margin = false)
    {
        public string Header { get; } = header;

        public Func<int, Value> Cell { get; } = cell;

        /// <summary>The Excel number format, or null for General.</summary>
        public string? Format { get; } = format;

        /// <summary>For an uncertain column's second half: the cell is the margin.</summary>
        public bool Margin { get; } = margin;

        public int Style { get; set; }
    }

    private static List<Column> Columns(TableData data)
    {
        var columns = new List<Column>();
        foreach (var info in data.Schema.Columns)
        {
            var values = data.Column(info.Name);
            var type = info.Type;
            switch (type.Kind)
            {
                case ColumnKind.Date:
                    columns.Add(new Column(info.Name, r => values[r], "yyyy-mm-dd"));
                    break;
                case ColumnKind.DateTime:
                    columns.Add(new Column(info.Name, r => values[r], "yyyy-mm-dd hh:mm"));
                    break;
                case ColumnKind.Number:
                    columns.Add(new Column(info.Name, r => values[r], NumberFormat(type.Decimal?.Places, type.Unit?.Name)));
                    break;
                case ColumnKind.Uncertain:
                    columns.Add(new Column(info.Name, r => values[r], NumberFormat(null, type.Unit?.Name)));
                    columns.Add(new Column(info.Name + " ±", r => values[r], NumberFormat(null, type.Unit?.Name), margin: true));
                    break;
                default:
                    columns.Add(new Column(info.Name, r => values[r], null));
                    break;
            }
        }

        return columns;
    }

    /// <summary>A number format such as <c>0.00" zl"</c>: fixed places when the column has them, and the unit after the number.</summary>
    private static string? NumberFormat(int? places, string? unit)
    {
        if (places is null && unit is null)
        {
            return null;
        }

        string number = places is int p ? (p == 0 ? "0" : "0." + new string('0', p)) : "General";
        return unit is null ? number : $"{number}\" {unit.Replace("\"", "", StringComparison.Ordinal)}\"";
    }

    private static string Sheet(TableData data, List<Column> columns)
    {
        var sb = new StringBuilder();
        sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n");
        sb.Append("<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">");
        sb.Append("<sheetViews><sheetView workbookViewId=\"0\"><pane ySplit=\"1\" topLeftCell=\"A2\" activePane=\"bottomLeft\" state=\"frozen\"/></sheetView></sheetViews>");
        sb.Append("<sheetFormatPr defaultRowHeight=\"15\"/>");
        if (columns.Count > 0)
        {
            sb.Append("<cols>");
            for (int c = 0; c < columns.Count; c++)
            {
                sb.Append(CultureInfo.InvariantCulture, $"<col min=\"{c + 1}\" max=\"{c + 1}\" width=\"{Width(data, columns[c])}\" customWidth=\"1\"/>");
            }

            sb.Append("</cols>");
        }

        sb.Append("<sheetData>");
        sb.Append("<row r=\"1\">");
        for (int c = 0; c < columns.Count; c++)
        {
            sb.Append("<c r=\"").Append(Reference(c, 1)).Append("\" s=\"1\" t=\"inlineStr\"><is><t xml:space=\"preserve\">")
                .Append(Escape(columns[c].Header)).Append("</t></is></c>");
        }

        sb.Append("</row>");
        for (int r = 0; r < data.RowCount; r++)
        {
            sb.Append(CultureInfo.InvariantCulture, $"<row r=\"{r + 2}\">");
            for (int c = 0; c < columns.Count; c++)
            {
                Cell(sb, Reference(c, r + 2), columns[c], columns[c].Cell(r));
            }

            sb.Append("</row>");
        }

        sb.Append("</sheetData>");
        if (columns.Count > 0)
        {
            sb.Append("<autoFilter ref=\"").Append(Reference(0, 1)).Append(':').Append(Reference(columns.Count - 1, data.RowCount + 1)).Append("\"/>");
        }

        sb.Append("</worksheet>");
        return sb.ToString();
    }

    private static void Cell(StringBuilder sb, string reference, Column column, Value value)
    {
        if (column.Margin)
        {
            value = value is UncertainValue margin ? new NumberValue(margin.Error) : MissingValue.Instance;
        }
        else if (value is UncertainValue uncertain)
        {
            value = new NumberValue(uncertain.Center.Value);
        }

        string style = column.Style == 0 ? "" : $" s=\"{column.Style}\"";
        switch (value)
        {
            case MissingValue or NothingValue:
                return; // an empty cell
            case NumberValue n:
                sb.Append("<c r=\"").Append(reference).Append('"').Append(style).Append("><v>")
                    .Append(n.Value.ToString(CultureInfo.InvariantCulture)).Append("</v></c>");
                return;
            case FloatValue f when double.IsFinite(f.Value):
                sb.Append("<c r=\"").Append(reference).Append('"').Append(style).Append("><v>")
                    .Append(f.Value.ToString("R", CultureInfo.InvariantCulture)).Append("</v></c>");
                return;
            case BoolValue b:
                sb.Append("<c r=\"").Append(reference).Append("\" t=\"b\"><v>").Append(b.Value ? '1' : '0').Append("</v></c>");
                return;
            case DateValue d:
                sb.Append("<c r=\"").Append(reference).Append('"').Append(style).Append("><v>")
                    .Append((d.Value.DayNumber - Epoch.DayNumber).ToString(CultureInfo.InvariantCulture)).Append("</v></c>");
                return;
            case DateTimeValue dt:
            {
                double serial = (dt.Value - Epoch.ToDateTime(TimeOnly.MinValue)).TotalDays;
                sb.Append("<c r=\"").Append(reference).Append('"').Append(style).Append("><v>")
                    .Append(serial.ToString("R", CultureInfo.InvariantCulture)).Append("</v></c>");
                return;
            }

            default:
                sb.Append("<c r=\"").Append(reference).Append("\" t=\"inlineStr\"><is><t xml:space=\"preserve\">")
                    .Append(Escape(ValueText.ToText(value))).Append("</t></is></c>");
                return;
        }
    }

    /// <summary>Excel's day zero: serial 1 is 1900-01-01, counting the 1900 leap day Excel believes in.</summary>
    private static readonly DateOnly Epoch = new(1899, 12, 30);

    /// <summary>A column width in characters, from the longest of its first rows.</summary>
    private static int Width(TableData data, Column column)
    {
        int width = column.Header.Length + 3; // room for the filter button
        for (int r = 0; r < Math.Min(data.RowCount, 200); r++)
        {
            var value = column.Cell(r);
            int length = value switch
            {
                DateValue => 10,
                DateTimeValue => 16,
                UncertainValue u when !column.Margin => ValueText.FormatNumber(u.Center.Value).Length,
                UncertainValue u => ValueText.FormatNumber(u.Error).Length,
                NumberValue n => ValueText.FormatNumber(n.Value).Length + (n.Unit is null ? 0 : n.Unit.Name.Length + 1),
                MissingValue => 0,
                _ => ValueText.ToText(value).Length,
            };
            width = Math.Max(width, length + 2);
        }

        return Math.Clamp(width, 6, 60);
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

    /// <summary>A sheet name Excel accepts: at most 31 characters, none of []:*?/\.</summary>
    private static string SheetName(string name)
    {
        var sb = new StringBuilder();
        foreach (char c in name)
        {
            sb.Append(c is '[' or ']' or ':' or '*' or '?' or '/' or '\\' ? '_' : c);
        }

        string result = sb.ToString().Trim('\'').Trim();
        if (result.Length > 31)
        {
            result = result[..31];
        }

        return result.Length == 0 ? "Sheet1" : result;
    }

    /// <summary>Text for XML, without the control characters XML cannot hold.</summary>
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
        entry.LastWriteTime = new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero); // the same table gives the same bytes
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(content);
    }

    /// <summary>The cell formats: 0 is plain, 1 the bold header; the rest are added per number format.</summary>
    private sealed class Styles
    {
        private readonly List<string> _formats = [];

        public int For(string? format)
        {
            if (format is null)
            {
                return 0;
            }

            int index = _formats.IndexOf(format);
            if (index < 0)
            {
                _formats.Add(format);
                index = _formats.Count - 1;
            }

            return index + 2;
        }

        public string Xml()
        {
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

            sb.Append("<fonts count=\"2\"><font><sz val=\"11\"/><name val=\"Calibri\"/></font><font><b/><sz val=\"11\"/><name val=\"Calibri\"/></font></fonts>");
            sb.Append("<fills count=\"2\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill></fills>");
            sb.Append("<borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders>");
            sb.Append("<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>");
            sb.Append(CultureInfo.InvariantCulture, $"<cellXfs count=\"{_formats.Count + 2}\">");
            sb.Append("<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/>");
            sb.Append("<xf numFmtId=\"0\" fontId=\"1\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\"/>");
            for (int i = 0; i < _formats.Count; i++)
            {
                sb.Append(CultureInfo.InvariantCulture, $"<xf numFmtId=\"{164 + i}\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/>");
            }

            sb.Append("</cellXfs>");
            sb.Append("<cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles>");
            sb.Append("</styleSheet>");
            return sb.ToString();
        }
    }

    private static string Workbook(string sheet, int columns, int rows)
    {
        string name = Escape(sheet.Replace("'", "''", StringComparison.Ordinal));
        var sb = new StringBuilder();
        sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n");
        sb.Append("<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">");
        sb.Append("<sheets><sheet name=\"").Append(Escape(sheet)).Append("\" sheetId=\"1\" r:id=\"rId1\"/></sheets>");
        if (columns > 0)
        {
            string last = Reference(columns - 1, rows + 1);
            int split = last.IndexOfAny("0123456789".ToCharArray());
            sb.Append("<definedNames><definedName name=\"_xlnm._FilterDatabase\" localSheetId=\"0\" hidden=\"1\">'")
                .Append(name).Append("'!$A$1:$").Append(last[..split]).Append('$').Append(last[split..]).Append("</definedName></definedNames>");
        }

        sb.Append("</workbook>");
        return sb.ToString();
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
