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

    public override void Tell(string message) => Console.Error.WriteLine(message);
}
