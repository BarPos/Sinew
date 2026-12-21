---
title: SQL Server reference
parent: SQL Server
grand_parent: Plugins
nav_order: 2
---

# SQL Server reference
{: .no_toc }

1. TOC
{:toc}

## Connections

A connection starts with `sqlserver:` or `mssql:`. It is written in `sinew.toml` under `[databases]`, or kept whole in a secret; a password written in the script is refused.

| Connection | Meaning |
| --- | --- |
| `sqlserver://user:${PASSWORD}@host:1433/database` | a SQL login |
| `sqlserver://host/database` | no user: Integrated Security, with your Windows account, or Kerberos on macOS and Linux |
| `sqlserver://host/database?instance=SQLEXPRESS` | a named instance |
| `sqlserver://host:1433/database?encrypt=true&trustServerCertificate=false` | SqlClient settings after `?` |
| `mssql://…` | the same as `sqlserver://…` |
| `sqlserver:Server=host;Database=Sales;User ID=app;Password=${PASSWORD}` | SqlClient's own connection string, after `sqlserver:` |

The port is optional; without it SqlClient uses 1433, or asks the SQL Server Browser for a named instance. The database after `/` is optional too; without it, the login's default database is used. Parts of the user name or password that are not letters or digits can be written with `%` escapes, such as `%40` for `@`.

## Settings after `?`

Any SqlClient connection-string keyword can follow `?`, as `name=value` pairs joined with `&`. These three are also accepted in the short form shown:

| Setting | Means |
| --- | --- |
| `encrypt` | `true` (SqlClient's default), `false`, or `strict` for TDS 8 |
| `trustServerCertificate` | `true` to accept a certificate your computer does not trust, as on a local or test server |
| `authentication` | how to sign in with Microsoft Entra ID: `ActiveDirectoryPassword`, `ActiveDirectoryInteractive`, `ActiveDirectoryIntegrated`, `ActiveDirectoryManagedIdentity`, `ActiveDirectoryDefault` and the others SqlClient knows |
| `instance` | the instance name, added after the host |

Other useful keywords include `Connect Timeout` (seconds to wait for the server, 15 by default), `Command Timeout` (seconds a query may run, 30 by default), `ApplicationIntent=ReadOnly` (to read from an Availability Group secondary) and `MultiSubnetFailover=true`. The application name is set to `sinew`, so a database administrator can see where a query came from.

## Parameters

Values after `with` are bound by name and written `@name` in the query:

<!-- no-run -->
```sinew
read sql sales "select * from dbo.Orders where Placed >= @since and Region = @region" with { since: @2026-01-01, region: "North" }
```

| Sinew value | Sent as |
| --- | --- |
| number | `decimal` |
| float | `float` |
| text | `nvarchar` |
| bool | `bit` |
| date | `datetime`, at midnight |
| datetime | `datetime` |
| secret | its value, as text |
| `missing` | `NULL` |

A list, record or table cannot be a parameter.

## Types

| SQL Server type | Sinew type |
| --- | --- |
| `tinyint`, `smallint`, `int`, `bigint` | number |
| `decimal`, `numeric`, `money`, `smallmoney` | number, exact |
| `float`, `real` | float |
| `bit` | bool |
| `char`, `varchar`, `nchar`, `nvarchar`, `text`, `ntext`, `xml` | text |
| `date` | date |
| `datetime`, `datetime2`, `smalldatetime` | datetime |
| `datetimeoffset` | datetime, in UTC |
| `time` | text, such as `10:30:00` |
| `uniqueidentifier` | text |
| `binary`, `varbinary`, `image` | text, as hexadecimal |
| `NULL` | missing |

Column names keep their case. A column without a name, such as `select count(*)`, is called `column1`, `column2` and so on by position; give it a name with `as`. When two columns have the same name, the second becomes `name_2`.

## Messages

Every message starts with `SQL Server:` and points at the `read sql` that failed.

| Message | Means |
| --- | --- |
| `cannot connect: Login failed for user '…'` | the user name or password is wrong, or the login has no access to the database |
| `cannot connect: … error occurred during the pre-login handshake` | usually the server's certificate is not trusted by this computer: add `trustServerCertificate=true` for a server you know, or install the certificate |
| `cannot connect: A network-related or instance-specific error …` | the host, port or instance is wrong, or a firewall blocks it |
| `this SQL Server connection is not valid: Keyword not supported: '…'` | a setting after `?` is misspelt |
| `the database refused the query: Invalid object name '…'` | the table does not exist, or is in another schema or database: write `dbo.Orders` |
| `the database refused the query: …` | any other error from SQL Server, with its text |
| `parameter x cannot be a list, record or table` | pass a number, text, bool, date or datetime |
| `a connection starts with its scheme, as in sqlserver://…` | the connection has no `sqlserver:` in front |

## Limits

- `read sql` reads; `write sql` does not write to SQL Server. Run inserts and updates with SQL Server's own tools.
- A query returns one result set. Only the first is read when a batch returns several.
- `sinew sql tables` does not list SQL Server's tables; query `INFORMATION_SCHEMA.TABLES` instead.
