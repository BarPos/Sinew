---
title: dBase and FoxPro
parent: Plugins
nav_order: 9
has_children: true
---

# dBase and FoxPro (.dbf)

The `dbf` plugin adds `read dbf`, which reads `.dbf` tables from dBase III to 7, Clipper, FoxPro and Visual FoxPro, with their memo files. Many accounting, inventory, mapping (shapefile attributes) and point-of-sale programs still keep their data in `.dbf` files.

## Install

In a project:

```sh
sinew add dbf
```

`sinew` asks once before installing it, as it does for every plugin ([Using plugins](../using-plugins.md)).

## Five-minute start

<!-- no-run -->
```sinew
use dbf

customers = read dbf "data/customers.dbf"
show customers
```

```text
customers · 3 rows × 6 columns · from dbf:customers.dbf
name   city      balance  joined      active   notes
text   text       number  date?       bool?    text?
-----  --------  -------  ----------  -------  --------------
Ada    London    1250.50  2026-01-05  true     first customer
Grace  New York    -3.25  2026-02-01  false    missing
Zoë    Kraków       0.00  missing     missing  accents: łódź
```

Field names come in lower case. `notes` is a memo field: its text was read from `customers.dbt`, next to the table. Rows marked deleted are left out; this file has one more.

## What you get

- Character, numeric, float, date, logical, integer, currency, double, datetime and memo fields.
- Text decoded with the code page the file names, or the one you give with `encoding`.
- `deleted: true` to see the rows marked deleted, with a `deleted` column.
- `as { … }` to declare column types.

## Next

- [dbf guide](guide.md): encodings, deleted rows, memo files and reading a whole folder of tables.
- [dbf reference](reference.md): every field type, code page and message.
