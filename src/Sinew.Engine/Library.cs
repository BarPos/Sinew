using System.Globalization;
using System.Text.RegularExpressions;
using Sinew.Engine.Tables;
using Sinew.Syntax;
using Sinew.Types;

namespace Sinew.Engine;

/// <summary>Ends a script early with an exit code: <c>exit(2)</c>. Hosts turn it into the process exit code.</summary>
public sealed class ScriptExitException(int code) : Exception($"the script called exit({code})")
{
    public int Code { get; } = code;
}

/// <summary>
/// The parsing helpers (parse_date, parse_number, extract), text functions (matches, pad, format), date
/// functions (between, age, business_days), schema and exit.
/// </summary>
public static class Library
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(2);

    public static void Register(Environment env)
    {
        void Add(string name, string[] parameters, Func<CallContext, Value> body)
            => env.Define(name, new BuiltinFunction(name, parameters, body));

        // parsing
        Add("parse_date", ["text", "format?"], ctx => ParseDate(ctx, dateTime: false));
        Add("parse_datetime", ["text", "format?"], ctx => ParseDate(ctx, dateTime: true));
        Add("parse_number", ["text", "locale?"], ParseNumber);
        Add("parse_duration", ["text"], ctx => Durations.TryParse(Text(ctx, 0), out var span) ? new DurationValue(span) : MissingValue.Instance);
        Add("extract", ["text", "pattern", "group?"], Extract);

        // text
        Add("matches", ["text", "pattern"], ctx => BoolValue.Of(Pattern(ctx, 1).IsMatch(Text(ctx, 0))));
        Add("pad", ["x", "width", "char?", "side?"], Pad);
        Add("format", ["x", "pattern"], Format);

        // dates
        Add("between", ["x", "low", "high"], Between);
        Add("age", ["born", "on?"], Age);
        Add("business_days", ["start", "end", "holidays?"], BusinessDays);

        // tables
        Add("schema", ["table"], Schema);

        // cli
        Add("exit", ["code?"], ctx =>
        {
            int code = 0;
            if (ctx[0] is not null)
            {
                code = ctx[0] is NumberValue { Unit: null, Value: var n } && n == decimal.Truncate(n) && n >= 0 && n <= 255
                    ? (int)n
                    : throw ctx.Error("exit takes a whole number from 0 to 255", 0, "0 means success; other numbers tell the caller something went wrong");
            }

            throw new ScriptExitException(code);
        });
    }

    private static Value ParseDate(CallContext ctx, bool dateTime)
    {
        string text = Text(ctx, 0).Trim();
        string what = dateTime ? "parse_datetime" : "parse_date";
        string[] formats;
        if (ctx[1] is null)
        {
            formats = dateTime
                ? ["yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF"]
                : ["yyyy-MM-dd"];
        }
        else
        {
            string format = Text(ctx, 1);
            if (format.Length == 0)
            {
                throw ctx.Error($"{what} needs a format such as \"dd.MM.yyyy\"", 1);
            }

            formats = [format];
        }

        try
        {
            if (dateTime)
            {
                return DateTime.TryParseExact(text, formats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var dt)
                    ? new DateTimeValue(dt)
                    : MissingValue.Instance;
            }

            return DateOnly.TryParseExact(text, formats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var date)
                ? new DateValue(date)
                : MissingValue.Instance;
        }
        catch (FormatException)
        {
            throw ctx.Error($"\"{formats[0]}\" is not a date format Sinew understands", 1,
                "use letters such as dd (day), MM (month), yyyy (year), HH (hour), mm (minute): \"dd.MM.yyyy HH:mm\"");
        }
    }

    private static Value ParseNumber(CallContext ctx)
    {
        string text = Text(ctx, 0);
        bool decimalComma;
        char group;
        if (ctx[1] is null)
        {
            decimalComma = ctx.Interpreter.CsvDecimalComma ?? false;
            group = decimalComma ? ' ' : ',';
        }
        else
        {
            string locale = Text(ctx, 1);
            if (locale is "," or ".")
            {
                decimalComma = locale == ",";
                group = decimalComma ? ' ' : ',';
            }
            else
            {
                decimalComma = Locales.UsesDecimalComma(locale);
                group = Locales.GroupSeparator(locale);
            }
        }

        // thousands separators must split the whole part into groups of three digits: 1 234 567
        string trimmed = text.Trim().Replace('\u2212', '-');
        char decimalSeparator = decimalComma ? ',' : '.';
        int point = trimmed.IndexOf(decimalSeparator, StringComparison.Ordinal);
        string whole = point < 0 ? trimmed : trimmed[..point];
        string fraction = point < 0 ? "" : trimmed[point..];
        string[] groups = whole.Split([group, ' ', '\u00A0', '\u202F', '\'']);
        if (groups.Length > 1 && (groups[1..].Any(g => g.Length != 3) || groups[0].TrimStart('-', '+').Length is 0 or > 3))
        {
            return MissingValue.Instance;
        }

        string cleaned = string.Concat(groups) + fraction;
        if (decimalComma)
        {
            if (cleaned.Contains('.', StringComparison.Ordinal))
            {
                return MissingValue.Instance;
            }

            cleaned = cleaned.Replace(',', '.');
        }
        else if (cleaned.Contains(',', StringComparison.Ordinal))
        {
            return MissingValue.Instance;
        }

        return decimal.TryParse(cleaned, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent, CultureInfo.InvariantCulture, out decimal value)
            ? new NumberValue(value)
            : MissingValue.Instance;
    }

    private static Value Extract(CallContext ctx)
    {
        var regex = Pattern(ctx, 1);
        Match match;
        try
        {
            match = regex.Match(Text(ctx, 0));
        }
        catch (RegexMatchTimeoutException)
        {
            throw ctx.Error("this pattern took too long to match", 1, "simplify the pattern");
        }

        if (!match.Success)
        {
            return MissingValue.Instance;
        }

        Group found;
        switch (ctx[2])
        {
            case null:
                found = match.Groups.Count > 1 ? match.Groups[1] : match.Groups[0];
                break;
            case NumberValue { Unit: null, Value: var n } when n == decimal.Truncate(n) && n >= 0 && n < match.Groups.Count:
                found = match.Groups[(int)n];
                break;
            case TextValue name when regex.GroupNumberFromName(name.Value) >= 0:
                found = match.Groups[name.Value];
                break;
            default:
                throw ctx.Error("group must be the number or the name of a group in the pattern", 2,
                    $"this pattern has groups 0 to {match.Groups.Count - 1}; 0 is the whole match");
        }

        return found.Success ? new TextValue(found.Value) : MissingValue.Instance;
    }

    private static Regex Pattern(CallContext ctx, int index)
    {
        string pattern = Text(ctx, index);
        try
        {
            return new Regex(pattern, RegexOptions.CultureInvariant, RegexTimeout);
        }
        catch (ArgumentException ex)
        {
            throw ctx.Error($"this is not a valid pattern: {ex.Message}", index, "patterns are regular expressions, such as \"[0-9]+\"");
        }
    }

    private static Value Pad(CallContext ctx)
    {
        string text = ctx[0] is TextValue t ? t.Value : ValueText.ToText(ctx[0]!);
        if (ctx[1] is not NumberValue { Unit: null, Value: var w } || w != decimal.Truncate(w) || w < 0 || w > 10_000)
        {
            throw ctx.Error("width must be a whole number of characters", 1);
        }

        int width = (int)w;
        char fill = ' ';
        if (ctx[2] is not null)
        {
            fill = ctx[2] is TextValue { Value: [var c] } ? c : throw ctx.Error("char must be one character, such as \"0\"", 2);
        }

        string side = ctx[3] is null ? "left" : Text(ctx, 3);
        if (text.Length >= width)
        {
            return new TextValue(text);
        }

        return side switch
        {
            "left" => new TextValue(text.PadLeft(width, fill)),
            "right" => new TextValue(text.PadRight(width, fill)),
            "both" => new TextValue(text.PadLeft(text.Length + (width - text.Length) / 2, fill).PadRight(width, fill)),
            _ => throw ctx.Error($"side must be \"left\", \"right\" or \"both\", not \"{side}\"", 3),
        };
    }

    private static Value Format(CallContext ctx)
    {
        string pattern = Text(ctx, 1);
        try
        {
            string result = ctx[0] switch
            {
                NumberValue n => n.Value.ToString(pattern, CultureInfo.InvariantCulture),
                FloatValue f => f.Value.ToString(pattern, CultureInfo.InvariantCulture),
                DateValue d => d.Value.ToString(pattern, CultureInfo.InvariantCulture),
                DateTimeValue dt => dt.Value.ToString(pattern, CultureInfo.InvariantCulture),
                DurationValue span => span.Value.ToString(pattern, CultureInfo.InvariantCulture),
                PeriodValue p => p.Start.ToString(pattern, CultureInfo.InvariantCulture),
                UncertainValue u => u.Center.Value.ToString(pattern, CultureInfo.InvariantCulture) + " ± " + u.Error.ToString(pattern, CultureInfo.InvariantCulture),
                TextValue => throw ctx.Error("format() takes a number, date, datetime or duration; text is already text", 0, "for text use pad, upper or lower"),
                var other => throw ctx.Error($"format() cannot format a {other!.TypeName}", 0),
            };
            return new TextValue(result);
        }
        catch (FormatException)
        {
            throw ctx.Error($"\"{pattern}\" is not a pattern for a {ctx[0]!.TypeName}", 1,
                ctx[0] is DurationValue
                    ? "duration patterns escape separators: \"hh\\\\:mm\""
                    : "numbers: \"0.00\" or \"#,##0\"; dates: \"dd.MM.yyyy\"");
        }
    }

    private static Value Between(CallContext ctx)
    {
        var x = ctx[0]!;
        var span = ctx.Span;
        var at = new NameExpr(span, "x");
        bool Compare(BinaryOp op, Value a, Value b) => Operators.Apply(new BinaryExpr(span, op, at, at, span), a, b) is BoolValue { Value: true };
        return BoolValue.Of(Compare(BinaryOp.GreaterEqual, x, ctx[1]!) && Compare(BinaryOp.LessEqual, x, ctx[2]!));
    }

    private static Value Age(CallContext ctx)
    {
        var born = DateOf(ctx, 0);
        var on = ctx[1] is null ? DateOnly.FromDateTime(ctx.Interpreter.Clock()) : DateOf(ctx, 1);
        int years = on.Year - born.Year;
        if (on.Month < born.Month || (on.Month == born.Month && on.Day < born.Day))
        {
            years--;
        }

        return new NumberValue(years);
    }

    private static Value BusinessDays(CallContext ctx)
    {
        var start = DateOf(ctx, 0);
        var end = DateOf(ctx, 1);
        var holidays = new HashSet<DateOnly>();
        if (ctx[2] is not null)
        {
            if (ctx[2] is not ListValue list)
            {
                throw ctx.Error($"holidays must be a list of dates, got a {ctx[2]!.TypeName}", 2);
            }

            foreach (var item in list.Items)
            {
                holidays.Add(item switch
                {
                    DateValue d => d.Value,
                    MissingValue => DateOnly.MinValue,
                    _ => throw ctx.Error($"holidays must be a list of dates, but one is a {item.TypeName}", 2),
                });
            }
        }

        int sign = 1;
        if (end < start)
        {
            (start, end) = (end, start);
            sign = -1;
        }

        // whole weeks first, then the days left over
        int days = end.DayNumber - start.DayNumber + 1;
        int count = days / 7 * 5;
        for (var d = start.AddDays(days / 7 * 7); d <= end; d = d.AddDays(1))
        {
            if (d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday))
            {
                count++;
            }
        }

        foreach (var holiday in holidays)
        {
            if (holiday >= start && holiday <= end && holiday.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday))
            {
                count--;
            }
        }

        return new NumberValue(sign * count);
    }

    private static Value Schema(CallContext ctx)
    {
        if (ctx[0] is not TableValue table)
        {
            throw ctx.Error($"schema() needs a table, got a {ctx[0]!.TypeName}", 0);
        }

        var columns = table.Schema.Columns;
        var data = TableData.FromColumns(
            ["column", "type", "nullable"],
            [
                [.. columns.Select(c => (Value)new TextValue(c.Name))],
                [.. columns.Select(c => (Value)new TextValue(c.Type.Name))],
                [.. columns.Select(c => (Value)BoolValue.Of(c.Nullable))],
            ],
            [],
            rowCount: columns.Count);
        return new TableValue(new DataNode(ctx.Span, data), table.Engine);
    }

    private static DateOnly DateOf(CallContext ctx, int index) => ctx[index] switch
    {
        DateValue d => d.Value,
        DateTimeValue dt => DateOnly.FromDateTime(dt.Value),
        var other => throw ctx.Error($"expected a date, got a {other!.TypeName}", index),
    };

    private static string Text(CallContext ctx, int index) => ctx[index] switch
    {
        TextValue t => t.Value,
        var other => throw ctx.Error($"expected text, got a {other!.TypeName}", index),
    };
}
