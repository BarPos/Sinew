---
title: DuckDB reference
parent: DuckDB
grand_parent: Plugins
nav_order: 2
---

# DuckDB reference
{: .no_toc }

1. TOC
{:toc}

## Connections

A connection starts with `duckdb:`.

| Connection | Opens |
| --- | --- |
| `duckdb:path/to/file.duckdb` | a database file, read-only |
| `duckdb::memory:` | an empty in-memory database, for querying files |
| `duckdb:` | the same as `duckdb::memory:` |
| `duckdb:Data Source=…;…` | DuckDB.NET's own connection string, for settings such as `ACCESS_MODE` |

A file connection holds no password, so it can be written in the script as well as in `sinew.toml`.

## Paths

| Where the path is written | It starts from |
| --- | --- |
| `[databases]` in `sinew.toml` | the folder of `sinew.toml` |
| a connection in the script, `read sql "duckdb:data/shop.duckdb" …` | the folder `sinew` runs in |
| inside the query, `read_parquet('data/*.parquet')` | the folder `sinew` runs in |

Run scripts from the project's folder, which is what `sinew run` and `sinew task` do, and all three agree.

## Parameters

Values after `with` are written `$name` in the query:

<!-- no-run -->
```sinew
read sql shop "select * from orders where day >= $since and region = $region" with { since: @2026-01-01, region: "North" }
```

Numbers, floats, text, bools, dates, datetimes, secrets and `missing` can be parameters; a list, record or table cannot. A parameter can name a file: `read_csv($file)`.

## Types

| DuckDB type | Sinew type |
| --- | --- |
| `TINYINT` to `BIGINT`, `UTINYINT` to `UBIGINT` | number |
| `DECIMAL(p,s)` | number, exact |
| `HUGEINT`, `UHUGEINT` | text: cast to `DECIMAL(38,0)` or `BIGINT` for a number |
| `FLOAT`, `DOUBLE` | float |
| `VARCHAR`, `JSON`, `UUID`, `ENUM` | text |
| `BOOLEAN` | bool |
| `DATE` | date |
| `TIMESTAMP`, `TIMESTAMP_NS`, `TIMESTAMP_MS`, `TIMESTAMP_S` | datetime |
| `TIMESTAMPTZ` | datetime, in UTC |
| `TIME` | text, such as `10:30:00` |
| `INTERVAL` | text, such as `3.00:00:00`; use `epoch(x)` for seconds |
| `BLOB` | text, as hexadecimal |
| `LIST`, `ARRAY` | not readable: use `to_json(x)` or `array_to_string(x, ', ')` |
| `STRUCT`, `MAP`, `UNION` | not readable, and the query stops: use `to_json(x)` |
| `NULL` | missing |

`read_csv` guesses `DOUBLE` for numbers with decimals. Give `types = \{'amount': 'DECIMAL(10,2)'\}` or cast in the query to get exact numbers.

## Messages

Every message starts with `DuckDB:` and points at the `read sql` that failed. DuckDB's own messages show the query with a caret under the part it refused.

| Message | Means |
| --- | --- |
| `database file not found: …; relative paths start from the folder sinew runs in` | the `.duckdb` file is not where the path says |
| `the database refused the query: IO Error: No files found that match the pattern …` | a path or wildcard in `read_parquet`, `read_csv` or `read_json` matches nothing |
| `the database refused the query: Catalog Error: Table with name … does not exist!` | wrong table name |
| `the database refused the query: … attached in read-only mode!` | the query tried to change the file; the plugin only reads |
| `MissingMethodException: No parameterless constructor …` | the result has a `STRUCT` or `MAP` column; convert it with `to_json` |
| `the database refused the query: Binder Error: …` | a type mismatch or unknown column in the SQL |

## Limits

- The plugin reads. A database file is opened read-only, and `write sql` does not write to DuckDB.
- Each query opens its own connection, so a temporary table or `SET` from one `read sql` is gone in the next. Put what belongs together in one query.
- DuckDB extensions that need downloading at run time, such as `httpfs` for files on S3, depend on the computer's network and DuckDB's extension site.
- `sinew sql tables` does not list DuckDB's tables; query `information_schema.tables` instead.
