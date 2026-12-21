---
title: Oracle reference
parent: Oracle
grand_parent: Plugins
nav_order: 2
---

# Oracle reference
{: .no_toc }

1. TOC
{:toc}

## Connections

A connection starts with `oracle:`. It is written in `sinew.toml` under `[databases]`, or kept whole in a secret; a password written in the script is refused.

| Connection | Meaning |
| --- | --- |
| `oracle://user:${PASSWORD}@host:1521/service_name` | EZConnect: host, port (1521 when left out) and service name |
| `oracle://user:${PASSWORD}@host/service_name?Connection Timeout=30` | ODP.NET attributes after `?` |
| `oracle:User Id=…;Password=${PASSWORD};Data Source=…` | ODP.NET's own connection string, after `oracle:` |

In ODP.NET's form, `Data Source` can be EZConnect (`host:1521/service`), a TNS alias from `tnsnames.ora`, or a full connect descriptor (`(DESCRIPTION=(ADDRESS=…)(CONNECT_DATA=(SERVICE_NAME=…)))`). `TNS_ADMIN` names the folder that holds `tnsnames.ora`, and `Wallet_Location` the folder of a wallet, as for Autonomous Database.

Parts of the user name or password that are not letters or digits can be written with `%` escapes in the URL form, such as `%40` for `@`.

## Useful attributes

| Attribute | Means |
| --- | --- |
| `Connection Timeout` | seconds to wait for the server (15 by default) |
| `TNS_ADMIN` | the folder with `tnsnames.ora` and `sqlnet.ora` |
| `Wallet_Location` | the folder with the wallet (`cwallet.sso`) |
| `DBA Privilege` | `SYSDBA` or `SYSOPER`; not needed for reports |

Any other ODP.NET managed driver attribute works too.

## Parameters

Values after `with` are bound by name and written `:name` in the query:

<!-- no-run -->
```sinew
read sql erp "select * from invoices where issued >= :since and customer = :customer" with { since: @2026-01-01, customer: "Ada" }
```

Numbers, floats, text, bools, dates, datetimes, secrets and `missing` (sent as `NULL`) can be parameters. A date is sent as midnight of that day. A list, record or table cannot be a parameter.

## Types

| Oracle type | Sinew type |
| --- | --- |
| `NUMBER`, `NUMBER(p,s)`, `INTEGER`, `FLOAT` | number, exact (up to 28 significant digits) |
| `BINARY_FLOAT`, `BINARY_DOUBLE` | float |
| `CHAR`, `VARCHAR2`, `NCHAR`, `NVARCHAR2`, `CLOB`, `NCLOB` | text |
| `DATE` | datetime (an Oracle `DATE` has a time of day) |
| `TIMESTAMP` | datetime |
| `TIMESTAMP WITH TIME ZONE`, `WITH LOCAL TIME ZONE` | datetime |
| `RAW`, `BLOB` | text, as hexadecimal |
| `NULL`, and the empty string, which Oracle stores as `NULL` | missing |

A `NUMBER` does not keep trailing zeros, so `2.50` comes back as `2.5`; `as { amount: dec(2) }` shows and checks two decimals.

## Column names

Names Oracle returns in capitals become lower case: `select TOTAL` and `select total` both give `total`. A name with any lower-case letter, which you can only get by quoting (`select 3 as "Total"`), keeps its case. A column without a name is called `column1`, `column2` and so on, and a repeated name becomes `name_2`.

## Messages

Every message starts with `Oracle:` and points at the `read sql` that failed. Oracle's own errors are quoted with their `ORA-` number and a link to Oracle's help page.

| Message | Means |
| --- | --- |
| `cannot connect: ORA-01017: invalid credential or not authorized; logon denied` | wrong user name or password, or the account is locked |
| `cannot connect: ORA-50201: Oracle Communication: Failed to connect to server or failed to parse connect string` | the host, port or service name is wrong, or a firewall blocks it |
| `cannot connect: ORA-12514 …` | the listener answered but does not know the service name |
| `the database refused the query: ORA-00942: table or view … does not exist` | the table is in another schema (write `owner.table`) or you have no right to read it |
| `the database refused the query: ORA-00904: … invalid identifier` | a column name is wrong; quoted names are case-sensitive |
| `this Oracle connection is not valid: …` | an attribute in the connection is misspelt |
| `parameter x cannot be a list, record or table` | pass a number, text, bool, date or datetime |

## Limits

- `read sql` reads; `write sql` does not write to Oracle.
- `sinew sql tables` does not list Oracle's tables; query `all_tables` instead.
- Oracle's thick-client features, such as LDAP naming, need the full Oracle Client and are not available.
