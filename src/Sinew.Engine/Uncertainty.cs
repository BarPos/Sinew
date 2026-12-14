using Sinew.Syntax;
using Sinew.Types;

namespace Sinew.Engine;

/// <summary>
/// Values with an error margin: <c>12.0 ± 0.4</c>. The margins of independent values combine in
/// quadrature (first-order propagation): for a + b and a - b the margin is √(da² + db²), for a × b it is
/// √((b·da)² + (a·db)²), and for a ÷ b it is √((da/b)² + (a·db/b²)²).
/// </summary>
public static class Uncertainty
{
    /// <summary><c>x ± e</c>: the error takes the unit of the value, or gives a plain value its unit.</summary>
    public static Value Make(BinaryExpr expr, Value a, Value b)
    {
        if (a is UncertainValue)
        {
            throw SinewException.Runtime("this value already has an error margin", expr.OperatorSpan);
        }

        if (a is not NumberValue center || b is not NumberValue error)
        {
            var other = a is NumberValue ? b : a;
            throw SinewException.Runtime(
                $"± needs numbers on both sides, got a {other.TypeName}",
                a is NumberValue ? expr.Right.Span : expr.Left.Span,
                a is FloatValue || b is FloatValue ? "error margins work with exact numbers: decimal(x) ± 0.1" : "write: 12.0 ± 0.4, or 12.0 kg ± 0.4 kg");
        }

        if (error.Value < 0)
        {
            throw SinewException.Runtime("an error margin cannot be negative", expr.Right.Span);
        }

        if (center.Unit is null && error.Unit is not null)
        {
            center = new NumberValue(center.Value, error.Unit); // 12.0 ± 0.4 kg
        }

        return new UncertainValue(center, InUnit(expr, error, center.Unit, expr.Right.Span));
    }

    /// <summary>+, -, * and / when at least one side has an error margin.</summary>
    public static Value Arithmetic(BinaryExpr expr, Value a, Value b)
    {
        var (ca, ea) = Split(expr, a, expr.Left.Span);
        var (cb, eb) = Split(expr, b, expr.Right.Span);
        if (expr.Op == BinaryOp.Modulo)
        {
            throw SinewException.Runtime("% does not work on values with an error margin", expr.OperatorSpan, "use x.value % n");
        }

        var center = Operators.Apply(expr, ca, cb);
        if (center is not NumberValue result)
        {
            throw SinewException.Runtime(
                $"values with an error margin cannot give a {center.TypeName}",
                expr.OperatorSpan,
                center is MixedMoneyValue ? "convert the amounts to one currency first" : null);
        }

        // Each side's contribution to the margin, as a quantity in the result's unit.
        NumberValue Times(NumberValue x, NumberValue y) => (NumberValue)Operators.Apply(expr with { Op = BinaryOp.Multiply }, x, y);
        NumberValue Over(NumberValue x, NumberValue y) => (NumberValue)Operators.Apply(expr with { Op = BinaryOp.Divide }, x, y);
        NumberValue left, right;
        switch (expr.Op)
        {
            case BinaryOp.Add or BinaryOp.Subtract:
                left = ea;
                right = eb;
                break;
            case BinaryOp.Multiply:
                left = Times(ea, cb);
                right = Times(ca, eb);
                break;
            default:
                left = Over(ea, cb);
                right = Over(Times(ca, eb), Times(cb, cb));
                break;
        }

        decimal error = Hypot(InUnit(expr, left, result.Unit, expr.Span), InUnit(expr, right, result.Unit, expr.Span));
        return new UncertainValue(result, error);
    }

    /// <summary>A value as its center and margin; a plain number has a margin of zero.</summary>
    private static (NumberValue Center, NumberValue Error) Split(BinaryExpr expr, Value value, TextSpan span) => value switch
    {
        UncertainValue u => (u.Center, u.ErrorValue),
        NumberValue n => (n, n.With(0)),
        _ => throw SinewException.Runtime(
            $"cannot {Verb(expr.Op)} a {value.TypeName} and a value with an error margin",
            span,
            value is FloatValue ? "error margins work with exact numbers: decimal(x)" : null),
    };

    private static string Verb(BinaryOp op) => op switch
    {
        BinaryOp.Add => "add",
        BinaryOp.Subtract => "subtract",
        BinaryOp.Multiply => "multiply",
        BinaryOp.Divide => "divide",
        _ => "combine",
    };

    /// <summary>The size of <paramref name="value"/> in <paramref name="unit"/>, which measures the same thing.</summary>
    private static decimal InUnit(BinaryExpr expr, NumberValue value, Unit? unit, TextSpan span)
    {
        if (value.Unit == unit)
        {
            return Math.Abs(value.Value);
        }

        if (value.Unit is null || unit is null || !value.Unit.SameDimension(unit))
        {
            throw SinewException.Runtime(
                $"the error margin is {(value.Unit is null ? "a plain number" : "in " + value.Unit.Name)}, but the value is {(unit is null ? "a plain number" : "in " + unit.Name)}",
                span,
                "give both the same unit, as in 12.0 kg ± 0.4 kg");
        }

        return Math.Abs(value.Unit.ConvertTo(value.Value, unit));
    }

    /// <summary>√(a² + b²) for margins: exact when one of them is zero.</summary>
    public static decimal Hypot(decimal a, decimal b)
    {
        a = Math.Abs(a);
        b = Math.Abs(b);
        if (a == 0 || b == 0)
        {
            return a + b;
        }

        double result = Math.Sqrt(((double)a * (double)a) + ((double)b * (double)b));
        return Round((decimal)result);
    }

    /// <summary>Keeps 15 significant digits, so a margin computed through doubles does not print noise.</summary>
    private static decimal Round(decimal value)
    {
        if (value == 0)
        {
            return 0;
        }

        int exponent = (int)Math.Floor(Math.Log10((double)value));
        int places = Math.Clamp(14 - exponent, 0, 28);
        return Math.Round(value, places, MidpointRounding.AwayFromZero) / 1.000000000000000000000000000000m;
    }

    /// <summary>
    /// The value as it is printed: the margin to at most two significant digits (trailing zeros dropped),
    /// and the center to the same decimal place. 24.0 ± 0.5656… prints as 24.00 ± 0.57, 592.82 ± 5 as 593 ± 5.
    /// </summary>
    public static (decimal Center, decimal Error) Rounded(UncertainValue value)
    {
        decimal error = value.Error;
        decimal center = value.Center.Value;
        if (error == 0)
        {
            return (center, 0);
        }

        int exponent = (int)Math.Floor(Math.Log10((double)error));
        if (Math.Round(error / Pow10(exponent - 1), MidpointRounding.AwayFromZero) >= 100)
        {
            exponent++; // 0.0996 rounds to 0.10
        }

        if (exponent >= 1)
        {
            // margins of 10 or more: both to the margin's second digit, as whole numbers
            decimal step = Pow10(exponent - 1);
            return (Normalize(Math.Round(center / step, MidpointRounding.AwayFromZero) * step),
                    Normalize(Math.Round(error / step, MidpointRounding.AwayFromZero) * step));
        }

        int places = 1 - exponent;
        decimal roundedError = Normalize(Math.Round(error, places, MidpointRounding.AwayFromZero)); // 0.40 → 0.4
        int shown = Scale(roundedError);
        return (WithScale(Math.Round(center, shown, MidpointRounding.AwayFromZero), shown), roundedError);
    }

    private static decimal Pow10(int exponent)
    {
        decimal result = 1;
        for (int i = 0; i < Math.Abs(exponent); i++)
        {
            result = exponent > 0 ? result * 10 : result / 10;
        }

        return result;
    }

    private static decimal Normalize(decimal value) => value / 1.000000000000000000000000000000m;

    /// <summary>The value written with at least <paramref name="places"/> decimals: 12 with 1 is 12.0.</summary>
    private static decimal WithScale(decimal value, int places)
    {
        while (Scale(value) < places)
        {
            value *= 1.0m;
        }

        return value;
    }

    private static int Scale(decimal value) => (decimal.GetBits(value)[3] >> 16) & 0xFF;

    /// <summary>-x keeps the margin.</summary>
    public static UncertainValue Negate(UncertainValue value) => value with { Center = value.Center.With(-value.Center.Value) };
}
