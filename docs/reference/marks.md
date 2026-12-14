---
title: Marks
parent: Reference
nav_order: 6
---

# Marks

A mark is the shape a layer draws. Each mark is a function that returns a layer; `+` adds it to a [chart](charts.md). Named encodings in the mark override the chart's for that layer only.

The examples use this data:

```sinew
sales   = read csv "data/sales.csv" as { amount: dec(2), date: date }
regions = read csv "data/regions.csv"
monthly =
  sales
  | where status == "paid"
  | join regions on region_id
  | group by month(date), region
  | summarize total = sum(amount), orders = count()
  | sort month
totals    = monthly | group by month | summarize total = sum(total)
by_region = monthly | group by region | summarize total = sum(total)
base      = chart(monthly, x: month, y: total)
```

## line

`line(x:, y:, color:)` joins the points of each series in order of `x`, with a 2-pixel line. With `color`, there is one line per value.

```sinew
show base + line(color: region)
```

![line](../images/line.svg)

## points

`points(x:, y:, color:, size:)` draws a dot per row. `size` scales the dots by a number column. Dots have a thin ring in the background colour, so overlapping dots stay visible.

```sinew
show chart(sales, x: amount, y: id, color: status) + points()
```

![points](../images/points.svg)

## area

`area(x:, y:, color:, stack:)` fills the space under a line. Without `stack`, each series is a light wash under its line; with `stack: true`, series are stacked on top of each other, and a series with no row at some `x` counts as zero there.

```sinew
show base + area(color: region, stack: true)
```

![area](../images/area.svg)

## bars

`bars(x:, y:, color:, stack:)` draws a bar per row from zero. Bars are at most 24 pixels thick, with a rounded end away from the axis. With `color`, series stand side by side, or on top of each other with `stack: true`. A single series is labelled with its values.

A category or a date on `x` gives upright bars; a category on `y` and a number on `x` gives bars that grow to the right.

```sinew
show base + bars(color: region, stack: true)
show chart(by_region, x: total, y: region) + bars()
```

![bars](../images/bars.svg)

## rule

`rule(y: value, label: "…")` draws a dashed reference line across the chart, such as a target or a limit; `rule(x: value)` draws an upright one. The line ends in its label and value. A rule given a column draws a line at each of its values.

```sinew
show chart(totals, x: month, y: total) + line() + points() + rule(y: 3000, label: "target")
```

![rule](../images/rule.svg)

## text

`text(label:)` writes a label above each point. Label only what the reader needs: an end value or an extreme, not every point.

```sinew
show chart(by_region, x: region, y: total) + points() + text(label: total)
```

![text](../images/text.svg)

## errorbar

`errorbar(ymin:, ymax:)` draws a vertical line from `ymin` to `ymax` at each `x`, with short caps.

```sinew
show chart(totals, x: month, y: total) + errorbar(ymin: total * 0.9, ymax: total * 1.1) + points()
```

![errorbar](../images/errorbar.svg)

Values with an [error margin](language.md#error-margins) (`12.0 ± 0.4`) get error bars without `errorbar()`: `points`, `line` and single-series `bars` draw one from `value - error` to `value + error` at each point.

```sinew
measured = totals | derive total = total ± 150
show chart(measured, x: month, y: total) + points()
```

## heat

`heat(x:, y:, fill:)` draws a grid of cells, one per row, coloured from light (least) to dark (most) by `fill`. Cells large enough for their value show it.

```sinew
show chart(monthly, x: month, y: region, fill: total) + heat()
```

![heat](../images/heat.svg)

## In the terminal

`show` draws charts with Unicode characters, so they work over SSH and in CI logs: Braille dots for lines, points and areas, blocks for bars, shades for heat maps. Bars are always drawn as rows. Without colour, series are told apart by their point symbols (● ○ ◆ ◇ ■ □ ▲ △) and stacked bars by their shades (█ ▓ ▒ ░). Colour is used at a terminal unless `NO_COLOR` is set.

The pictures on this page were made by [`images/make.snw`](https://github.com/BarPos/Sinew/blob/main/docs/images/make.snw).
