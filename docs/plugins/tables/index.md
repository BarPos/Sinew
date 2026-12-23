---
title: Styled tables
parent: Plugins
nav_order: 12
has_children: true
---

# Styled tables

The `tables` plugin turns a Sinew table into a table ready to publish: a title and subtitle, labels over groups of columns, number formats, colours, bars and sparklines in cells, group rows with subtotals, a totals row, icons, footnotes and a source line. It also shapes data in ways Sinew's own verbs do not: rollups, crosstabs, joins on similar names or the nearest date, finding duplicates, and transposing. The same styled table shows in the terminal, saves as HTML, Markdown and Excel, goes into reports, and goes into PDF and Word documents as a real table through the [documents](../documents/index.md) plugin.

## Install

In a project:

```sh
sinew add tables
```

`sinew` asks once before installing it, as it does for every plugin ([Using plugins](../using-plugins.md)). It needs Sinew 2026.12.22 or later, the first release with plugin contract 3. Icons and the data functions came in version 0.2.0 of the plugin; a project that already has 0.1 moves to it with `sinew add tables@^0.2`.

## Five-minute start

Given `sales.csv`:

```text
region,month,total,orders,share
North,Jan,1250.50,12,0.31
North,Feb,980,9,0.24
South,Jan,2210.25,20,0.45
South,Feb,1875,17,0.38
East,Jan,640,6,0.16
```

<!-- no-run -->
```sinew
use tables

unit zl = currency "PLN"
sales = read csv "data/sales.csv" as { total: zl dec(2) }

sales
  | tables.styled(title: "Paid revenue", subtitle: "January and February 2026")
  | tables.spanner("Totals", ["total", "orders"])
  | tables.label("region", "Region")
  | tables.format("share", "percent")
  | tables.footnote("Paid orders only.", "orders")
  | tables.source("CRM export")
  | tables.totals(["total", "orders"])
  | show
```

```text
Paid revenue
January and February 2026
──────────────────────────────────────────
                      Totals
               ────────────────────
Region  month        total  orders¹  share
──────────────────────────────────────────
North   Jan    1,250.50 zl       12    31%
North   Feb      980.00 zl        9    24%
South   Jan    2,210.25 zl       20    45%
South   Feb    1,875.00 zl       17    38%
East    Jan      640.00 zl        6    16%
──────────────────────────────────────────
Total          6,955.75 zl       64
──────────────────────────────────────────
¹ Paid orders only.
Source: CRM export
```

Every styling function takes a table, or a table already styled, first, so they chain with `|`. The table's data does not change: styling only decides how it looks.

## What you get

- 22 functions for titles, labels, spanners, formats, colours, bars, icons, sparklines, groups, totals, notes and layout.
- 7 data functions: `rollup`, `crosstab`, `fuzzy_join`, `dedupe`, `asof_join`, `transpose` and `split_rows`.
- One styled table for every output: the terminal, `.html` (with sorting, search and paging on request), `.md`, `.xlsx`, `.csv`, reports, and PDF and Word through the documents plugin.
- Units and `dec(n)` places shown without any formatting call.
- Clear messages for misspelt columns, with a suggestion.

## Next

- [Tables guide](guide.md): building a table step by step, groups and totals, colour rules, a house style and every output.
- [Tables reference](reference.md): every function and argument, the formats, where tables show, and the messages.
