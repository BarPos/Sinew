using System.Data.Common;
using System.Globalization;
using Sinew.Syntax;

namespace Sinew.Engine.Tables;

/// <summary>
/// <c>t | write sql db "visits"</c> and <c>t | write sql db "visits" upsert by id</c>: writes a table's rows to
/// a PostgreSQL or SQLite table, in one transaction. A table that does not exist yet is created from the
/// columns' types (with the upsert keys as its primary key). Append inserts every row; upsert updates the
/// rows whose key is already in the table and inserts the others.
/// </summary>
public static class SqlWriter
{
    public const string Usage = "write sql db \"visits\", or write sql db \"visits\" upsert by id";

    public static Value Run(VerbCall call)
    {
        call.RequireUngrouped();
        call.Allow(positional: true, assign: false, "mode", "by");
        var positional = call.Positional();
        if (positional.Count != 2)
        {
            throw call.Error("write sql needs a database and a table name");
        }

        string mode = call.Named("mode") is [var m] && call.Constant(m.Value) is TextValue { Value: var text } ? text : "append";
        var binder = call.Binder();
        var keys = call.Named("by").Select(a => binder.RequireColumn(a.Value)).ToList();
        if (mode == "upsert" && keys.Count == 0)
        {
            throw call.Error("upsert needs the key columns after by");
        }

        var interpreter = call.Interpreter;
        var (connectionText, label, connectionSpan) = interpreter.SqlConnectionText(positional[0].Value, call.Env);
        if (SqlSource.Scheme(connectionText) is { } scheme && interpreter.SqlProviders.ContainsKey(scheme))
        {
            throw call.Error(
                $"write sql works with PostgreSQL and SQLite; {scheme}: databases from plugins can only be read",
                positional[0].Span,
                "save the table to a file instead, such as: save \"out.csv\"");
        }

        var tableValue = call.Constant(positional[1].Value);
        if (tableValue is not TextValue { Value: var tableName })
        {
            throw call.Error($"the table name must be text, got a {tableValue.TypeName}", positional[1].Span);
        }

        string quotedTable = QuoteName(tableName, positional[1].Span);
        var connection = SqlSource.Parse(connectionText, interpreter.Tables.BaseDirectory, connectionSpan, interpreter.SqlProviders.Keys, write: true);
        if (label.Length == 0)
        {
            label = connection.Provider == SqlSource.Provider.Sqlite && !connectionText.Contains('=', StringComparison.Ordinal)
                ? Path.GetFileName(connectionText.StartsWith("sqlite:", StringComparison.OrdinalIgnoreCase) ? connectionText[7..] : connectionText)
                : "database";
        }

        var data = call.Input.Data;
        var columns = data.Schema.Columns;
        foreach (var column in columns)
        {
            if (SqlType(column.Type, connection.Provider) is null)
            {
                throw call.Error(
                    $"column '{column.Name}' holds {column.Type.Name} values, which a SQL table cannot store",
                    hint: $"turn it into text first: derive {column.Name} = text({column.Name})");
            }
        }

        using var db = SqlSource.Open(connection, connectionSpan);
        var existing = ExistingColumns(db, quotedTable);
        bool created = false;
        try
        {
            using var transaction = db.BeginTransaction();
            if (existing is null)
            {
                Execute(db, transaction, CreateStatement(quotedTable, columns, keys, connection.Provider));
                created = true;
            }
            else
            {
                var lower = existing.Select(c => c.ToLowerInvariant()).ToHashSet();
                foreach (var column in columns)
                {
                    if (!lower.Contains(column.Name.ToLowerInvariant()))
                    {
                        throw call.Error(
                            $"the table {tableName} has no column '{column.Name}'",
                            hint: $"its columns: {string.Join(", ", existing)}; pick the columns to write with select first");
                    }
                }
            }

            int updated = 0, inserted = 0;
            using var insert = Command(db, transaction,
                $"insert into {quotedTable} ({string.Join(", ", columns.Select(c => Quote(c.Name)))}) values ({string.Join(", ", columns.Select((_, i) => "@p" + i))})",
                columns.Count);
            DbCommand? update = null;
            var others = columns.Where(c => !keys.Contains(c.Name)).ToList();
            if (mode == "upsert" && !created)
            {
                string set = others.Count == 0
                    ? $"{Quote(keys[0])} = {Quote(keys[0])}"
                    : string.Join(", ", others.Select(c => $"{Quote(c.Name)} = @p{data.Schema.IndexOf(c.Name)}"));
                string where = string.Join(" and ", keys.Select(k => $"{Quote(k)} = @p{data.Schema.IndexOf(k)}"));
                update = Command(db, transaction, $"update {quotedTable} set {set} where {where}", columns.Count);
            }

            using (update)
            {
                var values = Enumerable.Range(0, columns.Count).Select(data.Column).ToList();
                for (int r = 0; r < data.RowCount; r++)
                {
                    foreach (string key in keys)
                    {
                        if (values[data.Schema.IndexOf(key)][r] is MissingValue)
                        {
                            throw call.Error($"row {r + 1} has no value in the key column '{key}'", hint: "drop such rows first: where " + key + " is not missing");
                        }
                    }

                    if (update is not null)
                    {
                        Fill(update, values, r, call);
                        if (update.ExecuteNonQuery() > 0)
                        {
                            updated++;
                            continue;
                        }
                    }

                    Fill(insert, values, r, call);
                    insert.ExecuteNonQuery();
                    inserted++;
                }
            }

            transaction.Commit();
            string what = mode == "upsert" ? $"{Schema.Plural(inserted, "new row")} and {updated} updated" : Schema.Plural(inserted, "row");
            interpreter.Tables.Notes.WriteLine($"note: wrote {what} to {tableName} in {label}{(created ? ", a new table" : "")}");
            return NothingValue.Instance;
        }
        catch (DbException ex)
        {
            throw call.Error($"the database refused the write, so nothing was written: {ex.Message}", hint: null);
        }
    }

    /// <summary>The table's column names, or null when it does not exist.</summary>
    private static List<string>? ExistingColumns(DbConnection db, string quotedTable)
    {
        try
        {
            using var command = db.CreateCommand();
            command.CommandText = $"select * from {quotedTable} where 1 = 0";
            using var reader = command.ExecuteReader();
            return [.. Enumerable.Range(0, reader.FieldCount).Select(reader.GetName)];
        }
        catch (DbException)
        {
            return null;
        }
    }

    private static string CreateStatement(string quotedTable, IReadOnlyList<ColumnInfo> columns, List<string> keys, SqlSource.Provider provider)
    {
        var parts = columns.Select(c => $"{Quote(c.Name)} {SqlType(c.Type, provider)}{(c.Nullable || keys.Contains(c.Name) ? "" : " not null")}").ToList();
        if (keys.Count > 0)
        {
            parts.Add($"primary key ({string.Join(", ", keys.Select(Quote))})");
        }

        return $"create table {quotedTable} ({string.Join(", ", parts)})";
    }

    /// <summary>The SQL type a new table's column gets, or null for values a SQL table cannot hold.</summary>
    private static string? SqlType(ColumnType type, SqlSource.Provider provider) => type.Kind switch
    {
        ColumnKind.Number => "numeric",
        ColumnKind.Float => provider == SqlSource.Provider.Sqlite ? "real" : "double precision",
        ColumnKind.Text => "text",
        ColumnKind.Bool => "boolean",
        ColumnKind.Date => "date",
        ColumnKind.DateTime => provider == SqlSource.Provider.Sqlite ? "datetime" : "timestamp",
        ColumnKind.Unknown => "text", // a column of only missing values
        _ => null,
    };

    private static void Execute(DbConnection db, DbTransaction transaction, string sql)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static DbCommand Command(DbConnection db, DbTransaction transaction, string sql, int parameters)
    {
        var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        for (int i = 0; i < parameters; i++)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = "@p" + i;
            command.Parameters.Add(parameter);
        }

        return command;
    }

    private static void Fill(DbCommand command, List<Value[]> values, int row, VerbCall call)
    {
        for (int c = 0; c < values.Count; c++)
        {
            command.Parameters[c].Value = values[c][row] switch
            {
                MissingValue => DBNull.Value,
                NumberValue n => n.Value,
                FloatValue f => f.Value,
                TextValue t => t.Value,
                BoolValue b => b.Value,
                DateValue d => d.Value,
                DateTimeValue d => d.Value,
                var other => throw call.Error($"a {other.TypeName} cannot be written to a SQL table"),
            };
        }
    }

    private static string Quote(string name) => "\"" + name.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

    /// <summary><c>visits</c> or <c>reports.visits</c>, quoted; other text is refused rather than spliced into SQL.</summary>
    private static string QuoteName(string name, TextSpan span)
    {
        var parts = name.Split('.');
        if (parts.Length > 2 || parts.Any(p => p.Length == 0 || !p.All(c => char.IsLetterOrDigit(c) || c == '_')))
        {
            throw SinewException.Runtime(
                $"'{name}' is not a table name",
                span,
                "a table name is letters, digits and _, with an optional schema: \"reports.visits\"");
        }

        return string.Join('.', parts.Select(Quote));
    }
}
