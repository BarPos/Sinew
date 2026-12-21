---
title: DuckDB
parent: Plugins
nav_order: 5
has_children: true
---

# DuckDB

The `duckdb` plugin lets `read sql` query [DuckDB](https://duckdb.org) database files, and use DuckDB's SQL on Parquet, CSV and JSON files directly: many files at once with a wildcard, joined with each other, and summed before Sinew sees a row.

## Install

In a project:

```sh
sinew add duckdb
```

DuckDB comes as a native library inside the plugin, so this plugin is bigger than the others: about 30 MB to download for each platform. `sinew` asks once before installing it ([Using plugins](../using-plugins.md)).

## Five-minute start

Query a folder of Parquet files without loading them all:

<!-- no-run -->
```sinew
use duckdb

totals = read sql "duckdb::memory:" "select region, sum(amount) as total from read_parquet('data/lake/*.parquet') group by region order by region"

show totals as table
```

```text
totals · 2 rows × 2 columns · from DuckDB
region   total
text    number
------  ------
North    12.50
South     3.25
```

Or query a DuckDB database file. Name it once in `sinew.toml`; the path is relative to `sinew.toml`:

```toml
[databases]
shop = "duckdb:data/shop.duckdb"
```

<!-- no-run -->
```sinew
use duckdb
orders = read sql shop "select * from orders where day >= $since" with { since: @2026-01-01 }
```

## When to use it

Sinew reads CSV, Parquet, JSON and Arrow by itself, and that is the simplest way to load one file. Reach for DuckDB when:

- the data is spread over many files (`'logs/2026-*.parquet'`),
- the files are bigger than you want in memory, and SQL can reduce them first,
- a Parquet file uses zstd compression or nested columns, which Sinew's own reader does not read yet,
- the data already lives in a `.duckdb` file, or
- you want to join several files with SQL.

## What you get

- `duckdb:file.duckdb` opens a database file read-only, so a query never changes it.
- `duckdb::memory:` is an empty database for querying files with `read_parquet`, `read_csv` and `read_json`.
- Parameters written `$name`, filled from `with { … }`.
- `DECIMAL` as exact numbers, `DOUBLE` as floats, `DATE` as dates, `TIMESTAMP` as datetimes.
- `cache`, `watch sql`, `explain` and `[databases]` work as for every database.

## Next

- [DuckDB guide](guide.md): files, wildcards, joins, exact numbers and caching.
- [DuckDB reference](reference.md): connections, paths, type mapping and messages.
