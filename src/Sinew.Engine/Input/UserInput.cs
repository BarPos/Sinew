using System.Globalization;
using Sinew.Engine.Tables;
using Sinew.Types;

namespace Sinew.Engine.Input;

/// <summary>
/// Where answers to ask, confirm and choose come from. Without a terminal (CI, a scheduled task,
/// piped input, --no-input, or an embedding program that supplies none) nothing is asked.
/// </summary>
public abstract class UserInput
{
    /// <summary>No terminal: questions take their defaults.</summary>
    public static readonly UserInput None = new NoTerminal();

    public abstract bool IsInteractive { get; }

    /// <summary>Shows the prompt and returns the answer, or null when input has ended.</summary>
    public abstract string? Ask(string prompt);

    /// <summary>Shows the prompt and returns the answer without showing what is typed (for ask secret).</summary>
    public virtual string? AskHidden(string prompt) => Ask(prompt);

    /// <summary>Shows a line such as a list of choices or why an answer was not accepted.</summary>
    public abstract void Tell(string message);

    private sealed class NoTerminal : UserInput
    {
        public override bool IsInteractive => false;

        public override string? Ask(string prompt) => null;

        public override void Tell(string message)
        {
        }
    }
}

/// <summary>Answers taken from a list, echoed with their prompts; used by tests and by embedding programs.</summary>
public sealed class ScriptedInput(IEnumerable<string> answers, TextWriter echo) : UserInput
{
    private readonly Queue<string> _answers = new(answers);

    public override bool IsInteractive => true;

    public override string? Ask(string prompt)
    {
        echo.Write(prompt);
        if (_answers.Count == 0)
        {
            echo.WriteLine();
            return null;
        }

        string answer = _answers.Dequeue();
        echo.WriteLine(answer);
        return answer;
    }

    public override string? AskHidden(string prompt)
    {
        echo.Write(prompt);
        if (_answers.Count == 0)
        {
            echo.WriteLine();
            return null;
        }

        echo.WriteLine(SecretValue.Mask);
        return _answers.Dequeue();
    }

    public override void Tell(string message) => echo.WriteLine(message);
}

/// <summary>Turns text typed on the command line or at a prompt into a value of a declared type.</summary>
public static class TextConversion
{
    /// <summary>The value, or null with a reason when the text does not fit the type.</summary>
    public static Value? Convert(string text, SinewType type, out string? problem)
    {
        problem = null;
        string trimmed = text.Trim();
        switch (type)
        {
            case OptionalType optional:
                return trimmed.Length == 0 ? MissingValue.Instance : Convert(text, optional.Inner, out problem);
            case QuantityType quantity:
            {
                // 1500.50, or 1500.50 zl: the unit is optional, but must be the declared one
                string number = trimmed;
                string unitName = quantity.Unit.Name;
                if (number.EndsWith(unitName, StringComparison.Ordinal) && number.Length > unitName.Length)
                {
                    number = number[..^unitName.Length].TrimEnd();
                }

                var converted = Convert(number, quantity.Number, out problem);
                if (converted is NumberValue n)
                {
                    return n with { Unit = quantity.Unit };
                }

                if (problem is not null)
                {
                    problem = $"'{text}' is not an amount in {unitName}";
                }

                return null;
            }

            case SimpleType { TypeName: "secret" }:
                return new SecretValue("answer", text);
            case AnyType or PathType or SimpleType { TypeName: "text" }:
                return new TextValue(text);
            case IntType:
                if (CsvSource.TryParseNumber(trimmed, false, out decimal i) && i == decimal.Truncate(i))
                {
                    return new NumberValue(i);
                }

                problem = $"'{text}' is not a whole number";
                return null;
            case DecimalType dec:
                if (CsvSource.TryParseNumber(trimmed, false, out decimal d) || decimal.TryParse(trimmed, NumberStyles.Number, CultureInfo.InvariantCulture, out d))
                {
                    return new NumberValue(dec.Apply(d));
                }

                problem = $"'{text}' is not a number";
                return null;
            case FloatType:
                if (double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out double f))
                {
                    return new FloatValue(f);
                }

                problem = $"'{text}' is not a number";
                return null;
            case SimpleType { TypeName: "bool" }:
                switch (trimmed.ToLowerInvariant())
                {
                    case "true" or "yes" or "y":
                        return BoolValue.True;
                    case "false" or "no" or "n":
                        return BoolValue.False;
                    default:
                        problem = $"'{text}' is not true or false";
                        return null;
                }

            case SimpleType { TypeName: "date" }:
                if (CsvSource.TryParseDate(trimmed, out var date))
                {
                    return new DateValue(date);
                }

                problem = $"'{text}' is not a date like 2026-12-13";
                return null;
            case SimpleType { TypeName: "datetime" }:
                if (CsvSource.TryParseDateTime(trimmed, out var dateTime))
                {
                    return new DateTimeValue(dateTime);
                }

                problem = $"'{text}' is not a date and time like 2026-12-13T08:30";
                return null;
            default:
                problem = $"a {type.Name} cannot be typed in";
                return null;
        }
    }
}
