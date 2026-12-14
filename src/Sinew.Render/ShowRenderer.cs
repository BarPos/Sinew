using System.Text;
using Sinew.Engine;
using Sinew.Engine.Tables;

namespace Sinew.Render;

/// <summary>
/// Prints values as text. Scalars, lists and records appear in their source-like form; tables
/// as a paged text table with column types. <see cref="ShowRules"/> decides when a chart or a
/// sparkline is drawn instead.
/// </summary>
public static class ShowRenderer
{
    /// <summary>At most this many rows are shown; longer tables show their first <see cref="HeadRows"/>.</summary>
    public const int MaxRows = 20;

    public const int HeadRows = 10;

    private const int MaxCellWidth = 40;

    public static string Render(Value value) => Render(value, null);

    /// <param name="label">The name of what is shown, such as the variable a pipeline starts from.</param>
    public static string Render(Value value, string? label) => value switch
    {
        NothingValue => "",
        TableValue table => RenderTable(table, label),
        ExplainValue { Rows: { } rows } explain => RenderTable(rows, explain.RowsLabel),
        _ => ValueText.Repr(value),
    };

    /// <summary>What the REPL echoes after an expression, or null to print nothing.</summary>
    public static string? Echo(Value value) => value is NothingValue ? null : Render(value);

    public static string RenderTable(TableValue table, string? label)
    {
        var data = table.Data;
        var schema = data.Schema;
        var sb = new StringBuilder();

        var title = new List<string>();
        if (label is not null)
        {
            title.Add(label);
        }

        title.Add($"{Schema.Plural(data.RowCount, "row")} × {Schema.Plural(schema.Count, "column")}");
        if (table.IsGrouped)
        {
            title.Add("grouped by " + string.Join(", ", table.GroupKeys));
        }

        if (!data.Sources.IsDefaultOrEmpty)
        {
            title.Add("from " + string.Join(", ", data.Sources));
        }

        sb.AppendLine(string.Join(" · ", title));
        if (schema.Count == 0)
        {
            return sb.ToString().TrimEnd('\n', '\r');
        }

        int[] rows = data.RowCount <= MaxRows
            ? [.. Enumerable.Range(0, data.RowCount)]
            : [.. Enumerable.Range(0, HeadRows)];

        var cells = new string[schema.Count][];
        var rightAlign = new bool[schema.Count];
        var widths = new int[schema.Count];
        for (int c = 0; c < schema.Count; c++)
        {
            var info = schema.Columns[c];
            var column = data.Column(c);
            cells[c] = [.. rows.Select(r => Cell(column[r]))];
            rightAlign[c] = info.Type.Kind is ColumnKind.Number or ColumnKind.Float or ColumnKind.Uncertain;
            widths[c] = new[] { info.Name.Length, info.TypeLabel.Length }.Concat(cells[c].Select(s => s.Length)).Max();
        }

        string Line(Func<int, string> text)
        {
            var line = new StringBuilder();
            for (int c = 0; c < schema.Count; c++)
            {
                if (c > 0)
                {
                    line.Append("  ");
                }

                string t = text(c);
                line.Append(rightAlign[c] ? t.PadLeft(widths[c]) : t.PadRight(widths[c]));
            }

            return line.ToString().TrimEnd();
        }

        sb.AppendLine(Line(c => schema.Columns[c].Name));
        sb.AppendLine(Line(c => schema.Columns[c].TypeLabel));
        sb.AppendLine(Line(c => new string('-', widths[c])));
        for (int r = 0; r < rows.Length; r++)
        {
            sb.AppendLine(Line(c => cells[c][r]));
        }

        if (data.RowCount == 0)
        {
            sb.AppendLine("(no rows)");
        }
        else if (rows.Length < data.RowCount)
        {
            sb.AppendLine($"… {Schema.Plural(data.RowCount - rows.Length, "more row")}");
        }

        return sb.ToString().TrimEnd('\n', '\r');
    }

    private static string Cell(Value value)
    {
        string text = value switch
        {
            NumberValue n => ValueText.FormatNumber(n.Value), // the unit is in the type row
            DateValue d => d.Value.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            DateTimeValue dt => ValueText.Repr(dt)[1..].Replace('T', ' '),
            _ => ValueText.ToText(value),
        };
        text = text.Replace("\r", "", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal);
        return text.Length <= MaxCellWidth ? text : text[..(MaxCellWidth - 1)] + "…";
    }
}
