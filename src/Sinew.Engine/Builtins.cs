using System.Globalization;
using Sinew.Types;

namespace Sinew.Engine;

/// <summary>
/// Built-in scalar functions. Table verbs and aggregates are registered by <see cref="Tables.Verbs"/>,
/// and questions by <see cref="Input.Questions"/>.
/// </summary>
public static class Builtins
{
    public static Environment CreateEnvironment()
    {
        var env = new Environment();
        void Add(string name, string[] parameters, Func<CallContext, Value> body)
            => env.Define(name, new BuiltinFunction(name, parameters, body));

        // io
        Add("print", ["...values"], ctx =>
        {
            ctx.Interpreter.Output.WriteLine(string.Join(" ", ctx.Rest.Select(ValueText.ToText)));
            return NothingValue.Instance;
        });

        // math
        Add("round", ["x", "places?", "mode?"], Round);
        Add("floor", ["x"], ctx => Number(ctx, 0) is { } d ? new NumberValue(decimal.Floor(d)) : new FloatValue(Math.Floor(Float(ctx, 0))));
        Add("ceil", ["x"], ctx => Number(ctx, 0) is { } d ? new NumberValue(decimal.Ceiling(d)) : new FloatValue(Math.Ceiling(Float(ctx, 0))));
        Add("abs", ["x"], ctx => Number(ctx, 0) is { } d ? new NumberValue(Math.Abs(d)) : new FloatValue(Math.Abs(Float(ctx, 0))));
        Add("clamp", ["x", "low", "high"], Clamp);
        Add("sqrt", ["x"], ctx =>
        {
            double x = AnyNumberAsDouble(ctx, 0);
            return x < 0 ? throw ctx.Error("sqrt of a negative number", 0) : new FloatValue(Math.Sqrt(x));
        });
        Add("log", ["x"], ctx =>
        {
            double x = AnyNumberAsDouble(ctx, 0);
            return x <= 0 ? throw ctx.Error("log needs a positive number", 0) : new FloatValue(Math.Log(x));
        });
        Add("exp", ["x"], ctx => new FloatValue(Math.Exp(AnyNumberAsDouble(ctx, 0))));
        Add("sin", ["x"], ctx => new FloatValue(Math.Sin(AnyNumberAsDouble(ctx, 0))));
        Add("cos", ["x"], ctx => new FloatValue(Math.Cos(AnyNumberAsDouble(ctx, 0))));
        Add("tan", ["x"], ctx => new FloatValue(Math.Tan(AnyNumberAsDouble(ctx, 0))));

        // conversions
        Add("float", ["x"], ToFloat);
        Add("decimal", ["x"], ToDecimal);
        Add("text", ["x"], ctx => new TextValue(ValueText.ToText(ctx[0]!)));
        Add("type_of", ["x"], ctx => new TextValue(ctx[0]!.TypeName));

        // text and collections
        Add("len", ["x"], ctx => ctx[0] switch
        {
            TextValue t => new NumberValue(t.Value.Length),
            ListValue l => new NumberValue(l.Items.Length),
            Tables.TableValue t => new NumberValue(t.Data.RowCount),
            RecordValue r => new NumberValue(r.Fields.Length),
            var other => throw ctx.Error($"len() needs text, a list or a record, got a {other!.TypeName}", 0),
        });
        Add("lower", ["text"], ctx => new TextValue(Text(ctx, 0).ToLowerInvariant()));
        Add("upper", ["text"], ctx => new TextValue(Text(ctx, 0).ToUpperInvariant()));
        Add("trim", ["text"], ctx => new TextValue(Text(ctx, 0).Trim()));
        Add("split", ["text", "separator"], ctx =>
        {
            string separator = Text(ctx, 1);
            if (separator.Length == 0)
            {
                throw ctx.Error("the separator cannot be empty", 1);
            }

            return new ListValue([.. Text(ctx, 0).Split(separator).Select(s => (Value)new TextValue(s))]);
        });
        Add("replace", ["text", "old", "new"], ctx =>
        {
            string old = Text(ctx, 1);
            if (old.Length == 0)
            {
                throw ctx.Error("the text to replace cannot be empty", 1);
            }

            return new TextValue(Text(ctx, 0).Replace(old, Text(ctx, 2), StringComparison.Ordinal));
        });
        Add("join", ["list", "separator?"], ctx =>
        {
            if (ctx[0] is not ListValue list)
            {
                throw ctx.Error($"join() needs a list, got a {ctx[0]!.TypeName}", 0);
            }

            string separator = ctx[1] is null ? "" : Text(ctx, 1);
            return new TextValue(string.Join(separator, list.Items.Select(ValueText.ToText)));
        });

        // time
        Add("today", [], _ => new DateValue(DateOnly.FromDateTime(DateTime.Now)));
        Add("now", [], _ => new DateTimeValue(DateTime.Now));
        foreach (var kind in Enum.GetValues<PeriodKind>())
        {
            string name = kind.ToString().ToLowerInvariant();
            Add(name, ["date"], ctx => ctx[0] switch
            {
                DateValue d => PeriodValue.Of(kind, d.Value),
                DateTimeValue dt => PeriodValue.Of(kind, DateOnly.FromDateTime(dt.Value)),
                PeriodValue p => PeriodValue.Of(kind, p.Start),
                var other => throw ctx.Error($"{name}() needs a date, got a {other!.TypeName}", 0),
            });
        }

        env.Define("missing", MissingValue.Instance);

        return env;
    }

    private static Value Round(CallContext ctx)
    {
        int places = 0;
        if (ctx[1] is not null)
        {
            decimal p = Number(ctx, 1) ?? throw ctx.Error("places must be a number", 1);
            if (p != decimal.Truncate(p) || p < 0 || p > Rounding.MaxPlaces)
            {
                throw ctx.Error($"places must be a whole number from 0 to {Rounding.MaxPlaces}", 1);
            }

            places = (int)p;
        }

        var mode = RoundingMode.Nearest;
        if (ctx[2] is not null && !Rounding.TryParseMode(Text(ctx, 2), out mode))
        {
            throw ctx.Error("unknown rounding mode", 2, "use one of: " + string.Join(", ", Rounding.ModeNames));
        }

        if (Number(ctx, 0) is { } d)
        {
            return new NumberValue(Rounding.Round(d, places, mode));
        }

        return new FloatValue(Math.Round(Float(ctx, 0), Math.Min(places, 15), Rounding.ToMidpointRounding(mode)));
    }

    private static Value Clamp(CallContext ctx)
    {
        if (Number(ctx, 0) is { } x)
        {
            decimal low = Number(ctx, 1) ?? throw ctx.Error("low must be a number like x", 1);
            decimal high = Number(ctx, 2) ?? throw ctx.Error("high must be a number like x", 2);
            if (low > high)
            {
                throw ctx.Error("low is greater than high");
            }

            return new NumberValue(Math.Clamp(x, low, high));
        }

        double fx = Float(ctx, 0);
        return new FloatValue(Math.Clamp(fx, Float(ctx, 1), Float(ctx, 2)));
    }

    private static Value ToFloat(CallContext ctx) => ctx[0] switch
    {
        NumberValue n => new FloatValue((double)n.Value),
        FloatValue f => f,
        TextValue t when double.TryParse(t.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) => new FloatValue(d),
        TextValue t => throw ctx.Error($"\"{t.Value}\" is not a number", 0),
        var other => throw ctx.Error($"cannot convert a {other!.TypeName} to float", 0),
    };

    private static Value ToDecimal(CallContext ctx)
    {
        switch (ctx[0])
        {
            case NumberValue n:
                return n;
            case FloatValue f:
                if (double.IsNaN(f.Value) || double.IsInfinity(f.Value))
                {
                    throw ctx.Error($"{ValueText.FormatFloat(f.Value)} has no decimal value", 0);
                }

                return new NumberValue((decimal)f.Value);
            case TextValue t:
                if (decimal.TryParse(t.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal d))
                {
                    return new NumberValue(d);
                }

                throw ctx.Error($"\"{t.Value}\" is not a number", 0);
            case var other:
                throw ctx.Error($"cannot convert a {other!.TypeName} to a number", 0);
        }
    }

    /// <summary>Returns the decimal value, or null when the argument is a float. Other types are errors.</summary>
    private static decimal? Number(CallContext ctx, int index) => ctx[index] switch
    {
        NumberValue n => n.Value,
        FloatValue => null,
        var other => throw ctx.Error($"expected a number, got a {other!.TypeName}", index),
    };

    private static double Float(CallContext ctx, int index) => ctx[index] switch
    {
        FloatValue f => f.Value,
        NumberValue => throw ctx.Error("cannot mix float and number in one call", index, "convert explicitly: float(x)"),
        var other => throw ctx.Error($"expected a number, got a {other!.TypeName}", index),
    };

    /// <summary>For functions that always return float (sqrt, log, trigonometry), a decimal argument is fine.</summary>
    private static double AnyNumberAsDouble(CallContext ctx, int index) => ctx[index] switch
    {
        FloatValue f => f.Value,
        NumberValue n => (double)n.Value,
        var other => throw ctx.Error($"expected a number, got a {other!.TypeName}", index),
    };

    private static string Text(CallContext ctx, int index) => ctx[index] switch
    {
        TextValue t => t.Value,
        var other => throw ctx.Error($"expected text, got a {other!.TypeName}", index),
    };
}
