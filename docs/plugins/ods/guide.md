---
title: ODS guide
parent: OpenDocument spreadsheets
grand_parent: Plugins
nav_order: 1
---

# ODS guide
{: .no_toc }

Spreadsheets made by people are rarely a clean table starting at A1. This guide shows how to get the table you want out of one. It assumes the plugin is added (`sinew add ods`). To follow along, download [`sales.ods`](https://github.com/BarPos/SinewPackages/tree/main/sources/ods/tests) into your project's `data` folder.

1. TOC
{:toc}

## Find the sheet

`ods.sheets` lists the sheets, in the order of their tabs:

<!-- no-run -->
```sinew
use ods
print(ods.sheets("data/sales.ods"))
```

```text
["Summary", "March"]
```

Choose one by name, or by its number counting from 1:

<!-- no-run -->
```sinew
use ods
march = read ods "data/sales.ods" with { sheet: "March" }
summary = read ods "data/sales.ods" with { sheet: 1 }
```

A name that is not there stops with the list of names that are: `there is no sheet "Marhc"; sheets: "Summary", "March"`.

## Skip titles and notes

Without `range`, `read ods` starts at cell A1 and reads everything that is filled. A sheet with a title above the table, or a table that starts in column B, gives empty rows and columns of missing values. Give the table's corners with `range`:

<!-- no-run -->
```sinew
use ods
march = read ods "data/sales.ods" with { sheet: "March", range: "B3:C5" }
show march as table
```

```text
march · 2 rows × 2 columns · from ods:sales.ods
     a  b
number  text
------  ----
     1  x
     2  y
```

The first row of the range gives the names. When the sheet grows every month, make the range taller than it needs to be: empty rows at the end are dropped.

## Sheets without a header row

`header: false` reads the first row as data and names the columns A, B, C… by their position in the range:

<!-- no-run -->
```sinew
use ods
raw = read ods "data/sales.ods" with { sheet: "March", range: "B4:C5", header: false }
named = raw | rename id = A, code = B
```

## Get the types right

The plugin reads the value a cell holds, not how it is formatted:

- `1,250.50 zł` in a currency cell is the exact number `1250.50`.
- `25 %` in a percentage cell is `0.25`.
- A date is a date, whatever format the cell shows it in; a date with a time is a datetime.
- A number typed as text (with a leading `'`) stays text.

Each column gets one type. A column with numbers and some text becomes text, so check columns you will calculate with by declaring their types. A cell that does not fit then stops the run at the read, instead of a sum going wrong later:

<!-- no-run -->
```sinew
use ods
sales = read ods "data/sales.ods" as { revenue: dec(2), orders: int }
```

## Read several sheets

When every month has its own sheet with the same columns, read each and stack them with `union`. `derive` keeps the sheet's name in a column, so you can still tell the months apart:

<!-- no-run -->
```sinew
use ods

jan = read ods "data/2026.ods" with { sheet: "January" } | derive month = "January"
feb = read ods "data/2026.ods" with { sheet: "February" } | derive month = "February"
year = jan | union feb
```
