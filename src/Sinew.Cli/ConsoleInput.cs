using Sinew.Engine.Input;

namespace Sinew.Cli;

/// <summary>Asks questions in the terminal. Prompts go to stderr, so a script's output can still be redirected.</summary>
internal sealed class ConsoleInput : UserInput
{
    public override bool IsInteractive => true;

    public override string? Ask(string prompt)
    {
        Console.Out.Flush();
        Console.Error.Write(prompt);
        return Console.ReadLine();
    }

    /// <summary>Reads a line without echoing it; falls back to a plain line when the input is not a console.</summary>
    public override string? AskHidden(string prompt)
    {
        if (Console.IsInputRedirected)
        {
            return Ask(prompt);
        }

        Console.Out.Flush();
        Console.Error.Write(prompt);
        var text = new System.Text.StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            switch (key.Key)
            {
                case ConsoleKey.Enter:
                    Console.Error.WriteLine();
                    return text.ToString();
                case ConsoleKey.Backspace:
                    if (text.Length > 0)
                    {
                        text.Length--;
                    }

                    break;
                default:
                    if (key.Modifiers.HasFlag(ConsoleModifiers.Control) && key.Key is ConsoleKey.C or ConsoleKey.D)
                    {
                        Console.Error.WriteLine();
                        return null;
                    }

                    if (!char.IsControl(key.KeyChar))
                    {
                        text.Append(key.KeyChar);
                    }

                    break;
            }
        }
    }

    public override void Tell(string message) => Console.Error.WriteLine(message);
}
