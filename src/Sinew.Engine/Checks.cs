using Sinew.Engine.Tables;
using Sinew.Syntax;

namespace Sinew.Engine;

/// <summary>
/// <c>expect</c> and <c>warn</c>. A check on columns (<c>expect sales.amount >= 0 zl</c>) runs once per row
/// of the table and reports the rows that break it; any other check is one condition.
/// </summary>
public static class Checks
{
    /// <summary>At most this many offending rows are printed.</summary>
    public const int ShownRows = 10;

    public static void Run(Interpreter interpreter, CheckStatement check, Environment env)
    {
        var failure = check.Condition is var condition && CheckedTable(interpreter, condition, env) is ({ } name, { } table)
            ? RunOnRows(interpreter, check, name, table, env)
            : RunOnce(interpreter, check, env);
        if (failure is null)
        {
            return;
        }

        if (check.IsWarning)
        {
            interpreter.Tables.Notes.WriteLine(DiagnosticFormatter.Format(failure, "warning"));
            return;
        }

        throw failure;
    }

    /// <summary>The one table whose columns the check reads as <c>t.column</c>, if any.</summary>
    private static (string? Name, TableValue? Table) CheckedTable(Interpreter interpreter, Expr condition, Environment env)
    {
        string? found = null;
        TableValue? table = null;
        foreach (var member in AstWalker.Descendants(condition).OfType<MemberExpr>())
        {
            string? name = member.Target switch
            {
                NameExpr n => n.Name,
                VariableExpr v => v.Name,
                _ => null,
            };
            if (name is null || !env.TryGet(name, out var value) || value is not TableValue t)
            {
                continue;
            }

            if (found is not null && found != name)
            {
                throw SinewException.Runtime(
                    $"this check reads columns of both {found} and {name}",
                    member.Span,
                    "a check runs over the rows of one table; join the tables first");
            }

            found = name;
            table = t;
        }

        return (found, table);
    }

    private static SinewException? RunOnce(Interpreter interpreter, CheckStatement check, Environment env)
    {
        var value = interpreter.Evaluate(check.Condition, env);
        if (value is BoolValue { Value: true })
        {
            return null;
        }

        if (value is not BoolValue and not MissingValue)
        {
            throw SinewException.Runtime(
                $"{Keyword(check)} needs a condition that is true or false, but this is a {value.TypeName}",
                check.Condition.Span);
        }

        string message = "this is false";
        if (check.Condition is BinaryExpr { Op: >= BinaryOp.Equal and <= BinaryOp.In } comparison)
        {
            var sides = new[] { comparison.Left, comparison.Right }
                .Where(side => side is not (NumberExpr or StringExpr or BoolExpr or DateExpr or DateTimeExpr))
                .Select(side => $"{side.Span.Text} is {ValueText.Repr(interpreter.Evaluate(side, env))}")
                .ToList();
            if (sides.Count > 0)
            {
                message += ": " + string.Join(", ", sides);
            }
        }
        else if (value is MissingValue)
        {
            message = "this is missing, not true";
        }

        return new SinewException(ErrorKind.Check, message, check.Condition.Span);
    }

    private static SinewException? RunOnRows(Interpreter interpreter, CheckStatement check, string name, TableValue table, Environment env)
    {
        // sales.amount >= 0 zl becomes amount >= 0 zl, evaluated for each row of sales
        var condition = AstWalker.Rewrite(check.Condition, e => e is MemberExpr { Target: NameExpr or VariableExpr } member &&
            (member.Target is NameExpr n ? n.Name : ((VariableExpr)member.Target).Name) == name
                ? new NameExpr(member.Span, member.Name)
                : null);
        var data = table.Data;
        var binder = new Binder(interpreter, env, data.Schema);
        var frame = Frame.All(data);
        var failing = new List<int>();
        string what;

        if (condition is IsUniqueExpr unique)
        {
            var values = Evaluator.EvaluateRows(interpreter, binder.Bind(unique.Value), frame);
            var counts = new Dictionary<Value, int>(KeyComparer.Instance);
            foreach (var v in values.Where(v => v is not MissingValue))
            {
                counts[v] = counts.GetValueOrDefault(v) + 1;
            }

            for (int row = 0; row < values.Length; row++)
            {
                if (values[row] is not MissingValue && counts[values[row]] > 1)
                {
                    failing.Add(row);
                }
            }

            what = "share a value with another row";
        }
        else
        {
            if (condition is NoMissingExpr noMissing)
            {
                condition = new IsMissingExpr(noMissing.Span, noMissing.Value, Negated: true);
                what = "have a missing value";
            }
            else
            {
                what = "break this";
            }

            var values = Evaluator.EvaluateRows(interpreter, binder.Bind(condition), frame);
            for (int row = 0; row < values.Length; row++)
            {
                switch (values[row])
                {
                    case BoolValue { Value: true }:
                        break;
                    case BoolValue or MissingValue:
                        failing.Add(row);
                        break;
                    default:
                        throw SinewException.Runtime(
                            $"{Keyword(check)} needs a condition that is true or false, but this is a {values[row].TypeName}",
                            check.Condition.Span);
                }
            }
        }

        if (failing.Count == 0)
        {
            return null;
        }

        var shown = data.Take([.. failing.Take(ShownRows)]);
        string details = interpreter.Preview(new TableValue(new DataNode(check.Span, shown), interpreter.Tables), name);
        if (failing.Count > ShownRows)
        {
            details += $"\n(the first {ShownRows} of {failing.Count} rows)";
        }

        string count = failing.Count == data.RowCount
            ? $"all {Schema.Plural(data.RowCount, "row")} of {name}"
            : $"{failing.Count} of {Schema.Plural(data.RowCount, "row")} of {name}";
        return new SinewException(ErrorKind.Check, $"{count} {what}", check.Condition.Span) { Details = details };
    }

    private static string Keyword(CheckStatement check) => check.IsWarning ? "warn" : "expect";

    /// <summary><c>x is unique</c> on a list: no value appears twice. Missing values are not compared.</summary>
    public static bool IsUnique(Value value, TextSpan span)
    {
        switch (value)
        {
            case ListValue list:
            {
                var seen = new HashSet<Value>(KeyComparer.Instance);
                return list.Items.Where(v => v is not MissingValue).All(seen.Add);
            }

            case TableValue table:
            {
                var data = table.Data;
                var seen = new HashSet<Value[]>(KeyComparer.Instance);
                var columns = Enumerable.Range(0, data.Schema.Count).Select(data.Column).ToList();
                for (int row = 0; row < data.RowCount; row++)
                {
                    if (!seen.Add([.. columns.Select(c => c[row])]))
                    {
                        return false;
                    }
                }

                return true;
            }

            default:
                throw SinewException.Runtime($"'is unique' needs a list or a column such as t.id, not a {value.TypeName}", span);
        }
    }

    /// <summary>The first and last day of <c>within last n days</c>, ending today.</summary>
    public static (DateOnly From, DateOnly To) Range(Interpreter interpreter, Value amount, WithinExpr within)
    {
        if (amount is not NumberValue { Unit: null, Value: var n } || n < 0 || n != decimal.Truncate(n) || n > 100_000)
        {
            throw SinewException.Runtime("within last needs a whole number, 0 or more", within.Amount.Span);
        }

        var today = DateOnly.FromDateTime(interpreter.Clock());
        int count = (int)n;
        var from = within.Period switch
        {
            "week" => today.AddDays(-7 * count),
            "month" => today.AddMonths(-count),
            "year" => today.AddYears(-count),
            _ => today.AddDays(-count),
        };
        return (from, today);
    }

    public static Value Within(Interpreter interpreter, Value value, Value amount, WithinExpr within)
        => InRange(value, Range(interpreter, amount, within), within.Value.Span);

    public static Value InRange(Value value, (DateOnly From, DateOnly To) range, TextSpan span) => value switch
    {
        MissingValue => BoolValue.False,
        DateValue d => BoolValue.Of(d.Value >= range.From && d.Value <= range.To),
        DateTimeValue dt => BoolValue.Of(DateOnly.FromDateTime(dt.Value) >= range.From && DateOnly.FromDateTime(dt.Value) <= range.To),
        _ => throw SinewException.Runtime($"within needs a date, not a {value.TypeName}", span),
    };
}
