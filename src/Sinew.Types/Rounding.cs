using System.Globalization;

namespace Sinew.Types;

/// <summary>The five rounding rules of <c>dec(places, round: mode)</c>.</summary>
public enum RoundingMode
{
    /// <summary>Halves away from zero, as taught in school. The default.</summary>
    Nearest,

    /// <summary>Halves to the even digit (banker's rounding).</summary>
    Even,

    /// <summary>Toward +∞ (ceiling).</summary>
    Up,

    /// <summary>Toward −∞ (floor).</summary>
    Down,

    /// <summary>Drops extra digits (truncation).</summary>
    Zero,
}

/// <summary>Exact decimal rounding. Values are System.Decimal: base 10, 28 significant digits.</summary>
public static class Rounding
{
    public const int MaxPlaces = 28;

    public static IReadOnlyList<string> ModeNames { get; } = ["nearest", "even", "up", "down", "zero"];

    /// <summary>Rounds to <paramref name="places"/> decimal places and fixes the scale, so 10 at dec(2) is 10.00.</summary>
    public static decimal Round(decimal value, int places, RoundingMode mode)
    {
        if (places is < 0 or > MaxPlaces)
        {
            throw new ArgumentOutOfRangeException(nameof(places), places, $"places must be between 0 and {MaxPlaces}");
        }

        decimal rounded = decimal.Round(value, places, ToMidpointRounding(mode));
        return WithScale(rounded, places);
    }

    /// <summary>Returns the same value written with exactly <paramref name="places"/> decimal places.</summary>
    public static decimal WithScale(decimal value, int places)
    {
        if (value.Scale == places)
        {
            return value;
        }

        string text = value.ToString("F" + places.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        return decimal.Parse(text, NumberStyles.Number, CultureInfo.InvariantCulture);
    }

    public static bool TryParseMode(string name, out RoundingMode mode)
    {
        switch (name)
        {
            case "nearest": mode = RoundingMode.Nearest; return true;
            case "even": mode = RoundingMode.Even; return true;
            case "up": mode = RoundingMode.Up; return true;
            case "down": mode = RoundingMode.Down; return true;
            case "zero": mode = RoundingMode.Zero; return true;
            default: mode = RoundingMode.Nearest; return false;
        }
    }

    public static string Name(RoundingMode mode) => ModeNames[(int)mode];

    // Since .NET Core 3.0 the last three MidpointRounding members are directed rounding modes.
    public static MidpointRounding ToMidpointRounding(RoundingMode mode) => mode switch
    {
        RoundingMode.Nearest => MidpointRounding.AwayFromZero,
        RoundingMode.Even => MidpointRounding.ToEven,
        RoundingMode.Up => MidpointRounding.ToPositiveInfinity,
        RoundingMode.Down => MidpointRounding.ToNegativeInfinity,
        RoundingMode.Zero => MidpointRounding.ToZero,
        _ => throw new ArgumentOutOfRangeException(nameof(mode)),
    };
}
