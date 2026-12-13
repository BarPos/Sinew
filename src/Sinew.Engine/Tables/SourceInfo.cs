using System.Globalization;
using System.Security.Cryptography;
using Sinew.Engine.Charts;

namespace Sinew.Engine.Tables;

/// <summary>
/// Where a table's rows came from, for provenance: a file (with the SHA-256 of its bytes) or a database
/// query (with the SHA-256 of the rows it returned). Secrets never appear here: a database is named by
/// its name in sinew.toml or the secret's name, never by its connection string.
/// </summary>
public sealed record SourceInfo(string Name, string Sha256, DateTime ReadAt, int Rows, string? Detail = null)
{
    /// <summary><c>sales.csv  (sha256 3f9a…, read 2026-12-13 11:40, 3 812 rows)</c></summary>
    public string Describe(int? rows = null)
        => $"{Name}  (sha256 {Sha256[..12]}…, read {ReadAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}, {Schema.Plural(rows ?? Rows, "row")})";

    public static SourceInfo Of(CsvSource source, int? rows = null) => new(source.Name, source.Sha256, source.ReadAt, rows ?? source.Lines.Count);

    public static string Hash(byte[] bytes) => System.Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    public static string Hash(string text) => Hash(System.Text.Encoding.UTF8.GetBytes(text));

    /// <summary>The sources behind a value: a table, a column, a row, a chart or a report's contents.</summary>
    public static IReadOnlyList<SourceInfo> Collect(Value value)
    {
        var found = new List<SourceInfo>();
        var seen = new HashSet<(string, string)>();
        void Add(SourceInfo info)
        {
            if (seen.Add((info.Name, info.Sha256)))
            {
                found.Add(info);
            }
        }

        void Walk(Value v)
        {
            switch (v)
            {
                case TableValue table:
                    Plan(table.Plan);
                    break;
                case ListValue { Table: { } t }:
                    Walk(t);
                    break;
                case RecordValue { Origin: ({ } t, _) }:
                    Walk(t);
                    break;
                case ChartValue chart:
                    Walk(chart.Table);
                    break;
                case Reports.ReportValue report:
                    foreach (var item in report.AllItems())
                    {
                        if (item is Reports.ShowItem shown)
                        {
                            Walk(shown.Value);
                        }
                    }

                    break;
            }
        }

        void Plan(PlanNode node)
        {
            switch (node)
            {
                case ScanNode scan:
                    Add(Of(scan.Source));
                    return;
                case DataNode data:
                    if (data.Source is { } csv)
                    {
                        Add(Of(csv, data.Result?.RowCount));
                    }

                    foreach (var origin in data.Origins)
                    {
                        Add(origin);
                    }

                    return;
            }

            foreach (var input in node.Inputs)
            {
                Plan(input);
            }
        }

        Walk(value);
        return found;
    }
}
