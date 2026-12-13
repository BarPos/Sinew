# Sinew

Sinew is a small interpreted language for loading tabular data, shaping it with pipelines, and turning it into charts, tables and text summaries.

It is for people who live between spreadsheets and scripts: analysts, admins and engineers who have CSV exports, database queries and logs, and need a report out of them.

```sinew
sales = read csv "data/sales.csv" as { amount: dec(2), date: date }

sales
  | where status == "paid"
  | group by month(date)
  | summarize total = sum(amount)
  | chart(x: month, y: total) + bars()
  | save "out/monthly.svg"
```

![A line chart of paid revenue by region, made with Sinew](images/revenue.svg)

Sinew is young: tests, units, reports and packages arrive in later releases.

## Install

On macOS or Linux:

```sh
curl -fsSL https://github.com/BarPos/Sinew/releases/latest/download/install.sh | sh
```

On Windows, in PowerShell:

```powershell
irm https://github.com/BarPos/Sinew/releases/latest/download/install.ps1 | iex
```

The script asks whether to install Sinew for you alone or for everyone on the computer:

| | Just you | Everyone on the computer |
| --- | --- | --- |
| macOS, Linux | `~/.local/bin` | `/usr/local/bin` (uses `sudo`) |
| Windows | `%LOCALAPPDATA%\Programs\Sinew` | `%ProgramFiles%\Sinew` (asks for administrator) |

To skip the question, pass `--user` or `--system` to `install.sh`, or `-Scope User` or `-Scope Machine` to `install.ps1` (or set `SINEW_INSTALL_SCOPE`). `--version` and `-Version` install a given version instead of the latest. Builds exist for Windows x64, Linux x64 and Arm64, and macOS on Apple silicon; Windows on Arm runs the x64 build.

You can also download the zip for your platform from the [releases page](https://github.com/BarPos/Sinew/releases), unpack it and put `sinew` on your `PATH`. Check it with:

```sh
sinew --version
```

## Update

```sh
sinew update            # install the latest release in place of this one
sinew update --check    # only say whether a newer release exists
```

Running the install script again does the same. When Sinew is installed for everyone, update it with `sudo sinew update`, or from a terminal opened as administrator on Windows.

Once a day, `sinew` asks GitHub whether a newer release exists. If one does, every run starts with a one-line notice until you update. The notice goes to standard error and only appears at a terminal, never in CI (`CI` is set) or when output is redirected. Set `SINEW_NO_UPDATE_CHECK=1` to turn the check off.

Next: [Getting started](getting-started.md), then the [reference](reference/index.md).
