# Sinew

Sinew is a small interpreted language for loading tabular data, shaping it with pipelines, and turning it into charts, tables and text summaries. Programs are `.snw` files run by the `sinew` command, or typed into its REPL. The interpreter can also be embedded in any .NET program through the `BarPos.Sinew.Runtime` package.

```sinew
price: dec(2) = 10.005      # exact decimal, stored as 10.01
fn net(x) = x * 0.77

show 0.1 + 0.2 == 0.3       # true: numbers are exact decimals by default
show price | net            # 7.7077
print("Net: {round(price | net, 2)} zł")
```

## Status

Sinew is being built in six milestones. **Milestone 1 (core and skeleton)** is in place:

- The solution with every project, Native AOT for the `sinew` command, and the CI, release and docs workflows.
- Lexer and Pratt parser with a position on every token, and error messages that point at the failing token.
- Values (numbers, floats, text, bools, dates, lists, records, functions), bindings, functions with `=` or `do … end` bodies, `if`, and the pipe `a | f(b)`.
- Exact decimals with `dec(places, round: mode)` and the five rounding modes `nearest`, `even`, `up`, `down`, `zero`.
- The REPL, `sinew run`, `sinew new` and `sinew check`.
- Install scripts for macOS, Linux and Windows, `sinew update`, and a daily check for new releases.

Next: tables and the core verbs (milestone 2), then pictures and the first public release (milestone 3).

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
sinew new project reports   # create a project, then: cd reports && sinew run
sinew update                # update to the latest release
sinew --version
```

## Building from source

You need the .NET 10 SDK.

```sh
dotnet build
dotnet test
dotnet run --project src/Sinew.Cli -- run examples/hello.snw
```

Golden tests live in `tests/golden/cases`: each `.snw` file runs and its output is compared with the `.out` file next to it. After an intended change, regenerate them with `SINEW_UPDATE_GOLDEN=1 dotnet test` and review the diff.

## Layout

| Folder | What it holds |
| --- | --- |
| `src/Sinew.Syntax` | lexer, parser, syntax tree, error formatting |
| `src/Sinew.Types` | types, decimals and rounding (units and nullability from milestone 4) |
| `src/Sinew.Engine` | interpreter and built-in functions (tables from milestone 2) |
| `src/Sinew.Render` | how values are shown (charts from milestone 3) |
| `src/Sinew.Packages` | `sinew.toml`, `sinew new` (lockfile and registry from milestone 5) |
| `src/BarPos.Sinew.Sdk` | public plugin interfaces (NuGet) |
| `src/BarPos.Sinew.Runtime` | embedding API for C# programs (NuGet) |
| `src/Sinew.Cli` | the `sinew` command |
| `tests/unit`, `tests/golden` | unit tests and golden tests |
| `docs/` | documentation site source, published to [barpos.github.io/Sinew](https://barpos.github.io/Sinew) |

## Licence

MIT, see [LICENSE](LICENSE).
