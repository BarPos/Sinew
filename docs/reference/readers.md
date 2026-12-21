---
title: Reading data
parent: Reference
nav_order: 3
---

# Reading data

Sinew reads CSV files, Excel workbooks, JSON, Parquet and Arrow files and SQL databases into tables. Whatever the source, the result is an ordinary table: every verb works on it, and `explain` shows where its rows came from, with a SHA-256 of what was read.

| Source | How | Notes |
| --- | --- | --- |
| CSV | `read csv "sales.csv"` | detects the delimiter, decimal comma, encoding and header |
| Excel | `read xlsx "book.xlsx" sheet "March"` | one sheet per read, with an optional cell range |
| JSON and NDJSON | `read json "orders.json"`, `read ndjson "log.ndjson"` | nested objects become record columns; `unnest` flattens them |
| Parquet | `read parquet "sales.parquet"` | flat tables; snappy, gzip, brotli or LZ4 compression |
| Arrow | `read arrow "sales.arrow"` | Arrow IPC files and streams, and Feather version 2 |
| PostgreSQL | `read sql db "select …"` | through Npgsql, built into `sinew` |
| SQLite | `read sql "sqlite:data/app.db" "select …"` | through the SQLite library that comes with the operating system |
| Watched files and queries | `watch "logs/*.csv" as logs` | read again when they change ([live data](live.md)) |

More formats and databases come as plugins from the registry. Add one with `sinew add <name>`, then `use` it in the script:

| Source | Plugin | How |
| --- | --- | --- |
| SQL Server and Azure SQL | [`sqlserver`](../plugins/sqlserver/index.md) | `read sql "sqlserver://host/Sales" "select …"` |
| MySQL and MariaDB | [`mysql`](../plugins/mysql/index.md) | `read sql "mysql://app@host/shop" "select …"` |
| Oracle | [`oracle`](../plugins/oracle/index.md) | `read sql "oracle://app@host:1521/ERPPDB" "select …"` |
| DuckDB, and Parquet, CSV or JSON files through DuckDB's SQL | [`duckdb`](../plugins/duckdb/index.md) | `read sql "duckdb:data/lake.duckdb" "select …"` |
| OpenDocument spreadsheets (.ods) | [`ods`](../plugins/ods/index.md) | `read ods "book.ods" with { sheet: "March" }` |
| XML | [`xml`](../plugins/xml/index.md) | `read xml "orders.xml" with { rows: "order" }` |
| Fixed-width text | [`fixed-width`](../plugins/fixed-width/index.md) | `read fwf "bank.txt" with { widths: [10, 8, 12] }` |
| dBase and FoxPro (.dbf) | [`dbf`](../plugins/dbf/index.md) | `read dbf "customers.dbf"` |
| Stata (.dta) | [`stata`](../plugins/stata/index.md) | `read dta "survey.dta"` |
| SPSS (.sav, .zsav) | [`spss`](../plugins/spss/index.md) | `read sav "survey.sav"` |

Each plugin has its own pages under [Plugins](../plugins/index.md), with a guide and every option. Column types can be declared after any of them, as for CSV: `read dbf "customers.dbf" as { balance: dec(2) }`.

## CSV

`read csv` reads a text file of rows. It works out how the file is written and says what it decided, on standard error:

```sinew
sales = read csv "data/sales.csv"
```

```text
note: sales.csv: 24 rows, 6 columns; delimiter ',', decimal point, UTF-8, header row
```

| It detects | From |
| --- | --- |
| the delimiter | `,`, `;`, tab or `\|` |
| the decimal mark | a point, or a comma (`12,50`) |
| the encoding | UTF-8 (with or without a byte order mark) or Windows-1250 |
| the header | whether the first row holds names or data; without names, columns are `column_1`, `column_2` … |
| each column's type | number, date, datetime, bool or text, from its values |

Any of these can be given instead, after `with`:

```sinew
receipts = read csv "data/receipts.csv" with { sep: ";", decimal: ",", header: true, encoding: "utf-8" }
```

| Option | Values |
| --- | --- |
| `sep` | one character, or `"tab"` |
| `decimal` | `","` or `"."` |
| `header` | `true` or `false` |
| `encoding` | an encoding name, such as `"utf-8"` or `"windows-1250"` |

A file whose numbers could be read either way, such as `1,500`, is read with a decimal point. When a project's files use a decimal comma, say so once in `sinew.toml` instead of in every `read`: `[settings] decimal = ","`, or a `locale` that writes numbers that way, such as `locale = "pl-PL"` ([settings](projects.md#settings)). A `decimal` option in `with { … }` still wins for its file.

`as { … }` declares the types of some columns; the rest are inferred. A declared type is checked on every row, and the first cell that does not fit stops the run with its line and column. Declare units and rounding here too:

```sinew
unit zl = currency "PLN"
paid = read csv "data/sales.csv" as { amount: zl dec(2), date: date, id: int }
```

### Named schemas

When several reads share column types, name them once with `type` and read `as` that name. A schema works with every reader, and `as { … }` after it adds columns or overrides the schema's type for a column:

```sinew
unit zl = currency "PLN"

type Sale = {
  amount: zl dec(2),
  date: date,
  status: text,
}

paid   = read csv "data/sales.csv" as Sale
by_id  = read csv "data/sales.csv" as Sale as { id: text }
show Sale
```

A package can export a schema like a function, so every project that uses it reads its files the same way: `read csv "x.csv" as finance.Sale`, or `use finance (Sale)` and then `as Sale` ([packages](packages.md)). After `show`, a final `as` names how to show the value, so write `show read csv "x.csv" as Sale as table`, or put the read in parentheses.

A blank cell is a missing value; a column with blanks gets a `?` type, such as `number?` ([missing values](checks.md#missing-values)). Reading is lazy: only the columns a pipeline uses are converted.

`read csv stdin` reads a table piped into `sinew`, as in `cat sales.csv | sinew run totals.snw` ([more](arguments.md#piped-input)).

## Excel

`read xlsx` reads one sheet: the first one, or the one named after `sheet`. The first row of the sheet's used area is the header; when the table starts lower down, or the sheet holds more than one table, give the cells with `range`.

```sinew
summary = read xlsx "data/clinic.xlsx"
march = read xlsx "data/clinic.xlsx" sheet "March" range "B3:F7"
show march
```

`sheet` and `range` can also be written as options: `read xlsx "book.xlsx" with { sheet: "March", range: "B3:F7" }`.

What each cell becomes:

| Cell | Value |
| --- | --- |
| a number | an exact decimal, as Excel stores it |
| a number formatted as a date or time | a date, or a datetime when it has a time of day |
| text | text; an empty cell is missing |
| TRUE or FALSE | a bool |
| a formula | the value Excel calculated when the file was last saved |
| an error such as `#N/A` | missing |

A column that mixes numbers and text (a total row with a label, say) becomes text, as the spreadsheet shows it; choose a `range` without that row to keep the numbers. Column types can be declared as with CSV: `read xlsx "book.xlsx" as { revenue: zl dec(2) }`.

Only `.xlsx` workbooks are read. Save older `.xls` files as `.xlsx` first. Sinew does not need Excel installed.

## JSON and NDJSON

`read json` reads an array of objects as rows; their keys become the columns, in the order they first appear, and a key a row lacks is missing there. `with { path: "data.orders" }` picks the part of the document that holds the rows (a number in the path picks an item of a list, from 1).

```sinew
orders = read json "data/orders.json" with { path: "data.orders" }
show schema(orders)
```

| JSON | Value |
| --- | --- |
| a number | an exact decimal |
| a string | text; a column of ISO dates (`2026-11-02`) or datetimes becomes dates or datetimes, and a datetime with a zone (`Z`, `+01:00`) is turned into UTC |
| `true`, `false` | a bool |
| `null` | missing |
| an object | a record, so the column is a record column |
| an array | a list |

A column whose values have different types, such as a number in one row and text in another, becomes text. Record and list columns are flattened with [`unnest`](verbs.md#unnest): `orders | unnest customer` gives `customer_name` and `customer_city`, and `unnest items` gives each item its own row.

`read ndjson` reads one JSON value per line (also called JSON Lines), as logs are often written; blank lines are skipped. `read json` reads such files too when they end in `.ndjson` or `.jsonl`, or hold one value per line.

```sinew
events = read ndjson "data/events.ndjson"
show events | where level == "error" as table
```

`read json stdin` reads JSON piped into `sinew`.

## Parquet and Arrow

`read parquet` and `read arrow` read the columnar files that data tools such as pandas, Polars, DuckDB and Spark write. Sinew reads them itself, so `sinew` stays one file.

```sinew
orders = read parquet "data/orders.parquet"
show orders | group by region | summarize total = sum(amount, skip na) as table
tickets = read arrow "data/tickets.arrow"
show tickets | unnest owner as table
```

| Stored as | Value |
| --- | --- |
| integers, decimals | exact decimals |
| floats and doubles | exact decimals, as written (a float's 15 significant digits); NaN is missing |
| strings, enums | text |
| dates | dates |
| timestamps | datetimes (in UTC when the file says they are) |
| times and durations | durations |
| Arrow structs and lists | records and lists, for `unnest` |
| nulls | missing |

`read parquet` reads flat tables, written with or without dictionaries, in data pages of version 1 or 2, compressed with snappy (the usual default), gzip, brotli or LZ4, or not at all. It cannot yet read nested columns (lists and structs) or zstd compression, which Polars uses by default: write such files with `compression="snappy"`, or save them as Arrow. `read arrow` reads files without compression.

Both take column types like CSV: `read parquet "x.parquet" as { amount: zl dec(2) }`.

## SQL databases

`read sql` takes a database and a query, and returns the rows:

```sinew
visits = read sql "sqlite:data/clinic.db" "select day, clinic, patients, revenue from visits order by id"
show visits | group by clinic | summarize patients = sum(patients) as table
```

### Naming the database

Passwords never belong in a script. A database is named in one of three ways:

| Write | Means |
| --- | --- |
| `read sql clinic "…"` | the database named `clinic` under `[databases]` in `sinew.toml` |
| `read sql secret("DB_URL") "…"` | the connection in the secret `DB_URL` (from `.env` or the environment) |
| `read sql "sqlite:data/app.db" "…"` | a SQLite file; a path ending in `.db`, `.sqlite` or `.sqlite3` works too |

In `sinew.toml`, a database is a connection string. `${NAME}` in it is filled from secrets, so the password stays in `.env`:

```toml
[databases]
clinic = "postgres://reports:${CLINIC_PASSWORD}@db.example.com/clinic"
warehouse = "${WAREHOUSE_URL}"
local = "data/clinic.db"          # a SQLite file, relative to this sinew.toml
```

A connection written in the script with a password in it is refused, and so is a `[databases]` entry with a password written out.

PostgreSQL connections are written as a URL (`postgres://user:password@host:5432/database?sslmode=require`) or in Npgsql's form (`Host=…;Database=…;Username=…`). SQLite files are opened read-only, so a query never changes them, and a file that does not exist is an error rather than a new, empty database.

### Other databases

A connection that starts with a scheme Sinew does not have built in goes to the plugin that handles it. After `sinew add sqlserver` and `use sqlserver`, a `sqlserver://…` connection is sent to the plugin; everything else (naming the database in `sinew.toml`, secrets, parameters, `explain`) works as for PostgreSQL:

<!-- no-run -->
```sinew
use sqlserver
orders = read sql sales "select OrderId, Total, Placed from dbo.Orders where Placed >= @since" with { since: @2026-01-01 }
```

```toml
[databases]
sales = "sqlserver://reports:${SALES_PASSWORD}@sql.example.com:1433/Sales?encrypt=true"
shop  = "mysql://reports:${SHOP_PASSWORD}@db.example.com/shop"
lake  = "duckdb:data/lake.duckdb"   # a DuckDB file, relative to this sinew.toml
```

| Scheme | Plugin | Parameters in the query |
| --- | --- | --- |
| `sqlserver:`, `mssql:` | `sqlserver` | `@name` |
| `mysql:`, `mariadb:` | `mysql` | `@name` |
| `oracle:` | `oracle` | `:name` |
| `duckdb:` | `duckdb` | `$name` |

A connection for one of these without its plugin stops with a message that names the plugin to add.

### Parameters

Values go into a query as parameters, never by pasting text into it. Name them with `@` in the query and give them after `with`:

```sinew
recent = read sql "sqlite:data/clinic.db" "select * from visits where day >= @since and clinic = @clinic" with { since: @2026-11-02, clinic: "North" }
show recent | select day, patients, revenue as table
```

Parameters can be numbers, text, bools, dates, datetimes, secrets or `missing`.

### Types

| Database type | Sinew type |
| --- | --- |
| integers, `numeric`, `decimal`, `money` | exact decimals |
| `real`, `double precision`, `float` | floats |
| `text`, `varchar`, `char` | text |
| `boolean` | bool |
| `date` | date |
| `timestamp`, `timestamptz` | datetime (`timestamptz` in UTC) |
| `NULL` | missing |

SQLite stores each value with its own type, so Sinew also looks at the values: a computed column such as `sum(revenue)`, which SQLite returns as whole numbers for some rows and fractions for others, is read as exact decimals, and text in a column declared `DATE` or `DATETIME` becomes dates.

### Caching slow queries

`cache` after a query keeps its rows on disk and uses them again, without asking the database, while they are younger than the given time:

<!-- no-run -->
```sinew
visits = read sql warehouse "select * from visits where day >= @since" with { since: @2026-01-01 } cache 1 h
```

Rows are kept per connection, query and parameter values, in `.sinew/cache/sql` in the project. When they come from the cache, the run says so and how old they are (`note: warehouse: rows from the cache, 12 min old`). `sinew run --refresh` sends every cached query again and keeps the new rows. `sinew sql cache` lists the kept queries, with the database, when and how many rows, and `sinew sql cache clear` drops them all.

The query and the rows it returned are hashed for provenance; the connection string is never recorded. `explain` names the database (`clinic`, or `secret DB_URL`) and the start of the query:

```sinew
explain visits
```

### Writing to SQL tables

`write sql` stores a table's rows in a PostgreSQL or SQLite table. The database is named the same way as for `read sql`. With `append`, the default, every row is inserted. With `upsert by` and one or more key columns, a row whose key is already in the table replaces that row's values, and the other rows are inserted.

<!-- no-run -->
```sinew
sales | where status == "paid" | write sql warehouse "reports.paid_sales"
monthly | write sql "sqlite:out/summary.db" "monthly" upsert by region, month
```

- A table that does not exist yet is created from the columns' types: numbers become `numeric`, floats `double precision` (`real` in SQLite), text `text`, bools `boolean`, dates `date` and datetimes `timestamp`. With `upsert by`, the keys become its primary key. A SQLite file that does not exist is created.
- An existing table must have a column for every column of the Sinew table, matched by name with case ignored. Pick the columns to write with `select` first. Extra columns in the database are left empty, or get their defaults.
- Everything is written in one transaction. When the database refuses a row, nothing is written, and the run stops with the database's message.
- The table name is letters, digits and `_`, with an optional schema (`"reports.paid_sales"`). Values always go in as parameters.
- Records, lists, durations and values with an error margin cannot be stored. Turn them into text first with `derive x = text(x)`.
- Databases added by plugins can be read but not written.

`sinew run` prints what was written: `note: wrote 3 new rows and 9 updated to monthly in summary.db`.
