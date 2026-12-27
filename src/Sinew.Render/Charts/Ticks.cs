using System.Globalization;
using Sinew.Engine;

namespace Sinew.Render.Charts;

/// <summary>Number formats for axes, labels and tooltips.</summary>
public static class Format
{
    /// <summary>An exact decimal with thousands separators: 184220.5 → 184,220.5.</summary>
    public static string Number(decimal value)
    {
        string text = value.ToString(CultureInfo.InvariantCulture);
        int dot = text.IndexOf('.', StringComparison.Ordinal);
        string whole = dot < 0 ? text : text[..dot];
        string fraction = dot < 0 ? "" : text[dot..];
        bool negative = whole.StartsWith('-');
        if (negative)
        {
            whole = whole[1..];
        }

        if (whole.Length > 3)
        {
            var parts = new List<string>();
            for (int end = whole.Length; end > 0; end -= 3)
            {
                parts.Insert(0, whole[Math.Max(0, end - 3)..end]);
            }

            whole = string.Join(",", parts);
        }

        return (negative ? "-" : "") + whole + fraction;
    }

    public static string Float(double value)
        => Math.Abs(value) < 1e15 && Math.Abs(value) >= 1e-6 || value == 0
            ? Number((decimal)Math.Round(value, 6))
            : ValueText.FormatFloat(value);

    /// <summary>A tick label: full under 10,000, compact (10K, 2.5M) on axes that reach it.</summary>
    public static string Tick(double value, double step, bool compact)
    {
        if (compact)
        {
            (double div, string suffix) = Math.Abs(value) >= 1e9 || step >= 1e9 ? (1e9, "B")
                : Math.Abs(value) >= 1e6 || step >= 1e6 ? (1e6, "M")
                : (1e3, "K");
            if (value == 0)
            {
                return "0";
            }

            int places = Places(step / div);
            return Number(Math.Round((decimal)(value / div), places)) + suffix;
        }

        return Number(Math.Round((decimal)value, Places(step)));
    }

    private static int Places(double step)
    {
        if (step <= 0 || double.IsNaN(step))
        {
            return 0;
        }

        int places = (int)Math.Ceiling(-Math.Log10(step) - 1e-9);
        return Math.Clamp(places, 0, 10);
    }
}

/// <summary>Picks tick positions and labels for continuous scales.</summary>
public static class Ticks
{
    /// <summary>A round step that gives about <paramref name="count"/> ticks over <paramref name="span"/>.</summary>
    public static double NiceStep(double span, int count)
    {
        double raw = span / Math.Max(1, count);
        double power = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        double error = raw / power;
        double factor = error >= 7.5 ? 10 : error >= 3.5 ? 5 : error >= 1.5 ? 2 : 1;
        return factor * power;
    }

    public static void Linear(Scale scale, double min, double max, int count = 5)
    {
        if (min == max)
        {
            double pad = min == 0 ? 1 : Math.Abs(min) * 0.1;
            min -= pad;
            max += pad;
        }

        double step = NiceStep(max - min, count);
        double lo = Math.Floor((min / step) + 1e-9) * step;
        double hi = Math.Ceiling((max / step) - 1e-9) * step;
        scale.Min = lo;
        scale.Max = hi;
        bool compact = Math.Max(Math.Abs(lo), Math.Abs(hi)) >= 10_000;
        scale.Ticks.Clear();
        for (double v = lo; v <= hi + (step / 2); v += step)
        {
            double tick = Math.Abs(v) < step / 1e6 ? 0 : v;
            scale.Ticks.Add((tick, Format.Tick(tick, step, compact)));
        }
    }

    /// <summary>
    /// Writes a number axis's tick labels in a chart style's format (number, plain, percent, compact or currency),
    /// with its places, prefix and suffix. Band and time axes keep theirs.
    /// </summary>
    public static void Relabel(Scale scale, string? format, string? prefix, string? suffix, int? places)
    {
        if (scale.Kind is not (ScaleKind.Linear or ScaleKind.Log) || scale.Ticks.Count == 0
            || format is null && prefix is null && suffix is null && places is null)
        {
            return;
        }

        double step = scale.Ticks.Count > 1 ? Math.Abs(scale.Ticks[1].Position - scale.Ticks[0].Position) : 1;
        bool compactDefault = scale.Ticks.Max(t => Math.Abs(t.Position)) >= 10_000;
        for (int i = 0; i < scale.Ticks.Count; i++)
        {
            double v = scale.Ticks[i].Position;
            string text = format switch
            {
                "percent" => Fixed(v * 100, places ?? PlacesFor(step * 100), grouped: true) + "%",
                "compact" => Compact(v, places),
                "plain" => Fixed(v, places ?? PlacesFor(step), grouped: false),
                "number" or "currency" => Fixed(v, places ?? (format == "currency" && step < 1 ? 2 : PlacesFor(step)), grouped: true),
                _ => places is int p ? Fixed(v, p, grouped: true) : scale.Kind == ScaleKind.Log ? Format.Tick(v, v, compactDefault) : Format.Tick(v, step, compactDefault),
            };
            if (prefix is not null && text.StartsWith('-'))
            {
                text = "-" + prefix + text[1..];
            }
            else if (prefix is not null)
            {
                text = prefix + text;
            }

            scale.Ticks[i] = (v, text + suffix);
        }
    }

    private static int PlacesFor(double step)
    {
        int places = 0;
        while (places < 6 && Math.Abs((step * Math.Pow(10, places)) - Math.Round(step * Math.Pow(10, places))) > 1e-6)
        {
            places++;
        }

        return places;
    }

    private static string Fixed(double v, int places, bool grouped)
        => v.ToString((grouped ? "#,##0" : "0") + (places > 0 ? "." + new string('0', places) : ""), System.Globalization.CultureInfo.InvariantCulture);

    private static string Compact(double v, int? places)
    {
        double a = Math.Abs(v);
        (double div, string unit) = a >= 1e12 ? (1e12, "T") : a >= 1e9 ? (1e9, "B") : a >= 1e6 ? (1e6, "M") : a >= 1e3 ? (1e3, "K") : (1, "");
        double scaled = v / div;
        int p = places ?? (Math.Abs(scaled - Math.Round(scaled)) < 1e-9 ? 0 : 1);
        return Fixed(scaled, p, grouped: false) + unit;
    }

    public static void Log(Scale scale, double min, double max)
    {
        if (!(min > 0) || !(max > 0) || double.IsInfinity(max))
        {
            (min, max) = (1, 10);
        }

        double lo = Math.Pow(10, Math.Floor(Math.Log10(min)));
        double hi = Math.Pow(10, Math.Ceiling(Math.Log10(max)));
        if (lo == hi)
        {
            hi = lo * 10;
        }

        scale.Min = lo;
        scale.Max = hi;
        scale.Ticks.Clear();
        bool compact = hi >= 10_000;
        for (double v = lo; v <= hi * 1.0001; v *= 10)
        {
            scale.Ticks.Add((v, Format.Tick(v, v, compact)));
        }
    }

    /// <summary>Ticks on days, weeks, months or years; periods tick on their own starts.</summary>
    public static void Time(Scale scale, double min, double max, bool withTime)
    {
        scale.Min = min;
        scale.Max = max;
        scale.Ticks.Clear();
        if (min == max)
        {
            scale.Min = min - 1;
            scale.Max = max + 1;
            scale.Ticks.Add((min, Label(min, scale.Period, withTime, monthly: false)));
            return;
        }

        double span = max - min;
        var first = DateOnly.FromDayNumber((int)Math.Floor(min));
        var last = DateOnly.FromDayNumber((int)Math.Ceiling(max));
        var ticks = new List<DateOnly>();
        bool monthly = false, yearly = false;
        if (scale.Period is Engine.PeriodKind.Year || span > 365 * 4)
        {
            yearly = true;
            int years = Math.Max(1, (int)Math.Ceiling((last.Year - first.Year + 1) / 8.0));
            for (int y = first.Year; y <= last.Year; y += years)
            {
                ticks.Add(new DateOnly(y, 1, 1));
            }
        }
        else if (scale.Period is Engine.PeriodKind.Month or Engine.PeriodKind.Quarter || span > 62)
        {
            monthly = true;
            int months = (last.Year * 12) + last.Month - ((first.Year * 12) + first.Month);
            int step = new[] { 1, 2, 3, 6, 12 }.FirstOrDefault(s => months / s <= 7, 12);
            if (scale.Period is Engine.PeriodKind.Quarter)
            {
                step = Math.Max(step, 3);
            }

            var start = new DateOnly(first.Year, first.Month, 1);
            for (var d = start; d <= last; d = d.AddMonths(step))
            {
                ticks.Add(d);
            }
        }
        else
        {
            int days = new[] { 1, 2, 7, 14, 28 }.FirstOrDefault(s => span / s <= 8, 28);
            for (var d = first; d <= last; d = d.AddDays(days))
            {
                ticks.Add(d);
            }
        }

        foreach (var d in ticks)
        {
            if (d.DayNumber >= min - 1e-9 && d.DayNumber <= max + 1e-9)
            {
                scale.Ticks.Add((d.DayNumber, Label(d.DayNumber, scale.Period, withTime, monthly, yearly)));
            }
        }
    }

    private static string Label(double day, Engine.PeriodKind? period, bool withTime, bool monthly, bool yearly = false)
    {
        var date = DateOnly.FromDayNumber((int)Math.Floor(day));
        if (period is { } kind)
        {
            return Engine.PeriodValue.Of(kind, date).ToString();
        }

        if (yearly)
        {
            return date.Year.ToString(CultureInfo.InvariantCulture);
        }

        if (monthly)
        {
            return date.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        }

        if (withTime && day != Math.Floor(day))
        {
            var time = new DateTime(date, TimeOnly.FromTimeSpan(TimeSpan.FromDays(day - Math.Floor(day))));
            return time.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        }

        return date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }
}
