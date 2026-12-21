---
title: SQL Server
parent: Plugins
nav_order: 2
has_children: true
---

# SQL Server

The `sqlserver` plugin lets `read sql` query Microsoft SQL Server and Azure SQL databases. It uses Microsoft's own driver, SqlClient, so it signs in the same ways other tools do: with a SQL login, with your Windows or Kerberos account, or with Microsoft Entra ID.

## Install

In a project:

```sh
sinew add sqlserver
```

`sinew` asks once before installing it, as it does for every plugin ([Using plugins](../using-plugins.md)).

## Five-minute start

Name the database once in `sinew.toml`. The password stays in `.env`, which is never committed:

```toml
# sinew.toml
[databases]
sales = "sqlserver://reports:${SALES_PASSWORD}@sql.example.com:1433/Sales?encrypt=true"
```

```sh
# .env
SALES_PASSWORD=…
```

Then query it from a script:

<!-- no-run -->
```sinew
use sqlserver

orders = read sql sales "select OrderId, Customer, Total, Placed from dbo.Orders where Placed >= @since" with { since: @2026-01-01 }

show orders
  | group by month(Placed)
  | summarize revenue = sum(Total)
```

`sinew run` shows a note with the number of rows read, then the result. Column names keep the case the database returns them in, so `Total` stays `Total`.

## What you get

- Connections as a URL (`sqlserver://…` or `mssql://…`) or in SqlClient's own `Server=…;Database=…` form.
- Sign-in with a SQL login, Integrated Security (leave the user out), or any SqlClient `authentication` mode, such as `ActiveDirectoryInteractive`.
- Parameters written `@name`, filled from `with { … }`, never pasted into the query.
- Exact numbers for `int`, `decimal` and `money`, dates for `date`, datetimes for `datetime2` and `datetimeoffset` (in UTC).
- `cache`, `watch sql`, `explain` and `[databases]` work as for every database.

## Next

- [SQL Server guide](guide.md): connecting in each way, parameters, a monthly report, caching and CI.
- [SQL Server reference](reference.md): connection settings, type mapping and messages.
