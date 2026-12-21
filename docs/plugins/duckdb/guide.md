---
title: DuckDB guide
parent: DuckDB
grand_parent: Plugins
nav_order: 1
---

# DuckDB guide
{: .no_toc }

This guide uses DuckDB to read data that is awkward for Sinew alone: folders of files, large files and DuckDB databases. It assumes the plugin is added (`sinew add duckdb`).

1. TOC
{:toc}

## Two ways to connect

**A database file.** Name it in `sinew.toml`. The path is relative to `sinew.toml`, so the project works from any folder:

```toml
[databases]
shop = "duckdb:data/shop.duckdb"
lake = "duckdb::memory:"
```

The file is opened read-only. A file that does not exist is an error, never a new empty database.

**No file at all.** `duckdb::memory:` is an empty database that lives for one query. It is all you need to query Parquet, CSV and JSON files with DuckDB's functions. Naming it in `sinew.toml`, as `lake` above, keeps scripts short.

## Query files

DuckDB's `read_parquet`, `read_csv` and `read_json` take a path, a wildcard or a list of paths. Paths inside the query start from the folder `sinew` runs in, usually the project's folder:

<!-- no-run -->
```sinew
use duckdb

# every month's export in one table
sales = read sql lake "select * from read_parquet('data/lake/*.parquet')"

# only what the report needs, summed before it reaches Sinew
by_region = read sql lake "select region, sum(amount) as total from read_parquet('data/lake/*.parquet') group by region"
```

A file name can be a parameter too, which helps when the script takes it as an argument:

<!-- no-run -->
```sinew
use duckdb
f = read sql lake "select * from read_csv($file)" with { file: "data/sales.csv" }
```

## Join files

Files of different kinds can be joined in one query:

<!-- no-run -->
```sinew
use duckdb

query = ("select o.id, o.amount, c.region " +
  "from read_parquet('data/orders/*.parquet') o " +
  "join read_csv('data/customers.csv') c on c.id = o.customer_id")
orders = read sql lake query
```

Joining in Sinew works just as well once both tables are loaded (see [Table verbs](../../reference/verbs.md)); doing it in DuckDB pays off when the files are large.

## Keep money exact

DuckDB guesses the types of a CSV file itself, and reads `12.50` as a `DOUBLE`, which comes back to Sinew as a float. Floats are fine for measurements but not for money. Tell DuckDB the type, and the column comes back as exact numbers:

<!-- no-run -->
```sinew
use duckdb
sales = read sql lake "select region, amount from read_csv('data/sales.csv', types = \{'amount': 'DECIMAL(10,2)'\})"
```

The braces are written `\{` and `\}` because a query is Sinew text, where `{` starts interpolation. Casting in the query works too: `select amount::DECIMAL(10,2) as amount`. Parquet files keep the type they were written with, so a `DECIMAL` column there is already exact.

`as { amount: dec(2) }` after a float column stops with `column 'amount' is dec(2) but this is a float`: Sinew does not turn floats into exact numbers silently.

## Lists, structs and other DuckDB types

Sinew's tables hold numbers, text, bools, dates and datetimes, so turn DuckDB's nested values into text in the query:

<!-- no-run -->
```sinew
use duckdb
events = read sql lake "select id, to_json(payload) as payload, array_to_string(tags, ', ') as tags from read_json('data/events.json')"
```

A `STRUCT` or `MAP` column that is not converted stops the query; a `LIST` column comes back as unreadable text. The [reference](reference.md#types) lists every type.

## Cache the result

Even fast queries over many files can be kept while you work on the chart:

<!-- no-run -->
```sinew
use duckdb
sales = read sql lake "select * from read_parquet('data/lake/*.parquet')" cache 1 h
```

`sinew run --refresh` reads the files again. Changes to the files do not clear the cache by themselves; use `watch sql … every` in a live report when the files change often.
