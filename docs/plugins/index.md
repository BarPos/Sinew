---
title: Plugins
nav_order: 7
has_children: true
---

# Plugins

Plugins add what Sinew does not do by itself: more databases for `read sql`, more file formats for `read`, and richer output: styled tables, more chart marks, and PDF and Word documents. Each plugin is a small program that `sinew` downloads from the registry, checks and starts when a script uses it. Once a plugin is added, its readers, functions and marks work like Sinew's own: tables come back typed, `as { … }` declares column types, `explain` says where the rows came from, and errors point at the line that failed.

Every plugin below has its own part of this site: an overview to start from, a guide that walks through real tasks, and a reference with every option, type and message.

## Databases

These plugins teach `read sql` more databases. Connections, `[databases]` in `sinew.toml`, secrets, parameters and `cache` work as they do for PostgreSQL and SQLite.

| Plugin | Reads | Connection starts with | Parameters |
| --- | --- | --- | --- |
| [sqlserver](sqlserver/index.md) | Microsoft SQL Server and Azure SQL | `sqlserver:`, `mssql:` | `@name` |
| [mysql](mysql/index.md) | MySQL and MariaDB | `mysql:`, `mariadb:` | `@name` |
| [oracle](oracle/index.md) | Oracle Database | `oracle:` | `:name` |
| [duckdb](duckdb/index.md) | DuckDB files, and Parquet, CSV and JSON files through DuckDB's SQL | `duckdb:` | `$name` |

## File formats

These plugins add a word after `read`.

| Plugin | Reads | Written |
| --- | --- | --- |
| [ods](ods/index.md) | OpenDocument spreadsheets from LibreOffice Calc and others | `read ods "book.ods"` |
| [xml](xml/index.md) | the repeated elements of an XML file | `read xml "orders.xml"` |
| [fixed-width](fixed-width/index.md) | fixed-width text, such as bank, payroll and mainframe exports | `read fwf "bank.txt"` |
| [dbf](dbf/index.md) | dBase, Clipper, FoxPro and Visual FoxPro tables | `read dbf "customers.dbf"` |
| [stata](stata/index.md) | Stata data files, with value labels | `read dta "survey.dta"` |
| [spss](spss/index.md) | SPSS data files, with value labels | `read sav "survey.sav"` |

## Tables, charts and documents

These plugins make what Sinew shows and saves look finished. They need Sinew 2026.12.22 or later.

| Plugin | Adds | Written |
| --- | --- | --- |
| [tables](tables/index.md) | publication-ready tables: titles, spanners, formats, colours, bars, sparklines, icons, groups, totals and footnotes; rollups, crosstabs, fuzzy and as-of joins | <code>t &#124; tables.styled(title: "Revenue")</code> |
| [charts](charts/index.md) | box plots, violins, densities, smoothed trends, bands, candlesticks, OHLC bars, waterfalls, lollipops and dumbbells | `chart(t, x: team, y: score) + charts.box()` |
| [documents](documents/index.md) | reports and notebooks as PDF, Word, OpenDocument, EPUB, LaTeX, HTML and Typst, with templates, invoices, mail merge, maths, references and citations | <code>report &#124; save "out/review.pdf"</code> |

## Start here

- [Using plugins](using-plugins.md) explains what happens when you add a plugin, how teams and CI share them, and what to do when one fails. Read it once; it applies to every plugin.
- Then open the page of the plugin you need. Each starts with a five-minute example.
- To write a plugin of your own, see [Writing a plugin](../reference/packages.md#writing-a-plugin) in the reference. The plugins here are its worked examples: their code is in [SinewPackages](https://github.com/BarPos/SinewPackages/tree/main/sources).

{: .note }
The examples in this part of the site need their plugin installed, so they are not run on every change to Sinew as the rest of the site's examples are. They were run against the plugins by hand, and each plugin runs its own tests, on all six platforms, before it is published.
