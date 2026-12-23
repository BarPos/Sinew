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

## Icons

`icons` puts an icon before each value. Arrows compare with zero; for the other sets, say what counts as good and bad:

<!-- no-run -->
```sinew
use tables

changes = read json "data/changes.json"
changes
  | tables.styled(title: "Against last month")
  | tables.format("change", "percent")
  | tables.icons("change")
  | tables.icons("delay", "lights", above: 10, below: 5, reverse: true)   # a long delay is bad
  | tables.icons("paid", "signs", only: true)
  | tables.icons("rating", "stars", only: true)
  | show
```

A row without a value, such as West here, gets no icon.

```text
Against last month
───────────────────────────────────
region  change  delay  paid  rating
───────────────────────────────────
North    ▲ 12%    ● 3  ✓      ★★★★★
South    ▼ -4%   ○ 12  ✗      ★★☆☆☆
East      ▶ 0%    ◐ 7  ✓      ★★★☆☆
West
───────────────────────────────────
```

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

## Subtotals and crosstabs as data

`group_rows` and `totals` only draw their rows. When you need the subtotals as data, to filter, chart or save them, use `rollup`:

<!-- no-run -->
```sinew
use tables

sales | tables.rollup(by: ["region", "month"], sum: ["total", "orders"], label: "All") | show
```

The `level` column says which rows are totals: 0 for a group, 1 for a region's subtotal, 2 for the grand total. `cube: true` adds the totals per month too.

`crosstab` puts one column's values across the top:

<!-- no-run -->
```sinew
use tables

sales
  | tables.crosstab(rows: "region", cols: "month", values: "orders", percent: "row", margins: true)
  | tables.format(["Feb", "Jan", "Total"], "percent")
  | show
```

```text
────────────────────────
region  Feb   Jan  Total
────────────────────────
North   43%   57%   100%
South   46%   54%   100%
East     0%  100%   100%
Total   41%   59%   100%
────────────────────────
```

Leave out `values` to count rows, and `percent` to see the numbers themselves.

## Match names that are spelled differently

Lists from two systems rarely agree on spelling. `fuzzy_join` matches rows whose texts are nearly the same, and says how sure it is:

<!-- no-run -->
```sinew
use tables

invoices = read csv "data/invoices.csv"
customers = read csv "data/customers.csv" | select name, city

invoices | tables.fuzzy_join(customers, on: "customer", right_on: "name", left: true) | sort score | show
```

Sorted by `score`, the matches to check by hand come first. `dedupe` does the same inside one table. Mark the duplicates first, and drop them when the marks look right:

<!-- no-run -->
```sinew
use tables

people = read csv "data/customers.csv"
people | tables.dedupe(on: "name", mark: true) | where duplicate_of is not missing | show
clean = people | tables.dedupe(on: "name")
```

## The latest value before a date

`asof_join` finds, for each row, the last row of another table at or before the same moment, such as the price when a trade was made:

<!-- no-run -->
```sinew
use tables

trades = read csv "data/trades.csv"
quotes = read csv "data/quotes.csv"
trades | tables.asof_join(quotes, on: "time", by: "symbol", within: 1 h) | show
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
