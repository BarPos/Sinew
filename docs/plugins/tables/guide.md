---
title: Tables guide
parent: Styled tables
grand_parent: Plugins
nav_order: 1
---

# Tables guide
{: .no_toc }

This guide builds the tables a monthly report needs, one function at a time. It assumes the plugin is added (`sinew add tables`) and uses the `sales.csv` from the [first page](index.md); the sample files are in [SinewPackages](https://github.com/BarPos/SinewPackages/tree/main/sources/tables/tests).

1. TOC
{:toc}

## Start from the data

Shape the data first, with Sinew's own verbs, and style it last. Styling never changes rows or values, so the order of the styling calls hardly matters, but every verb must come before the first `tables.` call:

<!-- no-run -->
```sinew
use tables

unit zl = currency "PLN"
sales = read csv "data/sales.csv" as { total: zl dec(2) }

by_region = sales | group by region | summarize total = sum(total), orders = sum(orders)
by_region | tables.styled(title: "Revenue by region") | show
```

A number column with a unit shows it (`1,250.50 zl`), with the places of its `dec(n)`, without any formatting call. To go back from a styled table to its plain rows, use `tables.rows(t)`.

## Name things for readers

Column names are for code; readers want words. `label` changes a header, `spanner` puts a label over neighbouring columns, and `move` and `hide` choose what is shown and in which order:

<!-- no-run -->
```sinew
use tables

sales
  | tables.styled(title: "Paid revenue")
  | tables.hide("share")
  | tables.move("region", after: "month")
  | tables.label("total", "Revenue")
  | tables.label("orders", "Orders")
  | tables.spanner("Paid", ["total", "orders"])
  | show
```

A spanner needs columns that sit next to each other in the data; if they don't, `move` them first. `move` without `after:` moves columns to the front. Columns are named as text, `"total"`, or as a list, `["total", "orders"]`.

## Format numbers and dates

`format` sets how a column is written:

<!-- no-run -->
```sinew
use tables

sales
  | tables.format("share", "percent")                  # 0.31 → 31%
  | tables.format("total", "compact", places: 1)       # 1,250.50 zl → 1.3K zl
  | show
```

The styles are `number`, `plain`, `currency`, `percent`, `compact`, `scientific` and `date` (with a `pattern` such as `"d MMM yyyy"`); the [reference](reference.md#formats) shows each. `currency` needs a column with a unit, so the plugin knows which currency to show.

## Groups and totals

`group_rows` puts a heading row above each group, and `subtotals` adds a row under it. `totals` adds a row at the bottom:

<!-- no-run -->
```sinew
use tables

sales
  | tables.styled(title: "By region")
  | tables.group_rows("region", subtotals: "sum")
  | tables.hide("share")
  | tables.totals(["total", "orders"])
  | show
```

```text
By region
─────────────────────────────
month           total  orders
─────────────────────────────
North
Jan       1,250.50 zl      12
Feb         980.00 zl       9
Subtotal  2,230.50 zl      21
South
Jan       2,210.25 zl      20
Feb       1,875.00 zl      17
Subtotal  4,085.25 zl      37
East
Jan         640.00 zl       6
Subtotal    640.00 zl       6
─────────────────────────────
Total     6,955.75 zl      64
─────────────────────────────
```

Both take `sum`, `mean`, `median`, `min`, `max` or `count`. `totals` sums every number column when you name none, and `label:` changes the word "Total".

## Draw the eye

Colour rules work on values, so they keep working when next month's data arrives:

<!-- no-run -->
```sinew
use tables

sales
  | tables.styled(title: "Where the money is")
  | tables.color("total", scale: "green")                          # shade by value
  | tables.bar("orders", color: "orange")                          # a bar in each cell
  | tables.highlight("region", equals: "South", row: true)         # one row stands out
  | tables.bold("orders", above: 15)
  | tables.stripe()
  | save "out/colours.html"
```

`color` shades number cells on a scale: `blue`, `green`, `red`, `orange`, `purple`, `gray`, or `diverging` for values around zero. `highlight` and `bold` pick cells by `above`, `below` or `equals`, and `row: true` styles the whole row. Colours are names or codes such as `"#ffcc00"`.

In the terminal, colours and bars show where the terminal can show colours, and not when `NO_COLOR` is set.

## Sparklines

A column that holds a list of numbers per row draws as a sparkline:

<!-- no-run -->
```sinew
use tables

trend = read json "data/trend.json"      # [{"region": "North", "weeks": [3, 5, 4, 8, 9]}, …]
trend | tables.spark("weeks") | show
```

```text
─────────────
region  weeks
─────────────
North   ▁▃▂▇█
South   █▆▅▃▁
─────────────
```

## A house style

A style you use in every report is an ordinary function:

<!-- no-run -->
```sinew
use tables

fn house(t, title) = t | tables.styled(title: title) | tables.stripe() | tables.source("Finance team")

sales | house("Paid revenue") | tables.format("share", "percent") | show
```

Put it in a package of your own to share it between projects.

## Save and publish

<!-- no-run -->
```sinew
use tables

table = sales | tables.styled(title: "Paid revenue") | tables.totals(["total", "orders"])

table | save "out/table.html"                              # a page with its own small style sheet
table | save "out/table.html" with { interactive: true }   # adds sorting, search and paging
table | save "out/table.md"                                # a plain Markdown table
table | save "out/table.xlsx"                              # title, spanners, colours, number formats, real values
```

The interactive page includes a small script only when you ask for it. The Excel workbook keeps the values as numbers, with the number formats and units, so it can still be calculated with.

In a report, `show table` puts the styled table in the HTML and Markdown output. With the [documents](../documents/index.md) plugin, the same table goes into PDF and Word as a real table, not a picture:

<!-- no-run -->
```sinew
use tables
use documents

review = report "Quarterly review" do
  show documents.figure(table, caption: "Revenue by region", label: "tab:revenue")
end
review | save "out/review.pdf"
```
