using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Sinew.Syntax;
using Sinew.Types;

namespace Sinew.Engine.Tables;

/// <summary>Choices a CSV reader would otherwise detect: <c>with { sep: ";", decimal: ",", header: false, encoding: "windows-1250" }</c>.</summary>
public sealed record CsvOptions(char? Separator = null, bool? DecimalComma = null, bool? Header = null, Encoding? Encoding = null);

/// <summary>A declared column type from <c>as { amount: dec(2) }</c>.</summary>
public sealed record DeclaredColumn(string Name, SinewType Type, TextSpan Span);

/// <summary>
/// A CSV file (or stdin text). The first time its schema is needed it detects the encoding, the
/// delimiter, the decimal separator and the header row, infers column types, and prints what it
/// decided. Cells are converted to values only for the columns a plan reads.
/// </summary>
public sealed class CsvSource
{
    private static readonly char[] Delimiters = [',', ';', '\t', '|'];
    private static int _providerRegistered;

    private readonly byte[]? _bytes;
    private readonly string? _text;
    private readonly CsvOptions _options;
    private readonly IReadOnlyList<DeclaredColumn> _declared;
    private readonly TextSpan _span;
    private readonly TextWriter _notes;
    private readonly Dictionary<string, Value[]> _converted = new(StringComparer.Ordinal);

    private Schema? _schema;
    private string?[][] _cells = [];
    private int[] _lines = [];
    private bool _decimalComma;

    private CsvSource(string name, byte[]? bytes, string? text, CsvOptions options, IReadOnlyList<DeclaredColumn> declared, TextSpan span, TextWriter notes)
    {
        Name = name;
        _bytes = bytes;
        _text = text;
        _options = options;
        _declared = declared;
        _span = span;
        _notes = notes;
    }

    /// <summary>The file name shown in previews and messages.</summary>
    public string Name { get; }

    public Schema Schema
    {
        get
        {
            if (_schema is null)
            {
                Load();
            }

            return _schema!;
        }
    }

    public static CsvSource FromFile(string fullPath, string name, CsvOptions options, IReadOnlyList<DeclaredColumn> declared, TextSpan span, TextWriter notes)
        => new(name, File.ReadAllBytes(fullPath), null, options, declared, span, notes);

    /// <summary>When the file was read, for provenance.</summary>
    public DateTime ReadAt { get; set; }

    /// <summary>The SHA-256 of the file's bytes, in lowercase hex, for provenance.</summary>
    public string Sha256 => _sha256 ??= System.Convert.ToHexString(
        System.Security.Cryptography.SHA256.HashData(_bytes ?? Encoding.UTF8.GetBytes(_text ?? ""))).ToLowerInvariant();

    private string? _sha256;

    /// <summary>The line in the file where each row starts, so why can point at rows.</summary>
    public IReadOnlyList<int> Lines
    {
        get
        {
            _ = Schema;
            return _lines;
        }
    }

    /// <summary>
    /// The column names of a CSV file, read from its first lines only, for the type checker. Null when
    /// the file cannot be read or understood; the run then reports the problem.
    /// </summary>
    public static IReadOnlyList<string>? ReadHeader(string fullPath, CsvOptions options)
    {
        try
        {
            using var stream = File.OpenRead(fullPath);
            var buffer = new byte[64 * 1024];
            int length = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            if (length == buffer.Length)
            {
                // cut after the 20th line, or the last whole line, so no record is cut in half
                int lines = 0;
                int cut = -1;
                for (int i = 0; i < length && lines < 20; i++)
                {
                    if (buffer[i] == (byte)'\n')
                    {
                        lines++;
                        cut = i + 1;
                    }
                }

                if (cut <= 0)
                {
                    return null;
                }

                length = cut;
            }

            var source = new CsvSource(Path.GetFileName(fullPath), buffer[..length], null, options, [], default, TextWriter.Null);
            return [.. source.Schema.Names];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SinewException or DecoderFallbackException)
        {
            return null;
        }
    }

    public static CsvSource FromText(string text, string name, CsvOptions options, IReadOnlyList<DeclaredColumn> declared, TextSpan span, TextWriter notes)
        => new(name, null, text, options, declared, span, notes);

    public static Encoding EncodingByName(string name)
    {
        RegisterCodePages();
        return Encoding.GetEncoding(name);
    }

    /// <summary>Reads the given columns (all when null), keeping only rows that pass every filter.</summary>
    public TableData Read(TableEngine engine, IReadOnlyList<string>? columns, IReadOnlyList<BExpr> filters)
    {
        var schema = Schema;
        var wanted = columns ?? [.. schema.Names];
        var needed = new HashSet<string>(wanted, StringComparer.Ordinal);
        foreach (var filter in filters)
        {
            Binder.CollectColumns(filter, needed);
        }

        var order = schema.Names.Where(needed.Contains).ToList();
        var sources = ImmutableArray.Create(Name);
        var data = TableData.FromColumns(order, [.. order.Select(Convert)], sources, [.. order.Select(c => (ColumnType?)schema[c].Type)], _lines.Length);
        foreach (var filter in filters)
        {
            data = engine.Filter(data, filter);
        }

        if (order.SequenceEqual(wanted))
        {
            return data;
        }

        return TableData.FromColumns([.. wanted], [.. wanted.Select(data.Column)], sources, [.. wanted.Select(c => (ColumnType?)schema[c].Type)], data.RowCount);
    }

    private void Load()
    {
        var (text, encodingName) = Decode();
        char delimiter = _options.Separator ?? DetectDelimiter(text);
        var (records, lines) = Parse(text, delimiter);

        bool header = _options.Header ?? LooksLikeHeader(records);
        string[] names;
        if (header && records.Count > 0)
        {
            names = [.. records[0].Select((n, i) => string.IsNullOrWhiteSpace(n) ? $"column_{i + 1}" : n.Trim())];
            records.RemoveAt(0);
            lines.RemoveAt(0);
        }
        else
        {
            int width = records.Count == 0 ? 0 : records.Max(r => r.Count);
            names = [.. Enumerable.Range(1, width).Select(i => $"column_{i}")];
        }

        var duplicate = names.GroupBy(n => n, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null)
        {
            throw Error($"{Name} has two columns named '{duplicate.Key}'");
        }

        _cells = new string?[names.Length][];
        for (int c = 0; c < names.Length; c++)
        {
            _cells[c] = new string?[records.Count];
        }

        for (int r = 0; r < records.Count; r++)
        {
            var record = records[r];
            if (record.Count > names.Length)
            {
                throw Error($"{Name} line {lines[r]} has {record.Count} fields, but the header has {names.Length}",
                    "check for an unquoted delimiter in a value");
            }

            for (int c = 0; c < names.Length; c++)
            {
                string? cell = c < record.Count ? record[c] : null;
                _cells[c][r] = string.IsNullOrWhiteSpace(cell) ? null : cell;
            }
        }

        _lines = [.. lines];
        _decimalComma = _options.DecimalComma ?? DetectDecimalComma();

        foreach (var declared in _declared)
        {
            if (!names.Contains(declared.Name))
            {
                string? hint = Suggestions.DidYouMean(declared.Name, names);
                throw new SinewException(ErrorKind.Type, $"{Name} has no column '{declared.Name}'", declared.Span,
                    hint ?? "columns: " + string.Join(", ", names));
            }
        }

        var infos = new List<ColumnInfo>();
        for (int c = 0; c < names.Length; c++)
        {
            var declared = _declared.FirstOrDefault(d => d.Name == names[c]);
            var type = declared is not null
                ? ColumnType.FromSinewType(declared.Type) ?? throw new SinewException(ErrorKind.Type, $"a column cannot be {declared.Type.Name}", declared.Span)
                : Infer(_cells[c]);
            infos.Add(new ColumnInfo(names[c], type, _cells[c].Any(v => v is null)));
        }

        _schema = new Schema(infos);

        string delimiterName = delimiter switch
        {
            '\t' => "tab",
            _ => $"'{delimiter}'",
        };
        _notes.WriteLine(
            $"note: {Name}: {Schema.Plural(_lines.Length, "row")}, {Schema.Plural(names.Length, "column")}; " +
            $"delimiter {delimiterName}, decimal {(_decimalComma ? "comma" : "point")}, {encodingName}, " +
            (header ? "header row" : "no header row"));
    }

    private Value[] Convert(string name)
    {
        if (_converted.TryGetValue(name, out var done))
        {
            return done;
        }

        int c = _schema!.IndexOf(name);
        var type = _schema.Columns[c].Type;
        var cells = _cells[c];
        var values = new Value[cells.Length];
        var declared = _declared.FirstOrDefault(d => d.Name == name);
        for (int r = 0; r < cells.Length; r++)
        {
            if (cells[r] is not { } cell)
            {
                if (declared is { Type: not OptionalType })
                {
                    throw new SinewException(
                        ErrorKind.Runtime,
                        $"{Name} line {_lines[r]}: column '{name}' is blank, but it is declared {declared.Type.Name}, which is never missing",
                        declared.Span,
                        $"declare it as {declared.Type.Name}? to allow missing values");
                }

                values[r] = MissingValue.Instance;
                continue;
            }

            values[r] = TryConvert(cell.Trim(), type, declared?.Type is IntType or OptionalType { Inner: IntType } or QuantityType { Number: IntType } or OptionalType { Inner: QuantityType { Number: IntType } }) ?? throw new SinewException(
                ErrorKind.Runtime,
                $"{Name} line {_lines[r]}: '{cell.Trim()}' in column '{name}' is not {Article(declared?.Type.Name ?? type.Name)}",
                declared?.Span ?? _span,
                declared is null ? null : "fix the file, or declare the column as text");
        }

        _converted[name] = values;
        return values;
    }

    private static string Article(string type) => type.StartsWith("int", StringComparison.Ordinal) ? "an " + type : "a " + type;

    private Value? TryConvert(string cell, ColumnType type, bool wholeOnly)
    {
        switch (type.Kind)
        {
            case ColumnKind.Number:
                if (!TryParseNumber(cell, _decimalComma, out decimal d))
                {
                    return null;
                }

                if (wholeOnly && d != decimal.Truncate(d))
                {
                    return null;
                }

                return new NumberValue(type.Decimal?.Apply(d) ?? d, type.Unit);
            case ColumnKind.Float:
                string normalized = _decimalComma ? cell.Replace(',', '.') : cell;
                return double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out double f) ? new FloatValue(f) : null;
            case ColumnKind.Bool:
                return cell.ToLowerInvariant() switch
                {
                    "true" => BoolValue.True,
                    "false" => BoolValue.False,
                    _ => null,
                };
            case ColumnKind.Date:
                return TryParseDate(cell, out var date) ? new DateValue(date) : null;
            case ColumnKind.DateTime:
                return TryParseDateTime(cell, out var dateTime) ? new DateTimeValue(dateTime) : null;
            case ColumnKind.Duration:
                return Durations.TryParse(cell, out var duration) ? new DurationValue(duration) : null;
            default:
                return new TextValue(cell);
        }
    }

    private ColumnType Infer(string?[] cells)
    {
        var present = cells.Where(c => c is not null).Select(c => c!.Trim()).ToList();
        if (present.Count == 0)
        {
            return ColumnType.Text;
        }

        if (present.All(c => c.Equals("true", StringComparison.OrdinalIgnoreCase) || c.Equals("false", StringComparison.OrdinalIgnoreCase)))
        {
            return ColumnType.Bool;
        }

        if (present.All(c => TryParseNumber(c, _decimalComma, out _)))
        {
            return ColumnType.Number;
        }

        if (present.All(c => TryParseDate(c, out _)))
        {
            return ColumnType.Date;
        }

        if (present.All(c => TryParseDateTime(c, out _)))
        {
            return ColumnType.DateTime;
        }

        return ColumnType.Text;
    }

    /// <summary>
    /// A plain decimal number: an optional sign, digits, and an optional fraction. Numbers with a leading
    /// zero, such as 007, stay text because they are usually codes.
    /// </summary>
    public static bool TryParseNumber(string text, bool decimalComma, out decimal value)
    {
        value = 0;
        char separator = decimalComma ? ',' : '.';
        int i = 0;
        if (text.Length > 0 && text[0] is '-' or '+')
        {
            i = 1;
        }

        int digitsStart = i;
        while (i < text.Length && char.IsAsciiDigit(text[i]))
        {
            i++;
        }

        int integerDigits = i - digitsStart;
        if (integerDigits == 0 || (integerDigits > 1 && text[digitsStart] == '0'))
        {
            return false;
        }

        if (i < text.Length)
        {
            if (text[i] != separator || i == text.Length - 1)
            {
                return false;
            }

            i++;
            while (i < text.Length && char.IsAsciiDigit(text[i]))
            {
                i++;
            }

            if (i != text.Length)
            {
                return false;
            }
        }

        string normalized = decimalComma ? text.Replace(',', '.') : text;
        return decimal.TryParse(normalized, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value);
    }

    public static bool TryParseDate(string text, out DateOnly date)
        => DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    public static bool TryParseDateTime(string text, out DateTime dateTime)
        => DateTime.TryParseExact(
            text,
            ["yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm:ss"],
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out dateTime);

    private (string Text, string EncodingName) Decode()
    {
        if (_text is not null)
        {
            return (_text, "text from stdin");
        }

        var bytes = _bytes!;
        if (_options.Encoding is { } chosen)
        {
            return (chosen.GetString(bytes), chosen.WebName);
        }

        if (bytes is [0xEF, 0xBB, 0xBF, ..])
        {
            return (Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3), "UTF-8 with BOM");
        }

        if (bytes is [0xFF, 0xFE, ..])
        {
            return (Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2), "UTF-16");
        }

        if (bytes is [0xFE, 0xFF, ..])
        {
            return (Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2), "UTF-16");
        }

        try
        {
            return (new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes), "UTF-8");
        }
        catch (DecoderFallbackException)
        {
            return (EncodingByName("windows-1250").GetString(bytes), "Windows-1250");
        }
    }

    private static void RegisterCodePages()
    {
        if (Interlocked.Exchange(ref _providerRegistered, 1) == 0)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        }
    }

    /// <summary>The delimiter that splits the first lines into the same number of fields, most often.</summary>
    private static char DetectDelimiter(string text)
    {
        var sample = text.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0).Take(50).ToList();
        char best = ',';
        int bestScore = 0;
        foreach (char candidate in Delimiters)
        {
            var counts = sample.Select(line => CountOutsideQuotes(line, candidate)).ToList();
            if (counts.Count == 0 || counts[0] == 0)
            {
                continue;
            }

            int consistent = counts.Count(c => c == counts[0]);
            int score = consistent * 1000 + counts[0];
            if (score > bestScore)
            {
                best = candidate;
                bestScore = score;
            }
        }

        return best;
    }

    private static int CountOutsideQuotes(string line, char delimiter)
    {
        int count = 0;
        bool quoted = false;
        foreach (char c in line)
        {
            if (c == '"')
            {
                quoted = !quoted;
            }
            else if (c == delimiter && !quoted)
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>Splits text into records, with quoted fields ("a, b" and "say ""hi""") and their starting line numbers.</summary>
    private static (List<List<string>> Records, List<int> Lines) Parse(string text, char delimiter)
    {
        var records = new List<List<string>>();
        var lines = new List<int>();
        var field = new StringBuilder();
        var record = new List<string>();
        bool quoted = false;
        bool fieldStarted = false;
        int line = 1;
        int recordLine = 1;

        void EndField()
        {
            record.Add(field.ToString());
            field.Clear();
            fieldStarted = false;
        }

        void EndRecord()
        {
            EndField();
            if (!(record.Count == 1 && record[0].Trim().Length == 0))
            {
                records.Add(record);
                lines.Add(recordLine);
            }

            record = [];
        }

        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (quoted)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"')
                    {
                        field.Append('"');
                        i++;
                    }
                    else
                    {
                        quoted = false;
                    }
                }
                else
                {
                    if (c == '\n')
                    {
                        line++;
                    }

                    field.Append(c);
                }

                continue;
            }

            if (c == '"' && !fieldStarted)
            {
                quoted = true;
                fieldStarted = true;
            }
            else if (c == delimiter)
            {
                EndField();
            }
            else if (c == '\n')
            {
                EndRecord();
                line++;
                recordLine = line;
            }
            else if (c != '\r')
            {
                if (!char.IsWhiteSpace(c))
                {
                    fieldStarted = true;
                }

                field.Append(c);
            }
        }

        if (field.Length > 0 || record.Count > 0)
        {
            EndRecord();
        }

        return (records, lines);
    }

    /// <summary>A first row whose cells are all filled, distinct and not numbers or dates is a header.</summary>
    private static bool LooksLikeHeader(List<List<string>> records)
    {
        if (records.Count == 0)
        {
            return false;
        }

        var first = records[0].Select(c => c.Trim()).ToList();
        return first.All(c => c.Length > 0) &&
               first.Distinct(StringComparer.Ordinal).Count() == first.Count &&
               !first.Any(c => TryParseNumber(c, false, out _) || TryParseNumber(c, true, out _) || TryParseDate(c, out _));
    }

    /// <summary>Decimal comma when numbers such as 12,5 appear and none such as 12.5 do.</summary>
    private bool DetectDecimalComma()
    {
        int commas = 0;
        int points = 0;
        foreach (var column in _cells)
        {
            foreach (var cell in column)
            {
                if (cell is null)
                {
                    continue;
                }

                string t = cell.Trim();
                if (t.Contains(',') && TryParseNumber(t, true, out _))
                {
                    commas++;
                }
                else if (t.Contains('.') && TryParseNumber(t, false, out _))
                {
                    points++;
                }
            }
        }

        return commas > 0 && points == 0;
    }

    private SinewException Error(string message, string? hint = null) => SinewException.Runtime(message, _span, hint);
}
