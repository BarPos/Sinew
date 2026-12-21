---
title: MySQL guide
parent: MySQL and MariaDB
grand_parent: Plugins
nav_order: 1
---

# MySQL guide
{: .no_toc }

This guide connects a project to a MySQL or MariaDB database and builds a report from it. It assumes the plugin is added (`sinew add mysql`).

1. TOC
{:toc}

## Connect

Write the connection under `[databases]` in `sinew.toml`. `${NAME}` is filled from `.env` or the environment:

```toml
[databases]
shop = "mysql://reports:${SHOP_PASSWORD}@db.example.com:3306/shop"
```

For MariaDB, `mariadb://` reads better and works the same way:

```toml
[databases]
legacy = "mariadb://reports:${LEGACY_PASSWORD}@10.0.0.12/erp"
```

Use a database user that can only read. Sinew only reads, but a read-only user makes sure no query can change anything.

### Encrypt the connection

MySqlConnector encrypts the connection when the server allows it. To require it, and to check the server's certificate, add `sslmode`:

```toml
[databases]
shop = "mysql://reports:${SHOP_PASSWORD}@db.example.com/shop?sslmode=VerifyFull"
```

`Required` insists on encryption without checking the certificate; `VerifyCA` and `VerifyFull` check it too. For a cloud database whose certificate comes from its own authority, also give the authority's file with `sslca=/path/to/ca.pem`.

## Check the connection

<!-- no-run -->
```sinew
use mysql
show read sql shop "select version() as version, database() as db"
```

A wrong password stops with `MySQL: cannot connect: Access denied for user …`. The [reference](reference.md#messages) lists the usual messages.

## Query with parameters

Write parameters `@name` in the query and give them after `with`:

<!-- no-run -->
```sinew
use mysql

since = @2026-01-01
orders = read sql shop "select id, customer, total, placed from orders where placed >= @since and status = @status" with { since: since, status: "paid" }
```

A long query can be split over lines by joining text inside parentheses:

<!-- no-run -->
```sinew
use mysql
query = ("select c.region, sum(o.total) as revenue " +
  "from orders o join customers c on c.id = o.customer_id " +
  "where o.placed >= @since group by c.region")
by_region = read sql shop query with { since: @2026-01-01 }
```

A query is Sinew text, so `{` in it starts interpolation: write `\{` and `\}` for a brace that belongs to the SQL, such as in a JSON path.

## Booleans and zero dates

MySQL has no true boolean type: `BOOL` is `TINYINT(1)`. Columns declared `BOOL` or `TINYINT(1)` come back as bools. An expression such as `select true as ok` or `select a > b` has no such declaration and comes back as the number `1` or `0`; compare it with `== 1`, or declare it: `as { ok: bool }`.

Old MySQL databases sometimes hold the date `0000-00-00`, which is not a real date. By default the driver refuses to read it and the query stops with `Unable to convert MySQL date/time to System.DateTime`. Add `allowZeroDateTime=true` to the connection and those values become missing:

```toml
[databases]
legacy = "mysql://reports:${LEGACY_PASSWORD}@db.example.com/erp?allowZeroDateTime=true"
```

## Build a report

<!-- no-run -->
```sinew
use mysql

orders = read sql shop "select customer, total, placed from orders where placed >= @since" with { since: @2026-01-01 } as { total: dec(2) }

top_customers = orders
  | group by customer
  | summarize revenue = sum(total), orders = count()
  | top 10 by revenue

show top_customers as table
chart(top_customers, x: customer, y: revenue) + bars() | save "out/top-customers.svg"
```

## Cache slow queries

<!-- no-run -->
```sinew
use mysql
orders = read sql shop "select * from orders" cache 30 min
```

The rows are kept in `.sinew/cache/sql` and reused while younger than 30 minutes. `sinew run --refresh` asks the database again.
