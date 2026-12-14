using System.Collections.Immutable;
using Sinew.Engine.Charts;
using Sinew.Engine.Tables;
using Sinew.Syntax;
using Sinew.Types;

namespace Sinew.Engine;

/// <summary>
/// Unit expressions (<c>kg / 1000</c> in a unit declaration, <c>zl</c> in <c>to zl</c>) and the
/// <c>to</c> function, which converts quantities and, with exchange rates, currencies.
/// </summary>
public static class UnitArithmetic
{
    public const string ToUsage = "x | to kg, or x | to zl using rates";

    public static void Register(Environment env)
        => env.Define("to", new SyntaxFunction("to", ToUsage, To));

    /// <summary>A unit expression: names of units, numbers, * and /. Returns the unit and a scale factor.</summary>
    public static (Unit? Unit, Ratio Scale) Evaluate(Interpreter interpreter, Expr expr) => Evaluate(interpreter.Units, expr);

    /// <summary>A unit expression evaluated against <paramref name="units"/>.</summary>
    public static (Unit? Unit, Ratio Scale) Evaluate(UnitScope units, Expr expr)
    {
        switch (expr)
        {
            case NameExpr name:
                if (!units.TryGet(name.Name, out var unit))
                {
                    throw UnknownUnit(units, name.Name, name.Span);
                }

                return (Unit.Of(unit), Ratio.One);
            case NumberExpr number:
                return (number.Unit is null ? null : TypeResolver.ResolveUnit(number.Unit, units, inType: false), new Ratio(number.Value, 1));
            case BinaryExpr { Op: BinaryOp.Multiply or BinaryOp.Divide } binary:
            {
                var (leftUnit, leftScale) = Evaluate(units, binary.Left);
                var (rightUnit, rightScale) = Evaluate(units, binary.Right);
                int sign = binary.Op == BinaryOp.Divide ? -1 : 1;
                var parts = (leftUnit?.Parts ?? []).Concat((rightUnit?.Parts ?? []).Select(p => (p.Unit, p.Power * sign)));
                var scale = sign == 1 ? leftScale * rightScale : leftScale / rightScale;
                if (scale.Denominator == 0)
                {
                    throw SinewException.Runtime("division by zero", binary.Right.Span);
                }

                return (Unit.From(parts), scale);
            }

            default:
                throw SinewException.Runtime("a unit is made of unit names, numbers, * and /", expr.Span, "for example: kg / 1000, or km / h");
        }
    }

    public static SinewException UnknownUnit(UnitScope units, string name, TextSpan span)
    {
        var known = units.Names.ToList();
        return new SinewException(
            ErrorKind.Type,
            $"unknown unit '{name}'",
            span,
            Suggestions.DidYouMean(name, known) ?? (known.Count == 0 ? $"declare it first: unit {name}" : "units: " + string.Join(", ", known)));
    }

    /// <summary>The unit written in <c>to zl</c>: plain unit names with * and /, no numbers.</summary>
    public static Unit TargetUnit(Interpreter interpreter, Expr expr) => TargetUnit(interpreter.Units, expr);

    public static Unit TargetUnit(UnitScope units, Expr expr)
    {
        var (unit, scale) = Evaluate(units, expr);
        if (unit is null || scale != Ratio.One)
        {
            throw SinewException.Runtime("to needs a unit, such as kg or zl", expr.Span, $"usage: {ToUsage}");
        }

        return unit;
    }

    /// <summary><c>unit kg</c>, <c>unit g = kg / 1000</c>, <c>unit zl = currency "PLN"</c>.</summary>
    public static void Declare(UnitScope units, UnitStatement statement, bool allowRebinding)
    {
        if (units.Contains(statement.Name) && !allowRebinding)
        {
            throw SinewException.Runtime($"unit '{statement.Name}' is already declared", statement.NameSpan, "each unit is declared once");
        }

        if (statement.Currency is { } code)
        {
            units.Define(UnitDefinition.ForCurrency(statement.Name, code));
            return;
        }

        if (statement.Definition is null)
        {
            units.Define(UnitDefinition.Base(statement.Name));
            return;
        }

        var (unit, scale) = Evaluate(units, statement.Definition);
        if (unit is null)
        {
            throw SinewException.Runtime("a unit is defined from other units", statement.Definition.Span, "write: unit g = kg / 1000");
        }

        units.Define(UnitDefinition.Derived(statement.Name, unit, scale));
    }

    private static Value To(SyntaxCall call)
    {
        var positional = call.Arguments.Where(a => a.IsPositional).ToList();
        var named = call.Arguments.Where(a => !a.IsPositional).ToList();
        foreach (var argument in named.Where(a => a.Name != "using"))
        {
            throw call.Error($"to does not take '{argument.Name}'", argument.Span);
        }

        Value input;
        Expr unitExpr;
        if (call.Input is { } piped)
        {
            if (positional.Count != 1)
            {
                throw call.Error("to needs one unit", positional.Count > 1 ? positional[1].Span : null);
            }

            input = piped;
            unitExpr = positional[0].Value;
        }
        else
        {
            if (positional.Count != 2)
            {
                throw call.Error("to needs a value and a unit");
            }

            input = call.Interpreter.Evaluate(positional[0].Value, call.Env);
            unitExpr = positional[1].Value;
        }

        var target = TargetUnit(call.Interpreter, unitExpr);
        var rates = named.Count == 0 ? null : new Rates(call.Interpreter, call.Interpreter.Evaluate(named[0].Value, call.Env), named[0].Value.Span);
        return Convert(call.Interpreter, input, target, rates, call.Span);
    }

    /// <summary>
    /// Inside a table verb (<c>derive pln = amount | to zl using rates</c>), <c>to</c> becomes a function of
    /// one value: the unit and the rates are worked out once.
    /// </summary>
    public static BuiltinFunction BindTo(Interpreter interpreter, Environment env, IReadOnlyList<Argument> arguments, bool piped, TextSpan span)
    {
        var positional = arguments.Where(a => a.IsPositional).ToList();
        int unitAt = piped ? 0 : 1;
        if (positional.Count != unitAt + 1)
        {
            throw SinewException.Runtime(piped ? "to needs one unit" : "to needs a value and a unit", span, $"usage: {ToUsage}");
        }

        var target = TargetUnit(interpreter, positional[unitAt].Value);
        var usingArgument = arguments.FirstOrDefault(a => a.Name == "using");
        var rates = usingArgument is null ? null : new Rates(interpreter, interpreter.Evaluate(usingArgument.Value, env), usingArgument.Value.Span);
        return new BuiltinFunction("to", ["x"], ctx => Convert(interpreter, ctx[0]!, target, rates, span));
    }

    /// <summary>Converts a quantity (or a list of them, or a sum of currencies) to <paramref name="target"/>.</summary>
    public static Value Convert(Interpreter interpreter, Value value, Unit target, Rates? rates, TextSpan span)
    {
        switch (value)
        {
            case MissingValue:
                return value;
            case ListValue list:
                return new ListValue([.. list.Items.Select(v => Convert(interpreter, v, target, rates, span))]);
            case MixedMoneyValue mixed:
            {
                decimal total = 0;
                foreach (var amount in mixed.Amounts)
                {
                    total += ((NumberValue)Convert(interpreter, amount, target, rates, span)).Value;
                }

                return new NumberValue(total, target);
            }

            case NumberValue { Unit: null }:
                throw SinewException.Runtime(
                    "this number has no unit to convert from",
                    span,
                    $"give it a unit first, as in 5 {target.Name}");
            case NumberValue n when n.Unit!.SameDimension(target):
                return new NumberValue(n.Unit.ConvertTo(n.Value, target), target);
            case NumberValue n when n.Unit!.Currency is { } from && target.Currency is { } to:
            {
                rates ??= interpreter.ProjectRates ??= Rates.FromProject(interpreter, span);
                decimal inBase = n.Value * rates.RateOf(from, span);
                decimal rate = rates.RateOf(to, span);
                return new NumberValue(rate == 1 ? inBase : inBase / rate, target);
            }

            case NumberValue n:
                throw SinewException.Runtime($"cannot convert {n.Unit!.Name} to {target.Name}: they measure different things", span);
            default:
                throw SinewException.Runtime($"to converts amounts with units, not a {value.TypeName}", span);
        }
    }
}

/// <summary>
/// Exchange rates: a table with a <c>currency</c> column (codes such as EUR) and a <c>rate</c>
/// column (what one unit is worth in the base currency), or a record such as <c>{ EUR: 4.28 }</c>.
/// The base currency, set in sinew.toml or listed with rate 1, needs no row.
/// </summary>
public sealed class Rates
{
    private readonly ImmutableDictionary<string, decimal> _rates;
    private readonly string? _base;
    private readonly string _what;

    public Rates(Interpreter interpreter, Value value, TextSpan span, string what = "the rates")
    {
        _base = interpreter.CurrencyBase;
        _what = what;
        var rates = ImmutableDictionary.CreateBuilder<string, decimal>(StringComparer.Ordinal);
        switch (value)
        {
            case RecordValue record:
                foreach (var (code, rate) in record.Fields)
                {
                    rates[code] = RateValue(rate, span, code);
                }

                break;
            case TableValue table:
            {
                var schema = table.Schema;
                if (!schema.Has("currency") || !schema.Has("rate"))
                {
                    throw SinewException.Runtime(
                        "an exchange-rate table needs the columns currency and rate",
                        span,
                        "currency holds codes such as EUR; rate is what one unit is worth in the base currency");
                }

                var data = table.Data;
                var codes = data.Column("currency");
                var values = data.Column("rate");
                for (int i = 0; i < data.RowCount; i++)
                {
                    if (codes[i] is TextValue code)
                    {
                        rates[code.Value.Trim().ToUpperInvariant()] = RateValue(values[i], span, code.Value);
                    }
                }

                break;
            }

            default:
                throw SinewException.Runtime(
                    $"exchange rates are a table or a record, not a {value.TypeName}",
                    span,
                    "for example: read csv \"rates.csv\", or { EUR: 4.28 }");
        }

        _rates = rates.ToImmutable();
    }

    private static decimal RateValue(Value value, TextSpan span, string code) => value switch
    {
        NumberValue { Value: > 0 } n => n.Value,
        _ => throw SinewException.Runtime($"the rate for {code} must be a number above 0, not {ValueText.Repr(value)}", span),
    };

    public decimal RateOf(string code, TextSpan span)
    {
        if (_rates.TryGetValue(code, out decimal rate))
        {
            return rate;
        }

        if (code == _base)
        {
            return 1;
        }

        throw SinewException.Runtime(
            $"{_what} have no rate for {code}",
            span,
            _base is null ? $"add a row for {code}, or set the base currency: [currency] base = \"{code}\" in sinew.toml" : $"add a row for {code}");
    }

    /// <summary>The rates named in sinew.toml: <c>[currency] rates = "data/rates.csv"</c>.</summary>
    public static Rates FromProject(Interpreter interpreter, TextSpan span)
    {
        if (interpreter.CurrencyRatesFile is not { } file)
        {
            throw SinewException.Runtime(
                "there are no exchange rates to convert with",
                span,
                "write: x | to zl using rates, or set [currency] rates = \"rates.csv\" in sinew.toml");
        }

        if (!File.Exists(file))
        {
            throw SinewException.Runtime($"the exchange-rate file from sinew.toml was not found: {file}", span);
        }

        var source = CsvSource.FromFile(file, Path.GetFileName(file), new CsvOptions(DecimalComma: interpreter.CsvDecimalComma), [], span, interpreter.Tables.Notes);
        var table = new TableValue(new ScanNode(span, source), interpreter.Tables);
        return new Rates(interpreter, table, span, Path.GetFileName(file));
    }
}
