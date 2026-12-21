---
title: MySQL reference
parent: MySQL and MariaDB
grand_parent: Plugins
nav_order: 2
---

# MySQL reference
{: .no_toc }

1. TOC
{:toc}

## Connections

A connection starts with `mysql:` or `mariadb:`. It is written in `sinew.toml` under `[databases]`, or kept whole in a secret; a password written in the script is refused.

| Connection | Meaning |
| --- | --- |
| `mysql://user:${PASSWORD}@host:3306/database` | a URL; the port defaults to 3306 |
| `mysql://user:${PASSWORD}@host/database?sslmode=Required` | MySqlConnector settings after `?` |
| `mariadb://…` | the same, for MariaDB |
| `mysql:Server=host;Database=shop;User ID=app;Password=${PASSWORD}` | MySqlConnector's own connection string, after `mysql:` |

Parts of the user name or password that are not letters or digits can be written with `%` escapes, such as `%40` for `@`.

## Settings after `?`

Any MySqlConnector connection option can follow `?`, as `name=value` pairs joined with `&`. `sslmode` (or `ssl-mode`) is accepted in lower case. The ones most often needed:

| Setting | Means |
| --- | --- |
| `sslmode` | `Preferred` (the default: encrypt when the server can), `Required`, `VerifyCA`, `VerifyFull`, or `None` |
| `sslca` | the certificate authority's file, for `VerifyCA` and `VerifyFull` |
| `allowZeroDateTime` | `true` to read `0000-00-00` dates as missing instead of stopping |
| `connectionTimeout` | seconds to wait for the server (15 by default) |
| `defaultCommandTimeout` | seconds a query may run (30 by default) |
| `characterSet` | the character set to talk in; `utf8mb4` is the default and right for nearly everything |

The full list is in [MySqlConnector's documentation](https://mysqlconnector.net/connection-options/).

## Parameters

Values after `with` are bound by name and written `@name` in the query:

<!-- no-run -->
```sinew
read sql shop "select * from orders where placed >= @since and status = @status" with { since: @2026-01-01, status: "paid" }
```

Numbers, floats, text, bools, dates, datetimes, secrets and `missing` (sent as `NULL`) can be parameters. A date is sent as midnight of that day. A list, record or table cannot be a parameter.

## Types

| MySQL type | Sinew type |
| --- | --- |
| `TINYINT`, `SMALLINT`, `MEDIUMINT`, `INT`, `BIGINT`, signed or unsigned, `YEAR`, `BIT` | number |
| `BOOL`, `TINYINT(1)` | bool |
| `DECIMAL`, `NUMERIC` | number, exact |
| `FLOAT`, `DOUBLE` | float |
| `CHAR`, `VARCHAR`, `TEXT`, `ENUM`, `SET`, `JSON` | text |
| `DATE` | date |
| `DATETIME`, `TIMESTAMP` | datetime |
| `TIME` | text, such as `10:30:00` |
| `BINARY`, `VARBINARY`, `BLOB` | text, as hexadecimal |
| `0000-00-00` with `allowZeroDateTime=true` | missing |
| `NULL` | missing |

`TIMESTAMP` values come back in the session's time zone, which is the server's unless the connection sets another. Column names keep the case the server returns. A column without a name is called `column1`, `column2` and so on by position, and a repeated name becomes `name_2`.

## Messages

Every message starts with `MySQL:` and points at the `read sql` that failed.

| Message | Means |
| --- | --- |
| `cannot connect: Access denied for user '…'@'…'` | wrong user name or password, or the user may not connect from this computer |
| `cannot connect: Unable to connect to any of the specified MySQL hosts.` | wrong host or port, the server is down, or a firewall blocks it |
| `this MySQL connection is not valid: Option '…' not supported.` | a setting after `?` is misspelt |
| `the database refused the query: Table '…' doesn't exist` | wrong table name, or the wrong database in the connection |
| `the database refused the query: You have an error in your SQL syntax …` | the SQL itself is wrong; the message quotes the part MySQL stopped at |
| `Unable to convert MySQL date/time to System.DateTime …` | the table holds `0000-00-00` dates: add `allowZeroDateTime=true` |
| `parameter x cannot be a list, record or table` | pass a number, text, bool, date or datetime |

## Limits

- `read sql` reads; `write sql` does not write to MySQL.
- A query returns one result set; only the first is read.
- `sinew sql tables` does not list MySQL's tables; query `information_schema.tables` instead.
