using System.Globalization;
using System.Text;
using Sinew.Syntax;
using Sinew.Types;

namespace Sinew.Engine;

/// <summary>
/// The duration type: literals such as <c>90 min</c>, arithmetic with datetimes and dates, printing and parsing.
/// A unit of time is a duration unless the program declares a unit of the same name with <c>unit</c>.
/// </summary>
public static class Durations
{
    /// <summary>The written units of time and their length.</summary>
    private static readonly Dictionary<string, TimeSpan> UnitLengths = new(StringComparer.Ordinal)
    {
        ["ms"] = TimeSpan.FromMilliseconds(1),
        ["s"] = TimeSpan.FromSeconds(1),
        ["sec"] = TimeSpan.FromSeconds(1),
        ["second"] = TimeSpan.FromSeconds(1),
        ["seconds"] = TimeSpan.FromSeconds(1),
        ["min"] = TimeSpan.FromMinutes(1),
        ["minute"] = TimeSpan.FromMinutes(1),
        ["minutes"] = TimeSpan.FromMinutes(1),
        ["h"] = TimeSpan.FromHours(1),
        ["hour"] = TimeSpan.FromHours(1),
        ["hours"] = TimeSpan.FromHours(1),
        ["d"] = TimeSpan.FromDays(1),
        ["day"] = TimeSpan.FromDays(1),
        ["days"] = TimeSpan.FromDays(1),
        ["week"] = TimeSpan.FromDays(7),
        ["weeks"] = TimeSpan.FromDays(7),
    };

    public static IEnumerable<string> UnitNames => UnitLengths.Keys;

    /// <summary>The length of a written unit of time, such as min, or null when it is not one.</summary>
    public static TimeSpan? UnitLength(string name) => UnitLengths.TryGetValue(name, out var length) ? length : null;

    /// <summary>
    /// <c>90 min</c> as a duration: the unit is one undeclared unit of time. Null when the literal is a quantity.
    /// </summary>
    public static DurationValue? FromLiteral(NumberExpr number, UnitScope units)
    {
        if (number.Unit is not { Factors: [{ Power: 1 } factor] } || units.TryGet(factor.Name, out _) || UnitLength(factor.Name) is not { } length)
        {
            return null;
        }

        return new DurationValue(Multiply(length, number.Value, number.Span));
    }

    public static TimeSpan Multiply(TimeSpan span, decimal factor, TextSpan? at)
    {
        try
        {
            decimal ticks = decimal.Round(span.Ticks * factor);
            return new TimeSpan(checked((long)ticks));
        }
        catch (OverflowException)
        {
            throw SinewException.Runtime("this duration is too long", at);
        }
    }

    /// <summary>A short form that reads well: 1 h 30 min, 2 d 4 h, 45 s, 250 ms.</summary>
    public static string Format(TimeSpan span)
    {
        if (span == TimeSpan.Zero)
        {
            return "0 s";
        }

        var sb = new StringBuilder();
        if (span < TimeSpan.Zero)
        {
            sb.Append('-');
            span = span.Duration();
        }

        void Part(long amount, string unit)
        {
            if (amount != 0)
            {
                if (sb.Length > 0 && sb[^1] != '-')
                {
                    sb.Append(' ');
                }

                sb.Append(amount.ToString(CultureInfo.InvariantCulture)).Append(' ').Append(unit);
            }
        }

        Part((long)span.TotalDays, "d");
        Part(span.Hours, "h");
        Part(span.Minutes, "min");
        long fraction = span.Ticks % TimeSpan.TicksPerSecond;
        if (fraction == 0)
        {
            Part(span.Seconds, "s");
        }
        else if (fraction % TimeSpan.TicksPerMillisecond == 0 && span.Seconds == 0)
        {
            Part(fraction / TimeSpan.TicksPerMillisecond, "ms");
        }
        else
        {
            decimal seconds = span.Seconds + (decimal)fraction / TimeSpan.TicksPerSecond;
            if (sb.Length > 0 && sb[^1] != '-')
            {
                sb.Append(' ');
            }

            sb.Append(seconds.ToString(CultureInfo.InvariantCulture)).Append(" s");
        }

        return sb.ToString();
    }

    /// <summary>
    /// Reads a duration written as text: <c>1 h 30 min</c>, <c>90 min</c>, <c>1:30</c> (hours and minutes),
    /// <c>1:30:15</c> or <c>2.03:00:00</c> (days.hours:minutes:seconds).
    /// </summary>
    public static bool TryParse(string text, out TimeSpan result)
    {
        result = TimeSpan.Zero;
        text = text.Trim();
        if (text.Length == 0)
        {
            return false;
        }

        if (text.Contains(':', StringComparison.Ordinal))
        {
            string clock = text.Count(c => c == ':') == 1 ? text + ":00" : text;
            return TimeSpan.TryParse(clock, CultureInfo.InvariantCulture, out result);
        }

        bool negative = text.StartsWith('-');
        if (negative)
        {
            text = text[1..].TrimStart();
        }

        int i = 0;
        bool any = false;
        while (i < text.Length)
        {
            while (i < text.Length && char.IsWhiteSpace(text[i]))
            {
                i++;
            }

            int start = i;
            while (i < text.Length && (char.IsAsciiDigit(text[i]) || text[i] == '.'))
            {
                i++;
            }

            if (start == i || !decimal.TryParse(text[start..i], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal amount))
            {
                return false;
            }

            while (i < text.Length && char.IsWhiteSpace(text[i]))
            {
                i++;
            }

            start = i;
            while (i < text.Length && char.IsAsciiLetter(text[i]))
            {
                i++;
            }

            if (UnitLength(text[start..i].ToLowerInvariant()) is not { } length)
            {
                return false;
            }

            try
            {
                result += Multiply(length, amount, null);
            }
            catch (SinewException)
            {
                return false;
            }

            any = true;
            while (i < text.Length && (char.IsWhiteSpace(text[i]) || text[i] == ','))
            {
                i++;
            }
        }

        if (negative)
        {
            result = -result;
        }

        return any;
    }

    /// <summary>Arithmetic that involves a duration, or null when neither side is one (or a datetime pair).</summary>
    public static Value? Apply(BinaryExpr expr, Value a, Value b)
    {
        TimeSpan Add(TimeSpan x, TimeSpan y) => Checked(() => expr.Op == BinaryOp.Add ? x + y : x - y, expr);

        return (expr.Op, a, b) switch
        {
            (BinaryOp.Add or BinaryOp.Subtract, DurationValue x, DurationValue y) => new DurationValue(Add(x.Value, y.Value)),
            (BinaryOp.Add or BinaryOp.Subtract, DateTimeValue x, DurationValue y) => new DateTimeValue(Checked(() => expr.Op == BinaryOp.Add ? x.Value + y.Value : x.Value - y.Value, expr)),
            (BinaryOp.Add, DurationValue x, DateTimeValue y) => new DateTimeValue(Checked(() => y.Value + x.Value, expr)),
            (BinaryOp.Add or BinaryOp.Subtract, DateValue x, DurationValue y) => FromDate(expr, x, expr.Op == BinaryOp.Add ? y.Value : -y.Value),
            (BinaryOp.Add, DurationValue x, DateValue y) => FromDate(expr, y, x.Value),
            (BinaryOp.Subtract, DateTimeValue x, DateTimeValue y) => new DurationValue(x.Value - y.Value),
            (BinaryOp.Multiply, DurationValue x, NumberValue { Unit: null } y) => new DurationValue(Multiply(x.Value, y.Value, expr.Span)),
            (BinaryOp.Multiply, NumberValue { Unit: null } x, DurationValue y) => new DurationValue(Multiply(y.Value, x.Value, expr.Span)),
            (BinaryOp.Divide, DurationValue x, NumberValue { Unit: null } y) => y.Value == 0
                ? throw new DivideByZeroException()
                : new DurationValue(Multiply(x.Value, 1 / y.Value, expr.Span)),
            (BinaryOp.Divide, DurationValue x, DurationValue y) => y.Value == TimeSpan.Zero
                ? throw new DivideByZeroException()
                : new NumberValue(Normalize((decimal)x.Value.Ticks / y.Value.Ticks)),
            (BinaryOp.Modulo, DurationValue x, DurationValue y) => y.Value == TimeSpan.Zero
                ? throw new DivideByZeroException()
                : new DurationValue(new TimeSpan(x.Value.Ticks % y.Value.Ticks)),
            (_, DurationValue, _) or (_, _, DurationValue) => throw SinewException.Runtime(
                $"cannot {OpWord(expr.Op)} a {a.TypeName} and a {b.TypeName}",
                expr.OperatorSpan,
                "durations add to datetimes, dates and other durations, multiply by plain numbers, and d / 1 h gives a number of hours"),
            _ => null,
        };
    }

    private static decimal Normalize(decimal value) => value / 1.000000000000000000000000000000000m;

    private static Value FromDate(BinaryExpr expr, DateValue date, TimeSpan by)
    {
        if (by.Ticks % TimeSpan.TicksPerDay == 0)
        {
            return new DateValue(Checked(() => date.Value.AddDays((int)(by.Ticks / TimeSpan.TicksPerDay)), expr));
        }

        return new DateTimeValue(Checked(() => date.Value.ToDateTime(TimeOnly.MinValue) + by, expr));
    }

    private static T Checked<T>(Func<T> compute, BinaryExpr expr)
    {
        try
        {
            return compute();
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or OverflowException)
        {
            throw SinewException.Runtime("the result is outside the dates Sinew can hold", expr.OperatorSpan);
        }
    }

    private static string OpWord(BinaryOp op) => op switch
    {
        BinaryOp.Add => "add",
        BinaryOp.Subtract => "subtract",
        BinaryOp.Multiply => "multiply",
        BinaryOp.Divide => "divide",
        _ => "take the remainder of",
    };
}
