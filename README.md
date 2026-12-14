# Sinew

[![CI](https://github.com/BarPos/Sinew/actions/workflows/ci.yml/badge.svg)](https://github.com/BarPos/Sinew/actions/workflows/ci.yml)
[![Latest release](https://img.shields.io/github/v/release/BarPos/Sinew)](https://github.com/BarPos/Sinew/releases/latest)
[![NuGet](https://img.shields.io/nuget/v/BarPos.Sinew.Runtime)](https://www.nuget.org/packages/BarPos.Sinew.Runtime)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue)](LICENSE)

**Sinew is a small language for data analysis and drawing the results.**

It loads tabular data, shapes it with pipelines, and turns it into charts, tables and text summaries. It is made for people who live between spreadsheets and scripts: analysts, admins and engineers who have CSV exports, spreadsheets, database queries and logs and need a report out of them. Sinew ships as a single native program for Windows, macOS and Linux, and it can be embedded in any .NET application.

**[Documentation](https://barpos.github.io/Sinew)** · **[Tutorials](https://barpos.github.io/Sinew/tutorials/)** · **[Reference](https://barpos.github.io/Sinew/reference/)** · **[Releases](https://github.com/BarPos/Sinew/releases)** · **[Packages](https://github.com/BarPos/SinewPackages)**

## A quick look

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

```text
monthly · 5 rows × 4 columns · from sales.csv, regions.csv
month    region    total  orders
month    text     number  number
-------  ------  -------  ------
2026-11  West    1577.68       3
2026-11  North   1359.47       2
2026-10  East    1350.91       2
2026-10  West    1296.66       3
2026-11  South   1144.35       2
```

![A line chart of paid revenue by region](docs/images/revenue.svg)

## Install

On macOS or Linux:

```sh
curl -fsSL https://github.com/BarPos/Sinew/releases/latest/download/install.sh | sh
```

On Windows, in PowerShell:

```powershell
irm https://github.com/BarPos/Sinew/releases/latest/download/install.ps1 | iex
```

The script asks whether to install for you alone or for everyone on the computer (pass `--user` or `--system`, or `-Scope User` or `-Scope Machine`, to skip the question). Builds exist for Windows, macOS and Linux on both x64 and Arm64, and the script picks the right one. You can also download a zip from the [releases page](https://github.com/BarPos/Sinew/releases) and put `sinew` on your `PATH`.

To update, run:

```sh
sinew update            # install the latest release
sinew update --check    # only say whether a newer one exists
```

Once a day `sinew` checks for a newer release and mentions it at the top of its output. Set `SINEW_NO_UPDATE_CHECK=1` to turn that off.

### Embedding in .NET

The interpreter is on NuGet (and GitHub Packages), so a C# program can run Sinew code and get values, Arrow tables and rendered charts back:

```sh
dotnet add package BarPos.Sinew.Runtime   # run Sinew from your program
dotnet add package BarPos.Sinew.Sdk       # write a C# plugin for Sinew
```

See [Embedding in C#](https://barpos.github.io/Sinew/reference/embedding.html).

## Using it

```sh
sinew                         # open the REPL
sinew run report.snw          # run a program
sinew watch dashboard.snw     # run, then redraw whenever a watched file or query changes
sinew run report.snw --help   # see the arguments a program takes
sinew check report.snw        # type-check without running
sinew test                    # run golden tests and expect checks
sinew new project reports     # start a project with a sinew.toml
```

## What you get

- **Exact decimals.** `0.1 + 0.2 == 0.3` is true. Money sums come out exact to the cent, and `dec(places, round: mode)` fixes the places and the rounding rule (`nearest`, `even`, `up`, `down` or `zero`).
- **Tables and pipelines.** `read csv` detects the delimiter, decimal comma, encoding and header row, and infers column types; a project can also set its decimal mark once in `sinew.toml`. Verbs such as `where`, `select`, `derive`, `group by`, `summarize`, `join`, `pivot`, `window` and `complete` (which adds the missing periods) pass a table along with `|`. Tables are held as Apache Arrow record batches, and filters and column choices are pushed down to the reader.
- **A small, readable language.** Names are bound once, `if` and `case` are expressions, and lambdas (`x => x * 2`) work with `map` and `filter`. Measurements can carry an error margin, `12.0 ± 0.4`, which arithmetic propagates and charts draw as error bars.
- **Units and currencies.** Write `unit kg`, `unit g = kg / 1000` or `unit eur = currency "EUR"`. Amounts of the same kind convert, different kinds never mix, and `to … using rates` converts money with rates from code or `sinew.toml`.
- **Checks you can trust.** A type checker runs before any data is read, so a misspelt column or a unit mistake stops the run before a file is loaded. `expect` and `warn` check the data, missing values need an explicit `skip na` or `fill`, `explain` shows where a value came from and `why` shows which input rows made a row.
- **Charts as values.** `chart(...)` plus layers (`line`, `points`, `area`, `bars`, `rule`, `text`, `errorbar`, `heat`), with titles, themes, scales and facets. `save` writes SVG, PNG, an HTML page, CSV, Markdown or an Excel workbook, and `show` draws charts right in the terminal, as pictures in terminals that speak the kitty or Sixel protocols and with Unicode characters everywhere else, picking a sensible picture from the shape of the data.
- **More sources.** `read xlsx` reads a sheet (or a cell range) of an Excel workbook without Excel installed. `read sql` queries PostgreSQL and SQLite with `@name` parameters; databases are named in `sinew.toml` so passwords stay in `.env`.
- **Reports.** `report "Title" do … end` collects `text`, pictures and `section`s into one document, and `describe` writes plain sentences computed from the data. Saved as HTML, a report is one self-contained page with hover values and a footer listing every source with its SHA-256.
- **Live data.** `watch` follows files, folders of files and queries; `live` bindings recompute only what depends on a change; and `sinew watch` turns a program into a terminal dashboard that redraws, and rewrites its saved reports, when the data changes.
- **Scripts that feel like tools.** An `args` block gives a program typed arguments and a generated `--help`. `ask`, `confirm` and `choose` ask questions, and `--no-input` makes runs safe for CI.
- **Projects and packages.** `sinew.toml` holds a project's settings, packages and named tasks. Secrets live in `.env` files and never show their value. `sinew add`, `install` and `upgrade` fetch packages from the [SinewPackages](https://github.com/BarPos/SinewPackages) registry, locked with SHA-256 checks in `sinew.lock`, and C# plugins extend the language without making `sinew` more than one file. Plugins in the registry add SQL Server, MySQL, Oracle and DuckDB to `read sql`, and read .ods, XML, fixed-width, .dbf, Stata and SPSS files.

## Learn more

- [Getting started](https://barpos.github.io/Sinew/getting-started.html): Sinew in five minutes.
- [Install and update](https://barpos.github.io/Sinew/install.html): install options, the six platforms, updating and uninstalling.
- [Tutorials](https://barpos.github.io/Sinew/tutorials/): a monthly sales report, money in several currencies, cleaning messy data, a script with arguments and tests, a live dashboard, and a project with packages.
- [Examples](https://barpos.github.io/Sinew/examples.html): short answers to common tasks such as top N, shares, running totals and pivots.
- [Reference](https://barpos.github.io/Sinew/reference/): the language, every verb, function, chart mark and command. Every example in it runs as a test.
- [`examples/`](examples): programs you can run straight from this repository.

## Building from source

You need the .NET 10 SDK, version 10.0.405 or later (set in `global.json`).

```sh
dotnet build
dotnet test
dotnet run --project src/Sinew.Cli -- run examples/hello.snw
```

Golden tests live in `tests/golden/cases`: each `.snw` file runs and its output is compared with the `.out` file next to it. Optional files next to a case feed it: `.args` (one argument per line), `.input` (one answer per line for questions) and `.stdin` (piped input). After an intended change, regenerate them with `SINEW_UPDATE_GOLDEN=1 dotnet test` and review the diff.

| Folder | What it holds |
| --- | --- |
| `src/Sinew.Syntax` | lexer, parser, syntax tree, error formatting |
| `src/Sinew.Types` | types, units, decimals and rounding |
| `src/Sinew.Engine` | interpreter, type checker, built-in functions, units, checks and lineage, tables, arguments and questions |
| `src/Sinew.Render` | show rules, charts, SVG, PNG and terminal output |
| `src/Sinew.Packages` | `sinew.toml`, settings, secrets, lockfile, registry client, `sinew new` and `sinew pack` |
| `src/BarPos.Sinew.Sdk` | public plugin interfaces (NuGet) |
| `src/BarPos.Sinew.Runtime` | embedding API for .NET programs (NuGet) |
| `src/Sinew.Cli` | the `sinew` command |
| `tests/unit`, `tests/golden` | unit tests and golden tests |
| `docs/` | source of [barpos.github.io/Sinew](https://barpos.github.io/Sinew) |

## Contributing

Bug reports, ideas and pull requests are welcome. Please open an [issue](https://github.com/BarPos/Sinew/issues) before starting anything bigger than a small fix, and read [CONTRIBUTING.md](CONTRIBUTING.md) for the setup and the rules for pull requests. To publish a package, open a pull request on [SinewPackages](https://github.com/BarPos/SinewPackages), or publish it from your own repository, starting from the [SinewCustomPackage](https://github.com/BarPos/SinewCustomPackage) template.

To report a security problem, please don't open a public issue: see [SECURITY.md](SECURITY.md).

## License

MIT, see [LICENSE](LICENSE).
