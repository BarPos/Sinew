using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml;
using Sinew.Syntax;

namespace Sinew.Engine.Tables;

/// <summary>
/// Reads one sheet of an .xlsx workbook with .NET's zip and XML classes (no Excel, no extra packages).
/// The first row of the range is the header. Numbers become exact decimals, cells formatted as dates become
/// dates (or datetimes when they carry a time), and formulas give their last calculated value.
/// </summary>
public static partial class XlsxSource
{
    private const string MainNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    /// <summary>A cell range such as B3:F40, as 0-based rows and columns, inclusive.</summary>
    public readonly record struct CellRange(int FirstRow, int FirstColumn, int LastRow, int LastColumn)
    {
        public override string ToString() => $"{ColumnName(FirstColumn)}{FirstRow + 1}:{ColumnName(LastColumn)}{LastRow + 1}";
    }

    public sealed record Sheet(string Name, IReadOnlyList<string> Names, IReadOnlyList<Value[]> Columns, CellRange Range, SourceInfo Info);

    public static Sheet Read(string fullPath, string displayName, string? sheetName, string? range, DateTime readAt, TextSpan span)
    {
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(fullPath);
        }
        catch (IOException ex)
        {
            throw SinewException.Runtime($"cannot read {displayName}: {ex.Message}", span, "close the file in Excel if it is open there");
        }

        ZipArchive zip;
        try
        {
            zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        }
        catch (InvalidDataException)
        {
            throw SinewException.Runtime($"{displayName} is not an .xlsx workbook", span, "older .xls files must be saved as .xlsx first");
        }

        using (zip)
        {
            var sheets = Sheets(zip, displayName, span);
            var (name, path) = sheetName is null
                ? sheets[0]
                : sheets.FirstOrDefault(s => s.Name == sheetName) is { Name: not null } found
                    ? found
                    : sheets.FirstOrDefault(s => string.Equals(s.Name, sheetName, StringComparison.OrdinalIgnoreCase)) is { Name: not null } loose
                        ? loose
                        : throw SinewException.Runtime(
                            $"{displayName} has no sheet '{sheetName}'",
                            span,
                            Suggestions.DidYouMean(sheetName, sheets.Select(s => s.Name)) ?? "sheets: " + string.Join(", ", sheets.Select(s => s.Name)));

            var strings = SharedStrings(zip);
            var dateStyles = DateStyles(zip);
            var cells = Cells(zip, path, strings, dateStyles, displayName, span);
            var requested = range is null ? (CellRange?)null : ParseRange(range, span);
            var area = requested ?? UsedArea(cells);
            if (area is not { } r)
            {
                throw SinewException.Runtime($"sheet '{name}' of {displayName} is empty", span);
            }

            var names = new List<string>();
            var columns = new List<Value[]>();
            int rowCount = r.LastRow - r.FirstRow; // without the header
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int c = r.FirstColumn; c <= r.LastColumn; c++)
            {
                string header = cells.TryGetValue((r.FirstRow, c), out var h) && h is not MissingValue ? ValueText.ToText(h).Trim() : "";
                if (header.Length == 0)
                {
                    header = ColumnName(c);
                }

                string unique = header;
                for (int n = 2; !seen.Add(unique); n++)
                {
                    unique = $"{header}_{n}";
                }

                var values = new Value[rowCount];
                for (int row = 0; row < rowCount; row++)
                {
                    values[row] = cells.TryGetValue((r.FirstRow + 1 + row, c), out var v) ? v : MissingValue.Instance;
                }

                names.Add(unique);
                columns.Add(Uniform(values));
            }

            string label = $"{displayName} [{name}]";
            return new Sheet(name, names, columns, r, new SourceInfo(label, SourceInfo.Hash(bytes), readAt, rowCount));
        }
    }

    /// <summary>A column with numbers and dates mixed keeps the numbers; whole-day datetimes become dates.</summary>
    private static Value[] Uniform(Value[] values)
    {
        var present = values.Where(v => v is not MissingValue).ToList();
        if (present.Count > 0 && present.All(v => v is DateTimeValue or DateValue) && present.Any(v => v is DateValue))
        {
            if (present.OfType<DateTimeValue>().All(d => d.Value.TimeOfDay == TimeSpan.Zero))
            {
                return [.. values.Select(v => v is DateTimeValue d ? new DateValue(DateOnly.FromDateTime(d.Value)) : v)];
            }

            return [.. values.Select(v => v is DateValue d ? new DateTimeValue(d.Value.ToDateTime(TimeOnly.MinValue)) : v)];
        }

        if (present.Select(v => v.GetType()).Distinct().Count() > 1)
        {
            // mixed kinds (a number among text, say): keep everything as text, as a spreadsheet shows it
            return [.. values.Select(v => v is MissingValue ? v : new TextValue(ValueText.ToText(v)))];
        }

        return values;
    }

    private static List<(string Name, string Path)> Sheets(ZipArchive zip, string displayName, TextSpan span)
    {
        var workbook = Load(zip, "xl/workbook.xml") ?? throw SinewException.Runtime($"{displayName} has no workbook part; is it really an .xlsx file?", span);
        var rels = Load(zip, "xl/_rels/workbook.xml.rels");
        var targets = new Dictionary<string, string>(StringComparer.Ordinal);
        if (rels is not null)
        {
            foreach (XmlElement rel in rels.GetElementsByTagName("Relationship"))
            {
                string target = rel.GetAttribute("Target");
                target = target.StartsWith('/') ? target.TrimStart('/') : "xl/" + target;
                targets[rel.GetAttribute("Id")] = target;
            }
        }

        var sheets = new List<(string, string)>();
        foreach (XmlElement sheet in workbook.GetElementsByTagName("sheet", MainNs))
        {
            string id = sheet.GetAttribute("id", RelNs);
            string path = targets.TryGetValue(id, out var t) ? t : $"xl/worksheets/sheet{sheets.Count + 1}.xml";
            sheets.Add((sheet.GetAttribute("name"), path));
        }

        return sheets.Count > 0 ? sheets : throw SinewException.Runtime($"{displayName} has no sheets", span);
    }

    private static List<string> SharedStrings(ZipArchive zip)
    {
        var list = new List<string>();
        if (Load(zip, "xl/sharedStrings.xml") is not { } doc)
        {
            return list;
        }

        foreach (XmlElement si in doc.GetElementsByTagName("si", MainNs))
        {
            list.Add(InlineText(si));
        }

        return list;
    }

    /// <summary>Text of an &lt;si&gt; or &lt;is&gt;: its &lt;t&gt; runs, without phonetic hints.</summary>
    private static string InlineText(XmlElement element)
    {
        var text = new System.Text.StringBuilder();
        foreach (XmlElement t in element.GetElementsByTagName("t", MainNs))
        {
            if (t.ParentNode is XmlElement { LocalName: "rPh" })
            {
                continue;
            }

            text.Append(t.InnerText);
        }

        return text.ToString();
    }

    /// <summary>The cell styles (by index) whose number format shows a date or time.</summary>
    private static HashSet<int> DateStyles(ZipArchive zip)
    {
        var result = new HashSet<int>();
        if (Load(zip, "xl/styles.xml") is not { } doc)
        {
            return result;
        }

        var custom = new Dictionary<int, string>();
        foreach (XmlElement format in doc.GetElementsByTagName("numFmt", MainNs))
        {
            if (int.TryParse(format.GetAttribute("numFmtId"), CultureInfo.InvariantCulture, out int id))
            {
                custom[id] = format.GetAttribute("formatCode");
            }
        }

        if (doc.GetElementsByTagName("cellXfs", MainNs) is not [XmlElement cellXfs, ..])
        {
            return result;
        }

        int index = 0;
        foreach (XmlNode node in cellXfs.ChildNodes)
        {
            if (node is not XmlElement { LocalName: "xf" } xf)
            {
                continue;
            }

            if (int.TryParse(xf.GetAttribute("numFmtId"), CultureInfo.InvariantCulture, out int formatId) &&
                (formatId is (>= 14 and <= 22) or (>= 45 and <= 47) || (custom.TryGetValue(formatId, out var code) && IsDateFormat(code))))
            {
                result.Add(index);
            }

            index++;
        }

        return result;
    }

    /// <summary>A format is a date format when it has d, m, y, h or s outside quotes and brackets ([Red], [$-409]).</summary>
    public static bool IsDateFormat(string code)
    {
        string bare = QuotedOrBracketed().Replace(code, "");
        bare = bare.Split(';')[0];
        return bare.IndexOfAny(['d', 'D', 'm', 'M', 'y', 'Y', 'h', 'H', 's', 'S']) >= 0 && !bare.Contains("General", StringComparison.OrdinalIgnoreCase);
    }

    [GeneratedRegex("\"[^\"]*\"|\\[[^\\]]*\\]|\\\\.")]
    private static partial Regex QuotedOrBracketed();

    private static Dictionary<(int Row, int Column), Value> Cells(
        ZipArchive zip, string path, List<string> strings, HashSet<int> dateStyles, string displayName, TextSpan span)
    {
        var cells = new Dictionary<(int, int), Value>();
        var entry = zip.GetEntry(path) ?? throw SinewException.Runtime($"{displayName} is missing the sheet part {path}", span);
        using var stream = entry.Open();
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { IgnoreWhitespace = false, DtdProcessing = DtdProcessing.Prohibit });
        int row = -1, column = -1;
        while (reader.Read())
        {
            if (reader.NodeType != XmlNodeType.Element)
            {
                continue;
            }

            if (reader.LocalName == "row")
            {
                row = int.TryParse(reader.GetAttribute("r"), CultureInfo.InvariantCulture, out int r) ? r - 1 : row + 1;
                column = -1;
                continue;
            }

            if (reader.LocalName != "c")
            {
                continue;
            }

            string? reference = reader.GetAttribute("r");
            if (reference is not null && TryParseCell(reference, out int cellRow, out int cellColumn))
            {
                row = cellRow;
                column = cellColumn;
            }
            else
            {
                column++;
            }

            string type = reader.GetAttribute("t") ?? "n";
            bool isDate = int.TryParse(reader.GetAttribute("s"), CultureInfo.InvariantCulture, out int style) && dateStyles.Contains(style);
            string? raw = null, inline = null;
            if (!reader.IsEmptyElement)
            {
                using var cell = reader.ReadSubtree();
                while (cell.Read())
                {
                    if (cell.NodeType != XmlNodeType.Element)
                    {
                        continue;
                    }

                    if (cell.LocalName == "v")
                    {
                        raw = cell.ReadElementContentAsString();
                    }
                    else if (cell.LocalName == "t")
                    {
                        inline += cell.ReadElementContentAsString();
                    }
                }
            }

            var value = CellValue(type, raw, inline, isDate, strings);
            if (value is not MissingValue)
            {
                cells[(row, column)] = value;
            }
        }

        return cells;
    }

    private static Value CellValue(string type, string? raw, string? inline, bool isDate, List<string> strings)
    {
        switch (type)
        {
            case "s":
                return int.TryParse(raw, CultureInfo.InvariantCulture, out int index) && index >= 0 && index < strings.Count
                    ? Text(strings[index])
                    : MissingValue.Instance;
            case "inlineStr":
                return inline is null ? MissingValue.Instance : Text(inline);
            case "str":
                return raw is null ? MissingValue.Instance : Text(raw);
            case "b":
                return raw is null ? MissingValue.Instance : new BoolValue(raw == "1");
            case "e":
                return MissingValue.Instance; // #N/A, #DIV/0! and other errors read as missing
            case "d":
                return raw is not null && DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var iso)
                    ? iso.TimeOfDay == TimeSpan.Zero ? new DateValue(DateOnly.FromDateTime(iso)) : new DateTimeValue(iso)
                    : MissingValue.Instance;
        }

        if (raw is null || raw.Length == 0)
        {
            return MissingValue.Instance;
        }

        if (!decimal.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal number))
        {
            if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double big))
            {
                return Text(raw);
            }

            number = (decimal)big;
        }

        if (!isDate)
        {
            return new NumberValue(number);
        }

        // Excel counts days from 1899-12-30 (the 1900 leap-year bug is built into that start).
        var start = new DateTime(1899, 12, 30, 0, 0, 0, DateTimeKind.Unspecified);
        double days = (double)number;
        if (days is < 0 or > 2958465)
        {
            return new NumberValue(number);
        }

        var moment = start.AddTicks((long)Math.Round(days * TimeSpan.TicksPerDay / TimeSpan.TicksPerMillisecond) * TimeSpan.TicksPerMillisecond);
        return moment.TimeOfDay == TimeSpan.Zero ? new DateValue(DateOnly.FromDateTime(moment)) : new DateTimeValue(moment);
    }

    private static Value Text(string text) => text.Length == 0 ? MissingValue.Instance : new TextValue(text);

    private static CellRange? UsedArea(Dictionary<(int Row, int Column), Value> cells)
    {
        if (cells.Count == 0)
        {
            return null;
        }

        return new CellRange(cells.Keys.Min(k => k.Row), cells.Keys.Min(k => k.Column), cells.Keys.Max(k => k.Row), cells.Keys.Max(k => k.Column));
    }

    public static CellRange ParseRange(string text, TextSpan span)
    {
        var parts = text.Split(':');
        if (parts.Length == 2 && TryParseCell(parts[0].Trim(), out int r1, out int c1) && TryParseCell(parts[1].Trim(), out int r2, out int c2) && r2 >= r1 && c2 >= c1)
        {
            return new CellRange(r1, c1, r2, c2);
        }

        throw SinewException.Runtime($"'{text}' is not a cell range", span, "write the top-left and bottom-right cells, as in range \"B3:F40\"");
    }

    public static bool TryParseCell(string reference, out int row, out int column)
    {
        row = column = -1;
        int i = 0, col = 0;
        while (i < reference.Length && char.IsAsciiLetter(reference[i]))
        {
            col = (col * 26) + (char.ToUpperInvariant(reference[i]) - 'A' + 1);
            i++;
        }

        if (i == 0 || i == reference.Length || !int.TryParse(reference.AsSpan(i), NumberStyles.None, CultureInfo.InvariantCulture, out int r) || r < 1)
        {
            return false;
        }

        row = r - 1;
        column = col - 1;
        return true;
    }

    public static string ColumnName(int column)
    {
        string name = "";
        for (int c = column + 1; c > 0; c = (c - 1) / 26)
        {
            name = (char)('A' + ((c - 1) % 26)) + name;
        }

        return name;
    }

    private static XmlDocument? Load(ZipArchive zip, string path)
    {
        var entry = zip.GetEntry(path);
        if (entry is null)
        {
            return null;
        }

        var doc = new XmlDocument { XmlResolver = null };
        using var stream = entry.Open();
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
        doc.Load(reader);
        return doc;
    }
}
