using System.Globalization;
using System.Text;
using System.Text.Json;
using Sinew.Engine.Tables;
using Sinew.Syntax;

namespace Sinew.Engine.Formats;

/// <summary>
/// <c>read json</c> and <c>read ndjson</c>: an array of objects (or one object per line) becomes rows, their
/// keys become columns. Nested objects become record columns and arrays list columns; <c>unnest</c> flattens
/// them. Text that is an ISO date or datetime in every row becomes a date or datetime column.
/// </summary>
public static class JsonSource
{
    public sealed record Result(IReadOnlyList<string> Names, IReadOnlyList<Value[]> Columns, int Rows);

    /// <summary>Reads JSON (or NDJSON when <paramref name="lines"/> is true, or when the text holds one value per line).</summary>
    public static Result Read(string text, bool lines, string? path, string name, TextSpan span)
    {
        var rows = new List<Value>();
        if (!lines)
        {
            try
            {
                using var document = JsonDocument.Parse(text, Options);
                var root = Navigate(document.RootElement, path, name, span);
                if (root.ValueKind == JsonValueKind.Array)
                {
                    rows.AddRange(root.EnumerateArray().Select(Convert));
                }
                else
                {
                    rows.Add(Convert(root));
                }
            }
            catch (JsonException ex) when (LooksLikeLines(text))
            {
                _ = ex; // several values, one per line: NDJSON
                lines = true;
            }
            catch (JsonException ex)
            {
                throw Invalid(ex, name, span, lineOffset: 0);
            }
        }

        if (lines)
        {
            if (path is not null)
            {
                throw SinewException.Runtime("the path option works with one JSON document, not with one value per line", span);
            }

            int number = 0;
            foreach (string line in text.Split('\n'))
            {
                number++;
                if (line.Trim().Length == 0)
                {
                    continue;
                }

                try
                {
                    using var document = JsonDocument.Parse(line, Options);
                    rows.Add(Convert(document.RootElement));
                }
                catch (JsonException ex)
                {
                    throw Invalid(ex, name, span, lineOffset: number - 1);
                }
            }
        }

        return ToColumns(rows);
    }

    private static readonly JsonDocumentOptions Options = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    private static bool LooksLikeLines(string text)
    {
        var nonEmpty = text.Split('\n').Where(l => l.Trim().Length > 0).Take(3).ToList();
        if (nonEmpty.Count < 2)
        {
            return false;
        }

        foreach (string line in nonEmpty)
        {
            try
            {
                using var _ = JsonDocument.Parse(line, Options);
            }
            catch (JsonException)
            {
                return false;
            }
        }

        return true;
    }

    private static SinewException Invalid(JsonException ex, string name, TextSpan span, int lineOffset)
    {
        long line = (ex.LineNumber ?? 0) + 1 + lineOffset;
        return SinewException.Runtime($"{name} is not valid JSON (line {line.ToString(CultureInfo.InvariantCulture)})", span,
            "check the file in a JSON validator; for one value per line use read ndjson");
    }

    /// <summary><c>with { path: "data.items" }</c>: the part of the document that holds the rows.</summary>
    private static JsonElement Navigate(JsonElement root, string? path, string name, TextSpan span)
    {
        if (path is null)
        {
            return root;
        }

        var current = root;
        foreach (string part in path.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            if (current.ValueKind == JsonValueKind.Object && current.TryGetProperty(part, out var next))
            {
                current = next;
            }
            else if (current.ValueKind == JsonValueKind.Array && int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out int index) &&
                     index >= 1 && index <= current.GetArrayLength())
            {
                current = current[index - 1];
            }
            else
            {
                string keys = current.ValueKind == JsonValueKind.Object ? string.Join(", ", current.EnumerateObject().Select(p => p.Name)) : current.ValueKind.ToString().ToLowerInvariant();
                throw SinewException.Runtime($"{name} has nothing at '{part}' of the path \"{path}\"", span,
                    current.ValueKind == JsonValueKind.Object ? "keys there: " + keys : $"there is a {keys} there");
            }
        }

        return current;
    }

    /// <summary>A JSON value as a Sinew value. Numbers are exact decimals when they fit.</summary>
    public static Value Convert(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.String => new TextValue(element.GetString()!),
        JsonValueKind.Number => element.TryGetDecimal(out decimal d) ? new NumberValue(d) : new FloatValue(element.GetDouble()),
        JsonValueKind.True => BoolValue.True,
        JsonValueKind.False => BoolValue.False,
        JsonValueKind.Object => new RecordValue([.. element.EnumerateObject().Select(p => new KeyValuePair<string, Value>(p.Name, Convert(p.Value)))]),
        JsonValueKind.Array => new ListValue([.. element.EnumerateArray().Select(Convert)]),
        _ => MissingValue.Instance,
    };

    /// <summary>Rows as columns: objects give a column per key (in the order keys first appear); other values one column, value.</summary>
    public static Result ToColumns(IReadOnlyList<Value> rows)
    {
        bool objects = rows.Count > 0 && rows.All(r => r is RecordValue or MissingValue);
        var names = new List<string>();
        if (objects)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in rows.OfType<RecordValue>())
            {
                foreach (var field in row.Fields)
                {
                    if (seen.Add(field.Key))
                    {
                        names.Add(field.Key);
                    }
                }
            }
        }
        else
        {
            names.Add("value");
        }

        var columns = new List<Value[]>();
        foreach (string column in names)
        {
            var values = new Value[rows.Count];
            for (int r = 0; r < rows.Count; r++)
            {
                values[r] = !objects ? rows[r] : rows[r] is RecordValue record && record.TryGet(column, out var v) ? v : MissingValue.Instance;
            }

            columns.Add(Settle(values));
        }

        return new Result(names, columns, rows.Count);
    }

    /// <summary>
    /// One type per column: ISO dates and datetimes written as text become dates; a column whose values
    /// have different types (a number in one row, text in another) becomes text.
    /// </summary>
    private static Value[] Settle(Value[] values)
    {
        var present = values.Where(v => v is not MissingValue).ToList();
        if (present.Count == 0)
        {
            return values;
        }

        if (present.All(v => v is TextValue))
        {
            var texts = present.Cast<TextValue>().Select(t => t.Value).ToList();
            if (texts.All(t => CsvSource.TryParseDate(t, out _)))
            {
                return [.. values.Select(v => v is TextValue t && CsvSource.TryParseDate(t.Value, out var d) ? new DateValue(d) : v)];
            }

            if (texts.All(t => TryParseDateTime(t, out _)))
            {
                return [.. values.Select(v => v is TextValue t && TryParseDateTime(t.Value, out var dt) ? new DateTimeValue(dt) : v)];
            }

            return values;
        }

        if (present.All(v => v is NumberValue or FloatValue) && present.Any(v => v is FloatValue))
        {
            // a number too large for a decimal: keep the column as floats
            return [.. values.Select(v => v is NumberValue n ? new FloatValue((double)n.Value) : v)];
        }

        var kinds = present.Select(v => v.GetType()).Distinct().Count();
        return kinds == 1 ? values : [.. values.Select(v => v is MissingValue or TextValue ? v : new TextValue(ValueText.ToText(v)))];
    }

    /// <summary>ISO datetimes; one with a zone (Z or +01:00) is turned into UTC.</summary>
    public static bool TryParseDateTime(string text, out DateTime value)
    {
        if (CsvSource.TryParseDateTime(text, out value))
        {
            return true;
        }

        if (text.Length >= 16 && text[4] == '-' && text[7] == '-' && text[10] is 'T' or ' ' &&
            DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var offset))
        {
            value = offset.UtcDateTime;
            return true;
        }

        return false;
    }

    /// <summary>The text of a file, from UTF-8 (with or without a byte order mark).</summary>
    public static string Decode(byte[] bytes) => bytes is [0xEF, 0xBB, 0xBF, ..] ? Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3) : Encoding.UTF8.GetString(bytes);
}
