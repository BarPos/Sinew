---
title: Oracle
parent: Plugins
nav_order: 4
has_children: true
---

# Oracle

The `oracle` plugin lets `read sql` query Oracle Database, including Autonomous Database and Oracle Database Free. It uses Oracle's own managed driver, ODP.NET, so no Oracle Client or Instant Client has to be installed.

## Install

In a project:

```sh
sinew add oracle
```

`sinew` asks once before installing it, as it does for every plugin ([Using plugins](../using-plugins.md)).

## Five-minute start

Name the database once in `sinew.toml`, with the password in `.env`. The part after the port is the service name:

```toml
# sinew.toml
[databases]
erp = "oracle://reports:${ERP_PASSWORD}@db.example.com:1521/ERPPDB"
```

```sh
# .env
ERP_PASSWORD=…
```

Then query it:

<!-- no-run -->
```sinew
use oracle

invoices = read sql erp "select invoice_no, customer, amount, issued from invoices where issued >= :since" with { since: @2026-01-01 }

show invoices | group by customer | summarize total = sum(amount) as table
```

Oracle names unquoted columns in capitals; Sinew gives them to you in lower case, so `AMOUNT` is `amount`.

## What you get

- Connections as an EZConnect URL (`oracle://user@host:port/service`) or in ODP.NET's own form, which also takes TNS names.
- Parameters written `:name`, bound by name, filled from `with { … }`.
- `NUMBER` as exact numbers, `DATE` and `TIMESTAMP` as datetimes, `BINARY_DOUBLE` as floats.
- `cache`, `watch sql`, `explain` and `[databases]` work as for every database.

## Next

- [Oracle guide](guide.md): connecting with a service name, TNS or a wallet, parameters, dates and a report.
- [Oracle reference](reference.md): connection settings, type mapping and messages.
