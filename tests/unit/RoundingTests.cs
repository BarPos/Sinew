using Sinew.Types;

namespace Sinew.Tests.Unit;

public class RoundingTests
{
    // The table from the language proposal: 2.345 and −2.345 rounded to dec(2).
    [Theory]
    [InlineData(RoundingMode.Nearest, "2.35", "-2.35")]
    [InlineData(RoundingMode.Even, "2.34", "-2.34")]
    [InlineData(RoundingMode.Up, "2.35", "-2.34")]
    [InlineData(RoundingMode.Down, "2.34", "-2.35")]
    [InlineData(RoundingMode.Zero, "2.34", "-2.34")]
    public void Five_rounding_modes_match_the_spec(RoundingMode mode, string positive, string negative)
    {
        Assert.Equal(decimal.Parse(positive, System.Globalization.CultureInfo.InvariantCulture), Rounding.Round(2.345m, 2, mode));
        Assert.Equal(decimal.Parse(negative, System.Globalization.CultureInfo.InvariantCulture), Rounding.Round(-2.345m, 2, mode));
    }

    [Fact]
    public void Rounding_fixes_the_scale()
    {
        Assert.Equal("10.00", Rounding.Round(10m, 2, RoundingMode.Nearest).ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal("3", Rounding.Round(2.5m, 0, RoundingMode.Nearest).ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void Decimals_are_exact()
    {
        Assert.Equal(0.3m, 0.1m + 0.2m);
    }

    [Theory]
    [InlineData("nearest", RoundingMode.Nearest)]
    [InlineData("even", RoundingMode.Even)]
    [InlineData("up", RoundingMode.Up)]
    [InlineData("down", RoundingMode.Down)]
    [InlineData("zero", RoundingMode.Zero)]
    public void Mode_names_parse(string name, RoundingMode expected)
    {
        Assert.True(Rounding.TryParseMode(name, out var mode));
        Assert.Equal(expected, mode);
    }
}
