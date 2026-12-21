---
title: OpenDocument spreadsheets
parent: Plugins
nav_order: 6
has_children: true
---

# OpenDocument spreadsheets (.ods)

The `ods` plugin adds `read ods`, which reads `.ods` spreadsheets from LibreOffice Calc, OpenOffice, Collabora and other office suites that save OpenDocument. It reads the values the spreadsheet stores, not the text it shows, so numbers stay exact and dates stay dates whatever the cell format.

## Install

In a project:

```sh
sinew add ods
```

`sinew` asks once before installing it, as it does for every plugin ([Using plugins](../using-plugins.md)).

## Five-minute start

<!-- no-run -->
```sinew
use ods

sales = read ods "data/sales.ods"
show sales
```

```text
sales · 3 rows × 5 columns · from ods:sales.ods
region  revenue   orders  opened      active
text     number  number?  date        bool
------  -------  -------  ----------  ------
North   1250.50     12.0  2026-01-05  true
South    980.00      9.0  2026-02-01  false
East    1100.25  missing  2026-03-09  true
```

The first sheet is read, its first row gives the column names, and each column gets one type. An empty cell is missing.

Pick another sheet, or part of one:

<!-- no-run -->
```sinew
use ods
print(ods.sheets("data/sales.ods"))                               # ["Summary", "March"]
march = read ods "data/sales.ods" with { sheet: "March", range: "B3:C5" }
```

## What you get

- `read ods` with the options `sheet`, `range` and `header`.
- `ods.sheets(file)`, the names of the sheets in order.
- Numbers, percentages and currency amounts as exact numbers, dates as dates, true/false cells as bools.
- Formulas read as the value they last calculated.
- `as { … }` to declare column types, as for CSV.

## Next

- [ODS guide](guide.md): sheets, ranges, title rows, types and several sheets at once.
- [ODS reference](reference.md): every option, the type mapping and the messages.
