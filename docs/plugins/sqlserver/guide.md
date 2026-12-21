---
title: SQL Server guide
parent: SQL Server
grand_parent: Plugins
nav_order: 1
---

# SQL Server guide
{: .no_toc }

This guide takes a project from nothing to a report that reads SQL Server every morning. It assumes the plugin is added (`sinew add sqlserver`) and that you can reach a server.

1. TOC
{:toc}

## Choose how to sign in

Write the connection under `[databases]` in `sinew.toml`. `${NAME}` is filled from `.env` or the environment, so no password is written in a file you commit.

With a SQL login:

```toml
[databases]
sales = "sqlserver://reports:${SALES_PASSWORD}@sql.example.com:1433/Sales?encrypt=true"
```

With your Windows account (or Kerberos on macOS and Linux), leave the user out:

```toml
[databases]
sales = "sqlserver://sql.example.com/Sales"
```

With Microsoft Entra ID on Azure SQL, name the `authentication` mode. An `@` inside the user name is written `%40`:

```toml
[databases]
azure = "sqlserver://you%40contoso.com@contoso.database.windows.net/Sales?authentication=ActiveDirectoryInteractive"
```

A named instance, such as SQL Server Express on your own computer, goes in `instance`. A local server usually has a certificate your computer does not trust, so allow it:

```toml
[databases]
local = "sqlserver://localhost/Sales?instance=SQLEXPRESS&trustServerCertificate=true"
```

Writing a password straight into a script is refused, so a password cannot end up in a commit by accident. When the whole connection is a secret, put it in `.env` and read it with `secret`:

<!-- no-run -->
```sinew
use sqlserver
orders = read sql secret("SALES_URL") "select top 10 * from dbo.Orders"
```

## Check the connection

A one-line query shows that the connection works and what the server is:

<!-- no-run -->
```sinew
use sqlserver
show read sql sales "select @@VERSION as version"
```

If it fails, the message starts with `SQL Server: cannot connect:` and gives SqlClient's reason. The [reference](reference.md#messages) lists the usual ones.

## Query with parameters

Values that change, such as a date range or a customer, go into the query as parameters. Write them `@name` and give them after `with`:

<!-- no-run -->
```sinew
use sqlserver

since = @2026-01-01
region = "North"

query = ("select o.OrderId, o.Total, o.Placed, c.Name as Customer " +
  "from dbo.Orders o join dbo.Customers c on c.CustomerId = o.CustomerId " +
  "where o.Placed >= @since and c.Region = @region")

orders = read sql sales query with { since: since, region: region }
```

A long query can be split over lines by joining text inside parentheses, as above. A parameter can be a number, text, a bool, a date, a datetime, a secret or `missing`. A date is sent as midnight of that day, which SQL Server compares with `date` and `datetime2` columns as you would expect. Lists cannot be parameters; filter with `where` in Sinew, or join a table in the query.

A query is Sinew text, so `{` in it starts interpolation. Write `\{` and `\}` when the SQL itself needs a brace.

## Build a monthly report

Let the database do the heavy filtering and Sinew the shaping and drawing:

<!-- no-run -->
```sinew
use sqlserver

orders = read sql sales "select Region, Total, Placed from dbo.Orders where Placed >= @since" with { since: @2026-01-01 } as { Total: dec(2) }

monthly = orders
  | group by Region, month(Placed)
  | summarize revenue = sum(Total)

show monthly as table
chart(monthly, x: month, y: revenue) + line(color: Region) | save "out/revenue.svg"
```

`as { Total: dec(2) }` checks that every total has at most two decimals and keeps them, so sums come out exact.

## Make slow queries cheap

A query that takes a minute to run does not need to run on every edit. `cache` keeps the rows on disk in `.sinew/cache/sql` and uses them while they are younger than the time you give:

<!-- no-run -->
```sinew
use sqlserver
orders = read sql sales "select * from dbo.Orders" cache 1 h
```

`sinew run --refresh` asks the server again. `sinew sql cache clear` drops every kept query.

## Keep a dashboard live

`watch sql` reads the query again on a timer while `sinew watch` or `sinew serve` runs:

<!-- no-run -->
```sinew
use sqlserver
watch sql sales "select count(*) as open_tickets from dbo.Tickets where Closed is null" as open every 1 min
show open
```

See [Live data](../../reference/live.md) for the rest.

## Run it in CI or on a schedule

On the computer that runs the report, set the secret as an environment variable instead of a `.env` file, and install with the lock:

```sh
export SALES_PASSWORD=…
sinew install --locked --yes
sinew run src/report.snw
```
