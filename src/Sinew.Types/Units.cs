using System.Collections.Immutable;
using System.Globalization;
using System.Text;

namespace Sinew.Types;

/// <summary>
/// An exact ratio of two decimals. Unit factors are ratios so that <c>unit min = h / 60</c> converts
/// 90 min to exactly 1.5 h: the multiplication happens before the division.
/// </summary>
public readonly record struct Ratio(decimal Numerator, decimal Denominator)
{
    public static readonly Ratio One = new(1, 1);

    public static Ratio operator *(Ratio a, Ratio b) => new(a.Numerator * b.Numerator, a.Denominator * b.Denominator);

    public static Ratio operator /(Ratio a, Ratio b) => new(a.Numerator * b.Denominator, a.Denominator * b.Numerator);

    public Ratio Pow(int power)
    {
        var result = One;
        for (int i = 0; i < Math.Abs(power); i++)
        {
            result *= this;
        }

        return power < 0 ? One / result : result;
    }

    /// <summary>value × this, multiplying first so exact results stay exact.</summary>
    public decimal Apply(decimal value) => value * Numerator / Denominator;
}

/// <summary>A unit declared with <c>unit</c>: a base unit, a multiple of others, or a currency.</summary>
public sealed class UnitDefinition
{
    private UnitDefinition(string name, ImmutableSortedDictionary<string, int> dimensions, Ratio factor, string? currency)
    {
        Name = name;
        Dimensions = dimensions;
        Factor = factor;
        Currency = currency;
    }

    public string Name { get; }

    /// <summary>The base units this unit is made of, with their powers: kg/h is { kg: 1, h: -1 }.</summary>
    public ImmutableSortedDictionary<string, int> Dimensions { get; }

    /// <summary>How many base units one of this unit is: g is kg / 1000, so 1/1000.</summary>
    public Ratio Factor { get; }

    /// <summary>The ISO code for a currency unit, such as PLN; null for other units.</summary>
    public string? Currency { get; }

    /// <summary><c>unit kg</c>: a new dimension of its own.</summary>
    public static UnitDefinition Base(string name)
        => new(name, ImmutableSortedDictionary<string, int>.Empty.Add(name, 1), Ratio.One, null);

    /// <summary><c>unit zl = currency "PLN"</c>. Two units with the same code are the same currency.</summary>
    public static UnitDefinition ForCurrency(string name, string code)
        => new(name, ImmutableSortedDictionary<string, int>.Empty.Add("¤" + code, 1), Ratio.One, code);

    /// <summary><c>unit g = kg / 1000</c>: a unit defined from others.</summary>
    public static UnitDefinition Derived(string name, Unit from, Ratio scale)
        => new(name, from.Dimensions, from.Factor * scale, from.Currency);

    public override string ToString() => Name;
}

/// <summary>
/// The unit of a quantity: named units with powers, such as zl, kg, zl/kg or kg·m. Two units with
/// the same dimensions convert into each other; currencies never convert without exchange rates.
/// </summary>
public sealed class Unit : IEquatable<Unit>
{
    private Unit(ImmutableArray<(UnitDefinition Unit, int Power)> parts)
    {
        Parts = parts;
        var dimensions = ImmutableSortedDictionary.CreateBuilder<string, int>(StringComparer.Ordinal);
        var factor = Ratio.One;
        foreach (var (unit, power) in parts)
        {
            foreach (var (dimension, p) in unit.Dimensions)
            {
                int total = dimensions.GetValueOrDefault(dimension) + p * power;
                if (total == 0)
                {
                    dimensions.Remove(dimension);
                }
                else
                {
                    dimensions[dimension] = total;
                }
            }

            factor *= unit.Factor.Pow(power);
        }

        Dimensions = dimensions.ToImmutable();
        Factor = factor;
        Name = Format(parts);
    }

    public ImmutableArray<(UnitDefinition Unit, int Power)> Parts { get; }

    public ImmutableSortedDictionary<string, int> Dimensions { get; }

    public Ratio Factor { get; }

    /// <summary>How the unit is written: zl, kg, zl/kg.</summary>
    public string Name { get; }

    /// <summary>The currency code when this is a plain currency such as zl; otherwise null.</summary>
    public string? Currency => Parts is [(var unit, 1)] ? unit.Currency : null;

    /// <summary>True when the unit involves money: zl, or zl/kg.</summary>
    public bool InvolvesCurrency => Dimensions.Keys.Any(d => d.StartsWith('¤'));

    public static Unit Of(UnitDefinition definition) => new([(definition, 1)]);

    /// <summary>Builds a unit from parts; returns null when they cancel out (kg/kg is a plain number).</summary>
    public static Unit? From(IEnumerable<(UnitDefinition Unit, int Power)> parts)
    {
        var merged = new List<(UnitDefinition Unit, int Power)>();
        foreach (var (unit, power) in parts)
        {
            int at = merged.FindIndex(p => p.Unit == unit);
            if (at >= 0)
            {
                merged[at] = (unit, merged[at].Power + power);
            }
            else
            {
                merged.Add((unit, power));
            }
        }

        merged.RemoveAll(p => p.Power == 0);
        return merged.Count == 0 ? null : new Unit([.. merged]);
    }

    public bool SameDimension(Unit? other) => other is not null && DimensionsEqual(Dimensions, other.Dimensions);

    private static bool DimensionsEqual(ImmutableSortedDictionary<string, int> a, ImmutableSortedDictionary<string, int> b)
        => a.Count == b.Count && a.All(p => b.TryGetValue(p.Key, out int q) && q == p.Value);

    /// <summary>A value in this unit, expressed in <paramref name="target"/>, which has the same dimension.</summary>
    public decimal ConvertTo(decimal value, Unit target) => target == this ? value : Normalize((Factor / target.Factor).Apply(value));

    /// <summary>Drops trailing zeros that a conversion adds: 1.5 h is 90 min, not 90.0 min.</summary>
    public static decimal Normalize(decimal value) => value / 1.0000000000000000000000000000m;

    /// <summary>
    /// The unit of a product. Parts of <paramref name="right"/> are first rewritten in the units of
    /// <paramref name="left"/> that measure the same thing, so 250 g × 12 zl/kg comes out in zl.
    /// Returns the product's unit (null for a plain number) and the factor the right value needs.
    /// </summary>
    public static (Unit? Unit, Ratio Scale) Multiply(Unit? left, Unit? right, int rightSign = 1)
    {
        var parts = new List<(UnitDefinition Unit, int Power)>(left?.Parts ?? []);
        var scale = Ratio.One;
        foreach (var (unit, power) in right?.Parts ?? [])
        {
            var match = parts.FirstOrDefault(p => p.Unit != unit && DimensionsEqual(p.Unit.Dimensions, unit.Dimensions)).Unit;
            if (match is not null)
            {
                scale *= (unit.Factor / match.Factor).Pow(power * rightSign);
                parts.Add((match, power * rightSign));
            }
            else
            {
                parts.Add((unit, power * rightSign));
            }
        }

        var result = From(parts);
        if (result is not null && result.Dimensions.Count == 0)
        {
            // km/m: the dimensions cancel, so the result is a plain number
            return (null, scale * result.Factor);
        }

        return (result, scale);
    }

    /// <summary>Of two units with the same dimension, the larger one: 250 g + 1 kg is 1.25 kg.</summary>
    public static Unit Larger(Unit a, Unit b)
        => a.Factor.Numerator * b.Factor.Denominator >= b.Factor.Numerator * a.Factor.Denominator ? a : b;

    public bool Equals(Unit? other) => other is not null && other.Name == Name;

    public override bool Equals(object? obj) => obj is Unit other && Equals(other);

    public override int GetHashCode() => Name.GetHashCode(StringComparison.Ordinal);

    public static bool operator ==(Unit? a, Unit? b) => a is null ? b is null : a.Equals(b);

    public static bool operator !=(Unit? a, Unit? b) => !(a == b);

    public override string ToString() => Name;

    private static string Format(ImmutableArray<(UnitDefinition Unit, int Power)> parts)
    {
        static string Part(UnitDefinition unit, int power)
            => power == 1 ? unit.Name : unit.Name + "^" + power.ToString(CultureInfo.InvariantCulture);

        var top = parts.Where(p => p.Power > 0).Select(p => Part(p.Unit, p.Power)).ToList();
        var bottom = parts.Where(p => p.Power < 0).Select(p => Part(p.Unit, -p.Power)).ToList();
        var sb = new StringBuilder();
        sb.Append(top.Count == 0 ? "1" : string.Join("*", top));
        foreach (string b in bottom)
        {
            sb.Append('/').Append(b);
        }

        return sb.ToString();
    }
}

/// <summary>The units a program has declared, by name.</summary>
public sealed class UnitScope
{
    private readonly Dictionary<string, UnitDefinition> _units = new(StringComparer.Ordinal);

    public IEnumerable<string> Names => _units.Keys;

    public bool TryGet(string name, out UnitDefinition unit) => _units.TryGetValue(name, out unit!);

    public bool Contains(string name) => _units.ContainsKey(name);

    public void Define(UnitDefinition unit) => _units[unit.Name] = unit;

    public UnitScope Clone()
    {
        var copy = new UnitScope();
        foreach (var unit in _units.Values)
        {
            copy.Define(unit);
        }

        return copy;
    }
}
