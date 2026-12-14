using System.Globalization;
using System.Text;
using BarPos.Sinew.Runtime;

namespace Sinew.Cli;

/// <summary>
/// <c>sinew watch [file]</c>: runs the file once, then checks its watched files and queries four times a
/// second. When one changes, the live bindings that use it are recomputed and the statements that show,
/// save or check them run again. At a terminal the output is a dashboard that redraws in place; when the
/// output is redirected each update is appended after a dated rule.
/// </summary>
internal static class WatchCommand
{
    private const string AlternateScreen = "\u001b[?1049h";
    private const string MainScreen = "\u001b[?1049l";
    private const string Home = "\u001b[H\u001b[2J";
    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(250);

    public static int Run(SinewEngine engine, string file, string display)
    {
        var live = engine.RunLive(File.ReadAllText(file), display);
        if (live.Result.Error is { } error)
        {
            Console.Out.Write(live.Output);
            Console.Out.Flush();
            Console.Error.WriteLine(error.Formatted);
            return 1;
        }

        if (live.Result.ShowedHelp || live.Result.ExitCode is not null)
        {
            Console.Out.Write(live.Output);
            return live.Result.ExitCode ?? 0;
        }

        if (!live.HasSources)
        {
            Console.Out.Write(live.Output);
            Console.Error.WriteLine($"note: {display} watches nothing, so there is nothing to redraw; add a line such as watch \"data/*.csv\" as data");
            return 0;
        }

        bool dashboard = !Console.IsOutputRedirected;
        bool color = Program.TerminalColor;
        using var stop = new ManualResetEventSlim();
        ConsoleCancelEventHandler onCancel = (_, e) =>
        {
            e.Cancel = true;
            stop.Set();
        };
        Console.CancelKeyPress += onCancel;
        try
        {
            if (dashboard)
            {
                Console.Out.Write(AlternateScreen);
            }

            Draw(live, display, null, dashboard, color);
            while (!stop.Wait(Tick))
            {
                if (live.Poll() is { } update)
                {
                    Draw(live, display, update, dashboard, color);
                }
            }
        }
        finally
        {
            Console.CancelKeyPress -= onCancel;
            if (dashboard)
            {
                Console.Out.Write(MainScreen);
                Console.Out.Write(live.Output);
            }

            Console.Out.Flush();
        }

        return 0;
    }

    private static void Draw(SinewLive live, string display, SinewLiveUpdate? update, bool dashboard, bool color)
    {
        string time = DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        string what = update is null ? "started" : $"updated ({string.Join(", ", update.Changed)} changed)";
        string header = $"sinew watch {display} · watching {string.Join(", ", live.Sources)} · {what} {time} · Ctrl+C stops";
        var sb = new StringBuilder();
        if (dashboard)
        {
            sb.Append(Home).Append(color ? $"\u001b[2m{header}\u001b[0m" : header).Append("\n\n");
        }
        else if (update is not null)
        {
            sb.Append($"\n── {what} {time} ──\n");
        }

        foreach (var block in live.Blocks)
        {
            if (block.Error is { } error)
            {
                sb.Append(color ? $"\u001b[31m{error.Formatted}\u001b[0m" : error.Formatted).Append('\n');
            }
            else
            {
                sb.Append(block.Output);
            }
        }

        foreach (string note in update?.Notes ?? [])
        {
            sb.Append(color ? $"\u001b[2m{note}\u001b[0m" : note).Append('\n');
        }

        Console.Out.Write(sb.ToString());
        Console.Out.Flush();
    }
}
