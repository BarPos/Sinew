---
title: Using plugins
parent: Plugins
nav_order: 1
---

# Using plugins
{: .no_toc }

Everything on this page applies to every plugin. The pages of each plugin build on it.

1. TOC
{:toc}

## Plugins belong to a project

A plugin is a dependency of a project, like a package, so start from a folder with a `sinew.toml`. If you do not have one yet:

```sh
sinew new project reports
cd reports
```

A script outside a project that says `use dbf` stops with `there is no package named 'dbf' here` and a hint to make a project. [Projects and settings](../reference/projects.md) explains projects in full.

## Adding a plugin

`sinew add` downloads a plugin from the registry:

```sh
sinew add dbf
```

```text
Adding dbf
dbf 0.1.0 is a plugin: it runs its own program on this computer.
  from https://github.com/BarPos/SinewPackages/releases/download/dbf-0.1.0/dbf-0.1.0.zip
  Read dBase, FoxPro and Visual FoxPro .dbf tables with read dbf
Allow it? [y/N]:
```

A plugin is a program, so `sinew` never installs one without asking. It shows where the archive comes from and what the plugin does, and waits for your answer. Then it checks the archive's SHA-256 against the registry, unpacks it into `.sinew/packages/dbf/0.1.0/`, and writes the exact version, hash and your answer to `sinew.lock`. Plugins are built for the six platforms Sinew runs on (Windows, Linux and macOS, on x64 and Arm64). When the registry has an archive per platform, `sinew` downloads only the one for your computer; otherwise it downloads one archive with all six. Either way, `sinew.lock` records every platform's hash, so the same lock works on every computer of a team.

Where there is no terminal to answer, as in CI, the question cannot be asked and the plugin is not installed. Pass `--yes` to allow it:

```sh
sinew add dbf --yes
```

## Using it in a script

`use` turns the plugin on for a script. From then on its readers are part of `read`, and its functions are written after its name:

<!-- no-run -->
```sinew
use dbf
customers = read dbf "data/customers.dbf"
```

A plugin whose name has a `-` is used with `_`: `sinew add fixed-width`, then `use fixed_width`.

Database plugins add no new words. They take over `read sql` for the connections they handle, so `use sqlserver` is what makes `read sql "sqlserver://…"` work. Output plugins add functions (`tables.styled(…)`), chart marks (`+ charts.box()`) and formats for `save` (`save "out/review.pdf"`), and options for those formats go after `with`:

<!-- no-run -->
```sinew
use documents
review | save "out/review.pdf" with { paper: "a4", author: "Analytics team" }
```

Without `use`, Sinew does not know the plugin's words. A file plugin's reader then stops with `read dbf is not a format Sinew knows`, and a database connection with a message that names the plugin to add:

```text
error: mysql: connections need the mysql plugin
 --> src/main.snw:1:14
  |
1 | t = read sql "mysql://app@db.example.com/shop" "select 1"
  |              ^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^ add it with: sinew add mysql, then write: use mysql
```

## Types, `as` and `explain`

Every plugin returns a table whose columns have one type each: numbers, floats, text, bools, dates and datetimes, with `?` after the type when a column has missing values. Each plugin's reference has a table of how its source's types become Sinew's.

Column types can be declared after any plugin reader, as for CSV. A value that does not fit stops the run at the line that read it:

<!-- no-run -->
```sinew
customers = read dbf "data/customers.dbf" as { balance: dec(2), joined: date }
```

`explain` names the plugin's source, so a number in a report can be traced back to its file or query:

<!-- no-run -->
```sinew
explain customers      # dbf:customers.dbf (3 rows)
```

## Paths

A reader's file path is taken from the script's folder when the file is there, and otherwise from the folder `sinew` runs in, which is usually the project's folder. Functions that a plugin adds, such as `ods.sheets("book.ods")`, always start from the folder `sinew` runs in, so give them the same path you would type in the terminal there.

## Working with others and in CI

Commit `sinew.toml` and `sinew.lock`; never commit `.sinew/`. The lock records that a plugin version was allowed (`approved = true`), so a teammate who clones the project is not asked again about a version the team already accepted:

```sh
git clone https://github.com/you/reports && cd reports
sinew install
```

In CI, install exactly what the lock says, and let the job allow the plugins in it:

```sh
sinew install --locked --yes
sinew test
```

## Updating and removing

`sinew packages` lists the project's dependencies, with `(plugin, allowed)` after each plugin and the newest version published. `sinew upgrade dbf` moves a plugin to the newest version its range allows, and asks again, because every new version of a plugin is a new program. `sinew remove dbf` takes it out of `sinew.toml` and the lock.

A plugin built for a newer `sinew` than yours is refused with a message to run `sinew update`. The four database plugins need Sinew 2026.12.14.8 or later, the first release that lets plugins add databases, and `tables`, `charts` and `documents` need 2026.12.22 or later, the first with plugin contract 3.

## How a plugin runs

`sinew` starts a plugin's program the first time a script uses it, for the computer it runs on, and stops it when the run ends. They talk over the program's standard input and output. The plugin never sees your `.env` or `sinew.toml`: it gets the file path or query, the values passed to its functions, the options after `with`, and for databases the connection with its secrets already filled in. A value a plugin makes, such as a styled table, stays a value of that plugin: Sinew keeps its data and asks the plugin to draw it when it is shown or saved. Plugins are built with Native AOT, so nothing else needs to be installed on the computer, not even .NET.

## When something goes wrong

| Message | What to do |
| --- | --- |
| `read xml is not a format Sinew knows` | add `use xml` to the script, or `sinew add xml` first |
| `mysql: connections need the mysql plugin` | `sinew add mysql`, then `use mysql` |
| `the package dbf 0.1.0 is in sinew.lock but not installed` | run `sinew install`; this happens on a fresh clone |
| `there is no terminal to confirm; pass --yes to allow it` | in CI, pass `--yes`; elsewhere run `sinew add` in a terminal |
| `there is no package named 'dbf' here` | run the script inside a project that has the plugin |
| `read dbf has no option 'delted'; options: encoding, deleted` | the option is misspelt; the message lists the right ones |
| `file not found: …` | the path is taken from the script's folder or the folder `sinew` runs in; see [Paths](#paths) |
| a message asking for `sinew update` | the plugin needs a newer `sinew`; run `sinew update` |

Each plugin's reference lists the messages that only it gives.
