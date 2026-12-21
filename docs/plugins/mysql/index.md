---
title: MySQL and MariaDB
parent: Plugins
nav_order: 3
has_children: true
---

# MySQL and MariaDB

The `mysql` plugin lets `read sql` query MySQL and MariaDB databases, including managed ones such as Amazon RDS and Aurora, Azure Database for MySQL and Google Cloud SQL. It uses the MySqlConnector driver.

## Install

In a project:

```sh
sinew add mysql
```

`sinew` asks once before installing it, as it does for every plugin ([Using plugins](../using-plugins.md)).

## Five-minute start

Name the database once in `sinew.toml`, with the password in `.env`:

```toml
# sinew.toml
[databases]
shop = "mysql://reports:${SHOP_PASSWORD}@db.example.com:3306/shop"
```

```sh
# .env
SHOP_PASSWORD=…
```

Then query it:

<!-- no-run -->
```sinew
use mysql

orders = read sql shop "select id, customer, total, paid, placed from orders where placed >= @since" with { since: @2026-01-01 }

show orders | where paid | group by month(placed) | summarize revenue = sum(total) as table
```

```text
orders · 2 rows × 2 columns · from MySQL
month    revenue
month     number
-------  -------
2026-01    12.50
2026-02     3.25
```

## What you get

- Connections as a URL (`mysql://…` or `mariadb://…`) or in MySqlConnector's own `Server=…;Database=…` form.
- Parameters written `@name`, filled from `with { … }`.
- `BOOL` columns as bools, `DECIMAL` as exact numbers, `DATE` as dates, `DATETIME` and `TIMESTAMP` as datetimes.
- `cache`, `watch sql`, `explain` and `[databases]` work as for every database.

## Next

- [MySQL guide](guide.md): connecting securely, parameters, zero dates, a report and caching.
- [MySQL reference](reference.md): connection settings, type mapping and messages.
