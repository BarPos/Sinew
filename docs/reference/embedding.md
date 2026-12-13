---
title: Embedding in C#
parent: Reference
nav_order: 11
---

# Embedding in C#

The interpreter ships as the NuGet package `BarPos.Sinew.Runtime`, so any .NET program can run Sinew code and get values, tables and rendered charts back.

```sh
dotnet add package BarPos.Sinew.Runtime
```

```csharp
using BarPos.Sinew.Runtime;

using var engine = SinewEngine.Create(new SinewOptions
{
    ProjectPath = "reports",                       // its sinew.toml settings, packages and .env secrets
    Arguments   = ["data/sales.csv", "--top", "5"], // as after -- in sinew run
});
engine.SetVariable("since", new DateOnly(2026, 1, 1));

var result = engine.Run("sales = read csv \"data/sales.csv\"\nsales | where date >= $since | summarize n = count()");
if (!result.Success)
{
    Console.Error.WriteLine(result.Error!.Formatted);
}

var table = result.AsTable();                       // an Apache Arrow record batch
byte[] svg = engine.Render(result, OutputFormat.Svg);
```

One engine keeps its bindings between runs, like a REPL session. Dispose it to stop the plugin programs it started.

## Options

| Option | Meaning |
| --- | --- |
| `ProjectPath` | a project folder (or a folder inside one): settings, packages from `sinew.lock` and secrets from `.env` files are used; defaults to `BaseDirectory` |
| `BaseDirectory` | the folder relative file names are read from; defaults to the current folder |
| `Arguments` | the script's arguments, checked against its `args` block |
| `Environment` | also read secrets from `.env.<name>`, as `sinew run --env <name>` does |
| `Secrets` | secrets given by the program; they win over environment variables and `.env` files |
| `UserInput` | answers to `ask`, `confirm`, `choose` and `ask secret` |
| `Output`, `Notes` | where `print` and `show` write, and where readers' notes go; by default output is collected in `result.Output` |
| `CheckTypes` | type-check each program before it runs (the default) |
| `TerminalWidth`, `TerminalColor` | how charts drawn as text look |

## Live programs

`RunLive` runs a program the way `sinew watch` does: `watch` sources are followed and `live` bindings recomputed when they change. Call `Poll` a few times a second; it reads what changed and returns a summary, or null when nothing did.

```csharp
var live = engine.RunLive(File.ReadAllText("dashboard.snw"), "dashboard.snw");
if (!live.Result.Success) { Console.Error.WriteLine(live.Result.Error!.Formatted); return; }

while (!stopping)
{
    if (live.Poll() is { } update)
    {
        Redraw(live.Output);                // or live.Blocks: each statement's output, or its error
        Log($"{string.Join(", ", update.Changed)} changed; {update.Rerun} lines ran again");
    }

    await Task.Delay(250);
}
```

`live.Refresh()` reads every watched source now, whether it changed or not. A program with no `watch` lines has nothing to poll (`live.HasSources` is false).

## Questions

Without a `UserInput`, the engine behaves as if there is no terminal: `ask` and `choose` return their defaults, `confirm` returns `false`, and a question without a default stops the run. To answer questions, pass an `IUserInput`:

```csharp
sealed class DialogInput : IUserInput
{
    public bool IsInteractive => true;
    public string? Ask(string prompt) => MyDialogs.AskText(prompt);
    public string? AskHidden(string prompt) => MyDialogs.AskPassword(prompt); // for ask secret
    public void Tell(string message) => MyDialogs.Show(message);
}

using var engine = SinewEngine.Create(new SinewOptions { UserInput = new DialogInput() });
```

`ListedAnswers` answers from a list, in order, which suits tests: `new ListedAnswers(["2026-11-01", "yes"])`. An answer that does not fit the question's type is asked again, with the reason passed to `Tell`.

## Plugins

Plugins reference only `BarPos.Sinew.Sdk`, which holds the plugin interfaces and the `PluginHost` that runs them, so they do not depend on the runtime's internals. See [Packages and plugins](packages.md#writing-a-plugin).
