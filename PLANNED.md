# Planned features

Features that could be added to Sinew, with a priority and a rough effort for each.

## How this list works

- Every feature has a number that never changes. A new feature gets the next free number at the bottom, even if it belongs next to an older one.
- When a feature is implemented, cross out its row with `~~…~~` and add the pull request that built it in the last column. Never delete a row.
- If a feature is dropped, cross it out too and write why in the last column.

**Priority**

| Level | Meaning |
| --- | --- |
| High | Fixes a trap or a gap people hit in everyday scripts. Do these first. |
| Medium | Clearly useful, but scripts work without it. |
| Low | Nice to have, or only for some users. |

**Effort**: S is about a day, M is a few days, L is a week or more.

**Source**: *spec* means the feature is in the language proposal but not built yet; *idea* means it is new.

## Features

| # | Feature | Priority | Effort | Source | Notes |
| --- | --- | --- | --- | --- | --- |
| ~~1~~ | ~~Built-in functions are not hidden by names you bind: after `\|` and inside aggregates a built-in always wins, and the type checker warns when a binding takes a built-in's name (such as `count = …`)~~ | ~~High~~ | ~~S~~ | ~~idea~~ | [#22](https://github.com/BarPos/Sinew/pull/22) |
| ~~2~~ | ~~`count by x` shortcut for `group by x \| summarize n = count()`~~ | ~~High~~ | ~~S~~ | ~~spec~~ | [#22](https://github.com/BarPos/Sinew/pull/22) |
| ~~3~~ | ~~Lambdas (`x => x * 2`) with `map` and `filter` on lists~~ | ~~High~~ | ~~M~~ | ~~idea~~ | [#19](https://github.com/BarPos/Sinew/pull/19) |
| ~~4~~ | ~~`case` expression for many branches: `case when amount > 1000 do "big" when amount > 100 do "mid" else "small" end`~~ | ~~High~~ | ~~S~~ | ~~idea~~ | [#19](https://github.com/BarPos/Sinew/pull/19) |
| ~~5~~ | ~~Named schemas: `type Sale = { amount: zl dec(2), date: date }`, used as `read csv "x.csv" as Sale` and exportable from packages~~ | ~~High~~ | ~~S–M~~ | ~~idea~~ | [#23](https://github.com/BarPos/Sinew/pull/23) |
| ~~6~~ | ~~`complete` verb that adds a row for every missing period in a range: `complete month(date) fill total = 0`~~ | ~~High~~ | ~~S~~ | ~~idea~~ | [#19](https://github.com/BarPos/Sinew/pull/19) |
| ~~7~~ | ~~Syntax highlighting grammar for VS Code and other editors~~ | ~~High~~ | ~~S~~ | ~~idea~~ | [#27](https://github.com/BarPos/Sinew/pull/27) |
| ~~8~~ | ~~`sinew fmt` code formatter~~ | ~~Medium~~ | ~~M~~ | ~~idea~~ | [#27](https://github.com/BarPos/Sinew/pull/27) |
| ~~9~~ | ~~Language server built on the type checker: errors as you type, column name completion~~ | ~~Medium~~ | ~~L~~ | ~~idea~~ | [#28](https://github.com/BarPos/Sinew/pull/28) |
| ~~10~~ | ~~`compare` verb: the rows added, removed and changed between two tables, by key~~ | ~~Medium~~ | ~~M~~ | ~~idea~~ | [#24](https://github.com/BarPos/Sinew/pull/24) |
| ~~11~~ | ~~`save "x.xlsx"` for tables~~ | ~~Medium~~ | ~~M~~ | ~~idea~~ | [#19](https://github.com/BarPos/Sinew/pull/19) |
| ~~12~~ | ~~Writing to SQL tables: append and upsert~~ | ~~Medium~~ | ~~M~~ | ~~idea~~ | [#25](https://github.com/BarPos/Sinew/pull/25) |
| ~~13~~ | ~~Snapshot and replay: `sinew run --snapshot` stores the inputs by their provenance hash, `--replay` runs a report again on exactly that data~~ | ~~Medium~~ | ~~M–L~~ | ~~idea~~ | [#26](https://github.com/BarPos/Sinew/pull/26) |
| ~~14~~ | ~~Optional cache for slow `read sql` queries~~ | ~~Low~~ | ~~S~~ | ~~idea~~ | [#26](https://github.com/BarPos/Sinew/pull/26) |
| ~~15~~ | ~~Parsing helpers: `parse_date(t, "dd.MM.yyyy")`, `parse_number(t, locale)`, regex `extract`~~ | ~~Medium~~ | ~~S~~ | ~~idea~~ | [#20](https://github.com/BarPos/Sinew/pull/20) |
| ~~16~~ | ~~`sinew serve`: a live report in the browser that reloads when it changes~~ | ~~Low~~ | ~~M~~ | ~~idea~~ | [#20](https://github.com/BarPos/Sinew/pull/20) |
| ~~17~~ | ~~`read json` and NDJSON, with `unnest` to flatten nested records~~ | ~~High~~ | ~~M~~ | ~~spec~~ | [#20](https://github.com/BarPos/Sinew/pull/20) |
| ~~18~~ | ~~`read parquet` and Arrow IPC~~ | ~~Medium~~ | ~~M~~ | ~~spec~~ | [#20](https://github.com/BarPos/Sinew/pull/20) |
| ~~19~~ | ~~`duration` type (`3 h`, `90 min` as time spans that work with dates and datetimes)~~ | ~~Medium~~ | ~~M~~ | ~~spec~~ | [#20](https://github.com/BarPos/Sinew/pull/20) |
| ~~20~~ | ~~Statistics: `corr`, `linfit`, `zscore`, `outliers`, `bins`~~ | ~~Medium~~ | ~~M~~ | ~~spec~~ | [#20](https://github.com/BarPos/Sinew/pull/20) |
| ~~21~~ | ~~Text functions: `matches`, `pad`, `format`~~ | ~~Medium~~ | ~~S~~ | ~~spec~~ | [#20](https://github.com/BarPos/Sinew/pull/20) |
| ~~22~~ | ~~Date functions: `between`, `age`, `business_days`~~ | ~~Medium~~ | ~~S~~ | ~~spec~~ | [#20](https://github.com/BarPos/Sinew/pull/20) |
| ~~23~~ | ~~Table functions: `rename`, `sample`, `schema`~~ | ~~Medium~~ | ~~S~~ | ~~spec~~ | [#20](https://github.com/BarPos/Sinew/pull/20) |
| ~~24~~ | ~~`exit(code)` to end a script with an exit code~~ | ~~Low~~ | ~~S~~ | ~~spec~~ | [#20](https://github.com/BarPos/Sinew/pull/20) |
| ~~25~~ | ~~Full graphics in terminals with Sixel or Kitty support~~ | ~~Low~~ | ~~M~~ | ~~spec~~ | [#19](https://github.com/BarPos/Sinew/pull/19) |
| ~~26~~ | ~~Decimal comma in CSV files: detected per file or set once in `[settings] locale`~~ | ~~Low~~ | ~~S~~ | ~~spec~~ | [#19](https://github.com/BarPos/Sinew/pull/19) |
| ~~27~~ | ~~Values with an error margin (`12.0 ± 0.4`), propagated through arithmetic and drawn as error bars~~ | ~~Low~~ | ~~L~~ | ~~spec~~ | [#19](https://github.com/BarPos/Sinew/pull/19) |
| ~~28~~ | ~~More databases and file formats as plugins: SQL Server, MySQL and MariaDB, Oracle and DuckDB for `read sql`; .ods, XML, fixed-width, .dbf, Stata and SPSS readers~~ | ~~Medium~~ | ~~L~~ | ~~spec~~ | [#21](https://github.com/BarPos/Sinew/pull/21); plugins in BarPos/SinewPackages |
| ~~29~~ | ~~Notebooks: `.snwnb` Markdown files with `sinew` code cells; run, check, test and `sinew render` to HTML or Markdown; language server support~~ | ~~High~~ | ~~M~~ | ~~idea~~ | [#33](https://github.com/BarPos/Sinew/pull/33) |
| ~~30~~ | ~~`sinew mcp`: a Model Context Protocol server for AI agents, with tools to run and check code in one session, list names, show table rows and read the reference~~ | ~~High~~ | ~~M~~ | ~~idea~~ | [#34](https://github.com/BarPos/Sinew/pull/34) |
| ~~31~~ | ~~`project_dir()` and `solution_dir()` for paths from the project or solution folder; `SinewEngine.BaseDirectory` can change between runs, for editors~~ | ~~Medium~~ | ~~S~~ | ~~idea~~ | [#36](https://github.com/BarPos/Sinew/pull/36) |
| ~~32~~ | ~~Find references, highlight, go to definition and rename in `sinew lsp`, for the names a file binds~~ | ~~Medium~~ | ~~M~~ | ~~idea~~ | [#37](https://github.com/BarPos/Sinew/pull/37) |
| ~~33~~ | ~~Secrets in the OS keychain: `sinew secrets set` and `remove`, read by `secret()` after the environment and `.env` files; `sinew secrets check --json`~~ | ~~Medium~~ | ~~M~~ | ~~idea~~ | [#38](https://github.com/BarPos/Sinew/pull/38) |
| ~~34~~ | ~~`sinew snapshots [--json]` lists the snapshots of `sinew run --snapshot` and `sinew snapshots remove` deletes one; `SinewEngine.ListSnapshots` and `RemoveSnapshot` for editors~~ | ~~Medium~~ | ~~S~~ | ~~idea~~ | [#39](https://github.com/BarPos/Sinew/pull/39) |
| ~~35~~ | ~~`sinew sql [--json]` lists the `[databases]` of a project, `sinew sql tables <name>` their tables and columns, `sinew sql cache [clear]` the queries `read sql … cache` keeps; `SinewEngine.Databases`, `DatabaseSchema` and `CachedQueries` for editors~~ | ~~Medium~~ | ~~S~~ | ~~idea~~ | [#40](https://github.com/BarPos/Sinew/pull/40) |
| ~~36~~ | ~~`sinew packages [--json]` lists the dependencies with their pinned, newest and latest versions; `sinew search [text] [--json]` lists the registry; `PackageManager.Status` and `Registry.List` for editors~~ | ~~Medium~~ | ~~S~~ | ~~idea~~ | [#41](https://github.com/BarPos/Sinew/pull/41) |
| ~~37~~ | ~~Solutions: `sinew new project` in a solution folder adds it to `members`; `sinew run file.snw` uses the project the file is in; a warning when a project sits in a solution's folder but is not a member~~ | ~~Medium~~ | ~~S~~ | ~~idea~~ | [#42](https://github.com/BarPos/Sinew/pull/42) |
| ~~38~~ | ~~Plugins packed per platform: `sinew pack` writes one archive per platform beside the one with every platform, and `sinew add` downloads only the build the computer runs~~ | ~~Medium~~ | ~~S–M~~ | ~~idea~~ | [#44](https://github.com/BarPos/Sinew/pull/44) |
| ~~39~~ | ~~Plugin contract 3, part A: a shared document model for reports and plugins, plugin values kept as data with a `present` request, pictures, `save … with { … }` options, units and formats sent to plugins~~ | ~~High~~ | ~~L~~ | ~~idea~~ | [#45](https://github.com/BarPos/Sinew/pull/45) |
| ~~40~~ | ~~Plugin contract 3, part B: chart marks from plugins drawn by core, charts sent to plugins~~ (charts reach plugins as SVG pictures since #45; `show … as` names from plugins moved to row 45) | ~~High~~ | ~~M–L~~ | ~~idea~~ | [#48](https://github.com/BarPos/Sinew/pull/48) |
| ~~41~~ | ~~`tables` plugin: styled, publication-ready tables for the terminal, HTML, PDF, Word and Excel; icons, rollups, crosstabs, fuzzy and as-of joins, duplicates, transposing~~ | ~~Medium~~ | ~~M~~ | ~~idea~~ | [#47](https://github.com/BarPos/Sinew/pull/47), [SinewPackages#3](https://github.com/BarPos/SinewPackages/pull/3), [SinewPackages#7](https://github.com/BarPos/SinewPackages/pull/7) |
| 42 | ~~`charts` plugin: box, violin, density, smooth, candles, waterfall~~, sankey, treemap and other marks; annotations and themes | Medium | M–L | idea | [#49](https://github.com/BarPos/Sinew/pull/49), [SinewPackages#4](https://github.com/BarPos/SinewPackages/pull/4) |
| ~~43~~ | ~~`sinew render --to <format>` for formats that plugins add, such as PDF~~ | ~~Medium~~ | ~~S~~ | ~~idea~~ | [#50](https://github.com/BarPos/Sinew/pull/50) |
| ~~44~~ | ~~`documents` plugin: reports and notebooks to PDF (through Typst), .docx, .doc, .rtf and HTML, with maths, references, citations and templates~~ | ~~High~~ | ~~L~~ | ~~idea~~ | [SinewPackages#5](https://github.com/BarPos/SinewPackages/pull/5), [SinewPackages#9](https://github.com/BarPos/SinewPackages/pull/9) |
| 45 | ~~`show … as` names from plugins, such as `show t as treemap`, picking the plugin's mark or presenter~~ | Low | S | idea | [#54](https://github.com/BarPos/Sinew/pull/54) |
