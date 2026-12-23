---
title: Embedding in C#
parent: Reference
nav_order: 17
---

# Embedding in C#

The interpreter ships as the NuGet package `BarPos.Sinew.Runtime`, so any .NET program can run Sinew code and get values, tables and rendered charts back.

```sh
dotnet add package BarPos.Sinew.Runtime
```

The package targets .NET 10. Each release is also published to GitHub Packages; to install from there, add the feed (GitHub asks for a token with the `read:packages` scope, even for public packages):

```sh
dotnet nuget add source https://nuget.pkg.github.com/BarPos/index.json --name barpos --username <your GitHub login> --password <token>
```

Versions are dates, such as `2026.12.13.4`, the same as the `sinew` release they come from.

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
| `UseKeychain` | whether `secret()` may read the OS keychain when a name is set nowhere else ([more](projects.md#in-the-keychain)); `true` by default |
| `UserInput` | answers to `ask`, `confirm`, `choose` and `ask secret` |
| `Output`, `Notes` | where `print` and `show` write, and where readers' notes go; by default output is collected in `result.Output` |
| `CheckTypes` | type-check each program before it runs (the default) |
| `TerminalWidth`, `TerminalColor` | how charts drawn as text look |
| `TerminalGraphics` | `"kitty"` or `"sixel"` to draw charts as images in those terminal protocols, `"auto"` to follow `[settings] graphics` or the terminal, or null for text ([more](show.md#pictures-in-the-terminal)) |
| `AllowRebinding` | lets a name be bound again, as in the REPL; programs bind each name once |
| `Shown` | called for each value `show` draws, after its text is written, with a `SinewShown`: its `Kind` (`chart`, `sparkline`, `picture`, `table`, `report`, `text`, or a plugin value's kind such as `styled_table`), its `Label`, the `Text` written, and `Render(ShownFormat.Svg, Png, Html or Markdown)`, which returns the value as that file's bytes or null when it has no such form. Editors use it to draw charts, pictures and styled tables themselves |

## The engine

| Member | Does |
| --- | --- |
| `SinewEngine.Create(options)` | a new engine with its own bindings |
| `Run(code, sourceName)`, `RunAsync(…)` | runs code and returns a `SinewResult`; `sourceName` appears in error messages. Cancelling the token passed to `RunAsync` stops the run before its next statement, function call or table verb; the task then fails with `OperationCanceledException`, and bindings made before that stay |
| `RunFile(path)` | reads a file and runs it; relative paths in it start from `BaseDirectory`, as for `Run` |
| `RunLive(code, sourceName)` | runs a program that watches its sources ([below](#live-programs)) |
| `Bindings` | the names bound at the top level, sorted, each a `SinewBinding` with its `Type`, `Unit` (for numbers with a unit), a one-line `Preview`, and for tables `Columns` and, once the table has run, `Rows`. Listing never runs a table |
| `GetTable(name)` | the rows of the table bound to `name` as an Arrow `RecordBatch`, running it first if needed; null when the name holds no table |
| `GetText(name)` | the whole value bound to `name` as the console prints it, over as many lines as it takes (a table shows its columns and first rows); null when the name is not bound |
| `Remove(name)`, `ClearBindings()` | remove one top-level binding, or all of them, as an IDE's environment pane does; built-in names stay. `Remove` returns false when the name was not bound |
| `BaseDirectory` | the folder relative paths start from; an editor sets it to the folder of the file it runs. Changing it keeps the bindings and the project |
| `ProjectDirectory`, `SolutionDirectory` | the folders `project_dir()` and `solution_dir()` return, or null |
| `SetVariable(name, value)` | makes a .NET value available to Sinew code as `name` or `$name` |
| `Render(result, format)`, `RenderAsync(…)` | the result's value as `Text`, `Svg`, `Png`, `Html`, `Csv`, `Markdown` or `Xlsx` bytes, as `save` writes them; throws `InvalidOperationException` when the value has no such form |
| `CheckCode(code)` | type-checks without running, with this engine's project and bindings; returns the first error or null |
| `SinewEngine.Check(code, sourceName, baseDirectory)` | the same, with no engine, as `sinew check` does |
| `SinewEngine.ListSnapshots(directory)`, `RemoveSnapshot(folder)` | the snapshots `sinew run --snapshot` kept for the project around `directory`, newest first, each a `SnapshotInfo` with its `Directory`, `Script`, `TakenAt`, `Arguments`, `Files` read, number of `Queries` and `PipedInputs`, and `Bytes`; `RemoveSnapshot` deletes one and refuses any other folder ([more](cli.md#snapshots-and-replay)) |
| `engine.Databases()`, `engine.DatabaseSchema(name)` | the databases under `[databases]`, each a `DatabaseInfo` with its `Name`, `Kind`, `Connection` as written, `MissingSecrets` and `Error`; and the tables and views of one, each a `DatabaseTable` with `Schema`, `Name`, `Kind` and `Columns`, or `InvalidOperationException` with the reason ([more](cli.md#databases)) |
| `SinewEngine.CachedQueries(directory)`, `ClearQueryCache(directory)` | the queries `read sql … cache` keeps for the project, newest first, each a `CachedQueryInfo` with `File`, `Database`, `Query`, `CachedAt`, `Rows` and `Bytes`; and deleting them |
| `SinewEngine.Version` | the version, such as `2026.12.13.4.02da81d` |

A `SinewResult` has `Success`, `Output` (what `print` and `show` wrote, when no `Output` writer was given), `Error`, `Value` (the last value as .NET: `decimal`, `double`, `string`, `bool`, `DateOnly`, `DateTime`, lists and dictionaries), `AsTable()` (the last value as an Arrow record batch, or null), `Display` (the last value as the REPL shows it) and `ShowedHelp` (the script printed its `--help` instead of running).

A `SinewError` has `Kind` (`syntax`, `type`, `runtime`, or `check` for a failed `expect`), `Message`, `Hint`, `SourceName`, `Line`, `Column` and `Formatted`, the message with the source line and a caret, as `sinew` prints it. `IsIncompleteInput` is true when the code only stopped because it ends early, such as a `do` without its `end`, which a REPL can use to ask for another line.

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
