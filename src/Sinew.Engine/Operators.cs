using System.Collections.Immutable;
using Sinew.Syntax;
using Sinew.Types;

namespace Sinew.Engine;

/// <summary>Arithmetic, comparison and membership. Decimals never mix with floats without an explicit conversion.</summary>
public static class Operators
{
    public static Value Apply(BinaryExpr expr, Value a, Value b)
    {
        if (a is MissingValue || b is MissingValue)
        {
            // Arithmetic with a missing value is missing; a comparison with one is false, so where drops the row.
            bool both = a is MissingValue && b is MissingValue;
            return expr.Op switch
            {
                BinaryOp.Equal => BoolValue.Of(both),
                BinaryOp.NotEqual => BoolValue.Of(!both),
                BinaryOp.Less or BinaryOp.LessEqual or BinaryOp.Greater or BinaryOp.GreaterEqual or BinaryOp.In => BoolValue.False,
                _ => MissingValue.Instance,
            };
        }

        try
        {
            if (expr.Op == BinaryOp.PlusMinus)
            {
                return Uncertainty.Make(expr, a, b);
            }

            if ((a is UncertainValue || b is UncertainValue) && expr.Op is BinaryOp.Add or BinaryOp.Subtract or BinaryOp.Multiply or BinaryOp.Divide or BinaryOp.Modulo)
            {
                return Uncertainty.Arithmetic(expr, a, b);
            }

            if ((a is DurationValue || b is DurationValue || (a is DateTimeValue && b is DateTimeValue)) &&
                expr.Op is BinaryOp.Add or BinaryOp.Subtract or BinaryOp.Multiply or BinaryOp.Divide or BinaryOp.Modulo &&
                Durations.Apply(expr, a, b) is { } timed)
            {
                return timed;
            }

            return expr.Op switch
            {
                BinaryOp.Add => Add(expr, a, b),
                BinaryOp.Subtract or BinaryOp.Multiply or BinaryOp.Divide or BinaryOp.Modulo => Arithmetic(expr, a, b),
                BinaryOp.Equal => BoolValue.Of(StrictEquals(expr, a, b)),
                BinaryOp.NotEqual => BoolValue.Of(!StrictEquals(expr, a, b)),
                BinaryOp.Less => BoolValue.Of(Compare(expr, a, b) < 0),
                BinaryOp.LessEqual => BoolValue.Of(Compare(expr, a, b) <= 0),
                BinaryOp.Greater => BoolValue.Of(Compare(expr, a, b) > 0),
                BinaryOp.GreaterEqual => BoolValue.Of(Compare(expr, a, b) >= 0),
                BinaryOp.In => BoolValue.Of(Contains(expr, a, b)),
                _ => throw new InvalidOperationException($"operator {expr.Op} is handled elsewhere"),
            };
        }
        catch (OverflowException)
        {
            throw SinewException.Runtime("number overflow: the result is beyond about ±7.9 × 10^28", expr.Span);
        }
        catch (DivideByZeroException)
        {
            throw SinewException.Runtime("division by zero", expr.Right.Span);
        }
    }

    private static Value Add(BinaryExpr expr, Value a, Value b) => (a, b) switch
    {
        (Charts.ChartValue chart, Charts.LayerValue layer) => Charts.Charts.AddLayer(chart, layer),
        (Charts.ChartValue, Charts.SyntaxFunction mark) => throw SinewException.Runtime(
            $"{mark.Name} is a function; call it to make a layer", expr.Right.Span, $"write: + {mark.Name}()"),
        (Charts.LayerValue, _) => throw SinewException.Runtime("a layer is added to a chart, not the other way round", expr.Left.Span,
            "start from the chart: chart(t, x: …, y: …) + line()"),
        (Charts.ChartValue, _) => throw SinewException.Runtime($"cannot add a {b.TypeName} to a chart", expr.Right.Span,
            "add layers such as line(), bars() or points()"),
        (NumberValue x, NumberValue y) => AddQuantities(expr, x, y, subtract: false),
        (MixedMoneyValue, _) or (_, MixedMoneyValue) => AddMoney(expr, a, b, subtract: false),
        (FloatValue x, FloatValue y) => new FloatValue(x.Value + y.Value),
        (TextValue x, TextValue y) => new TextValue(x.Value + y.Value),
        (ListValue x, ListValue y) => new ListValue(x.Items.AddRange(y.Items)),
        (DateValue x, NumberValue days) => new DateValue(x.Value.AddDays(WholeDays(expr, days))),
        (NumberValue days, DateValue x) => new DateValue(x.Value.AddDays(WholeDays(expr, days))),
        (TextValue, _) or (_, TextValue) => throw SinewException.Runtime(
            $"cannot add {a.TypeName} and {b.TypeName}",
            expr.OperatorSpan,
            "to build text use interpolation: \"total: {x}\""),
        _ => throw Mismatch(expr, a, b, "add"),
    };

    private static int WholeDays(BinaryExpr expr, NumberValue days)
    {
        if (days.Unit is not null)
        {
            throw SinewException.Runtime($"dates move by a plain number of days, not by {days.Unit.Name}", expr.OperatorSpan);
        }

        if (days.Value != decimal.Truncate(days.Value) || Math.Abs(days.Value) > 3_000_000)
        {
            throw SinewException.Runtime("dates move by a whole number of days", expr.OperatorSpan);
        }

        return (int)days.Value;
    }

    private static Value Arithmetic(BinaryExpr expr, Value a, Value b)
    {
        switch (a, b)
        {
            case (DateValue x, NumberValue days) when expr.Op == BinaryOp.Subtract:
                return new DateValue(x.Value.AddDays(-WholeDays(expr, days)));
            case (DateValue x, DateValue y) when expr.Op == BinaryOp.Subtract:
                return new NumberValue(x.Value.DayNumber - y.Value.DayNumber);
            case (NumberValue x, NumberValue y) when expr.Op == BinaryOp.Subtract:
                return AddQuantities(expr, x, y, subtract: true);
            case (MixedMoneyValue, _) or (_, MixedMoneyValue) when expr.Op == BinaryOp.Subtract:
                return AddMoney(expr, a, b, subtract: true);
            case (NumberValue x, NumberValue y) when expr.Op is BinaryOp.Multiply or BinaryOp.Divide:
            {
                if (expr.Op == BinaryOp.Divide && y.Value == 0)
                {
                    throw new DivideByZeroException();
                }

                var (unit, scale) = Unit.Multiply(x.Unit, y.Unit, expr.Op == BinaryOp.Divide ? -1 : 1);
                decimal raw = expr.Op == BinaryOp.Multiply ? x.Value * y.Value : x.Value / y.Value;
                return new NumberValue(scale == Ratio.One ? raw : Unit.Normalize(scale.Apply(raw)), unit);
            }

            case (NumberValue x, NumberValue y):
            {
                // remainder: both sides in the same unit, like addition
                var (left, right, unit) = SameUnit(expr, x, y, "take the remainder of");
                return new NumberValue(left % right, unit);
            }
            case (FloatValue x, FloatValue y):
                if (expr.Op is BinaryOp.Divide or BinaryOp.Modulo && y.Value == 0)
                {
                    throw new DivideByZeroException();
                }

                return new FloatValue(expr.Op switch
                {
                    BinaryOp.Subtract => x.Value - y.Value,
                    BinaryOp.Multiply => x.Value * y.Value,
                    BinaryOp.Divide => x.Value / y.Value,
                    _ => x.Value % y.Value,
                });
            default:
                string verb = expr.Op switch
                {
                    BinaryOp.Subtract => "subtract",
                    BinaryOp.Multiply => "multiply",
                    BinaryOp.Divide => "divide",
                    _ => "take the remainder of",
                };
                throw Mismatch(expr, a, b, verb);
        }
    }

    private static SinewException Mismatch(BinaryExpr expr, Value a, Value b, string verb)
    {
        if (a is NumberValue && b is FloatValue || a is FloatValue && b is NumberValue)
        {
            return SinewException.Runtime(
                $"cannot mix float and number in one operation",
                expr.OperatorSpan,
                "convert one side explicitly: float(x) or decimal(x)");
        }

        return SinewException.Runtime($"cannot {verb} {a.TypeName} and {b.TypeName}", expr.OperatorSpan);
    }

    /// <summary>Two numbers in one unit: converted when they measure the same thing, an error when not.</summary>
    private static (decimal Left, decimal Right, Unit? Unit) SameUnit(BinaryExpr expr, NumberValue x, NumberValue y, string verb)
    {
        if (x.Unit == y.Unit)
        {
            return (x.Value, y.Value, x.Unit);
        }

        if (x.Unit is null || y.Unit is null)
        {
            var unit = (x.Unit ?? y.Unit)!;
            throw SinewException.Runtime(
                $"cannot {verb} {x.TypeName} and {y.TypeName}",
                expr.OperatorSpan,
                $"give the plain number a unit, as in 5 {unit.Name}");
        }

        if (!x.Unit.SameDimension(y.Unit))
        {
            throw UnitMismatch(expr, x.Unit, y.Unit, verb);
        }

        var target = Unit.Larger(x.Unit, y.Unit);
        return (x.Unit.ConvertTo(x.Value, target), y.Unit.ConvertTo(y.Value, target), target);
    }

    /// <summary>A sum of different currencies compared with something: it has to be converted first.</summary>
    public static SinewException MixedComparison(BinaryExpr expr, Unit first)
        => SinewException.Runtime(
            "cannot compare an amount that adds different currencies",
            expr.OperatorSpan,
            $"convert it with exchange rates first: (… | to {first.Name} using rates)");

    /// <summary>A new column whose values add different currencies.</summary>
    public static SinewException MixedColumn(string name, Unit first, TextSpan? span)
        => SinewException.Runtime(
            $"column '{name}' adds different currencies, which never convert by themselves",
            span,
            $"convert with exchange rates: (… | to {first.Name} using rates)");

    public static SinewException UnitMismatch(BinaryExpr expr, Unit left, Unit right, string verb)
    {
        if (left.Currency is not null && right.Currency is not null)
        {
            return SinewException.Runtime(
                $"cannot {verb} {left.Name} and {right.Name}: currencies never convert by themselves",
                expr.OperatorSpan,
                $"convert first with exchange rates: x | to {left.Name} using rates");
        }

        return SinewException.Runtime($"cannot {verb} {left.Name} and {right.Name}: they measure different things", expr.OperatorSpan);
    }

    private static Value AddQuantities(BinaryExpr expr, NumberValue x, NumberValue y, bool subtract)
    {
        if (x.Unit is { Currency: not null } && y.Unit is { Currency: not null } && !x.Unit.SameDimension(y.Unit))
        {
            // 10 zl + 5 eur: kept apart until | to zl using rates converts it
            return AddMoney(expr, x, y, subtract);
        }

        var (left, right, unit) = SameUnit(expr, x, y, subtract ? "subtract" : "add");
        return new NumberValue(subtract ? left - right : left + right, unit);
    }

    private static MixedMoneyValue AddMoney(BinaryExpr expr, Value a, Value b, bool subtract)
    {
        ImmutableArray<NumberValue> Amounts(Value v, bool negate) => v switch
        {
            MixedMoneyValue m => [.. m.Amounts.Select(n => negate ? n.With(-n.Value) : n)],
            NumberValue { Unit.Currency: not null } n => [negate ? n.With(-n.Value) : n],
            _ => throw SinewException.Runtime(
                $"cannot {(subtract ? "subtract" : "add")} {a.TypeName} and {b.TypeName}",
                expr.OperatorSpan,
                "amounts in different currencies only add to other amounts; convert with | to zl using rates"),
        };

        return new MixedMoneyValue([.. Amounts(a, false), .. Amounts(b, subtract)]);
    }

    private static bool StrictEquals(BinaryExpr expr, Value a, Value b)
    {
        if ((a as MixedMoneyValue ?? b as MixedMoneyValue) is { } mixed)
        {
            throw MixedComparison(expr, mixed.Amounts[0].Unit!);
        }

        if (a is NumberValue x && b is NumberValue y && x.Unit != y.Unit)
        {
            var (left, right, _) = SameUnit(expr, x, y, "compare");
            return left == right;
        }

        if (a.TypeName != b.TypeName && a is not NothingValue && b is not NothingValue)
        {
            throw Mismatch(expr, a, b, "compare");
        }

        return ValuesEqual(a, b);
    }

    /// <summary>Structural equality. Decimals compare by value, so 0.30 == 0.3.</summary>
    public static bool ValuesEqual(Value a, Value b) => (a, b) switch
    {
        (NumberValue x, NumberValue y) => x.Value == y.Value && x.Unit == y.Unit,
        (UncertainValue x, UncertainValue y) => ValuesEqual(x.Center, y.Center) && x.Error == y.Error,
        (FloatValue x, FloatValue y) => x.Value.Equals(y.Value),
        (TextValue x, TextValue y) => string.Equals(x.Value, y.Value, StringComparison.Ordinal),
        (BoolValue x, BoolValue y) => x.Value == y.Value,
        (DateValue x, DateValue y) => x.Value == y.Value,
        (DateTimeValue x, DateTimeValue y) => x.Value == y.Value,
        (DurationValue x, DurationValue y) => x.Value == y.Value,
        (PeriodValue x, PeriodValue y) => x == y,
        (ColumnRefValue x, ColumnRefValue y) => x.Column == y.Column,
        (MissingValue, MissingValue) => true,
        (ListValue x, ListValue y) => SequenceEqual(x.Items, y.Items),
        (RecordValue x, RecordValue y) => x.Fields.Length == y.Fields.Length &&
            x.Fields.All(f => y.TryGet(f.Key, out var other) && ValuesEqual(f.Value, other)),
        (NothingValue, NothingValue) => true,
        _ => ReferenceEquals(a, b),
    };

    private static bool SequenceEqual(ImmutableArray<Value> x, ImmutableArray<Value> y)
    {
        if (x.Length != y.Length)
        {
            return false;
        }

        for (int i = 0; i < x.Length; i++)
        {
            if (!ValuesEqual(x[i], y[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static int Compare(BinaryExpr expr, Value a, Value b) => (a, b) switch
    {
        (UncertainValue x, _) => Compare(expr, x.Center, b is UncertainValue y0 ? y0.Center : b),
        (_, UncertainValue y) => Compare(expr, a, y.Center),
        (MixedMoneyValue m, _) => throw MixedComparison(expr, m.Amounts[0].Unit!),
        (_, MixedMoneyValue m) => throw MixedComparison(expr, m.Amounts[0].Unit!),
        (NumberValue x, NumberValue y) when x.Unit == y.Unit => x.Value.CompareTo(y.Value),
        (NumberValue x, NumberValue y) => SameUnit(expr, x, y, "compare") is var (l, r, _) ? l.CompareTo(r) : 0,
        (FloatValue x, FloatValue y) => x.Value.CompareTo(y.Value),
        (TextValue x, TextValue y) => string.CompareOrdinal(x.Value, y.Value),
        (DateValue x, DateValue y) => x.Value.CompareTo(y.Value),
        (DateTimeValue x, DateTimeValue y) => x.Value.CompareTo(y.Value),
        (DurationValue x, DurationValue y) => x.Value.CompareTo(y.Value),
        (PeriodValue x, PeriodValue y) when x.Kind == y.Kind => x.Start.CompareTo(y.Start),
        _ => throw Mismatch(expr, a, b, "compare"),
    };

    private static bool Contains(BinaryExpr expr, Value item, Value container) => (item, container) switch
    {
        (_, ListValue list) => list.Items.Any(x => x.TypeName == item.TypeName && ValuesEqual(x, item)),
        (TextValue part, TextValue whole) => whole.Value.Contains(part.Value, StringComparison.Ordinal),
        (TextValue field, RecordValue record) => record.TryGet(field.Value, out _),
        _ => throw SinewException.Runtime(
            $"'in' needs a list, text or record on the right, got a {container.TypeName}",
            expr.Right.Span),
    };
}
