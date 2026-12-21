---
title: Oracle guide
parent: Oracle
grand_parent: Plugins
nav_order: 1
---

# Oracle guide
{: .no_toc }

This guide connects a project to an Oracle database and builds a report from it. It assumes the plugin is added (`sinew add oracle`).

1. TOC
{:toc}

## Connect

### With a service name

Most Oracle databases are reached by host, port and service name. Write them as a URL in `sinew.toml`; the port defaults to 1521:

```toml
[databases]
erp = "oracle://reports:${ERP_PASSWORD}@db.example.com:1521/ERPPDB"
```

The service name is the pluggable database's name, not the SID of the container database. Ask your database administrator for it, or look in `tnsnames.ora` for `SERVICE_NAME`.

### With TNS names or a wallet

When your company connects through `tnsnames.ora`, or a cloud database needs a wallet, use ODP.NET's own form after `oracle:`. It takes any ODP.NET connection-string attribute:

```toml
[databases]
erp = "oracle:User Id=reports;Password=${ERP_PASSWORD};Data Source=ERP_PROD;TNS_ADMIN=/etc/oracle"
cloud = "oracle:User Id=reports;Password=${ADB_PASSWORD};Data Source=mydb_high;TNS_ADMIN=/home/me/wallet;Wallet_Location=/home/me/wallet"
```

`Data Source` is an alias from `tnsnames.ora` in the `TNS_ADMIN` folder, or a full connect descriptor.

Use a database user that can only read the tables the report needs.

## Check the connection

<!-- no-run -->
```sinew
use oracle
show read sql erp "select banner_full from v$version"
```

A wrong password stops with `Oracle: cannot connect: ORA-01017`, and a wrong host or service name with `ORA-50201`. The [reference](reference.md#messages) explains the usual ones.

## Query with parameters

Write parameters `:name` in the query and give them after `with`. They are bound by name, so the same one can appear twice:

<!-- no-run -->
```sinew
use oracle

late = read sql erp "select invoice_no, customer, amount, due from invoices where due < :today and paid_on is null and amount > :floor" with { today: today(), floor: 100 }
```

A long query can be split over lines by joining text inside parentheses:

<!-- no-run -->
```sinew
use oracle
query = ("select c.region, sum(i.amount) as revenue " +
  "from invoices i join customers c on c.id = i.customer_id " +
  "where i.issued >= :since group by c.region")
by_region = read sql erp query with { since: @2026-01-01 }
```

## Names, dates and numbers

**Column names.** Oracle stores unquoted names in capitals. The plugin turns names that are all capitals into lower case, so `select invoice_no` gives a column `invoice_no`. A name you quote with lower-case letters, such as `"Total"`, keeps its case.

**Dates.** An Oracle `DATE` holds a time of day too, so it comes back as a datetime. When you only care about the day, group by it with `day(issued)`, or by `month(issued)` and the other periods; the time of day drops out. A date you pass as a parameter is sent as midnight of that day.

**Numbers.** `NUMBER` columns are exact numbers. Oracle does not keep trailing zeros, so `2.50` in a `NUMBER(10,2)` column comes back as `2.5`. Declare the scale when you want it shown and checked:

<!-- no-run -->
```sinew
use oracle
invoices = read sql erp "select invoice_no, amount from invoices" as { amount: dec(2) }
```

## Build a report

<!-- no-run -->
```sinew
use oracle

invoices = read sql erp "select customer, amount, issued from invoices where issued >= :since" with { since: @2026-01-01 } as { amount: dec(2) }

monthly = invoices
  | group by month(issued)
  | summarize invoiced = sum(amount), invoices = count()

show monthly as table
chart(monthly, x: month, y: invoiced) + bars() | save "out/invoiced.svg"
```

## Cache slow queries

<!-- no-run -->
```sinew
use oracle
invoices = read sql erp "select * from invoices" cache 1 h
```

The rows are kept in `.sinew/cache/sql` and reused while younger than an hour. `sinew run --refresh` asks the database again.
