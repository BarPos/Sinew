---
title: Plugins
nav_order: 7
has_children: true
---

# Plugins

Plugins add data sources that Sinew does not read by itself: more databases for `read sql`, and more file formats for `read`. Each plugin is a small program that `sinew` downloads from the registry, checks and starts when a script uses it. Once a plugin is added, its readers work like Sinew's own: tables come back typed, `as { … }` declares column types, `explain` says where the rows came from, and errors point at the line that failed.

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

## Start here

- [Using plugins](using-plugins.md) explains what happens when you add a plugin, how teams and CI share them, and what to do when one fails. Read it once; it applies to every plugin.
- Then open the page of the plugin you need. Each starts with a five-minute example.
- To write a plugin of your own, see [Writing a plugin](../reference/packages.md#writing-a-plugin) in the reference. The plugins here are its worked examples: their code is in [SinewPackages](https://github.com/BarPos/SinewPackages/tree/main/sources).

{: .note }
The examples in this part of the site need their plugin installed, so they are not run on every change to Sinew as the rest of the site's examples are. Each plugin runs its own tests, on all six platforms, before it is published.
