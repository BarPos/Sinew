namespace Sinew.Render;

/// <summary>
/// The colours of a chart. Categorical hues are assigned in a fixed order, never cycled: a ninth
/// series and beyond share the "other" grey. The order was checked for colour-blind separation.
/// </summary>
public sealed class Theme
{
    public static readonly Theme Light = new(
        "light",
        surface: "#ffffff",
        ink: "#191919",
        secondary: "#666666",
        grid: "#e7e7e7",
        axis: "#c2c2c2",
        other: "#a3a3a3",
        series: ["#257de0", "#f47230", "#00b894", "#f2a600", "#ee7fac", "#008a17", "#6a4ce2", "#ec4647"],
        sequential: ["#cce3fd", "#9dc8f7", "#6aabf1", "#338ced", "#2370cd", "#1757ac", "#0e3d7e"]);

    public static readonly Theme Dark = new(
        "dark",
        surface: "#191919",
        ink: "#efefef",
        secondary: "#9c9c9c",
        grid: "#303030",
        axis: "#474747",
        other: "#6b6b6b",
        series: ["#338ced", "#e76624", "#00a888", "#d28e05", "#e24d8b", "#0aac23", "#9887ef", "#eb6263"],
        sequential: ["#0e3d7e", "#0f4a96", "#1757ac", "#1b64be", "#2370cd", "#338ced", "#84b9f3"]);

    /// <summary>Colour names accepted by <c>color: "…"</c>, mapped to the categorical hues.</summary>
    public static readonly string[] ColorNames = ["blue", "orange", "aqua", "yellow", "magenta", "green", "violet", "red", "gray", "grey", "black", "white"];

    private Theme(string name, string surface, string ink, string secondary, string grid, string axis, string other, string[] series, string[] sequential)
    {
        Name = name;
        Surface = Rgb.Parse(surface);
        Ink = Rgb.Parse(ink);
        Secondary = Rgb.Parse(secondary);
        Grid = Rgb.Parse(grid);
        Axis = Rgb.Parse(axis);
        Other = Rgb.Parse(other);
        Series = [.. series.Select(Rgb.Parse)];
        Sequential = [.. sequential.Select(Rgb.Parse)];
    }

    public string Name { get; }

    public Rgb Surface { get; }

    public Rgb Ink { get; }

    public Rgb Secondary { get; }

    public Rgb Grid { get; }

    public Rgb Axis { get; }

    public Rgb Other { get; }

    public IReadOnlyList<Rgb> Series { get; }

    /// <summary>One hue, light to dark (on the dark theme, dark to light), for magnitudes.</summary>
    public IReadOnlyList<Rgb> Sequential { get; }

    public static Theme Named(string name) => name == "dark" ? Dark : Light;

    /// <summary>The theme of a chart: its light or dark theme with the colours its style sets laid over it.</summary>
    public static Theme For(Engine.Charts.ChartValue chart) => Named(chart.Theme).Restyle(chart.Style);

    /// <summary>
    /// This theme with a chart style's colours; a colour the style names that is not a colour keeps the theme's.
    /// Named colours (blue, orange…) are the theme's own hues.
    /// </summary>
    public Theme Restyle(Engine.Charts.ChartStyle? style)
    {
        if (style is null)
        {
            return this;
        }

        string Color(string? text, Rgb fallback) => text is not null && TryNamedColor(text, out var color) ? color.Hex : fallback.Hex;
        string[] Colors(IEnumerable<string>? texts, IReadOnlyList<Rgb> fallback)
        {
            var parsed = texts?.Select(t => TryNamedColor(t, out var c) ? c.Hex : null).Where(c => c is not null).Cast<string>().ToArray();
            return parsed is { Length: > 0 } ? parsed : [.. fallback.Select(c => c.Hex)];
        }

        string[] ramp = Colors(style.Ramp, Sequential);
        return new Theme(
            Name,
            surface: Color(style.Background, Surface),
            ink: Color(style.Ink, Ink),
            secondary: Color(style.Muted, Secondary),
            grid: Color(style.Grid, Grid),
            axis: Color(style.Grid, Axis),
            other: Other.Hex,
            series: Colors(style.Palette, Series),
            sequential: ramp.Length >= 2 ? ramp : [ramp[0], ramp[0]]);
    }

    public Rgb SeriesColor(int index) => index < Series.Count ? Series[index] : Other;

    /// <summary>A colour on the sequential ramp, <paramref name="t"/> from 0 (least) to 1 (most).</summary>
    public Rgb Ramp(double t)
    {
        t = Math.Clamp(double.IsNaN(t) ? 0 : t, 0, 1) * (Sequential.Count - 1);
        int i = Math.Min((int)t, Sequential.Count - 2);
        return Rgb.Mix(Sequential[i], Sequential[i + 1], t - i);
    }

    /// <summary>White or near-black, whichever reads better on <paramref name="fill"/>.</summary>
    public static Rgb LabelOn(Rgb fill) => fill.Luminance > 0.45 ? Rgb.Parse("#0b0b0b") : Rgb.Parse("#ffffff");

    public bool TryNamedColor(string text, out Rgb color)
    {
        int index = Array.IndexOf(ColorNames, text.ToLowerInvariant());
        color = index switch
        {
            < 0 => default,
            < 8 => Series[index],
            8 or 9 => Secondary,
            10 => Rgb.Parse("#191919"),
            _ => Rgb.Parse("#ffffff"),
        };
        return index >= 0 || Rgb.TryParse(text, out color);
    }
}
