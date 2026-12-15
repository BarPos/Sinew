---
title: Reference
nav_order: 6
has_children: true
---

# Reference

- [The language](language.md): values, names and types, operators, `if`, functions, the pipe and keywords.
- [Table verbs](verbs.md): `where`, `select`, `group by`, `summarize`, `join`, `pivot`, windows and your own verbs.
- [Reading data](readers.md): CSV with its options, Excel workbooks with `read xlsx`, and PostgreSQL and SQLite with `read sql`.
- [show](show.md): how a value is drawn, and `show … as`.
- [Charts](charts.md): `chart()`, layers, titles, sizes, themes, scales, facets and saving.
- [Marks](marks.md): `line`, `points`, `area`, `bars`, `rule`, `text`, `errorbar` and `heat`.
- [Units and currencies](units.md): `unit`, conversions with `to`, exchange rates and units in columns.
- [Types, missing values and checks](checks.md): the type checker, `T?` and `skip na`, `fill`, `expect`, `warn`, `explain`, `why` and `sinew test`.
- [Functions](functions.md): numbers, text, dates and the rest.
- [Arguments and questions](arguments.md): `args` blocks, `--help`, `ask`, `confirm`, `choose`, `--no-input` and piped input.
- [Reports](reports.md): `report`, `text`, `section` and `describe`; reports saved as HTML with a sources footer, or as Markdown.
- [Notebooks](notebooks.md): `.snwnb` files that mix Markdown text and code cells, and `sinew render` to save them as HTML or Markdown.
- [Live data](live.md): `watch`, `live` bindings and the `sinew watch` dashboard.
- [Command line](cli.md): every `sinew` command, output, environment variables and exit codes.
- [Projects and settings](projects.md): `sinew.toml`, solutions, settings, `[databases]`, tasks and secrets.
- [Packages and plugins](packages.md): `use`, `sinew add`, packages from GitHub, `install`, `upgrade`, the lockfile, plugins and publishing.
- [Embedding in C#](embedding.md): running Sinew from a .NET program with `BarPos.Sinew.Runtime`.
