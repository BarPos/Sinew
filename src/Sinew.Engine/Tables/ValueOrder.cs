using Sinew.Syntax;

namespace Sinew.Engine.Tables;

/// <summary>Ordering and key equality for table values. Missing values sort last and never equal a real value.</summary>
public static class ValueOrder
{
    /// <summary>Compares two values of the same type; missing sorts after everything else.</summary>
    public static int Compare(Value a, Value b)
    {
        if (a is MissingValue)
        {
            return b is MissingValue ? 0 : 1;
        }

        if (b is MissingValue)
        {
            return -1;
        }

        return (a, b) switch
        {
            (NumberValue x, NumberValue y) => x.Value.CompareTo(y.Value),
            (UncertainValue x, UncertainValue y) => x.Center.Value.CompareTo(y.Center.Value),
            (FloatValue x, FloatValue y) => x.Value.CompareTo(y.Value),
            (TextValue x, TextValue y) => string.CompareOrdinal(x.Value, y.Value),
            (BoolValue x, BoolValue y) => x.Value.CompareTo(y.Value),
            (DateValue x, DateValue y) => x.Value.CompareTo(y.Value),
            (DateTimeValue x, DateTimeValue y) => x.Value.CompareTo(y.Value),
            (DurationValue x, DurationValue y) => x.Value.CompareTo(y.Value),
            (PeriodValue x, PeriodValue y) when x.Kind == y.Kind => x.Start.CompareTo(y.Start),
            _ => throw SinewException.Runtime($"cannot order a {a.TypeName} against a {b.TypeName}", null),
        };
    }

    public static bool IsOrderable(Value value) => value is NumberValue or UncertainValue or FloatValue or TextValue or BoolValue or
        DateValue or DateTimeValue or DurationValue or PeriodValue or MissingValue;
}

/// <summary>Equality for join and group keys: 1.0 equals 1, and text compares exactly.</summary>
public sealed class KeyComparer : IEqualityComparer<Value>, IEqualityComparer<Value[]>
{
    public static readonly KeyComparer Instance = new();

    public bool Equals(Value? x, Value? y)
    {
        if (x is null || y is null)
        {
            return x is null && y is null;
        }

        return x.GetType() == y.GetType() && Operators.ValuesEqual(x, y);
    }

    public int GetHashCode(Value value) => value switch
    {
        NumberValue n => (n.Value / 1.000000000000000000000000000000000m).GetHashCode(),
        TextValue t => StringComparer.Ordinal.GetHashCode(t.Value),
        PeriodValue p => HashCode.Combine(p.Kind, p.Start),
        _ => value.GetHashCode(),
    };

    public bool Equals(Value[]? x, Value[]? y)
    {
        if (x is null || y is null || x.Length != y.Length)
        {
            return ReferenceEquals(x, y);
        }

        for (int i = 0; i < x.Length; i++)
        {
            if (!Equals(x[i], y[i]))
            {
                return false;
            }
        }

        return true;
    }

    public int GetHashCode(Value[] values)
    {
        var hash = default(HashCode);
        foreach (var value in values)
        {
            hash.Add(GetHashCode(value));
        }

        return hash.ToHashCode();
    }
}
