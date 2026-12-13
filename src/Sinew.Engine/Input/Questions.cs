using Sinew.Engine.Tables;
using Sinew.Syntax;
using Sinew.Types;

namespace Sinew.Engine.Input;

/// <summary>
/// ask, confirm, choose and interactive(): questions for the person running the script. Answers are
/// checked against their type and asked again until valid. Without a terminal nothing is asked.
/// </summary>
public static class Questions
{
    public static void Register(Environment env)
    {
        void Add(string name, string[] parameters, Func<CallContext, Value> body)
            => env.Define(name, new BuiltinFunction(name, parameters, body));

        Add("interactive", [], ctx => BoolValue.Of(ctx.Interpreter.Input.IsInteractive));
        Add("ask", ["question", "type?", "default?"], ctx =>
        {
            string question = Question(ctx);
            SinewType? type = ctx[1] switch
            {
                null => null,
                TypeValue t => t.Type,
                var other => throw ctx.Error($"type must be a type such as int or date, got a {other.TypeName}", 1),
            };
            return Ask(ctx.Interpreter, question, type, ctx[2], ctx.Span);
        });
        Add("confirm", ["question", "default?"], ctx =>
        {
            string question = Question(ctx);
            bool fallback = ctx[1] switch
            {
                null => false,
                BoolValue b => b.Value,
                var other => throw ctx.Error($"the default must be true or false, got a {other.TypeName}", 1),
            };
            return Confirm(ctx.Interpreter.Input, question, fallback, ctx.Span);
        });
        Add("choose", ["question", "options", "default?"], ctx =>
        {
            string question = Question(ctx);
            var options = Options(ctx);
            return Choose(ctx.Interpreter.Input, question, options, ctx[2], ctx.Span, ctx.SpanOf(2));
        });
    }

    private static string Question(CallContext ctx) => ctx[0] is TextValue t
        ? t.Value
        : throw ctx.Error($"the question must be text, got a {ctx[0]!.TypeName}", 0);

    private static List<Value> Options(CallContext ctx)
    {
        List<Value> options = ctx[1] switch
        {
            ListValue list => [.. list.Items],
            TableValue table when table.Schema.Count == 1 => [.. table.Data.Column(0)],
            TableValue table => throw ctx.Error(
                $"choose needs a list or a table with one column; this table has {table.Schema.Count}",
                1,
                "pick the column first, as in t | distinct region"),
            var other => throw ctx.Error($"choose needs a list of options, got a {other!.TypeName}", 1),
        };
        options = [.. options.Where(o => o is not MissingValue)];
        if (options.Count == 0)
        {
            throw ctx.Error("choose has no options to offer", 1);
        }

        return options;
    }

    /// <summary>Asks for a value of <paramref name="type"/> (from the default, or text when neither is given).</summary>
    public static Value Ask(Interpreter interpreter, string question, SinewType? type, Value? fallback, TextSpan span)
    {
        type ??= fallback switch
        {
            NumberValue => DecimalType.Unscaled,
            FloatValue => FloatType.Instance,
            BoolValue => new SimpleType("bool"),
            DateValue => new SimpleType("date"),
            DateTimeValue => new SimpleType("datetime"),
            _ => new SimpleType("text"),
        };
        bool hidden = type is SimpleType { TypeName: "secret" };
        if (hidden && fallback is TextValue text)
        {
            fallback = new SecretValue(question, text.Value);
        }

        if (fallback is not null)
        {
            fallback = Interpreter.Coerce(fallback, type, span, "the default");
        }

        var input = interpreter.Input;
        if (!input.IsInteractive)
        {
            return fallback ?? throw SinewException.Runtime(
                $"cannot ask \"{question}\": there is no terminal to answer and no default",
                span,
                "give a default, or run the script in a terminal without --no-input");
        }

        string prompt = fallback is null ? $"{question}: " : $"{question} [{ValueText.ToText(fallback)}]: ";
        while (true)
        {
            string? answer = (hidden ? input.AskHidden(prompt) : input.Ask(prompt))
                ?? throw SinewException.Runtime($"no answer to \"{question}\": input ended", span);
            if (answer.Trim().Length == 0)
            {
                if (fallback is not null)
                {
                    return fallback;
                }

                input.Tell("  an answer is needed");
                continue;
            }

            var value = TextConversion.Convert(answer, type, out string? problem);
            if (value is not null)
            {
                return value is SecretValue secret ? secret with { Name = question } : value;
            }

            input.Tell($"  {problem}; please try again");
        }
    }

    private static BoolValue Confirm(UserInput input, string question, bool fallback, TextSpan span)
    {
        if (!input.IsInteractive)
        {
            return BoolValue.False;
        }

        string prompt = $"{question} {(fallback ? "[Y/n]" : "[y/N]")}: ";
        while (true)
        {
            string? answer = input.Ask(prompt) ?? throw SinewException.Runtime($"no answer to \"{question}\": input ended", span);
            switch (answer.Trim().ToLowerInvariant())
            {
                case "":
                    return BoolValue.Of(fallback);
                case "y" or "yes":
                    return BoolValue.True;
                case "n" or "no":
                    return BoolValue.False;
                default:
                    input.Tell("  please answer y or n");
                    break;
            }
        }
    }

    private static Value Choose(UserInput input, string question, List<Value> options, Value? fallback, TextSpan span, TextSpan defaultSpan)
    {
        if (fallback is not null && !options.Any(o => KeyComparer.Instance.Equals(o, fallback)))
        {
            throw SinewException.Runtime($"the default {ValueText.Repr(fallback)} is not one of the options", defaultSpan);
        }

        if (!input.IsInteractive)
        {
            return fallback ?? throw SinewException.Runtime(
                $"cannot ask \"{question}\": there is no terminal to answer and no default",
                span,
                "give a default, or run the script in a terminal without --no-input");
        }

        input.Tell($"{question}:");
        for (int i = 0; i < options.Count; i++)
        {
            input.Tell($"  {i + 1}) {ValueText.ToText(options[i])}");
        }

        string prompt = fallback is null ? $"Pick 1-{options.Count}: " : $"Pick 1-{options.Count} [{ValueText.ToText(fallback)}]: ";
        while (true)
        {
            string? answer = input.Ask(prompt) ?? throw SinewException.Runtime($"no answer to \"{question}\": input ended", span);
            string trimmed = answer.Trim();
            if (trimmed.Length == 0 && fallback is not null)
            {
                return fallback;
            }

            if (int.TryParse(trimmed, out int number) && number >= 1 && number <= options.Count)
            {
                return options[number - 1];
            }

            var byText = options.FirstOrDefault(o => string.Equals(ValueText.ToText(o), trimmed, StringComparison.OrdinalIgnoreCase));
            if (byText is not null)
            {
                return byText;
            }

            input.Tell($"  type a number from 1 to {options.Count}, or one of the options");
        }
    }
}
