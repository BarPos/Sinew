---
title: A monthly sales report
parent: Tutorials
nav_order: 1
---

# A monthly sales report
{: .no_toc }

You have an export of orders, `sales.csv`, and a list of regions, `regions.csv`. By the end of this tutorial you will have a script that prints paid revenue per month and region, draws it as a chart, and saves both the chart and the table.

1. TOC
{:toc}

## Look at the data

Start the REPL with `sinew` in the folder that holds `data/`, or write the lines below into `report.snw` and run `sinew run report.snw`.

```sinew
unit zl = currency "PLN"
sales   = read csv "data/sales.csv" as { amount: zl dec(2), date: date }
regions = read csv "data/regions.csv"
show sales | head 5
```

`read csv` detects the delimiter, the decimal mark, the encoding and the header, and tells you what it found:

```text
note: sales.csv: 24 rows, 6 columns; delimiter ',', decimal point, UTF-8, header row
sales · 5 rows × 6 columns · from sales.csv
    id  date        region_id  status     amount  customer
number  date           number  text    zl dec(2)  text
------  ----------  ---------  ------  ---------  --------
     1  2026-09-11          2  paid       592.82  Ben
     2  2026-09-27          1  paid       532.85  Dev
     3  2026-09-02          1  paid       387.99  Dev
     4  2026-09-03          4  paid       747.63  Ben
     5  2026-09-08          1  paid        63.64  Dev
```

Two things are worth noticing:

- `as { amount: zl dec(2), date: date }` gives two columns a type. `amount` is money in zloty with exactly two decimal places, so sums are exact to the cent. Other columns get a type from their values.
- `unit zl = currency "PLN"` declares the unit first. Units are covered in [the next tutorial](currencies.md); here they make sure that nothing else is ever added to an amount by mistake.

## Ask a first question

How many orders are there of each status, and what are they worth?

```sinew
show sales
  | group by status
  | summarize orders = count(), total = sum(amount)
  | sort status as table
```

```text
status    orders     total
text      number        zl
--------  ------  --------
paid          20  10005.42
pending        2   1193.89
refunded       2    908.74
```

Read the pipeline from top to bottom: take `sales`, put the rows into groups by `status`, make one row per group with a count and a sum, and sort. `as table` asks for a table; without it, `show` would draw bars, because a category and a number make a bar chart.

## Keep the paid orders and add region names

```sinew
paid = sales
  | where status == "paid"
  | join regions on region_id expect one
```

`where` keeps the rows where the condition is true. `join … on region_id` adds the columns of `regions` to each order with the same `region_id`. `expect one` makes the join stop the run if a region appeared twice in `regions.csv`, which would silently double the orders.

## Revenue per month and region

```sinew
monthly = paid
  | group by month(date), region
  | summarize total = sum(amount), orders = count()
  | sort month, region
show monthly as table
```

```text
month    region    total  orders
month    text         zl  number
-------  ------  -------  ------
2026-09  North    984.48       3
2026-09  South   1087.40       3
2026-09  West     747.63       1
2026-10  East    1350.91       2
...
```

`month(date)` turns each date into its month, and grouping by it makes a column named `month`. `week`, `quarter` and `year` work the same way.

## Draw it

```sinew
chart(monthly, x: month, y: total)
  + line(color: region)
  + points()
  | title "Paid revenue by region"
  | save "out/revenue.svg"
```

![A line chart of paid revenue by region](../images/revenue.svg)

A chart is built from layers added with `+`: a line per region, and points on top. `title` and `save` are ordinary functions that take a chart. Change the extension to `.png` for an image or `.html` for a page with the chart and its data. The axis says `total (zl)` because the column has a unit.

## Shares of the total

Which region brings in the most?

```sinew
by_region = paid
  | group by region
  | summarize total = sum(amount)
  | window share: dec(1) = total / sum(total) * 100
  | sort total desc
show by_region as table
```

```text
region    total   share
text         zl  dec(1)
------  -------  ------
West    3621.97    36.2
North   2800.79    28.0
South   2231.75    22.3
East    1350.91    13.5
```

`window` adds a column computed over all rows, so `sum(total)` is the grand total. Dividing zloty by zloty gives a plain number, and `dec(1)` rounds it to one place.

## Save the results

```sinew
monthly | save "out/monthly.csv"
by_region | save "out/by-region.md"
```

`.csv` writes the data for a spreadsheet; `.md` writes a Markdown table for a wiki or a pull request.

## Guard the report

A report should fail loudly instead of publishing wrong numbers. Add checks that must hold every time it runs:

```sinew
expect sales.id is unique
expect sales.amount > 0 zl
expect count(paid) > 0
```

If one fails, the run stops with exit code 1 and lists the rows that break the rule, so a scheduled job shows up as failed.

## The whole script

```sinew
unit zl = currency "PLN"

sales   = read csv "data/sales.csv" as { amount: zl dec(2), date: date }
regions = read csv "data/regions.csv"

expect sales.id is unique
expect sales.amount > 0 zl

monthly =
  sales
  | where status == "paid"
  | join regions on region_id expect one
  | group by month(date), region
  | summarize total = sum(amount), orders = count()
  | sort month

chart(monthly, x: month, y: total)
  + line(color: region)
  + points()
  | title "Paid revenue by region"
  | save "out/revenue.svg"

show monthly | top 5 by total
```

Next: [Money in several currencies](currencies.md).
