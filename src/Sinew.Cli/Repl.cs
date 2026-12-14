using System.Text;
using BarPos.Sinew.Runtime;

namespace Sinew.Cli;

/// <summary>The interactive prompt. Unfinished input (an open bracket or do-block) continues on the next line.</summary>
internal static class Repl
{
    public static int Run()
    {
        bool interactive = !Console.IsInputRedirected;
        if (interactive)
        {
            Console.WriteLine($"Sinew {SinewEngine.Version}. Type :help for help, :quit to leave.");
        }

        var engine = SinewEngine.Create(new SinewOptions { Output = Console.Out, AllowRebinding = true, TerminalWidth = Program.TerminalWidth, TerminalColor = Program.TerminalColor, TerminalGraphics = Program.TerminalGraphics });
        var live = engine.StartInteractiveLive();
        var buffer = new StringBuilder();
        int inputNumber = 1;

        while (true)
        {
            if (interactive)
            {
                Console.Write(buffer.Length == 0 ? "> " : ". ");
            }

            string? line = Console.ReadLine();
            if (line is null)
            {
                if (buffer.Length > 0)
                {
                    Evaluate(engine, buffer.ToString(), inputNumber, forceComplete: true);
                }

                if (interactive && _exitCode is null)
                {
                    Console.WriteLine();
                }

                return _exitCode ?? 0;
            }

            if (buffer.Length == 0 && live.HasSources && live.Poll() is { Changed.Count: > 0 } update)
            {
                // watched files changed since the last input: their tables and the live bindings are fresh again
                Console.Error.WriteLine($"note: {string.Join(", ", update.Changed)} changed; watched tables and live values were read again");
            }

            if (buffer.Length == 0)
            {
                string trimmed = line.Trim();
                if (trimmed is ":quit" or ":q" or ":exit")
                {
                    return 0;
                }

                if (trimmed is ":help" or ":h")
                {
                    PrintHelp();
                    continue;
                }

                if (trimmed.Length == 0)
                {
                    continue;
                }
            }

            // An empty line ends unfinished input and shows the error.
            bool force = buffer.Length > 0 && line.Trim().Length == 0;
            buffer.AppendLine(line);
            if (Evaluate(engine, buffer.ToString(), inputNumber, force))
            {
                buffer.Clear();
                inputNumber++;
            }

            if (_exitCode is { } code)
            {
                return code; // exit(code) leaves the REPL
            }
        }
    }

    private static int? _exitCode;

    /// <summary>Returns false when the input is unfinished and more lines are needed.</summary>
    private static bool Evaluate(SinewEngine engine, string code, int inputNumber, bool forceComplete)
    {
        var result = engine.Run(code, $"<repl:{inputNumber}>");
        if (result.Error is { } error)
        {
            if (error.IsIncompleteInput && !forceComplete)
            {
                return false;
            }

            Console.Out.Flush();
            Console.Error.WriteLine(error.Formatted);
            if (engine.RunUpToFailure(code, error, $"<repl:{inputNumber}>") is var (partial, step) && partial.Display is { Length: > 0 } shown)
            {
                Console.Error.WriteLine($"up to the failing step (| {step.Split('\n')[0].Trim()}):");
                Console.WriteLine(shown);
            }

            return true;
        }

        if (result.ExitCode is { } exit)
        {
            _exitCode = exit;
            return true;
        }

        if (result.Display is { Length: > 0 } display)
        {
            Console.WriteLine(display);
        }

        return true;
    }

    private static void PrintHelp()
    {
        Console.WriteLine("""
            Type an expression to see its value, or bind a name with =.
              x = 0.1 + 0.2              exact decimals: x == 0.3 is true
              price: dec(2) = 10.005     stored as 10.01 (rounding rule: nearest)
              fn net(x) = x * 0.77       a function
              100 | net                  the pipe: net(100)
              t = read csv "sales.csv"   a table; then: t | where amount > 0 | top 5 by amount
            An unfinished line (open bracket, do-block) continues on the next line; an empty line ends it.
            :help shows this, :quit leaves.
            """);
    }
}
