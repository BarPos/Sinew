---
title: dbf guide
parent: dBase and FoxPro
grand_parent: Plugins
nav_order: 1
---

# dbf guide
{: .no_toc }

`.dbf` files often come from programs that are decades old, so the trouble is rarely the format and usually the letters, the deleted rows and the files around the table. This guide covers those. It assumes the plugin is added (`sinew add dbf`); the sample files are in [SinewPackages](https://github.com/BarPos/SinewPackages/tree/main/sources/dbf/tests).

1. TOC
{:toc}

## Keep the files together

A table with memo fields has a second file with the same name: `.dbt` for dBase, `.fpt` for FoxPro. Copy both. Without it, the memo columns are missing, and nothing else is wrong, so it is easy to miss.

Index files (`.ndx`, `.mdx`, `.cdx`, `.ntx`) are not needed; the plugin reads the rows in the order they are stored.

## Fix the letters

Old programs wrote text in a code page, not UTF-8. The table's header usually names it, and the plugin uses that. When the header names none, Windows-1252 (Western European) is used. If letters such as `ł`, `ő` or `ж` come out wrong, the header is missing or wrong; give the code page yourself:

<!-- no-run -->
```sinew
use dbf
customers = read dbf "data/customers.dbf" with { encoding: "cp852" }
```

| Data from | Try |
| --- | --- |
| DOS programs in Central Europe (Polish, Czech, Hungarian…) | `"cp852"` |
| DOS programs in Western Europe or the US | `"cp437"` or `"cp850"` |
| Windows programs in Central Europe | `"windows-1250"` |
| Windows programs in Western Europe or the US | `"windows-1252"` |
| Russian and other Cyrillic, DOS or Windows | `"cp866"` or `"windows-1251"` |

The encoding applies to character and memo fields. Field names are always plain ASCII.

## Deleted rows

dBase does not remove a deleted row; it marks it and leaves it in the file until the table is packed. `read dbf` leaves marked rows out, as the program that wrote them did. To see them, for an audit or to recover data, ask for them:

<!-- no-run -->
```sinew
use dbf
all = read dbf "data/customers.dbf" with { deleted: true }
show all | where deleted | select name, city as table
```

`deleted: true` adds a `deleted` column, `true` for the marked rows.

## Numbers and money

Numeric fields (`N`) are stored as text in the file, and become exact numbers. Their declared decimals are not kept as a scale, so declare it to check it and to show it:

<!-- no-run -->
```sinew
use dbf
customers = read dbf "data/customers.dbf" as { balance: dec(2) }
```

Currency fields (`Y`, FoxPro) have four decimals and are exact. Double fields (`B` and `O`) are floats; with declared decimals, they become exact numbers rounded to those decimals.

A numeric field full of `*` is how dBase writes a number too large for its field. It is read as missing.

## Read a folder of tables

Old systems keep one table per file. Read the ones you need and join them in Sinew:

<!-- no-run -->
```sinew
use dbf

customers = read dbf "data/klienci.dbf" with { encoding: "cp852" }
invoices = read dbf "data/faktury.dbf" with { encoding: "cp852" }

by_customer = invoices
  | join customers on kod
  | group by nazwa
  | summarize total = sum(kwota)
```

Field names are cut to ten characters by the format, so the same key often has the same short name in every table, which makes the joins easy.

## Shapefile attributes

A shapefile's attributes are a `.dbf` file next to the `.shp`. Read it like any table; the shapes themselves are not read:

<!-- no-run -->
```sinew
use dbf
regions = read dbf "maps/regions.dbf"
```
