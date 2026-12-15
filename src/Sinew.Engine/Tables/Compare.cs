using System.Collections.Immutable;
using Sinew.Syntax;

namespace Sinew.Engine.Tables;

/// <summary>
/// <c>old | compare new by id</c>: the rows added, removed and changed between two tables, matched by key.
/// </summary>
/// <remarks>
/// The result has the key columns, <c>change</c> ("added", "removed" or "changed"), <c>changed</c> (the
/// names of the columns whose values differ, for a changed row), and for every other column its value in
/// the new table and, as <c>column_before</c>, in the old one. Only columns both tables have are compared.
/// Rows that are the same in both are left out.
/// Rows of the old table come first, in its order, then the added rows in the new table's order.
/// </remarks>
public static class Compare
{
    public const string Usage = "compare new_table by id";

    public static Value Run(VerbCall call)
    {
        call.RequireUngrouped();
        call.Allow(positional: true, assign: false, "by");
        var positional = call.Positional();
        if (positional.Count != 1)
        {
            throw call.Error("compare needs the table to compare with, as in old | compare new by id");
        }

        var otherValue = call.Constant(positional[0].Value);
        if (otherValue is not TableValue { IsGrouped: false } other)
        {
            throw call.Error($"compare needs a table, got a {otherValue.TypeName}", positional[0].Span);
        }

        var by = call.Named("by");
        if (by.Count == 0)
        {
            throw call.Error("compare needs the key columns that match rows, after by", hint: $"usage: {Usage}");
        }

        var oldSchema = call.Input.Schema;
        var newSchema = other.Schema;
        var keys = new List<string>();
        foreach (var argument in by)
        {
            string key = call.Binder().RequireColumn(argument.Value);
            if (!newSchema.Has(key))
            {
                throw call.Error($"the table to compare with has no column '{key}'", argument.Span,
                    $"its columns: {string.Join(", ", newSchema.Names)}");
            }

            keys.Add(key);
        }

        // value columns: the new table's order, then the ones only the old table has
        var valueColumns = newSchema.Names.Where(n => !keys.Contains(n))
            .Concat(oldSchema.Names.Where(n => !keys.Contains(n) && !newSchema.Has(n)))
            .ToList();
        foreach (string reserved in new[] { "change", "changed" }.Concat(valueColumns.Select(c => c + "_before")))
        {
            if (keys.Contains(reserved) || valueColumns.Contains(reserved))
            {
                throw call.Error($"compare adds a column named '{reserved}', and the tables already have one",
                    hint: "rename it first: t | rename other = " + reserved);
            }
        }

        var before = call.Input.Data;
        var after = other.Data;
        var oldIndex = Index(before, keys, "old", call);
        var newIndex = Index(after, keys, "new", call);

        var rows = new List<(string Change, int Old, int New, string? Changed)>();
        for (int r = 0; r < before.RowCount; r++)
        {
            var key = KeyOf(before, keys, r);
            if (!newIndex.TryGetValue(key, out int n))
            {
                rows.Add(("removed", r, -1, null));
                continue;
            }

            var differing = valueColumns.Where(c => !Same(before, after, c, r, n)).ToList();
            if (differing.Count > 0)
            {
                rows.Add(("changed", r, n, string.Join(", ", differing)));
            }
        }

        for (int r = 0; r < after.RowCount; r++)
        {
            if (!oldIndex.ContainsKey(KeyOf(after, keys, r)))
            {
                rows.Add(("added", -1, r, null));
            }
        }

        var names = new List<string>();
        var columns = new List<Value[]>();
        var types = new List<ColumnType?>();
        foreach (string key in keys)
        {
            names.Add(key);
            columns.Add([.. rows.Select(row => row.Old >= 0 ? before.Get(row.Old, key) : after.Get(row.New, key))]);
            types.Add(oldSchema[key].Type);
        }

        names.Add("change");
        columns.Add([.. rows.Select(row => (Value)new TextValue(row.Change))]);
        types.Add(ColumnType.Text);
        names.Add("changed");
        columns.Add([.. rows.Select(row => row.Changed is null ? MissingValue.Instance : (Value)new TextValue(row.Changed))]);
        types.Add(ColumnType.Text);

        foreach (string column in valueColumns)
        {
            var type = newSchema.Has(column) ? newSchema[column].Type : oldSchema[column].Type;
            names.Add(column);
            columns.Add([.. rows.Select(row => row.New >= 0 && newSchema.Has(column) ? after.Get(row.New, column) : MissingValue.Instance)]);
            types.Add(type);
            names.Add(column + "_before");
            columns.Add([.. rows.Select(row => row.Old >= 0 && oldSchema.Has(column) ? before.Get(row.Old, column) : MissingValue.Instance)]);
            types.Add(oldSchema.Has(column) ? oldSchema[column].Type : type);
        }

        var data = TableData.FromColumns(names, columns, [.. before.Sources.Concat(after.Sources).Distinct()], types, rows.Count);
        return call.Result(new DataNode(call.Span, data));
    }

    private static Dictionary<Value[], int> Index(TableData data, List<string> keys, string which, VerbCall call)
    {
        var index = new Dictionary<Value[], int>(KeyComparer.Instance);
        for (int r = 0; r < data.RowCount; r++)
        {
            var key = KeyOf(data, keys, r);
            if (!index.TryAdd(key, r))
            {
                throw call.Error(
                    $"compare matches rows by key, but {string.Join(", ", key.Select(ValueText.ToText))} is in the {which} table twice",
                    hint: "add key columns until each row has its own key: compare new by id, date");
            }
        }

        return index;
    }

    private static Value[] KeyOf(TableData data, List<string> keys, int row)
    {
        var key = new Value[keys.Count];
        for (int i = 0; i < keys.Count; i++)
        {
            key[i] = data.Get(row, keys[i]);
        }

        return key;
    }

    private static bool Same(TableData before, TableData after, string column, int oldRow, int newRow)
    {
        if (!before.Schema.Has(column) || !after.Schema.Has(column))
        {
            return true; // a column only one table has is shown, not compared
        }

        var a = before.Get(oldRow, column);
        var b = after.Get(newRow, column);
        if (a is MissingValue || b is MissingValue)
        {
            return a is MissingValue && b is MissingValue;
        }

        return KeyComparer.Instance.Equals(a, b);
    }
}
