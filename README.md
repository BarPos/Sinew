# Sinew

Sinew is a small interpreted language for data analysis and for drawing the results: it loads tabular data, shapes it with pipelines, and turns it into charts, tables and text summaries. Programs are `.snw` files run by the `sinew` command, or typed into its REPL. The interpreter can also be embedded in any .NET program through the `BarPos.Sinew.Runtime` package.

```sinew
sales   = read csv "data/sales.csv" as { amount: dec(2), date: date }
regions = read csv "data/regions.csv"

monthly =
  sales
  | where status == "paid"
  | join regions on region_id
  | group by month(date), region
  | summarize total = sum(amount), orders = count()
  | sort month

show monthly | top 5 by total

chart(monthly, x: month, y: total)
  + line(color: region)
  + points()
  | title "Paid revenue by region"
  | save "out/revenue.svg"
```

![A line chart of paid revenue by region](docs/images/revenue.svg)

## Status

Sinew is being built in six milestones. **Milestone 1 (core and skeleton)** is in place:

- The solution with every project, Native AOT for the `sinew` command, and the CI, release and docs workflows.
- Lexer and Pratt parser with a position on every token, and error messages that point at the failing token.
- Values (numbers, floats, text, bools, dates, lists, records, functions), bindings, functions with `=` or `do … end` bodies, `if`, and the pipe `a | f(b)`.
- Exact decimals with `dec(places, round: mode)` and the five rounding modes `nearest`, `even`, `up`, `down`, `zero`.
- The REPL, `sinew run`, `sinew new` and `sinew check`.
- Install scripts for macOS, Linux and Windows, `sinew update`, and a daily check for new releases.

**Milestone 2 (tables)** adds:

- `read csv`, which detects the delimiter, a decimal comma, the encoding (UTF-8 or Windows-1250) and the header row, and infers column types.
- The core verbs `where`, `select`, `derive`, `group by`, `summarize`, `sort`, `top`, `join`, `union`, `pivot`, `unpivot`, `distinct` and `window`, with aggregates, window functions and calendar periods such as `month(date)`.
- Column parameters (`fn f(t, value: column)`), so your own verbs read like the built-in ones.
- Tables held as Apache Arrow record batches, with lazy plans that push filters and column selection down to the reader.
- Launch arguments in an `args do … end` block with a generated `--help`, the questions `ask`, `confirm` and `choose`, `--no-input`, and `read csv stdin`.

**Milestone 3 (pictures)** adds:

- `show` rules that pick a picture from the shape of the data (sparkline, line, sorted bars, scatter or table), and `show … as` to pick one by name.
- Charts as values: `chart(table, x:, y:, color:)` plus layers (`line`, `points`, `area`, `bars`, `rule`, `text`, `errorbar`, `heat`), changed with `title`, `size`, `theme`, `labels`, `scale` and `facet`.
- `save` to SVG, PNG, an HTML page with the data, CSV or Markdown. PNG is drawn by Sinew's own renderer with an embedded font, so `sinew` stays a single file.
- Charts in the terminal, drawn with Unicode characters.
- A [reference](https://barpos.github.io/Sinew/reference/) for every verb, mark and function; each example in it runs as a test.

**Milestone 4 (trust)** adds:

- Units and currencies: `unit kg`, `unit g = kg / 1000`, `unit zl = currency "PLN"`. Amounts of the same kind convert, different kinds never mix, and `to … using rates` converts currencies with rates from code or `sinew.toml`.
- Optional columns (`number?`) and a missing-value policy: aggregates need `skip na` or `fill` when values are missing.
- A type checker that runs before any data is read, so a unit error or a misspelt column stops the run before a file is loaded.
- `expect` and `warn` checks on data, `explain` (where a value came from) and `why` (which input rows made a row).
- `sinew test`, for golden tests and `expect` checks, and a `sinew check` that type-checks.

**Milestone 5 (projects and packages)** adds:

- Solutions and projects in `sinew.toml` (read with Tomlyn), settings resolved from code, project, solution and defaults, and named `[tasks]`.
- Secrets in `.env` files, the `secret` type that never shows its value, `ask secret`, and `sinew secrets check`.
- Packages from the [SinewPackages](https://github.com/BarPos/SinewPackages) registry: `sinew add`, `remove`, `install`, `upgrade`, and `sinew.lock` with SHA-256 checks. `use money_tools` brings a package in.
- C# plugins built with `BarPos.Sinew.Sdk`, which run as separate programs so `sinew` stays a single file, and `sinew pack` for publishing.
- A public `IUserInput` and arguments in the embedding API.

Next: live data (milestone 6).

## Installing

```sh
# macOS and Linux
curl -fsSL https://github.com/BarPos/Sinew/releases/latest/download/install.sh | sh
```

```powershell
# Windows
irm https://github.com/BarPos/Sinew/releases/latest/download/install.ps1 | iex
```

The script asks whether to install for you alone or for everyone on the computer; running it again updates Sinew. So does `sinew update`. Once a day `sinew` checks GitHub for a newer release and says so at the top of its output; set `SINEW_NO_UPDATE_CHECK=1` to turn that off. Details are in the [docs](https://barpos.github.io/Sinew).

## Using it

```sh
sinew                       # open the REPL
sinew run examples/hello.snw
cd examples && sinew run revenue.snw
sinew run examples/monthly.snw --help
sinew new project reports   # create a project, then: cd reports && sinew run
sinew update                # update to the latest release
sinew --version
```

## Building from source

You need the .NET 10 SDK, version 10.0.405 or later (set in `global.json`).

```sh
dotnet build
dotnet test
dotnet run --project src/Sinew.Cli -- run examples/hello.snw
```

Golden tests live in `tests/golden/cases`: each `.snw` file runs and its output is compared with the `.out` file next to it. Optional files next to a case feed it: `.args` (one script argument per line), `.input` (one answer per line for `ask`, `confirm` and `choose`) and `.stdin` (piped input). After an intended change, regenerate them with `SINEW_UPDATE_GOLDEN=1 dotnet test` and review the diff.

## Layout

| Folder | What it holds |
| --- | --- |
| `src/Sinew.Syntax` | lexer, parser, syntax tree, error formatting |
| `src/Sinew.Types` | types, units, decimals and rounding |
| `src/Sinew.Engine` | interpreter, type checker, built-in functions, units, checks and lineage, tables (plans, optimizer, Arrow executor, CSV reader), arguments and questions |
| `src/Sinew.Render` | how values are shown: show rules, charts, SVG, PNG and terminal output |
| `src/Sinew.Packages` | `sinew.toml`, settings, `.env` secrets, lockfile, registry client, `sinew new` and `sinew pack` |
| `src/BarPos.Sinew.Sdk` | public plugin interfaces (NuGet) |
| `src/BarPos.Sinew.Runtime` | embedding API for C# programs (NuGet) |
| `src/Sinew.Cli` | the `sinew` command |
| `tests/unit`, `tests/golden` | unit tests and golden tests |
| `docs/` | documentation site source (`docs/images/make.snw` draws its pictures), published to [barpos.github.io/Sinew](https://barpos.github.io/Sinew) |

## Licence

MIT, see [LICENSE](LICENSE).
