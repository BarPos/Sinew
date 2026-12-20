---
title: Projects and settings
parent: Reference
nav_order: 15
---

# Projects and settings
{: .no_toc }

A project is a folder with a `sinew.toml` file. It names the program to run, the packages it uses, its settings and its tasks. A solution groups several projects that share settings, one lockfile and one `.sinew` folder.

1. TOC
{:toc}

## Creating one

```sh
sinew new project reports      # a project: sinew.toml, src/main.snw, .gitignore, .env.example
sinew new solution sales       # a solution: sinew.toml with [solution]
sinew new package money-tools  # a package others can use: sinew.toml with [package], src/lib.snw
sinew new plugin pdf-export    # a C# plugin: see Packages
```

Every `sinew new` adds `.sinew/`, `.env` and `.env.*` to `.gitignore` (but not `.env.example`), and creates `.env.example` for the names of the secrets the folder needs. `sinew.lock` is not ignored: commit it.

## A solution

```text
sales-analytics/            # solution
  sinew.toml
  sinew.lock                # one lockfile for every member
  .env
  .sinew/                   # packages and build output, git-ignored
  reports/                  # project
    sinew.toml
    src/main.snw
  common/                   # project used by reports as a library
    sinew.toml
    src/dates.snw
```

```toml
# sales-analytics/sinew.toml
[solution]
name    = "sales-analytics"
members = ["reports", "common"]

[settings]
locale   = "pl-PL"
timezone = "Europe/Warsaw"

[numbers]
round = "nearest"

[currency]
base  = "PLN"
rates = "data/rates.csv"

[rules]
strict         = true
repl_partial   = true
require_expect = false
```

A project belongs to the solution above it only when the solution lists it in `members`. `sinew new project` run in the solution folder adds the new project to `members` for you. A project that sits in the solution's folder but is not listed gets none of its settings, and `sinew run` warns about it.

Every member gets the solution's settings. A setting the project writes in its own `sinew.toml` wins over the solution's for that project only; settings it does not write keep the solution's values. `sinew run file.snw` uses the project the file is in, so `sinew run reports/src/main.snw` from the solution folder runs with the reports project's settings. Relative file names in the script still start at the folder you run it from.

Run `sinew` commands from a project folder; `sinew install`, `sinew build` and `sinew check` in the solution folder cover every member.

## A project

```toml
# sales-analytics/reports/sinew.toml
[project]
name    = "reports"
version = "1.2.0"
entry   = "src/main.snw"                # what sinew run runs

[dependencies]
charts-extra = "^2.1"                    # from the registry
pdf-export   = "1.0"                     # a C# plugin, same syntax
common       = { path = "../common" }    # a project in this solution

[tasks]
monthly = "run src/monthly.snw -- --out out/"
ci      = "check && test"

[paths]                                  # defaults shown
packages = ".sinew/packages"
build    = ".sinew/build"
```

A project used through a `path` dependency, such as `common`, works as a package: every `.snw` file in its `src/` folder, except its own `entry`, is part of it.

## Settings

Settings are resolved from the most specific source: a value written in code beats the project's `sinew.toml`, which beats the solution's, which beats Sinew's defaults.

| Table | Key | Default | Meaning |
| --- | --- | --- | --- |
| `[settings]` | `locale` | `"en-US"` | the locale of the data; when it writes numbers with a decimal comma (`"pl-PL"`, `"de-DE"` …), CSV files are read that way |
| `[settings]` | `decimal` | `"auto"` | the decimal mark of CSV files: `","`, `"."`, or `"auto"` to detect it per file; it beats `locale` |
| `[settings]` | `graphics` | `"auto"` | how `show` draws charts at a terminal: `"blocks"` (text), `"kitty"`, `"sixel"`, or `"auto"` to detect it ([more](show.md#pictures-in-the-terminal)) |
| `[settings]` | `timezone` | local time | the time zone of `today()` and `now()`, such as `"Europe/Warsaw"` |
| `[numbers]` | `round` | `"nearest"` | how `dec(n)` rounds when no `round:` is written: `nearest`, `even`, `up`, `down` or `zero` |
| `[currency]` | `base` | none | the currency whose rate is 1 |
| `[currency]` | `rates` | none | the exchange-rate file `to` uses when no `using` is written ([more](units.md#currencies-and-exchange-rates)) |
| `[rules]` | `strict` | `true` | a type error stops `sinew run`; with `false` it is printed as a warning and the program runs |
| `[rules]` | `repl_partial` | `true` | when a pipeline fails in the REPL, the result up to the failing step is shown |
| `[rules]` | `require_expect` | `false` | a program that saves a file must have at least one `expect` |
| `[paths]` | `packages` | `.sinew/packages` | where packages are unpacked |
| `[paths]` | `build` | `.sinew/build` | where `sinew build` and `sinew pack` write |

`[databases]` names databases for `read sql` and `watch sql`: each key is a name, each value a connection string in which `${NAME}` is filled from [secrets](#secrets). A SQLite path is relative to the `sinew.toml`. See [SQL databases](readers.md#naming-the-database).

```toml
[databases]
clinic = "postgres://reports:${CLINIC_PASSWORD}@db.example.com/clinic"
local  = "data/clinic.db"
```

Paths are relative to the `sinew.toml` that sets them. A key Sinew does not know is reported as a warning when the program runs, so a misspelt setting is not silently ignored.

## Tasks

A task is a named list of `sinew` commands separated by `&&`. Each runs in the folder of the `sinew.toml` that defines it, and the task stops at the first one that fails.

```sh
sinew task            # lists the tasks
sinew task ci         # runs: sinew check, then sinew test
```

Words after the task name are added to each command of the task.

## Secrets

Secrets live in `.env` files next to `sinew.toml`, one `NAME=value` per line:

```sh
# .env (never committed)
DB_URL=postgres://reports:s3cret@db.example.com/sales
API_KEY="key with spaces"
```

Files are read in this order, later ones winning: `.env`, `.env.local`, then `.env.<environment>` when the program runs with `sinew run --env <environment>` (so `--env prod` reads `.env.prod`). In a solution, the solution's files are read first and the project's after them. Real environment variables beat every file, which is how CI and servers pass secrets.

### In the keychain

A secret can also live in the computer's own password store instead of a file: the macOS Keychain, the Windows Credential Manager, or on Linux the Secret Service (GNOME Keyring or KWallet, through `secret-tool` from libsecret). Sinew reads it there only when the name is set neither in the environment nor in a `.env` file.

```sh
sinew secrets set DB_URL              # asks for the value without showing it
sinew secrets set DB_URL --env prod   # only for sinew run --env prod
echo "$TOKEN" | sinew secrets set API_KEY
sinew secrets remove DB_URL
```

Entries belong to the folder of the project, or of the solution when there is one, so two projects can keep different values under the same name. A value stored for an environment wins over one stored for all. Set `SINEW_KEYCHAIN=off` to stop Sinew from looking there, for example on a build server.

`secret("NAME")` returns a value of the `secret` type. It can be passed to readers and plugins, but it is never shown, printed, joined into text, saved or recorded: anywhere it would appear, Sinew writes `****`. `explain` shows which secret was used, by name, never its value.

<!-- no-run -->
```sinew
key = secret("API_KEY")
print(key)                    # ****
print("using {key}")          # using ****
pass = ask secret("Database password")   # typing is hidden; returns a secret
```

A secret that is not set stops the program with a message naming it. `sinew secrets check` lists every `secret("…")` the code uses and whether each one is set, and where (a file, the environment or the keychain); `--json` writes the same as JSON, for editors:

```text
$ sinew secrets check
  API_KEY  set (.env)                      used in src/main.snw
  DB_URL   MISSING                         used in src/load.snw
1 secret is missing: add it to .env (see .env.example) or set the environment variable.
```

It exits with 1 when something is missing, so it fits in a CI task.

## Build

`sinew build` checks every `.snw` file under each project's `src/` folder, as `sinew check` does, and writes the list of files that passed, with their SHA-256, to `.sinew/build/checked.txt`.
